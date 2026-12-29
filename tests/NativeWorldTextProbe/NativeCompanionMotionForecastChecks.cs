using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    // 第 0 步（Issue #203）：验证"逐帧预演 = 真实执行"这个地基。
    //
    // 这里验证的是**产品里的那份实现**（CompanionMotionForecast.Step），通过反射调用，
    // 避免测试里另存一份模型各自漂移。
    //
    // 真实队友身体按脚本按键跑，逐帧记录帧初/帧末状态，然后做两种比较：
    //   单帧  ：从真实帧初状态推一帧，和真实帧末比。证明"这一步的规则和碰撞顺序"是对的。
    //   连续  ：只从第 0 帧的真实状态出发，之后完全用模型自己推出来的状态接着往下算，
    //           和真实轨迹逐帧比，最后比落点。这才是"预演一串按键到落点"真正要的东西。
    //
    // 灵敏度对照：同一套连续推演，但每帧都按"什么都不按"。身体真的动了的场景里它必须明显偏离，
    // 否则说明这套比较测不出错（假绿）。
    internal static class NativeCompanionMotionForecastChecks
    {
        private const int Floor = 60;
        // "差在几像素以内才继续"的门槛。先把实测数字全部打印出来，再按这个门槛判定。
        private const float Tolerance = 2f;

        private struct Keys
        {
            internal bool Left, Right, Jump, Down, Up;
            // 每个工厂都写全五个字段：项目把"从未赋值"当错误（CS0649），只写部分字段会编译失败。
            internal static Keys None => new Keys { Left = false, Right = false, Jump = false, Down = false, Up = false };
            internal static Keys Rightward => new Keys { Left = false, Right = true, Jump = false, Down = false, Up = false };
            internal static Keys Downward => new Keys { Left = false, Right = false, Jump = false, Down = true, Up = false };
            internal static Keys Jumping => new Keys { Left = false, Right = false, Jump = true, Down = false, Up = false };
        }

        // 帧初/帧末快照。Pos/Vel/JumpCount/ReleaseJump/StairFall 是模型自己拥有的状态；
        // 其余是身体与装备参数，连续推演时按每帧真实值读（预演本来就会读当前身体的这些参数）。
        private struct Snap
        {
            internal Vector2 Pos, Vel;
            internal bool StairFall, ReleaseJump;
            internal int JumpCount;

            internal static Snap Capture(Player body) => new Snap
            {
                Pos = body.position,
                Vel = body.velocity,
                StairFall = body.stairFall,
                ReleaseJump = body.releaseJump,
                JumpCount = body.jump,
            };
        }

        private sealed class Frame
        {
            internal Snap Pre, Post;
            internal Keys Input;
        }

        private struct Result
        {
            internal string Name;
            internal int Frames, Substepped, SingleWorst, RolloutWorst;
            internal float SinglePos, SingleVel, RolloutPos, RolloutVel, RolloutLast, ControlPos, ControlLast;
            internal Vector2 Start, End;
            internal float Top;
        }

        // 通过反射调用产品里的 CompanionMotionForecast.Step 与 CompanionMotionBody.Capture。
        private sealed class ProductForecast
        {
            private readonly Type bodyType, inputType, stateType;
            private readonly MethodInfo capture, step;
            private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            internal ProductForecast()
            {
                System.Reflection.Assembly host = null;
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                    if (assembly.GetName().Name == "JueMingR.TerrariaHost") host = assembly;
                Require(host != null, "the TerrariaHost assembly is loaded");
                bodyType = host.GetType("JueMingR.TerrariaHost.Companions.CompanionMotionBody", true);
                inputType = host.GetType("JueMingR.TerrariaHost.Companions.CompanionMotionInput", true);
                stateType = host.GetType("JueMingR.TerrariaHost.Companions.CompanionMotionState", true);
                var forecastType = host.GetType("JueMingR.TerrariaHost.Companions.CompanionMotionForecast", true);
                capture = bodyType.GetMethod("Capture", Static);
                step = forecastType.GetMethod("Step", Static);
                Require(capture != null && step != null, "the product forecast exposes Capture and Step");
            }

            internal bool Step(Player body, Keys keys, ref Snap state, out bool substepped)
            {
                object input = Activator.CreateInstance(inputType);
                inputType.GetField("Left", Instance).SetValue(input, keys.Left);
                inputType.GetField("Right", Instance).SetValue(input, keys.Right);
                inputType.GetField("Jump", Instance).SetValue(input, keys.Jump);
                inputType.GetField("Down", Instance).SetValue(input, keys.Down);
                inputType.GetField("Up", Instance).SetValue(input, keys.Up);
                object owned = Activator.CreateInstance(stateType);
                stateType.GetField("Position", Instance).SetValue(owned, state.Pos);
                stateType.GetField("Velocity", Instance).SetValue(owned, state.Vel);
                stateType.GetField("StairFall", Instance).SetValue(owned, state.StairFall);
                stateType.GetField("ReleaseJump", Instance).SetValue(owned, state.ReleaseJump);
                stateType.GetField("Jump", Instance).SetValue(owned, state.JumpCount);
                object[] args = { capture.Invoke(null, new object[] { body }), input, owned, null, null };
                bool ok = (bool)step.Invoke(null, args);
                substepped = (bool)args[3];
                state.Pos = (Vector2)stateType.GetField("Position", Instance).GetValue(args[2]);
                state.Vel = (Vector2)stateType.GetField("Velocity", Instance).GetValue(args[2]);
                state.StairFall = (bool)stateType.GetField("StairFall", Instance).GetValue(args[2]);
                state.ReleaseJump = (bool)stateType.GetField("ReleaseJump", Instance).GetValue(args[2]);
                state.JumpCount = (int)stateType.GetField("Jump", Instance).GetValue(args[2]);
                return ok;
            }
        }

        internal static void Run(object context)
        {
            new Harmony("JueMingR.Tests.QuickItemOutlets").Unpatch(AccessTools.Method(typeof(Player), "Spawn"),
                HarmonyPatchType.Prefix, "JueMingR.Tests.QuickItemOutlets");
            Main.spawnTileX = 60; Main.spawnTileY = 58;
            Main.leftWorld = Main.topWorld = 0; Main.rightWorld = Main.maxTilesX * 16; Main.bottomWorld = Main.maxTilesY * 16;
            Fill(2, 118, Floor, TileID.Stone);
            NativeCompanionCoreLifecycleChecks.PrepareHuman();
            var host = Get(context, "Companions");
            var profiles = Get(host, "profiles");
            NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); Call(host, "Update", 0UL); return (bool)Get(profiles, "Ready"); });
            var originalTiles = Main.tile;
            int oldWidth = Main.maxTilesX, oldHeight = Main.maxTilesY;
            float oldRight = Main.rightWorld, oldBottom = Main.bottomWorld;
            var human = Main.LocalPlayer;
            var ownerStart = human.position;
            var ownerSpeed = human.velocity;
            var forecast = new ProductForecast();
            var results = new List<Result>();
            try
            {
                Main.maxTilesX = 160; Main.maxTilesY = 160;
                Main.rightWorld = 160 * 16; Main.bottomWorld = 160 * 16;
                Terraria.Initializers.WingStatsInitializer.Load();
                const float x = 60 * 16 + 8;

                // 站着不动：先确认模型在"什么都不发生"时也不漂。
                results.Add(Measure(host, profiles, human, forecast, "idle", x, Floor,
                    () => Fill(2, 118, Floor, TileID.Stone), _ => Keys.None, 40));
                // 平地走。
                results.Add(Measure(host, profiles, human, forecast, "flat", x, Floor,
                    () => Fill(2, 118, Floor, TileID.Stone), _ => Keys.Rightward, 60));
                // 按住跳几种时长：先空两帧让 releaseJump 为真，再按住 k 帧；跑够久让它落回地面。
                foreach (int hold in new[] { 1, 5, 10, 15, 20 })
                    results.Add(Measure(host, profiles, human, forecast, "jump" + hold, x, Floor,
                        () => Fill(2, 118, Floor, TileID.Stone),
                        tick => tick >= 2 && tick < 2 + hold ? Keys.Jumping : Keys.None, 220));
                // 穿平台：站在平台上按住下。
                results.Add(Measure(host, profiles, human, forecast, "platform", x, Floor - 4, () =>
                {
                    Fill(2, 118, Floor, TileID.Stone);
                    Fill(50, 80, Floor - 4, TileID.Platforms);
                }, tick => tick < 30 ? Keys.Downward : Keys.None, 120));
                // 走出边缘：一直往右，走出边缘后落到下层。
                results.Add(Measure(host, profiles, human, forecast, "edge", x, Floor, () =>
                {
                    Fill(2, 70, Floor, TileID.Stone);
                    Fill(2, 118, Floor + 6, TileID.Stone);
                }, _ => Keys.Rightward, 220));
                // 斜坡：向右抬升的整排斜坡砖。
                results.Add(Measure(host, profiles, human, forecast, "slope", x, Floor, () =>
                {
                    Fill(2, 118, Floor, TileID.Stone);
                    for (int column = 62; column <= 75; column++)
                    {
                        int top = Floor - 1 - (column - 62);
                        for (int row = top; row <= Floor; row++) Fill(column, column, row, TileID.Stone);
                        Require(WorldGen.SlopeTile(column, top, 2, true, true) && Main.tile[column, top].slope() == 2,
                            "slope: the ramp tile really is a right-rising slope");
                    }
                }, _ => Keys.Rightward, 120));
            }
            finally
            {
                Main.tile = originalTiles;
                Main.maxTilesX = oldWidth; Main.maxTilesY = oldHeight;
                Main.rightWorld = oldRight; Main.bottomWorld = oldBottom;
                human.position = ownerStart; human.velocity = ownerSpeed;
            }

            foreach (var result in results)
                Console.WriteLine(FormattableString.Invariant($"PREDICT {result.Name} frames={result.Frames} substep={result.Substepped} single: maxPos={result.SinglePos:F4}@{result.SingleWorst} maxVel={result.SingleVel:F4} rollout: maxPos={result.RolloutPos:F4}@{result.RolloutWorst} maxVel={result.RolloutVel:F4} last={result.RolloutLast:F4} control(noKeys): maxPos={result.ControlPos:F4} last={result.ControlLast:F4} | real: start=({result.Start.X:F1},{result.Start.Y:F1}) end=({result.End.X:F1},{result.End.Y:F1}) top={result.Top:F1}"));
            foreach (var result in results)
            {
                Require(result.Substepped == 0, result.Name + ": a frame needed native sub-stepping, which the product forecast does not cover");
                Require(result.SinglePos <= Tolerance, result.Name + ": single-frame prediction diverges from the real body");
                Require(result.RolloutPos <= Tolerance, result.Name + ": chained rollout diverges from the real body");
                // 灵敏度对照只对身体真的动了的场景要求：站着不动时"什么都不按"本来就该一致。
                if (result.Name != "idle")
                    Require(result.ControlPos > Tolerance, result.Name + ": the no-keys control did not diverge, so this comparison cannot detect errors");
            }
            Console.WriteLine("PREDICT all scenarios within " + Tolerance.ToString("F1") + " px");
        }

        private static Result Measure(object host, object profiles, Player human, ProductForecast forecast, string name, float x, int floor,
            Action terrain, Func<int, Keys> script, int frames)
        {
            using (var run = new NativeCompanionVerticalFollowChecks.Scenario(host, profiles, human, "predict-" + name, x, floor, terrain))
            using (var recorder = new Recorder(run.Body, script, forecast))
            {
                for (int tick = 0; tick < frames; tick++) run.StepOwner(Vector2.Zero);
                return recorder.Analyze(name);
            }
        }

        private static void Fill(int start, int end, int y, ushort type)
        {
            for (int x = start; x <= end; x++)
            {
                Tile tile = Main.tile[x, y];
                tile.active(true); tile.type = type;
                if (type == TileID.Platforms) tile.frameX = tile.frameY = 0;
            }
        }

        // 脚本按键 + 逐帧记录。prefix 用低优先级，保证排在产品 PlayerBefore 之后、原始 Update 之前：
        // 宿主先把导航结果写进 controlX，这里再覆盖成脚本按键，物理看到的才是脚本。
        private sealed class Recorder : IDisposable
        {
            private static Player target;
            private static Func<int, Keys> script;
            private static ProductForecast forecast;
            private static int frame;
            private static readonly List<Frame> frames = new List<Frame>();
            private static Frame pending;
            private readonly Harmony hook;

            internal Recorder(Player body, Func<int, Keys> input, ProductForecast product)
            {
                target = body; script = input; forecast = product; frame = 0; frames.Clear(); pending = null;
                hook = new Harmony("JueMingR.Tests.Forecast." + Guid.NewGuid().ToString("N"));
                var update = AccessTools.Method(typeof(Player), "Update", new[] { typeof(int) });
                const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
                hook.Patch(update,
                    prefix: new HarmonyMethod(typeof(Recorder).GetMethod(nameof(Before), flags)) { priority = Priority.Low },
                    postfix: new HarmonyMethod(typeof(Recorder).GetMethod(nameof(After), flags)));
            }

            private static void Before(Player __instance)
            {
                if (!ReferenceEquals(__instance, target) || script == null) return;
                pending = new Frame { Pre = Snap.Capture(__instance), Input = script(frame) };
                __instance.controlLeft = pending.Input.Left;
                __instance.controlRight = pending.Input.Right;
                __instance.controlJump = pending.Input.Jump;
                __instance.controlDown = pending.Input.Down;
                __instance.controlUp = pending.Input.Up;
            }

            private static void After(Player __instance)
            {
                if (!ReferenceEquals(__instance, target) || script == null || pending == null) return;
                pending.Post = Snap.Capture(__instance);
                frames.Add(pending);
                pending = null;
                frame++;
            }

            internal Result Analyze(string name)
            {
                var result = new Result { Name = name, Frames = frames.Count, SingleWorst = -1, RolloutWorst = -1 };
                if (frames.Count == 0) { script = null; target = null; return result; }

                // 单帧：每帧都从真实帧初状态出发。
                for (int index = 0; index < frames.Count; index++)
                {
                    var item = frames[index];
                    var state = item.Pre;
                    forecast.Step(target, item.Input, ref state, out bool substepped);
                    if (substepped) { result.Substepped++; continue; }
                    float deltaPos = Vector2.Distance(state.Pos, item.Post.Pos);
                    float deltaVel = Vector2.Distance(state.Vel, item.Post.Vel);
                    if (deltaPos > result.SinglePos) { result.SinglePos = deltaPos; result.SingleWorst = index; }
                    if (deltaVel > result.SingleVel) result.SingleVel = deltaVel;
                }

                // 连续：只从第 0 帧真实状态出发，之后用模型自己的状态接着算；对照组每帧都不按键。
                Rollout(false, ref result);
                Rollout(true, ref result);

                if (result.SinglePos > 1e-4f || result.RolloutPos > 1e-4f) Diagnose(name);

                result.Start = frames[0].Pre.Pos;
                result.End = frames[frames.Count - 1].Post.Pos;
                result.Top = frames[0].Post.Pos.Y;
                foreach (var item in frames) if (item.Post.Pos.Y < result.Top) result.Top = item.Post.Pos.Y;
                script = null; target = null;
                return result;
            }

            private static void Rollout(bool noKeys, ref Result result)
            {
                var carried = frames[0].Pre;
                for (int index = 0; index < frames.Count; index++)
                {
                    var item = frames[index];
                    forecast.Step(target, noKeys ? Keys.None : item.Input, ref carried, out bool substepped);
                    if (substepped) { result.Substepped++; return; }
                    float deltaPos = Vector2.Distance(carried.Pos, item.Post.Pos);
                    if (noKeys)
                    {
                        if (deltaPos > result.ControlPos) result.ControlPos = deltaPos;
                        if (index == frames.Count - 1) result.ControlLast = deltaPos;
                    }
                    else
                    {
                        float deltaVel = Vector2.Distance(carried.Vel, item.Post.Vel);
                        if (deltaPos > result.RolloutPos) { result.RolloutPos = deltaPos; result.RolloutWorst = index; }
                        if (deltaVel > result.RolloutVel) result.RolloutVel = deltaVel;
                        if (index == frames.Count - 1) result.RolloutLast = deltaPos;
                    }
                }
            }

            // 偏差现场：单帧与连续各打若干帧，便于对到具体分支。
            private static void Diagnose(string name)
            {
                int printed = 0;
                var carried = frames[0].Pre;
                for (int index = 0; index < frames.Count && printed < 24; index++)
                {
                    var item = frames[index];
                    var single = item.Pre;
                    forecast.Step(target, item.Input, ref single, out _);
                    float singleDelta = Vector2.Distance(single.Pos, item.Post.Pos);
                    forecast.Step(target, item.Input, ref carried, out _);
                    float rollDelta = Vector2.Distance(carried.Pos, item.Post.Pos);
                    if (singleDelta <= 1e-4f && rollDelta <= 1e-4f) continue;
                    printed++;
                    Console.WriteLine(FormattableString.Invariant($"DIAG {name} f={index} keys L{item.Input.Left}R{item.Input.Right}J{item.Input.Jump}D{item.Input.Down} real pre=({item.Pre.Pos.X:F2},{item.Pre.Pos.Y:F2}) v=({item.Pre.Vel.X:F3},{item.Pre.Vel.Y:F3}) stair={item.Pre.StairFall} jump={item.Pre.JumpCount} rel={item.Pre.ReleaseJump} post=({item.Post.Pos.X:F2},{item.Post.Pos.Y:F2}) v=({item.Post.Vel.X:F3},{item.Post.Vel.Y:F3}) stair={item.Post.StairFall} jump={item.Post.JumpCount} rel={item.Post.ReleaseJump} single=({single.Pos.X:F2},{single.Pos.Y:F2}) d={singleDelta:F3} roll=({carried.Pos.X:F2},{carried.Pos.Y:F2}) d={rollDelta:F3}"));
                }
            }

            public void Dispose() { hook.UnpatchAll(hook.Id); }
        }
    }
}
