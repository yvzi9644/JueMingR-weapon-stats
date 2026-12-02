using System;
using System.Collections.Generic;
using System.Linq;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Llm;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionFieldChatChecks
    {
        internal static void CheckExplicitPool(object host, Player body, Action step, string chosenSite,
            Action<CompanionTaskSnapshot> confirmWet)
        {
            using (var chat = new FieldChat(host, body, step))
            {
                const string subject = "刚指定的水池";
                const string request = "请就在" + subject + "钓鱼。";
                var unknown = "site:" + Guid.NewGuid().ToString("N");
                var hold = chat.Send("先原地待命。", "stand_by", new[] { Execute("stand_by") }).Single();
                var before = chat.TaskIds();
                var prior = chat.Current;
                Require(!hold.IsError && prior?.IsActive == true, "an independent current commission owns the actor before the invalid site proposal");
                string rejected = Submit(unknown);
                Require(before.SetEquals(chat.TaskIds()) && prior?.TaskId == chat.Current?.TaskId &&
                    rejected.Contains("site_witness"), "an unavailable explicit witness cannot replace the previous operation: " + rejected);
                string accepted = Submit(chosenSite);
                var task = chat.Current;
                var bound = (IEnumerable<string>)Get(Get(chat.Actor, "TaskWork"), "FixedSiteReferences");
                Require(task.State == "accepted" && !before.Contains(task.TaskId) && bound.SequenceEqual(new[] { chosenSite }),
                    "actual explicit fish admission retains the original sealed site token: " + accepted);
                Console.WriteLine("PASS R5 explicit fishing witness: invalid token left the task untouched, current token admitted the same site.");
                confirmWet(task);

                string Submit(string reference)
                {
                    var scope = new Dictionary<string, object>
                    {
                        ["destination"] = "site", ["reference"] = reference, ["liquid"] = "water",
                        ["purpose"] = "fish", ["relative_to"] = "here", ["radius"] = 250
                    };
                    var meaning = Tool("interpret_player_request", ("act", "commission"), ("evidence", request),
                        ("effects", new object[] { new Dictionary<string, object> { ["effect"] = "fish_at", ["scope"] = scope } }));
                    var semanticTurn = NativeCompanionContinuityChecks.ProtocolReply(null, Wire("exact-fish-effect", meaning));
                    string decision = null;
                    chat.Replay(request, "fish_at", (connection, turn, round) =>
                    {
                        if (round == 1)
                            return NativeCompanionContinuityChecks.ProtocolReply(null, Wire("read-real-bank", Tool("find_game",
                                ("kind", "sites"), ("arguments", new Dictionary<string, object> { ["limit"] = 8 }))));
                        var wire = String.Join(" | ", turn.Messages.SelectMany(message => message.Results ?? Array.Empty<LlmToolResult>())
                            .Select(result => result.Output));
                        if (round == 2)
                        {
                            Require(wire.Contains(chosenSite), "the actual site lookup exposes the previously measured pool: " + wire);
                            return NativeCompanionContinuityChecks.ProtocolReply(null, Wire("commit-exact-fish", Tool("interpret_goal",
                                ("intent", "commission"), ("action", "fish"), ("subject", subject), ("liquid", "water"),
                                ("purpose", "fish"), ("relative_to", "here"), ("radius", 250), ("commit", true))));
                        }
                        decision = wire;
                        return new LlmTurn("以实际回执为准。", Array.Empty<LlmToolCall>(), "{}");
                    }, meaning: semanticTurn);
                    return decision ?? chat.Transcript();
                }
            }
        }

        internal static void CheckFishingProgressAfterDeath(object host, Player body, Action step, Rectangle pool)
        {
            using (var chat = new FieldChat(host, body, step))
            {
                string species = Lang.GetItemNameValue(ItemID.Bass);
                var scope = new Dictionary<string, object>
                {
                    ["destination"] = "here", ["quantity"] = 2, ["item_type"] = (int)ItemID.Bass
                };
                body.inventory[20] = new Item(ItemID.Bass) { stack = 3 };
                int initial = Bass();
                var original = Submit("在这里替我钓两条" + species + "。");
                FeedOne();
                for (int i = 0; i < 240 && Count() != 1; i++) step();
                Require(Count() == 1 && Bass() == initial + 1 && chat.Current.IsActive,
                    "the first real native GetItem records one catch and ignores the pre-existing Bass stack");

                foreach (var item in body.inventory.Where(item => item?.bait > 0)) item.TurnToAir();
                for (int i = 0; i < 300 && chat.Current.State != "waiting"; i++) step();
                Require(Count() == 1 && chat.Current.State == "waiting" && Bass() == initial + 1,
                    "the equipment wait preserves 1/2 progress and the accepted inventory item: " +
                    Details(chat.Current) + " catch=" + Count() + " inventory=" + Bass() +
                    " nativeBait=" + body.GetFishingConditions().BaitItemType);
                body.inventory[5] = new Item(ItemID.Worm) { stack = 20 };

                body.KillMe(PlayerDeathReason.ByCustomReason("isolated softcore catch progress"), 999, 0);
                var retired = chat.TaskSnapshot(original.TaskId);
                Require(body.dead && retired.State == "cancelled" && retired.Attempts.Last().Completed == 1 && Bass() == initial + 1,
                    "native softcore death withdraws the attempt and preserves its one real accepted Bass");
                int plannerCalls = 0;
                chat.OnPlanner(_ =>
                {
                    plannerCalls++;
                    return new LlmTurn("保留已取得的渔获。", Array.Empty<LlmToolCall>(), "{}");
                });
                for (int i = 0; i < 480 && (body.dead || chat.Current.TaskId == original.TaskId); i++) step();
                var continued = chat.Current;
                var newJob = GetOptional(chat.Actor, "TaskWork");
                var remaining = ((IEnumerable<CompanionTaskStep>)Get(newJob, "Steps")).Single();
                Require(!body.dead && continued.TaskId != original.TaskId && continued.GoalId == original.GoalId &&
                    Equals(remaining.Arguments["quantity"], 1) && plannerCalls == 0,
                    "natural revival admits only the single previously authorized catch still owed");
                FeedOne();
                for (int i = 0; i < 240 && chat.Current.IsActive; i++) step();
                var finished = chat.Current;
                Require(finished.State == "succeeded" && Count() == 2 && Bass() == initial + 2 &&
                    finished.Attempts.Last().Value == ItemID.Bass.ToString() &&
                    chat.TaskSnapshot(original.TaskId).Attempts.Last().Completed == 1,
                    "same-goal completion reports cumulative two, preserves the original receipt, and exposes the real species output");
                Console.WriteLine("PASS R5 native Bass: 1/2 before missing bait and softcore death, legal revival with one remaining, same-goal 2/2 and original receipt retained.");

                for (int i = 0; i < 45; i++) step();
                var stopped = Submit("请另外接一单，在这里钓两条" + species + "。");
                FeedOne();
                for (int i = 0; i < 240 && Count() != 1; i++) step();
                var profile = (CompanionProfile)Get(chat.Actor, "Profile");
                Require(Count() == 1 && (bool)Call(host, "StopChatTask", profile.OwnerId, profile.Id, stopped.TaskId),
                    "the public stop command retires the second fishing commission");
                for (int i = 0; i < 45; i++) step();
                var stoppedView = chat.TaskSnapshot(stopped.TaskId);
                Require(stoppedView.State == "cancelled" && stoppedView.Attempts.Last().Completed == 1 &&
                    Bass() == initial + 3 && NativeCompanionFishingLineChecks.WetBobber(body) == null,
                    "a stopped commission keeps its actual first Bass and does not cast again");
                Console.WriteLine("PASS R5 stopped commission: actual first catch remains in the receipt and inventory, no restart.");

                var late = Submit("再单独接一单，在这里给我钓两条" + species + "。");
                FeedOne();
                bool stoppedAtGrant = false;
                var actorsInWorld = ((System.Collections.IDictionary)Get(host, "actors")).Values.Cast<object>()
                    .Where(role => (bool)Get(role, "Ready") && ((Player)Get(role, "Body")).active && !((Player)Get(role, "Body")).dead)
                    .Select(role => (Role: role, Body: (Player)Get(role, "Body"))).ToArray();
                var priorFrozen = actorsInWorld.Select(role => role.Body.frozen).ToArray();
                bool zeroGrantWhileReceiptArrives = false;
                NativeCompanionFishingLineChecks.BeforeProjectileUpdates = () =>
                {
                    var line = Get(chat.Actor, "FishingLine");
                    if (!(bool)Get(line, "PullReceived")) return;
                    var old = Get(chat.Actor, "TaskWork");
                    Require((bool)Get(old, "FishingPullPending"), "the accepted reel, rather than the task state, owns the pending product");
                    NativeCompanionFishingLineChecks.BeforeProjectileUpdates = null;
                    stoppedAtGrant = (bool)Call(host, "StopChatTask", profile.OwnerId, profile.Id, late.TaskId);
                    Require(stoppedAtGrant && chat.TaskSnapshot(late.TaskId).Attempts.Last().Completed == 0,
                        "original native reel is already received before projectile Update admits inventory");
                    var priorPlan = ((IEnumerable<CompanionTaskStep>)Get(old, "Steps")).ToArray();
                    var priorAnchors = (System.Collections.IList)Get(old, "StepAnchors");
                    var blocked = (CompanionTaskSnapshot)Call(host, "SubmitGoalTask", Get(old, "Identity"), "核对上一次收竿",
                        priorPlan, priorAnchors[0], Guid.NewGuid(), late.GoalId, false, null, null, 0, null, null, 0L,
                        false, true, null, null, null, null);
                    Require(blocked.TaskId == Guid.Empty && blocked.Detail.Contains("等待原版渔获回执"),
                        "a same-goal replacement cannot spend its old unadjusted quota in the native reel window");
                    // The original reel is already accepted. Freeze every
                    // real body before the vanilla projectile awards it so
                    // the same physical tick has no eligible search owner.
                    foreach (var role in actorsInWorld) role.Body.frozen = true;
                    zeroGrantWhileReceiptArrives = actorsInWorld.Length >= 2 && actorsInWorld.All(role =>
                        role.Body.CCed && !(bool)Call(host, "TaskSearchTurn", role.Role));
                };
                try
                {
                    for (int i = 0; i < 240 && !stoppedAtGrant; i++) step();
                    Require(zeroGrantWhileReceiptArrives && Bass() == initial + 4 &&
                        chat.TaskSnapshot(late.TaskId).Attempts.Last().Completed == 1,
                        "all in-world bodies lost search eligibility while the already issued native reel still delivered and settled in this tick");
                    Console.WriteLine("R6 BUDGET actual-roles=" + actorsInWorld.Length + " eligible=0 native-reel-pickup=1 original-attempt=1");
                }
                finally
                {
                    NativeCompanionFishingLineChecks.BeforeProjectileUpdates = null;
                    for (int i = 0; i < actorsInWorld.Length; i++) actorsInWorld[i].Body.frozen = priorFrozen[i];
                }
                for (int i = 0; i < 240 && Bass() != initial + 4; i++) step();
                var settledLate = chat.TaskSnapshot(late.TaskId);
                Require(stoppedAtGrant && settledLate.State == "cancelled" && settledLate.Attempts.Last().Completed == 1 &&
                    Bass() == initial + 4 && GetOptional(chat.Actor, "Fishing") == null,
                    "the late original product belongs to the retired task and cannot restart fishing: " +
                    Details(settledLate) + " catch=" + settledLate.Attempts.Last().Completed + " inventory=" + Bass());
                Console.WriteLine("PASS R5 late native product: submitted reel, stop before original GetItem, one accepted receipt credited to the retired task.");

                int Bass() => body.inventory.Where(item => item.type == ItemID.Bass).Sum(item => item.stack);
                int Count() => chat.Current?.Attempts.LastOrDefault()?.Completed ?? 0;
                CompanionTaskSnapshot Submit(string request)
                {
                    var meaning = Tool("interpret_player_request", ("act", "commission"), ("evidence", request),
                        ("effects", new object[] { new Dictionary<string, object> { ["effect"] = "fish_at", ["scope"] = scope } }));
                    var semantics = NativeCompanionContinuityChecks.ProtocolReply(null, Wire("bounded-catch", meaning));
                    string decision = null;
                    chat.Replay(request, "fish_at", (connection, turn, round) =>
                    {
                        if (round == 1) return NativeCompanionContinuityChecks.ProtocolReply(null, Wire("take-bass", Execute("fish_at",
                            ("destination", "here"), ("quantity", 2), ("item_type", (int)ItemID.Bass))));
                        decision = String.Join(" | ", turn.Messages.SelectMany(message => message.Results ?? Array.Empty<LlmToolResult>())
                            .Select(result => result.Output));
                        return new LlmTurn("已收到任务回执。", Array.Empty<LlmToolCall>(), "{}");
                    }, meaning: semantics);
                    Require(chat.Current?.State == "accepted", "the ordinary sealed and scoped conversation accepts this exact fishing action: " +
                        decision + " task=" + Details(chat.Current) + " history=" + chat.Transcript());
                    return chat.Current;
                }
                void FeedOne()
                {
                    for (int frame = 0; frame < 1800; frame++)
                    {
                        step();
                        var activity = GetOptional(chat.Actor, "Fishing");
                        var bobber = NativeCompanionFishingLineChecks.WetBobber(body);
                        if (activity != null && (bool)Get(activity, "CastConfirmed") && bobber != null &&
                            pool.Contains(bobber.Center.ToTileCoordinates()))
                        {
                            NativeCompanionFishingLineChecks.DefineBite(bobber, ItemID.Bass);
                            return;
                        }
                    }
                    throw new InvalidOperationException("The authorized pool never got an original wet float. " + Details(chat.Current));
                }
            }
        }

    }
}
