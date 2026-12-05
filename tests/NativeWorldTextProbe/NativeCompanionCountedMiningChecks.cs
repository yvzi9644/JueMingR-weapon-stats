using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Llm;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionCountedMiningChecks
    {
        private static bool SkipAchievement() => false;

        internal static void Run(object context)
        {
            NativeFishingChecks.InitializeNativeEnvironment();
            Terraria.UI.ItemSorting.SetupWhiteLists();
            Framing.Initialize();
            var host = Get(context, "Companions");
            var profiles = Get(host, "profiles");
            var input = Get(context, "Input");
            var patches = new Harmony("JueMingR.Tests.CompanionCountedMining");
            // The CPU host lacks the achievement UI. The original tool
            // selection, item use, tile mutation and settlement still run.
            foreach (string name in new[] { "HandleSpecialEvent", "HandleMining", "HandleRunning" })
                patches.Patch(AccessTools.Method(typeof(Terraria.GameContent.Achievements.AchievementsHelper), name),
                    prefix: new HarmonyMethod(typeof(NativeCompanionCountedMiningChecks), nameof(SkipAchievement)));
            new Harmony("JueMingR.Tests.QuickItemOutlets").Unpatch(AccessTools.Method(typeof(Player), "Spawn"),
                HarmonyPatchType.Prefix, "JueMingR.Tests.QuickItemOutlets");
            var fixture = NativeCompanionChatChecks.Attach(host);
            try
            {
                NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return (bool)Get(profiles, "Ready"); });
                Main.leftWorld = Main.topWorld = 0;
                Main.rightWorld = Main.maxTilesX * 16;
                Main.bottomWorld = Main.maxTilesY * 16;
                Main.spawnTileX = 58;
                Main.spawnTileY = 55;
                NativeCompanionCoreLifecycleChecks.PrepareHuman();
                var human = Main.LocalPlayer;
                for (int x = 42; x <= 74; x++)
                    for (int y = 44; y <= 61; y++)
                    {
                        Main.tile[x, y].ClearEverything();
                        if (y >= 55) NativeToolsChecks.Tile(x, y, TileID.Dirt);
                    }
                const string name = "定量挖掘";
                Require((bool)Call(host, "Create", name), "create a real companion in the isolated mining fixture");
                var id = (Guid)Get(host, "LastCreatedId");
                NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return (bool)Call(profiles, "IsSaved", id); });
                var profile = ((IEnumerable<CompanionProfile>)Get(host, "Profiles")).Single(row => row.Id == id);
                var behavior = profile.Behavior;
                behavior.Follow = behavior.AttackEnabled = behavior.BuffEnabled = false;
                Require((bool)Call(host, "SetBehavior", id, behavior), "configure a stationary native companion");
                NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return (bool)Call(profiles, "IsSaved", id); });
                Require((bool)Call(host, "Join", id), "join the native mining fixture: " + GetOptional(host, "Feedback"));
                var body = (Player)Call(host, "GetBody", id);
                var actor = Call(host, "Owned", body);
                body.inventory[0].SetDefaults(ItemID.MoltenPickaxe);
                var existingDrops = new HashSet<WorldItem>(Main.item.Where(item => item?.active == true));
                var replies = new List<LlmToolResult>();
                LlmTurn Reply() => new LlmTurn("已查看原版操作回执。", Array.Empty<LlmToolCall>(), "{}");
                LlmTurn Propose(params LlmToolCall[] calls) => new LlmTurn("", calls, "{}");
                object Chat() => Call(host, "GetChat", profile.OwnerId, id);
                CompanionTaskSnapshot View() => (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, id, null);
                void Pump(Func<bool> done) => NativeQuickItemChecks.Until(() => { Call(host, "PumpChat"); return done(); });
                void Tick()
                {
                    NativeCompanionFishingLineChecks.Step(context, input, body, null);
                    // The isolated actor step omits Main's world-item pass.
                    // The original drop must age, move, collide and become
                    // eligible for the next native Player.Update to grab it.
                    for (int i = 0; i < Main.maxItems; i++)
                        if (Main.item[i]?.active == true && !existingDrops.Contains(Main.item[i])) Main.item[i].UpdateItem(i);
                }
                void Put(Player player, int x)
                {
                    player.Bottom = new Vector2(x * 16 + 8, 55 * 16);
                    player.velocity = Vector2.Zero;
                    if (player == body) Call(Get(actor, "Behavior"), "PositionChanged", body);
                }
                void Send(string playerText, LlmTurn meaning, LlmToolCall[] candidate, Action afterSend = null,
                    LlmToolCall[] continuation = null)
                {
                    lock (replies) replies.Clear();
                    fixture.Remote.FixtureMeaning = meaning;
                    fixture.Remote.FixturePlayerText = playerText;
                    fixture.Remote.Reply = request =>
                    {
                        if (request.Messages.Last().Kind == LlmMessageKind.ToolResults)
                        {
                            lock (replies) replies.AddRange(request.Messages.Last().Results);
                            return Task.FromResult(Reply());
                        }
                        return Task.FromResult(request.PlayerText == playerText ? Propose(candidate) :
                            continuation == null ? Reply() : Propose(continuation));
                    };
                    Require((bool)Call(host, "SendChat", profile.OwnerId, id, playerText, null), "send the authored mining request");
                    afterSend?.Invoke();
                    Pump(() => !(bool)Get(Chat(), "IsRunning"));
                }
                LlmToolResult Result(string call)
                {
                    lock (replies) return replies.LastOrDefault(reply => reply.Id == call);
                }
                string Describe(CompanionTaskSnapshot task) => task?.State + " " + task?.Detail + " " +
                    (task == null ? "" : String.Join(" / ", task.Attempts.Select(attempt => attempt.Detail)));
                CompanionTaskSnapshot Finish()
                {
                    for (int i = 0; i < 450 && View()?.IsActive == true; i++) Tick();
                    return View();
                }
                LlmToolCall Mining(string call, Dictionary<string, object> args) => Tool(call, "start_local_task",
                    ("operation", "mine_area"), ("arguments", args));
                Dictionary<string, object> Counted(int type, int amount, int? radius, string origin = "here")
                {
                    var args = new Dictionary<string, object> { ["destination"] = origin, ["tile_type"] = type,
                        ["mode"] = "break", ["amount"] = amount };
                    if (radius.HasValue) args["radius"] = radius.Value;
                    return args;
                }
                const int originX = 58, groundY = 55;
                void SeedTiles(bool inRange)
                {
                    Put(human, originX); Put(body, originX);
                    for (int x = 55; x <= 64; x++) NativeToolsChecks.Tile(x, groundY, TileID.Dirt);
                    if (inRange)
                        foreach (int x in new[] { 58, 59, 60 }) NativeToolsChecks.Tile(x, groundY, TileID.Stone);
                    NativeToolsChecks.Tile(57, groundY, TileID.Copper);
                    NativeToolsChecks.Tile(61, groundY, TileID.Stone);
                    NativeToolsChecks.Tile(64, groundY, TileID.Stone);
                }
                bool Live(int x, int type) => Main.tile[x, groundY].active() && Main.tile[x, groundY].type == type;
                string stone = Lang.GetItemNameValue(ItemID.StoneBlock);
                string copper = Lang.GetItemNameValue(ItemID.CopperOre);
                string raw = "请在我周围半径2格内挖掉2块" + stone + "。";
                void Denied(string text, Dictionary<string, object> args)
                {
                    Guid? previous = View()?.TaskId;
                    Send(text, NativeCompanionChatChecks.SemanticGrant(text, "mine_area"), new[] { Mining("seam", args) });
                    for (int i = 0; i < 20; i++) Tick();
                    Require(Result("seam")?.IsError == true && View()?.TaskId == previous &&
                        Live(57, TileID.Copper) && Live(61, TileID.Stone) && Live(64, TileID.Stone),
                        "bad proposal cannot admit any break or change the fixture tiles: " + text + " · " + Result("seam")?.Output);
                }

                Pump(() => (bool)Get(Chat(), "CanSend"));
                SeedTiles(false);
                Denied(raw, Counted(TileID.Stone, 2, null));
                Denied(raw, Counted(TileID.Copper, 2, 2));
                Denied(raw, Counted(TileID.Stone, 2, 2, "companion"));
                Denied(raw, Counted(TileID.Stone, 3, 2));
                Denied("半径2格以内，挖掉2块" + stone + "。", Counted(TileID.Stone, 2, null));
                Denied("在你周围两格，挖掉2块" + stone + "。", Counted(TileID.Stone, 2, null, "companion"));
                Put(body, 62);
                Denied("在我脚下，挖掉2块" + stone + "。", Counted(TileID.Stone, 2, null, "companion"));
                Put(body, originX);
                Denied("在我周围半径2格内挖掉2块" + copper + "旁边的" + stone + "。", Counted(TileID.Copper, 2, 2));
                var identity = new CompanionTaskIdentity(profile.OwnerId, id, (long)Get(host, "session"),
                    (long)Get(actor, "Generation"), ((CompanionProfile)Get(actor, "Profile")).DataEpoch);
                var observed = (CompanionTaskOutcome)Call(host, "TryGetTaskObservation", identity, "observe_tiles",
                    new Dictionary<string, object> { ["radius"] = 4, ["tile_type"] = (int)TileID.Copper },
                    Call(host, "CaptureTaskSendAnchor", human));
                Require(observed.Value != null, "the original observer supplies a real nearby decoy tile reference");
                foreach (string destructive in new[] { raw, "挖开2块" + stone + "。" })
                {
                    Guid? previous = View()?.TaskId;
                    Send(destructive, NativeCompanionChatChecks.SemanticGrant(destructive, "world_use"),
                        new[] { Tool("decoy", "start_local_task", ("operation", "world_use"),
                            ("arguments", new Dictionary<string, object> { ["action"] = "mine", ["target"] = observed.Value })) });
                    for (int i = 0; i < 20; i++) Tick();
                    Require(Result("decoy")?.IsError == true && View()?.TaskId == previous && Live(57, TileID.Copper),
                        "a single observed grid cell cannot bypass the restriction on counted destruction: " + destructive);
                }

                SeedTiles(true);
                // Change the owner after the message but before the model's
                // candidate is handled. The stone beside the new position
                // would get included if admission or arrival re-centered it.
                Send(raw, NativeCompanionChatChecks.SemanticGrant(raw, "mine_area"),
                    new[] { Mining("exact", Counted(TileID.Stone, 2, 2)) }, () => Put(human, 62));
                var exact = Finish();
                Require(Result("exact")?.IsError == false && exact?.State == "succeeded" &&
                    exact.Attempts.Single().Completed == 2 &&
                    Enumerable.Range(58, 3).Count(x => Live(x, TileID.Stone)) == 1 &&
                    Live(57, TileID.Copper) && Live(61, TileID.Stone),
                    "native counted mining settles exactly two of three original in-range stones: " + Describe(exact));
                Console.WriteLine("PASS counted mining actual native quota, immutable owner origin, nearby wrong material and out-of-range stone.");

                SeedTiles(true);
                string near = "在附近挖开1块" + stone + "。";
                Send(near, NativeCompanionChatChecks.SemanticGrant(near, "mine_area"),
                    new[] { Mining("near", Counted(TileID.Stone, 1, null, "companion")) });
                var nearby = Finish();
                Require(Result("near")?.IsError == false && nearby?.State == "succeeded" && nearby.Attempts.Single().Completed == 1 &&
                    Enumerable.Range(58, 4).Count(x => Live(x, TileID.Stone)) == 3,
                    "ordinary companion-local use still settles one actual stone without a dictated radius: " + Describe(nearby));

                SeedTiles(true);
                string all = "请把脚下的" + stone + "全挖掉。";
                Send(all, NativeCompanionChatChecks.SemanticGrant(all, "mine_area"), new[] { Mining("whole",
                    new Dictionary<string, object> { ["destination"] = "companion", ["tile_type"] = (int)TileID.Stone,
                        ["mode"] = "break", ["extent"] = "all" }) });
                var whole = Finish();
                Require(Result("whole")?.IsError == false && whole?.State == "succeeded" && whole.Attempts.Single().Completed == 3 &&
                    Enumerable.Range(58, 3).All(x => !Live(x, TileID.Stone)) && Live(61, TileID.Stone),
                    "the established whole footprint still settles all three authorized tiles: " + Describe(whole));

                SeedTiles(false);
                const int collectX = 56, collectY = groundY - 1;
                NativeToolsChecks.Tile(57, groundY, TileID.Dirt);
                NativeToolsChecks.Tile(collectX, collectY, TileID.Copper);
                Put(human, 64);
                int Ore() => body.inventory.Where(item => item?.type == ItemID.CopperOre).Sum(item => item.stack);
                int beforeOre = Ore();
                var beforeCollect = new HashSet<WorldItem>(Main.item.Where(item => item?.active == true));
                string collect = "挖一块" + copper + "。";
                var collectArgs = Counted(TileID.Copper, 1, null, "companion");
                collectArgs["mode"] = "collect";
                collectArgs["product_type"] = (int)ItemID.CopperOre;
                Send(collect, NativeCompanionChatChecks.SemanticGrant(collect, "mine_area"),
                    new[] { Mining("collect", collectArgs) });
                WorldItem copperDrop = null;
                bool observedUnsettledDrop = false;
                for (int i = 0; i < 450 && View()?.IsActive == true; i++)
                {
                    Tick();
                    copperDrop = copperDrop ?? Main.item.FirstOrDefault(item => item?.active == true &&
                        item.type == ItemID.CopperOre && !beforeCollect.Contains(item));
                    if (observedUnsettledDrop || copperDrop?.active != true || Ore() != beforeOre) continue;
                    Require(View()?.IsActive == true && View().Attempts.All(attempt => attempt.Completed == 0),
                        "a genuine copper drop on the ground does not settle collection while still outside the inventory");
                    observedUnsettledDrop = true;
                }
                var collected = View();
                Require(Result("collect")?.IsError == false && collected?.State == "succeeded" &&
                    collected.Attempts.Single().Completed == 1 && !Main.tile[collectX, collectY].active() &&
                    observedUnsettledDrop && copperDrop?.active == false && Ore() == beforeOre + 1,
                    "ordinary collecting settles once after a real drop enters the bag: " + Describe(collected) +
                    $" · drop={copperDrop?.active}/{copperDrop?.Center}/{copperDrop?.timeSinceItemSpawned} · feet={body.Bottom}");
                Console.WriteLine("PASS nearby counted use, native whole footprint and adjacent real inventory collection.");

                SeedTiles(true);
                string staged = "先原地等一下，再在我周围半径2格内挖掉2块" + stone + "。";
                var hold = Node("stand_by", new Dictionary<string, object>());
                var work = Node("mine_area", Counted(TileID.Stone, 2, 2));
                var overreach = Node("mine_area", Counted(TileID.Stone, 2, 8));
                LlmToolCall Register(string toolId, IReadOnlyDictionary<string, object> mining) => Tool(toolId, "interpret_goal",
                    ("intent", "plan"), ("subject", "附近小范围挖掘"),
                    ("requirements", new object[] { Stage("稍等", hold), Stage("挖掘", mining) }));
                LlmToolCall Submit(string toolId, IReadOnlyDictionary<string, object> step) =>
                    Tool(toolId, "start_local_task", ("steps", new object[] { step }));
                Send(staged, NativeCompanionChatChecks.SemanticGrant(staged, "stand_by", "mine_area"),
                    new[] { Register("register-expanded", overreach), Register("register-exact", work), Submit("hold", hold) },
                    () => Put(human, 62), new[] { Submit("continue-expanded", overreach), Submit("continue-exact", work) });
                var holdTask = View();
                Require(Result("register-expanded")?.IsError == true && Result("register-exact")?.IsError == false &&
                    Result("hold")?.IsError == false && holdTask?.State == "accepted",
                    "ordered registration rejects enlarged geometry and starts only the offered wait: " + Describe(holdTask));
                NativeQuickItemChecks.Until(() =>
                {
                    Tick();
                    return Result("continue-exact") != null && View()?.TaskId != holdTask.TaskId && View()?.IsActive == false;
                });
                var continued = View();
                Require(Result("continue-expanded")?.IsError == true && Result("continue-exact")?.IsError == false &&
                    continued.GoalId == holdTask.GoalId && continued.State == "succeeded" && continued.Attempts.Single().Completed == 2 &&
                    Enumerable.Range(58, 3).Count(x => Live(x, TileID.Stone)) == 1 && Live(61, TileID.Stone),
                    "background continuation consumes the same original circle and quota: " + Describe(continued));
                Console.WriteLine("PASS registered and continued native stage rejects enlargement and settles in the original radius.");
            }
            finally
            {
                fixture.Restore();
                patches.UnpatchAll(patches.Id);
            }
        }

        private static LlmToolCall Tool(string id, string name, params (string Key, object Value)[] fields) =>
            new LlmToolCall(id, name, "{}", fields.ToDictionary(field => field.Key, field => field.Value));

        private static IReadOnlyDictionary<string, object> Node(string operation, IReadOnlyDictionary<string, object> arguments) =>
            new Dictionary<string, object> { ["operation"] = operation, ["arguments"] = arguments };

        private static IReadOnlyDictionary<string, object> Stage(string name, IReadOnlyDictionary<string, object> step) =>
            new Dictionary<string, object> { ["id"] = name, ["steps"] = new object[] { step } };
    }
}
