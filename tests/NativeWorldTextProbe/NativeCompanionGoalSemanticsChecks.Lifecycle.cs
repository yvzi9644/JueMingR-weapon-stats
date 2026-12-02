using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using JueMingR.Features.MapMarkers;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionGoalSemanticsChecks
    {
        private static void CheckGoalLifecycle(object host, CompanionProfile profile, Player player,
            NativeCompanionVerticalFollowChecks.Scenario scene, int source, int exit, int floor,
            Action<string, Action, Func<string, string>[]> sendPending, Func<CompanionTaskSnapshot> taskView,
            Action<Func<string, string>> configureContinuation)
        {
            Guid profileId = profile.Id;
            int pylonRow = floor - 4;
            var ledger = (System.Collections.IDictionary)Get(host, "taskLedger");
            object Grant(string effect, params (string Key, object Value)[] scope) =>
                Fields(("effect", effect), ("scope", Fields(scope)));
            string Meaning(string raw, params object[] grants) => Turn(Use("scoped-meaning", "interpret_player_request",
                Fields(("act", "commission"), ("evidence", raw), ("effects", grants))));
            object Task(string id, params object[] steps) => Use(id, "start_local_task", Fields(("title", id), ("steps", steps)));
            void Send(string text, params Func<string, string>[] replies) => sendPending(text, null, replies);
            var worker = scene.Body;
            var actor = scene.Actor;
            var conversation = ((System.Collections.IDictionary)Get(host, "chats"))[(profile.OwnerId, profileId)];
            var previousMarkers = GetOptional(host, "TaskMarkers");
            var first = new MarkerRecord(Guid.NewGuid().ToString("N"), source + 4, floor, 8, "西桥");
            var second = new MarkerRecord(Guid.NewGuid().ToString("N"), exit + 10, floor, 8, "东桥");
            var hold = Fields(("operation", "stand_by"));
            var followStep = Fields(("operation", "follow_owner"));
            var stop = Fields(("operation", "cease_fire"));
            object Stage(string id, params object[] steps) => Fields(("id", id), ("steps", steps));
            string Reference(MarkerRecord marker) => "marker:" + marker.Id;
            Dictionary<string, object> Destination(MarkerRecord marker) => Fields(("destination", "reference"),
                ("reference", Reference(marker)));
            object MoveGrant(MarkerRecord marker) => Grant("move_to", ("destination", "reference"),
                ("reference", Reference(marker)));
            object ObserveMarkers(string id) => Use(id, "find_game", Fields(("kind", "observe"),
                ("operation", "observe_destinations")));
            bool CanAttack() => (bool)Call(host, "TaskAttackEnabled", actor);
            bool firstVisible = true;
            Set(host, "TaskMarkers", (Func<IReadOnlyList<MarkerRecord>>)(() =>
                firstVisible ? new[] { first, second } : new[] { second }));
            try
            {
                var settings = new CompanionBehavior { Follow = true, AttackEnabled = true, HealthRecoveryEnabled = false };
                if (configureContinuation != null)
                {
                    worker.inventory[41] = new Item(ItemID.VenusMagnum);
                    worker.inventory[54] = new Item(ItemID.MusketBall) { stack = 40 };
                    settings.MainWeapons = new[] { new CompanionWeaponPreference(ItemID.VenusMagnum, 0, 41) };
                }
                Require((bool)Call(host, "SetBehavior", profileId, settings) && CanAttack(),
                    "ordinary attack preference is really enabled before the cease-fire");
                var firstMove = Fields(("operation", "move_to"), ("arguments", Destination(first)));
                const string commissionText = "先停火，再去西桥，到了原地等我。";
                Send(commissionText, _ => Meaning(commissionText, Grant("cease_fire"), MoveGrant(first),
                        Grant("stand_by")), _ => Turn(ObserveMarkers("lifecycle-marker")),
                    _ => Turn(Task("lifecycle-commission", stop, firstMove, hold)),
                    wire =>
                    {
                        Require(ToolReceipt(wire, "lifecycle-commission").Contains("accepted"), "same native goal accepted: " + wire);
                        return Text("已出发。");
                    });
                var failedJob = taskView();
                if (configureContinuation != null)
                {
                    int replies = 0;
                    configureContinuation(wire =>
                    {
                        int exchange = Interlocked.Increment(ref replies);
                        if (exchange == 1)
                            return Turn(Task("cease-after-body", firstMove, hold));
                        Require(exchange == 2 && ToolReceipt(wire, "cease-after-body").Contains("accepted"),
                            "the real background planner re-admits only the original unfinished route and wait: " +
                            ToolReceipt(wire, "cease-after-body"));
                        return Text("继续前往原地点。");
                    });
                    int charge = worker.inventory[54].stack;
                    for (int tick = 0; tick < 8 && !taskView().Attempts.Any(row => row.Operation == "cease_fire"); tick++)
                        scene.StepOwner(Vector2.Zero);
                    Require(taskView().IsActive && !CanAttack(), "cease-fire has settled before the original trip is interrupted");
                    worker.KillMe(PlayerDeathReason.ByCustomReason("softcore cease-fire continuation fixture"), 999, 0);
                    Require(worker.dead, "ordinary native softcore death");
                    worker.respawnTimer = 1;
                    NativeQuickItemChecks.Until(() => { scene.StepOwner(Vector2.Zero); return !worker.dead; });
                    const int enemySlot = 17;
                    var oldEnemy = Main.npc[enemySlot];
                    var enemy = Main.npc[enemySlot] = new NPC();
                    NativeCompanionNavigationChecks.InitializeTarget(enemy, enemySlot,
                        new Vector2((float)((first.X + 9) * 16), worker.Center.Y));
                    enemy.damage = 0;
                    try
                    {
                        void Frame()
                        {
                            scene.StepOwner(Vector2.Zero);
                            bool serverFrame = Main.dedServ;
                            try
                            {
                                // The original server frame does not need
                                // client texture assets in this CPU fixture.
                                Main.dedServ = true;
                                enemy.UpdateNPC(enemySlot);
                            }
                            finally { Main.dedServ = serverFrame; }
                        }
                        for (int tick = 0; tick < 600 && (taskView().TaskId == failedJob.TaskId || taskView().IsActive ||
                            GetOptional(conversation, "Planner") != null); tick++)
                        {
                            Frame();
                            Require(!worker.controlUseItem && worker.inventory[54].stack == charge && !CanAttack(),
                                "the actual resumed body never presses or fires the native weapon before explicit release");
                            if (tick % 6 == 0) Thread.Sleep(1);
                        }
                        var renewed = taskView();
                        Require(Volatile.Read(ref replies) == 2 && failedJob.TaskId != renewed.TaskId &&
                            failedJob.GoalId == renewed.GoalId && renewed.State == "succeeded" &&
                            renewed.Attempts.Select(row => row.Operation).SequenceEqual(new[] { "move_to", "stand_by" }) &&
                            Math.Abs(worker.Bottom.X - (first.X * 16 + 8)) < 16,
                            "real body recovery and background replanning finish only the original travel and wait: " + renewed.Detail);
                        worker.KillMe(PlayerDeathReason.ByCustomReason("softcore finished cease-fire fixture"), 999, 0);
                        Require(worker.dead, "ordinary native softcore death after the route and waiting steps succeeded");
                        worker.respawnTimer = 1;
                        NativeQuickItemChecks.Until(() => { Frame(); return !worker.dead; });
                        for (int tick = 0; tick < 30; tick++)
                        {
                            Frame();
                            Require(!worker.controlUseItem && worker.inventory[54].stack == charge && !CanAttack(),
                                "the settled goal's live cease-fire also survives a later legal respawn");
                        }
                        Require(taskView().TaskId == renewed.TaskId && taskView().State == "succeeded" &&
                            ((CompanionTaskSnapshot)Call(host, "StopTask", profile.OwnerId, profileId, renewed.TaskId)).TaskId == renewed.TaskId,
                            "completed effects stay settled and their ongoing cease-fire can still be explicitly cancelled");
                        bool pressed = false;
                        for (int tick = 0; tick < 140 && worker.inventory[54].stack == charge; tick++)
                        {
                            Frame();
                            pressed |= worker.controlUseItem;
                        }
                        Require(CanAttack() && pressed && worker.inventory[54].stack < charge,
                            "the same native weapon and target have a real attack pulse and ammo debit after explicit release");
                        Console.WriteLine("PASS III real softcore recovery + background planner retain no-fire native input; explicit release fires and debits ammo.");
                    }
                    finally
                    {
                        configureContinuation(null);
                        Main.npc[enemySlot] = oldEnemy;
                    }
                    return;
                }
                firstVisible = false;
                for (int tick = 0; tick < 3 && taskView().IsActive; tick++)
                {
                    NativeQuickItemChecks.BeginWorldStep();
                    Call(host, "PumpTask", actor);
                }
                var failed = taskView();
                Require(failed.State == "failed" && failed.Attempts.Any(entry =>
                    entry.Operation == "cease_fire" && entry.State == "succeeded") && !CanAttack() &&
                    failed.TaskId == failedJob.TaskId,
                    "a native marker resolution failure retires travel while retaining the executed cease-fire: " + failed.Detail);
                firstVisible = true;
                const string walk = "那这段走路过去，到了照旧等我。";
                Send(walk, _ => Turn(Use("cease-revise-meaning", "interpret_player_request",
                        Fields(("act", "revise"), ("evidence", walk), ("travel", "walk")))),
                    _ => Turn(Use("cease-revise-route", "revise_goal_travel",
                        Fields(("goal_id", failed.GoalId.ToString("N")), ("mode", "walk")))),
                    wire =>
                    {
                        Require(ToolReceipt(wire, "cease-revise-route").Contains("已受理"), "verified restart accepted: " + wire);
                        return Text("改为走路。");
                    });
                var retry = taskView();
                Require(retry.GoalId == failed.GoalId && retry.TaskId != failed.TaskId && !CanAttack(),
                    "new attempt immediately keeps the same goal's live cease-fire");
                for (int tick = 0; tick < 450 && taskView().IsActive; tick++)
                {
                    scene.StepOwner(Vector2.Zero);
                    Require(!CanAttack(), "real body stays under cease-fire throughout the retried route");
                }
                var settled = taskView();
                Require(settled.State == "succeeded" && settled.Attempts.Select(row => row.Operation)
                    .SequenceEqual(new[] { "move_to", "stand_by" }) && worker.Bottom.X > (source + 2) * 16 &&
                    !CanAttack() && (bool)Get(Get(actor, "TaskTravel"), "LocalHold"),
                    "real arrival followed by original wait never replays the completed cease-fire: " + settled.Detail);
                Require(((CompanionTaskSnapshot)Call(host, "StopTask", profile.OwnerId, profileId, settled.TaskId)).TaskId ==
                    settled.TaskId && CanAttack(), "explicit cancellation releases this goal's cease-fire");
                Console.WriteLine("PASS III native route failure, same-goal walking retry and actual standby retain completed cease-fire; explicit cancellation releases it.");

                NativeCompanionFacilityFollowChecks.PlacePylon(source, pylonRow, TeleportPylonType.Victory);
                NativeCompanionFacilityFollowChecks.PlacePylon(exit, pylonRow, TeleportPylonType.Underground);
                Main.npc[0] = NativeCompanionFacilityFollowChecks.PylonResident(NPCID.Guide, 0, exit + 3, floor);
                Main.npc[1] = NativeCompanionFacilityFollowChecks.PylonResident(NPCID.Merchant, 1, exit + 4, floor);
                string entryName = Lang.GetItemNameValue(ItemID.TeleportationPylonVictory);
                string exitName = Lang.GetItemNameValue(ItemID.TeleportationPylonUnderground);
                string entryRef = "pylon:" + source + ":" + pylonRow + ":" + (int)TeleportPylonType.Victory;
                string outboundRef = "pylon:" + exit + ":" + pylonRow + ":" + (int)TeleportPylonType.Underground;
                player.Bottom = worker.Bottom = new Vector2(source * 16 + 8, floor * 16);
                player.velocity = worker.velocity = Vector2.Zero;
                Call(Get(actor, "Behavior"), "PositionChanged", worker);
                const string both = "先去西桥，再去东桥。收尾时原地待命。";
                var moves = Fields(("operation", "move_to"), ("each", new[] { Destination(first), Destination(second) }));
                Send(both, _ => Meaning(both, MoveGrant(first), MoveGrant(second), Grant("stand_by")),
                    _ => Turn(ObserveMarkers("two-leg-markers")),
                    _ => Turn(Use("two-leg-plan", "interpret_goal", Fields(("intent", "plan"), ("subject", "两段桥再待命"),
                        ("requirements", new[] { Stage("bridges", moves), Stage("finish", hold) }))),
                        Task("two-leg-native", moves)),
                    wire =>
                    {
                        Require(ToolReceipt(wire, "two-leg-native").Contains("accepted"), "native same-cursor each accepted: " + wire);
                        return Text("按顺序走两段。");
                    });
                var task = taskView();
                var nativeJob = ledger[task.TaskId];
                for (int tick = 0; tick < 8 && GetOptional(nativeJob, "Current") == null; tick++) scene.StepOwner(Vector2.Zero);
                var attemptA = Get(nativeJob, "Current");
                Require((int)Get(nativeJob, "Iteration") == 0, "real first leg is in flight at message receipt");
                var goal = Get(conversation, "Goal");
                var originalStages = Get(goal, "Stages");
                int version = (int)Get(goal, "Version"), cursor = (int)Get(nativeJob, "Cursor");
                long epoch = (long)Get(conversation, "ControlEpoch");
                const string changeTail = "收尾改成跟随我";
                string changeText = "当前这趟得从" + entryName + "传到" + exitName + "，" + changeTail + "。";
                Func<string, string>[] Replies(string id, bool accept) => new Func<string, string>[]
                {
                    _ => Turn(Use(id + "-seal", "interpret_player_request", Fields(("act", "revise"),
                        ("evidence", changeText), ("travel", "required_pylon"), ("source_pylon_name", entryName),
                        ("destination_pylon_name", exitName), ("effects", new[] { Fields(("effect", "follow_owner"),
                            ("evidence", changeTail)) })))),
                    _ => Turn(Use(id + "-observe", "find_game", Fields(("kind", "observe"), ("operation", "observe_travel")))),
                    _ => Turn(Use(id, "interpret_goal", Fields(("intent", "revise"), ("goal_id", task.GoalId.ToString("N")),
                        ("travel", Fields(("mode", "required_pylon"), ("source_pylon", entryRef), ("destination_pylon", outboundRef))),
                        ("requirements", new[] { Stage("finish", followStep) })))),
                    wire =>
                    {
                        string receipt = ToolReceipt(wire, id);
                        Require(accept ? receipt.Contains("已受理当前目标的交通改法") && receipt.Contains("已更新后续要求") :
                            receipt.Contains("goal_stale"), "whole transaction checks actual route identity: " + receipt);
                        return Text(accept ? "均已修改。" : "原计划继续。");
                    }
                };
                using (var responseGate = new ManualResetEventSlim())
                {
                    var delayed = Replies("stale-leg", false);
                    var interpret = delayed[0];
                    delayed[0] = wire =>
                    {
                        Require(responseGate.Wait(TimeSpan.FromSeconds(15)), "second leg starts before model output");
                        return interpret(wire);
                    };
                    sendPending(changeText, () =>
                    {
                        for (int tick = 0; tick < 275 &&
                            ((int)Get(nativeJob, "Iteration") == 0 || GetOptional(nativeJob, "Current") == null); tick++)
                            scene.StepOwner(Vector2.Zero);
                        Require((int)Get(nativeJob, "Cursor") == cursor && (int)Get(nativeJob, "Iteration") == 1 &&
                            !ReferenceEquals(attemptA, Get(nativeJob, "Current")) &&
                            ((CompanionTaskSnapshot)Get(nativeJob, "View")).Attempts.Any(row =>
                                row.Iteration == 0 && row.State == "succeeded"),
                            "actual A arrival crosses into the native B iteration while the first reply is pending");
                        responseGate.Set();
                    }, delayed);
                }
                Require(ReferenceEquals(originalStages, Get(goal, "Stages")) && (int)Get(goal, "Version") == version &&
                    (long)Get(conversation, "ControlEpoch") == epoch && Get(nativeJob, "TravelMethod").ToString() == "Automatic",
                    "neither the new transport nor the new tail applies to the other iteration");
                const string quotedChange = "请把『改走陆路』换一种说法。";
                Send(quotedChange,
                    _ => Turn(Use("quoted-route-meaning", "interpret_player_request",
                        Fields(("act", "revise"), ("evidence", quotedChange), ("travel", "walk")))),
                    wire =>
                    {
                        string receipt = ToolReceipt(wire, "quoted-route-meaning");
                        Require(receipt.Contains("semantic_effect_source"), "text rewrite cannot seal a live route revision: " + receipt);
                        return Text("这是文字改写。");
                    });
                Require(taskView().IsActive && taskView().TaskId == task.TaskId &&
                    Get(nativeJob, "TravelMethod").ToString() == "Automatic" && (int)Get(goal, "Version") == version,
                    "the active native B leg still uses the original route after the quoted instruction");
                Send(changeText, Replies("same-leg", true));
                Require((int)Get(goal, "Version") == version + 1 && (long)Get(conversation, "ControlEpoch") == epoch + 1 &&
                    Get(nativeJob, "TravelMethod").ToString() == "RequirePylon" && !ReferenceEquals(originalStages, Get(goal, "Stages")),
                    "on the same unchanged leg the native method and future requirement commit together once");
                Console.WriteLine("PASS IV a genuine A-to-B each transition rejects both edits; the unchanged-leg positive commits both once.");
            }
            finally
            {
                Call(host, "StopTask", profile.OwnerId, profileId, null);
                Set(host, "TaskMarkers", previousMarkers);
            }
        }
    }
}
