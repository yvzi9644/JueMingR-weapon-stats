using System;
using System.Linq;
using System.Threading;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionGoalSemanticsChecks
    {
        private static void CheckCombatTakeover(object host, CompanionProfile profile,
            NativeCompanionVerticalFollowChecks.Scenario scene, Action<string, Action, Func<string, string>[]> send,
            Func<CompanionTaskSnapshot> taskView, Action<Func<string, string>> configureContinuation)
        {
            Lighting.Mode = Terraria.Graphics.Light.LightMode.Color;
            PopupText.popupText = Enumerable.Range(0, 20).Select(_ => new PopupText()).ToArray();
            NativeCompanionCommandSemanticsChecks.PrepareAreaCombatDrops();
            Player worker = scene.Body;
            for (int i = 0; i < 58; i++) worker.inventory[i] = new Item();
            worker.inventory[41] = new Item(ItemID.VenusMagnum);
            Require((bool)Call(host, "SetBehavior", profile.Id, new CompanionBehavior
            {
                Follow = true,
                AttackEnabled = true,
                HealthRecoveryEnabled = false,
                MainWeapons = new[] { new CompanionWeaponPreference(ItemID.VenusMagnum, 0, 41) }
            }), "main weapon and attack settings are genuinely enabled");

            const int targetSlot = 17;
            const int reachableSlot = 18;
            var prior = Main.npc[targetSlot];
            var priorReachable = Main.npc[reachableSlot];
            var target = Main.npc[targetSlot] = new NPC();
            NativeCompanionNavigationChecks.InitializeTarget(target, targetSlot, worker.Center + new Vector2(135f, 0));
            target.damage = 0;
            target.life = target.lifeMax = 55;
            target.dontTakeDamage = true;
            var reachable = Main.npc[reachableSlot] = new NPC();
            NativeCompanionNavigationChecks.InitializeTarget(reachable, reachableSlot, worker.Center + new Vector2(160f, 0));
            reachable.damage = 0;
            reachable.life = reachable.lifeMax = 55;
            try
            {
                const string stop = "先停火";
                string clear = "拿到" + Lang.GetItemNameValue(ItemID.Gel) + "以后清理我周围50格的怪";
                string raw = stop + "，随后" + clear + "。";
                var area = Fields(("radius", 50));
                object Condition(bool execution = false)
                {
                    var condition = Fields(("observation", "has_item"), ("arguments", Fields(("item_type", (int)ItemID.Gel))),
                        ("expected", true), ("wait", true));
                    if (execution) condition["timeout_ticks"] = 1200;
                    return condition;
                }
                var effects = new object[]
                {
                    Fields(("effect", "cease_fire"), ("evidence", stop)),
                    Fields(("effect", "clear_area"), ("scope", area), ("evidence", clear), ("condition", Condition()))
                };
                var steps = new object[]
                {
                    Fields(("operation", "cease_fire")),
                    Fields(("operation", "clear_area"), ("arguments", area), ("condition", Condition(execution: true)))
                };
                void Order(string text, object[] orderedEffects, object[] orderedSteps) => send(text, null, new Func<string, string>[]
                {
                    _ => Turn(Use("combat-meaning", "interpret_player_request",
                        Fields(("act", "commission"), ("evidence", text), ("effects", orderedEffects)))),
                    wire =>
                    {
                        Require(ToolReceipt(wire, "combat-meaning").Contains("独立判读"),
                            "the real semantic exchange is sealed: " + ToolReceipt(wire, "combat-meaning"));
                        return Turn(Use("combat-submit", "start_local_task", Fields(("steps", orderedSteps))));
                    },
                    wire =>
                    {
                        string receipt = ToolReceipt(wire, "combat-submit");
                        Require(receipt.Contains("accepted"), "the real chat admitted both ordered effects: " + receipt);
                        return Text("按顺序执行。");
                    }
                });
                Order(raw, effects, steps);
                var accepted = taskView();
                bool AttackEnabled() => (bool)Call(host, "TaskAttackEnabled", scene.Actor);
                void Frame()
                {
                    scene.StepOwner(Vector2.Zero);
                    bool server = Main.dedServ;
                    try
                    {
                        Main.dedServ = true;
                        if (target.active) target.UpdateNPC(targetSlot);
                        if (reachable.active) reachable.UpdateNPC(reachableSlot);
                    }
                    finally { Main.dedServ = server; }
                    NativeCompanionNavigationChecks.UpdateOwnedShots(worker);
                }
                for (int frame = 0; frame < 25; frame++)
                {
                    Frame();
                    Require(!AttackEnabled() && !worker.controlUseItem,
                        "the sealed cease-fire really suppresses weapon input while the next step waits on inventory");
                }
                Require(taskView().Attempts.Any(row => row.Operation == "cease_fire" && row.State == "succeeded") &&
                    !taskView().Attempts.Any(row => row.Operation == "clear_area"),
                    "only the cease-fire is executed before its authorized successor is eligible");
                worker.inventory[12] = new Item(ItemID.Gel);
                bool consideredReachable = false;
                for (int frame = 0; frame < 1020 && taskView().IsActive; frame++)
                {
                    Frame();
                    var controller = GetOptional(scene.Actor, "TaskCombat");
                    consideredReachable |= controller != null && ReferenceEquals(GetOptional(controller, "Target"), reachable);
                    Require(!AttackEnabled() && !worker.controlUseItem,
                        "both candidates preserve cease-fire without ammo: frame=" + frame + ", enabled=" + AttackEnabled() +
                        ", used=" + worker.controlUseItem + ", held=" + worker.HeldItem.type + ", ready=" + consideredReachable +
                        ", task=" + taskView().Detail);
                }
                var failed = taskView();
                Require(consideredReachable && failed.TaskId == accepted.TaskId && failed.State == "partial" && reachable.life == 55 &&
                    !AttackEnabled(), "the invulnerable candidate cannot starve the second; failed firearm intake leaves the hold in force");
                worker.inventory[54] = new Item(ItemID.MusketBall) { stack = 40 };
                for (int frame = 0; frame < 36; frame++) Frame();
                Require(reachable.life == 55 && worker.inventory[54].stack == 40 && !AttackEnabled(),
                    "supplying ammunition after the failed order does not resume ordinary attacks");
                target.active = false;
                const string retry = "现在清理我周围50格的怪。";
                Order(retry, new[] { Fields(("effect", "clear_area"), ("scope", area)) },
                    new[] { Fields(("operation", "clear_area"), ("arguments", area)) });
                var retried = taskView();
                bool pressed = false;
                for (int frame = 0; frame < 260 && taskView().IsActive; frame++)
                {
                    Frame();
                    pressed |= worker.controlUseItem;
                }
                var complete = taskView();
                Require(complete.TaskId == retried.TaskId && complete.State == "succeeded" && complete.Attempts.Last().Completed == 1 &&
                    pressed && worker.inventory[54].stack < 40 && reachable.life <= 0 && AttackEnabled(),
                    "the later authorized actual native attack consumes the hold, spends ammunition and defeats the enemy: " + complete.Detail);
                Console.WriteLine("PASS clear-area rotates past an invulnerable target; no-ammo attempt preserves cease-fire, and explicit retry defeats the next enemy natively.");

                Order("现在停火。", new[] { Fields(("effect", "cease_fire")) },
                    new[] { Fields(("operation", "cease_fire")) });
                for (int i = 0; i < 8 && taskView().IsActive; i++) Frame();
                Require(!AttackEnabled() && taskView().State == "succeeded", "a separate cease-fire has settled before the fresh staged goal");
                var owner = Main.LocalPlayer;
                owner.Bottom = new Vector2(worker.Bottom.X + 22 * 16, worker.Bottom.Y);
                owner.velocity = Vector2.Zero;
                NativeCompanionNavigationChecks.InitializeTarget(reachable, reachableSlot, worker.Center + new Vector2(9 * 16, 0));
                reachable.damage = 0;
                reachable.life = reachable.lifeMax = 55;
                const string staged = "先走到我这里，再清理我周围50格的怪。";
                var walking = Fields(("destination", "here"));
                var walk = Fields(("operation", "move_to"), ("arguments", walking));
                var clearStage = Fields(("operation", "clear_area"), ("arguments", area));
                object Stage(string name, object step) => Fields(("id", name), ("steps", new[] { step }));
                object Submit(string id, object step) => Use(id, "start_local_task", Fields(("steps", new[] { step })));
                send(staged, null, new Func<string, string>[]
                {
                    _ => Turn(Use("staged-meaning", "interpret_player_request", Fields(("act", "commission"), ("evidence", staged),
                        ("effects", new[] { Fields(("effect", "move_to"), ("scope", walking)), Fields(("effect", "clear_area"), ("scope", area)) })))),
                    _ => Turn(Use("staged-register", "interpret_goal", Fields(("intent", "plan"), ("subject", "先走再清"),
                        ("requirements", new[] { Stage("walk", walk), Stage("clear", clearStage) }))), Submit("staged-walk", walk)),
                    wire =>
                    {
                        Require(ToolReceipt(wire, "staged-walk").Contains("accepted"), "only the registered travel stage is admitted: " + wire);
                        return Text("先走到发话点。");
                    }
                });
                var firstLeg = taskView();
                int ammunition = worker.inventory[54].stack;
                float departure = worker.Bottom.X;
                bool PassesHeldWeapon() => !worker.controlUseItem && worker.inventory[54].stack == ammunition &&
                    reachable.life == 55 && !AttackEnabled();
                for (int frame = 0; frame < 14; frame++)
                {
                    Frame();
                    Require(taskView().TaskId == firstLeg.TaskId && PassesHeldWeapon(),
                        "a registered but unsubmitted combat stage must retain cease-fire throughout the physical first approach");
                }
                Require(worker.Bottom.X > departure && taskView().IsActive, "the body really moves into range of a living attackable enemy");
                void Pause(bool paused, Guid task)
                {
                    string order = paused ? "把这项委托暂停一下。" : "现在接着做这项委托。";
                    var scope = Fields(("paused", paused));
                    send(order, null, new Func<string, string>[]
                    {
                        _ => Turn(Use("staged-control-meaning", "interpret_player_request", Fields(("act", "commission"), ("evidence", order),
                            ("effects", new[] { Fields(("effect", "set_task_paused"), ("scope", scope)) })))),
                        _ => Turn(Use("staged-control", "start_local_task", Fields(("operation", "set_task_paused"),
                            ("arguments", Fields(("task_id", task.ToString("N")), ("paused", paused)))))),
                        wire =>
                        {
                            Require(ToolReceipt(wire, "staged-control").Contains(paused ? "paused" : "running"),
                                "native staged task changes its actual pause state: " + ToolReceipt(wire, "staged-control"));
                            return Text("按原任务回执继续。");
                        }
                    });
                }
                Pause(true, firstLeg.TaskId);
                for (int frame = 0; frame < 8; frame++) { Frame(); Require(PassesHeldWeapon(), "pause does not release existing cease-fire"); }
                Pause(false, firstLeg.TaskId);

                int acceptedLegs = 0, acceptedCombat = 0;
                configureContinuation(wire =>
                {
                    if (wire.Contains("\"tool_call_id\":\"staged-continued-walk\""))
                    {
                        Require(ToolReceipt(wire, "staged-continued-walk").Contains("accepted"), "native recovery re-admits the original move");
                        Interlocked.Increment(ref acceptedLegs);
                        return Text("仍执行原来的移动。");
                    }
                    if (wire.Contains("\"tool_call_id\":\"staged-continued-combat\""))
                    {
                        Require(ToolReceipt(wire, "staged-continued-combat").Contains("accepted"), "the next actual combat stage is admitted");
                        Interlocked.Increment(ref acceptedCombat);
                        return Text("到达后才执行清场。");
                    }
                    return Volatile.Read(ref acceptedLegs) == 0 ?
                        Turn(Submit("staged-continued-walk", walk)) : Turn(Submit("staged-continued-combat", clearStage));
                });
                worker.KillMe(Terraria.DataStructures.PlayerDeathReason.ByCustomReason("验证原版死亡仍保留分期停火"), 999, 0);
                Require(worker.dead, "genuine softcore death interrupts the approach");
                worker.respawnTimer = 1;
                NativeQuickItemChecks.Until(() => { Frame(); return !worker.dead; });
                bool actualCombatInput = false;
                for (int frame = 0; frame < 700 && (Volatile.Read(ref acceptedCombat) == 0 || taskView().IsActive); frame++)
                {
                    Frame();
                    Call(host, "PumpChat");
                    var current = taskView();
                    if (current.Attempts.Any(row => row.Operation == "clear_area"))
                        actualCombatInput |= worker.controlUseItem;
                    else Require(PassesHeldWeapon(), "the legally respawned body still cannot fire in the actual approach");
                    if (frame % 6 == 0) Thread.Sleep(1);
                }
                var stagedDone = taskView();
                Require(stagedDone.GoalId == firstLeg.GoalId && stagedDone.State == "succeeded" &&
                    stagedDone.Attempts.Last().Operation == "clear_area" && stagedDone.Attempts.Last().Completed == 1 &&
                    Volatile.Read(ref acceptedLegs) == 1 && Volatile.Read(ref acceptedCombat) == 1 &&
                    actualCombatInput && worker.inventory[54].stack < ammunition && reachable.life <= 0 && AttackEnabled(),
                    "the first stage never shoots and the resumed explicit later stage actually debits ammo and defeats the enemy: " + stagedDone.Detail);
                Console.WriteLine("PASS separate cease-fire survives a staged approach, user pause and softcore continuation; its later clear stage fires natively.");
            }
            finally
            {
                configureContinuation(null);
                Main.npc[targetSlot] = prior;
                Main.npc[reachableSlot] = priorReachable;
            }
        }
    }
}
