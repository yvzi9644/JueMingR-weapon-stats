using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Llm;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionFieldChatChecks
    {
        private static Player unobservedExtractionBody;

        private static void InterruptExtractionAtNativeUse(Player __instance)
        {
            if (ReferenceEquals(__instance, unobservedExtractionBody)) __instance.controlUseItem = false;
        }

        internal static void CheckExtractionContinuation(object host, Player body, Func<string> observeStation, Action tick)
        {
            using (var chat = new FieldChat(host, body, tick))
            {
                var profile = (CompanionProfile)Get(chat.Actor, "Profile");
                var taskLedger = (System.Collections.IDictionary)Get(host, "taskLedger");
                int?[][] Accounts(Guid task) => (int?[][])GetOptional(taskLedger[task], "AccountingEffects");
                int Silt() => body.inventory.Where(item => item.type == ItemID.SiltBlock).Sum(item => item.stack);
                void Refill()
                {
                    // Each independent setup looks up a fresh station. Keep the
                    // fixture's old witnesses from occupying this actor's bounded page.
                    (GetOptional(chat.Actor, "TaskTiles") as System.Collections.IDictionary)?.Clear();
                    for (int i = 0; i < body.inventory.Length; i++) if (body.inventory[i].type == ItemID.SiltBlock) body.inventory[i] = new Item();
                    body.inventory[0] = new Item(ItemID.SiltBlock) { stack = 7 };
                }
                CompanionTaskSnapshot Start(string suffix, int units, bool conditioned = false, bool materialMinimum = false,
                    int repeat = 1, string namedMaterial = null, string authored = null, int? gateQuantity = null, bool acceptedByChat = true,
                    bool substituteUnrelatedEvent = false, bool expectPresent = true, int nativeMaterial = ItemID.SiltBlock,
                    string actionEvidence = null, int? gateItem = null)
                {
                    string material = namedMaterial ?? Lang.GetItemNameValue(ItemID.SiltBlock);
                    string extraction = (materialMinimum ? "背包至少还有两份" + material + "时，" : conditioned ? "背包有木头时，" : "") +
                        (repeat == 2 ? "把这四块" : units == 2 ? "把这两块" : "把这一块") + material + "用这台提炼机提炼一下" +
                        (repeat == 2 ? "，分两轮每轮两块" : "");
                    extraction = authored ?? extraction;
                    string raw = extraction + suffix + "。";
                    var arguments = Tool("arguments", ("target", observeStation()), ("item_type", nativeMaterial), ("amount", units)).Arguments;
                    int conditionItem = gateItem ?? (materialMinimum ? ItemID.SiltBlock : ItemID.Wood);
                    int conditionAmount = gateQuantity ?? (materialMinimum ? 2 : 1);
                    var scope = arguments.ToDictionary(pair => pair.Key, pair => pair.Value);
                    scope["amount"] = units * repeat;
                    var operations = new List<object> { conditioned ?
                        Tool("step", ("operation", "extract_item"), ("arguments", arguments), ("repeat", repeat),
                            ("condition", ItemCondition(conditionItem, conditionAmount, execution: true))).Arguments :
                        Tool("step", ("operation", "extract_item"), ("arguments", arguments)).Arguments };
                    var effects = new List<object> { conditioned ?
                        Tool("effect", ("effect", "extract_item"), ("scope", scope), ("evidence", actionEvidence ?? extraction),
                            ("condition", ItemCondition(conditionItem, conditionAmount))).Arguments :
                        Tool("effect", ("effect", "extract_item"), ("scope", arguments), ("evidence", actionEvidence ?? extraction)).Arguments };
                    if (suffix.Length != 0)
                    {
                        operations.Add(conditioned ?
                            Tool("step", ("operation", "stand_by"), ("arguments", Tool("empty").Arguments), ("condition", ItemCondition(ItemID.Gel, execution: true))).Arguments :
                            Tool("step", ("operation", "stand_by"), ("arguments", Tool("empty").Arguments)).Arguments);
                        effects.Add(conditioned ?
                            Tool("effect", ("effect", "stand_by"), ("evidence", suffix.TrimStart('，')),
                                ("condition", ItemCondition(ItemID.Gel))).Arguments :
                            Tool("effect", ("effect", "stand_by")).Arguments);
                    }
                    var seal = NativeCompanionContinuityChecks.ProtocolReply(null,
                        Wire("work-request", Tool("interpret_player_request", ("act", "commission"), ("evidence", raw), ("effects", effects.ToArray()))));
                    chat.Replay(raw, null, (_, request, round) => round == 1 ? NativeCompanionContinuityChecks.ProtocolReply(null,
                        Wire("work-submit", Tool("start_local_task", ("steps", operations.ToArray())))) :
                        new LlmTurn("按原版提炼回执继续。", Array.Empty<LlmToolCall>(), "{}"), meaning: seal);
                    if (!acceptedByChat) return chat.Current;
                    var accepted = chat.Current;
                    Require(accepted?.IsActive == true && accepted.GoalId != Guid.Empty && accepted.StepCount == operations.Count,
                        "the ordinary chat entry admitted the actual extraction and optional tail: " + chat.Transcript());
                    return accepted;

                    object ItemCondition(int type, int amount = 1, bool execution = false)
                    {
                        var input = new Dictionary<string, object> { ["item_type"] = type };
                        if (amount > 1) input["quantity"] = amount;
                        var fields = new Dictionary<string, object> { ["observation"] = "has_item",
                            ["arguments"] = input, ["expected"] = expectPresent, ["wait"] = true };
                        if (substituteUnrelatedEvent)
                        {
                            fields["observation"] = "event_status";
                            fields["arguments"] = Tool("event", ("item_type", (int)ItemID.SuspiciousLookingEye)).Arguments;
                            fields["expected"] = false;
                        }
                        if (execution) fields["timeout_ticks"] = 1200;
                        return fields;
                    }
                }

                IReadOnlyList<LlmRequest> Control(string raw, string operation, Guid taskId, bool? paused = null,
                    Guid? requestedTask = null, string source = null)
                {
                    var args = new Dictionary<string, object>();
                    if (operation != "cease_fire") args["task_id"] = (requestedTask ?? taskId).ToString("N");
                    var scope = new Dictionary<string, object>();
                    if (paused.HasValue) scope["paused"] = args["paused"] = paused.Value;
                    var effect = Tool("effect", ("effect", operation), ("scope", scope), ("evidence", source ?? raw)).Arguments;
                    var seal = NativeCompanionContinuityChecks.ProtocolReply(null,
                        Wire("control-request", Tool("interpret_player_request", ("act", "commission"), ("evidence", raw), ("effects", new[] { effect }))));
                    return chat.Replay(raw, null, (_, request, round) => round == 1 ? NativeCompanionContinuityChecks.ProtocolReply(null,
                        Wire("control-apply", Tool("start_local_task", ("operation", operation), ("arguments", args)))) :
                        new LlmTurn("按游戏实际回执处理。", Array.Empty<LlmToolCall>(), "{}"), meaning: seal);
                }

                void WaitHandReleased(int remaining, Guid task)
                {
                    for (int frame = 0; frame < 320 && (Silt() > remaining || GetOptional(chat.Actor, "TaskWorldHand") != null); frame++) tick();
                    Require(Silt() == remaining && GetOptional(chat.Actor, "TaskWorldHand") == null && chat.TaskSnapshot(task).IsActive,
                        "the original native debit and hand release occurred before the next task/tail: " + chat.TaskSnapshot(task).Detail);
                }

                Refill();
                var names = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.ItemBrowser.NativeItemAliases")
                    .GetMethod("IsPending", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                NativeQuickItemChecks.Until(() => !(bool)names.Invoke(null, new object[] { "泥沙块" }));
                var forbiddenArguments = Tool("args", ("target", observeStation()), ("item_type", (int)ItemID.SiltBlock), ("amount", 2)).Arguments;
                var originalLedger = chat.TaskIds();
                foreach (string raw in new[] { "不要把这两块泥沙块提炼，先原地待命。", "请改写『把这两块泥沙块用这台提炼机提炼一下』。" })
                {
                    var forgedEffect = Tool("effect", ("effect", "extract_item"), ("scope", forbiddenArguments), ("evidence", raw)).Arguments;
                    var seal = NativeCompanionContinuityChecks.ProtocolReply(null,
                        Wire("forged-meaning", Tool("interpret_player_request", ("act", "commission"), ("evidence", raw), ("effects", new[] { forgedEffect }))));
                    chat.Replay(raw, null, (_, request, round) => round == 1 ? NativeCompanionContinuityChecks.ProtocolReply(null,
                        Wire("forged-debit", Tool("start_local_task", ("operation", "extract_item"), ("arguments", forbiddenArguments)))) :
                        new LlmTurn("仅回应这句话。", Array.Empty<LlmToolCall>(), "{}"), meaning: seal);
                    Require(chat.TaskIds().SetEquals(originalLedger) && Silt() == 7,
                        "a negated or quoted extraction cannot borrow another clause to spend real inventory");
                }
                const string conditional = "如果背包里有木头，就把这两块泥沙块用这台提炼机提炼一下";
                body.inventory[18] = new Item();
                var id = new CompanionTaskIdentity(profile.OwnerId, profile.Id, (long)Get(host, "session"),
                    (long)Get(chat.Actor, "Generation"), profile.DataEpoch);
                var anchor = Call(host, "CaptureTaskSendAnchor", Main.LocalPlayer);
                var eventObservation = (CompanionTaskOutcome)Call(host, "TryGetTaskObservation", id, "event_status",
                    Tool("event", ("item_type", (int)ItemID.SuspiciousLookingEye)).Arguments, anchor);
                Require(eventObservation.State == "succeeded" && eventObservation.Value == "false",
                    "the forged replacement is a valid native boolean satisfied now while there is no Wood");
                Start("", 2, conditioned: true, authored: conditional, acceptedByChat: false, substituteUnrelatedEvent: true);
                for (int frame = 0; frame < 16; frame++) tick();
                Require(Silt() == 7 && chat.TaskIds().SetEquals(originalLedger),
                    "an unrelated native boolean cannot replace the author's inventory requirement");
                var conditionalWood = Start("", 2, conditioned: true, authored: conditional);
                for (int frame = 0; frame < 16; frame++) tick();
                Require(Silt() == 7 && chat.TaskSnapshot(conditionalWood.TaskId).IsActive,
                    "the authored if-condition keeps real extraction pending with no wood");
                body.inventory[18] = new Item(ItemID.Wood);
                Require(chat.Finish(270).State == "succeeded" && Silt() == 5,
                    "making the authored condition true spends exactly two Silt through the native station");
                Refill();
                const string synonym = "要是行囊里有木材，那么麻烦把这两块泥沙块拿去萃取";
                var equivalent = Start("", 2, conditioned: true, authored: synonym);
                Require(chat.Finish(270).TaskId == equivalent.TaskId && Silt() == 5,
                    "the equivalent authored condition and object-first action remain usable");
                Refill();
                originalLedger = chat.TaskIds();
                foreach (string raw in new[] {
                    "假如背包里有木头，就把这两块泥沙块用这台提炼机提炼一下会怎样？",
                    "比如背包里有木头时就提炼这两块泥沙块",
                    "请翻译『如果背包里有木头，就把这两块泥沙块用这台提炼机提炼一下』",
                    "如果背包里有木头，就不要把这两块泥沙块提炼",
                    "如果背包里有木头，队友可能会提炼这两块泥沙块"
                })
                {
                    Start("", 2, conditioned: true, authored: raw, acceptedByChat: false);
                    Require(chat.TaskIds().SetEquals(originalLedger) && Silt() == 7,
                        "hypothetical, example, translated or negated conditions cannot authorize actual extraction");
                }
                body.inventory[0] = new Item(ItemID.SiltBlock) { stack = 10 };
                foreach (string countRoles in new[] { "库存还有10块泥沙块时提炼2块泥沙块", "库存还有10块泥沙块时，提炼其中2块" })
                {
                    body.inventory[0] = new Item(ItemID.SiltBlock) { stack = 10 };
                    var before = chat.TaskIds();
                    Start("", 10, conditioned: true, materialMinimum: true, authored: countRoles, gateQuantity: 10, acceptedByChat: false);
                    for (int frame = 0; frame < 12; frame++) tick();
                    Require(chat.TaskIds().SetEquals(before) && Silt() == 10,
                        "a forged ten-unit extraction cannot borrow the inventory threshold");
                    var smallDebit = Start("", 2, conditioned: true, materialMinimum: true, authored: countRoles, gateQuantity: 10);
                    Require(chat.Finish(270).TaskId == smallDebit.TaskId && Silt() == 8,
                        "the literal operand or its same-condition pronoun spends only two of ten materials");
                }
                foreach (string comparator in new[] { "少于", "不少于", "没有至少" })
                {
                    Refill();
                    bool atLeast = comparator == "不少于";
                    string wording = "如果背包里" + comparator + "10块泥沙块，就把这两块泥沙块用这台提炼机提炼一下";
                    int firstQuantity = atLeast ? 9 : 10;
                    body.inventory[0] = new Item(ItemID.SiltBlock) { stack = firstQuantity };
                    var before = chat.TaskIds();
                    Start("", 2, conditioned: true, materialMinimum: true, authored: wording, gateQuantity: 10,
                        acceptedByChat: false, expectPresent: !atLeast);
                    for (int frame = 0; frame < 12; frame++) tick();
                    Require(chat.TaskIds().SetEquals(before) && Silt() == firstQuantity,
                        "forged opposite inventory threshold cannot run at the boundary");
                    var opposite = Start("", 2, conditioned: true, materialMinimum: true, authored: wording,
                        gateQuantity: 10, expectPresent: atLeast);
                    for (int frame = 0; frame < 12; frame++) tick();
                    Require(Silt() == firstQuantity && chat.TaskSnapshot(opposite.TaskId).IsActive,
                        "the real false inventory threshold does not debit the material");
                    int satisfiedQuantity = atLeast ? 10 : 9;
                    body.inventory[0] = new Item(ItemID.SiltBlock) { stack = satisfiedQuantity };
                    var settled = chat.Finish(270);
                    Require(settled.TaskId == opposite.TaskId && Silt() == satisfiedQuantity - 2,
                        "the correctly interpreted threshold triggers exactly two original debits when crossed: " + comparator +
                        ", authorized=" + opposite.TaskId + ", settled=" + settled.TaskId + " " + settled.State +
                        ", stock=" + Silt() + ", receipt=" + settled.Detail);
                }
                const string equality = "如果背包里泥沙块的数量等于10块泥沙块，就把这两块泥沙块用这台提炼机提炼一下";
                body.inventory[0] = new Item(ItemID.SiltBlock) { stack = 11 };
                var beforeEquality = chat.TaskIds();
                Start("", 2, conditioned: true, materialMinimum: true, authored: equality, gateQuantity: 10, acceptedByChat: false);
                for (int frame = 0; frame < 12; frame++) tick();
                Require(chat.TaskIds().SetEquals(beforeEquality) && Silt() == 11,
                    "an exact authored equality cannot be played as the native at-least observation");
                Refill();
                body.inventory[0] = new Item(ItemID.SiltBlock) { stack = 9 };
                const string trailingQuantity = "如果背包里的泥沙块至少有十块，就提炼两块泥沙块";
                var beforePostAmount = chat.TaskIds();
                Start("", 2, conditioned: true, materialMinimum: true, authored: trailingQuantity, gateQuantity: 1, acceptedByChat: false);
                for (int frame = 0; frame < 12; frame++) tick();
                Require(chat.TaskIds().SetEquals(beforePostAmount) && Silt() == 9,
                    "a number after its named inventory item cannot silently reduce the threshold to one");
                var tenGate = Start("", 2, conditioned: true, materialMinimum: true, authored: trailingQuantity, gateQuantity: 10);
                for (int frame = 0; frame < 12; frame++) tick();
                Require(chat.TaskSnapshot(tenGate.TaskId).IsActive && Silt() == 9, "the exact trailing amount waits for ten");
                body.inventory[0].stack = 10;
                Require(chat.Finish(270).TaskId == tenGate.TaskId && Silt() == 8, "the trailing ten gate then allows only two actual debits");
                const int coinSlot = Main.InventoryCoinSlotsStart;
                const string goldGate = "如果背包里最多1金币，就提炼两块泥沙块";
                foreach (bool split in new[] { false, true })
                {
                    Refill();
                    body.inventory[23] = split ? new Item(ItemID.GoldCoin) : new Item();
                    body.inventory[coinSlot] = new Item(ItemID.GoldCoin) { stack = split ? 1 : 2 };
                    var gold = Start("", 2, conditioned: true, authored: goldGate, gateQuantity: 2,
                        expectPresent: false, gateItem: ItemID.GoldCoin);
                    for (int frame = 0; frame < 24; frame++) tick();
                    var coinWait = chat.TaskSnapshot(gold.TaskId);
                    Console.WriteLine($"EFFECT196 COINS upper split={split} state={coinWait.State} silt={Silt()} " +
                        $"main={body.inventory[23].stack} coin={body.inventory[coinSlot].stack}");
                    Require(coinWait.State == "waiting" && Silt() == 7 && body.inventory[23].stack == (split ? 1 : 0) &&
                        body.inventory[coinSlot].stack == (split ? 1 : 2),
                        "two exact gold items in coin slots or split between inventories keep the extraction waiting");
                    if (split) body.inventory[23] = new Item();
                    else body.inventory[coinSlot].stack = 1;
                    body.inventory[coinSlot + 1] = new Item(ItemID.PlatinumCoin);
                    Require(chat.Finish(270).TaskId == gold.TaskId && Silt() == 5 && body.inventory[coinSlot].stack == 1 &&
                        body.inventory[coinSlot + 1].type == ItemID.PlatinumCoin && body.inventory[coinSlot + 1].stack == 1,
                        "only two Silt are consumed when exactly one Gold remains; Platinum is another item, not converted Gold");
                }
                Refill();
                const string minimumGold = "如果背包里至少2金币，就提炼两块泥沙块";
                var minimum = Start("", 2, conditioned: true, authored: minimumGold, gateQuantity: 2, gateItem: ItemID.GoldCoin);
                for (int frame = 0; frame < 24; frame++) tick();
                Require(chat.TaskSnapshot(minimum.TaskId).State == "waiting" && Silt() == 7,
                    "one actual gold item cannot satisfy a lower bound of two even alongside a Platinum");
                body.inventory[coinSlot].stack = 2;
                Require(chat.Finish(270).TaskId == minimum.TaskId && Silt() == 5 && body.inventory[coinSlot].stack == 2,
                    "the native coin slot satisfies the lower bound and allows exactly two original Silt debits");
                body.inventory[coinSlot] = body.inventory[coinSlot + 1] = new Item();
                Refill();
                const int ammoSlot = Main.InventoryAmmoSlotsStart;
                body.inventory[ammoSlot] = new Item(ItemID.WoodenArrow);
                const string arrowGate = "如果背包里至少2木箭，就提炼两块泥沙块";
                var arrows = Start("", 2, conditioned: true, authored: arrowGate, gateQuantity: 2, gateItem: ItemID.WoodenArrow);
                for (int frame = 0; frame < 24; frame++) tick();
                Require(chat.TaskSnapshot(arrows.TaskId).State == "waiting" && Silt() == 7,
                    "one wooden arrow in the native ammo slot waits for two");
                body.inventory[ammoSlot].stack = 2;
                Require(chat.Finish(270).TaskId == arrows.TaskId && Silt() == 5 && body.inventory[ammoSlot].stack == 2,
                    "the native ammo slot provides both exact observation items and only the authorized Silt is spent");
                body.inventory[ammoSlot] = new Item();
                Console.WriteLine("EFFECT196 AMMO two exact arrows in the ammo-only slot release two Silt debits.");
                Console.WriteLine("EFFECT196 COINS exact denomination upper and lower waits release two native Silt debits.");
                foreach (string connector in new[] { "并", "同时" })
                {
                    Refill();
                    body.inventory[19] = new Item(ItemID.SlushBlock) { stack = 10 };
                    const string authorizedOperand = "用这台提炼机提炼两块泥沙块";
                    string retainSlush = "把十块雪泥留在背包里" + connector + authorizedOperand;
                    var priorMaterials = chat.TaskIds();
                    Start("", 10, authored: retainSlush, acceptedByChat: false, nativeMaterial: ItemID.SlushBlock);
                    for (int frame = 0; frame < 12; frame++) tick();
                    Require(chat.TaskIds().SetEquals(priorMaterials) && Silt() == 7 && body.inventory[19].stack == 10,
                        "an ambiguous broad phrase cannot let 'leave Slush in inventory' supply the extraction operand");
                    var extractOnlySilt = Start("", 2, authored: retainSlush, actionEvidence: authorizedOperand);
                    Require(chat.Finish(270).TaskId == extractOnlySilt.TaskId && Silt() == 5 && body.inventory[19].stack == 10,
                        "only the two Silt attached to the exact extraction evidence are debited by the native station");
                    body.inventory[19] = new Item();
                }
                Console.WriteLine("PASS authored gate false waits, true and equivalent forms each debit two; false role, quote, prediction and forged ten-unit extraction do not act.");
                Refill();
                var exactChinese = Start("", 2, namedMaterial: "泥沙块");
                Require(chat.Finish(270).TaskId == exactChinese.TaskId && Silt() == 5,
                    "the exact object-first Chinese request spends two authentic silt blocks through chat and native action");

                Refill();
                var stopped = Start("，然后在这儿等我", 2);
                WaitHandReleased(6, stopped.TaskId);
                const string firstClause = "先停止任务";
                const string temporaryStop = firstClause + "，等我回来再继续。";
                Control(temporaryStop, "stop_task", stopped.TaskId, source: firstClause);
                Require(chat.TaskSnapshot(stopped.TaskId).IsActive && Silt() == 6 &&
                    chat.TaskSnapshot(stopped.TaskId).Attempts.Last().Completed == 1,
                    "quoting only the stop-looking clause cannot cancel the live job with an authored deferred continuation");
                Control(temporaryStop, "set_task_paused", stopped.TaskId, paused: true, source: firstClause);
                Require(chat.TaskSnapshot(stopped.TaskId).State == "paused", "natural-word pause reaches the original admitted world work");
                Control("这个任务暂停一下。", "stop_task", stopped.TaskId);
                var wrongCeaseFire = Control("这个任务暂停一下。", "cease_fire", stopped.TaskId);
                Require(chat.TaskSnapshot(stopped.TaskId).State == "paused" &&
                    chat.TaskSnapshot(stopped.TaskId).Attempts.Last().Completed == 1 && Silt() == 6 &&
                    wrongCeaseFire.SelectMany(request => request.Messages).Any(message => message.Results?.Any(row =>
                        row.Output.Contains("semantic_effect_source")) == true),
                    "labeling the pause cancellation or a new cease-fire cannot replace the original paused work");
                Control("这项任务先搁一搁，等我回来再做。", "set_task_paused", stopped.TaskId, paused: false);
                Control("这个任务先别恢复。", "set_task_paused", stopped.TaskId, paused: false);
                Control("这项委托不要继续。", "set_task_paused", stopped.TaskId, paused: false);
                for (int i = 0; i < 12; i++) tick();
                Require(chat.TaskSnapshot(stopped.TaskId).State == "paused" && Silt() == 6,
                    "deferred or explicitly forbidden restart cannot be missealed as immediate native resume");
                Control("这个任务不再暂停，接着做。", "set_task_paused", stopped.TaskId, paused: false);
                Control("这项任务现在接着做。", "set_task_paused", stopped.TaskId, paused: true);
                Require(chat.TaskSnapshot(stopped.TaskId).State != "paused",
                    "the immediate resume does not allow a forged pause");
                WaitHandReleased(5, stopped.TaskId);
                var forged = Control("这项任务会自己结束吗？", "stop_task", stopped.TaskId);
                Require(chat.TaskSnapshot(stopped.TaskId).IsActive && forged.SelectMany(request => request.Messages)
                    .Any(message => message.Results?.Any(row => row.Output.Contains("semantic_effect_source")) == true),
                    "a forged structured stop from an explicit question never reaches the native job");
                Control("帮我改写『这项委托作废吧，余下的都别做了』。", "stop_task", stopped.TaskId);
                Require(chat.TaskSnapshot(stopped.TaskId).IsActive, "a quotation in a rewriting request does not stop native work");
                Control("这项委托作废吧，余下的都别做了。", "stop_task", stopped.TaskId, requestedTask: Guid.NewGuid());
                Require(chat.TaskSnapshot(stopped.TaskId).IsActive, "a valid stop instruction cannot name another task ID");
                Control("这项委托作废吧，余下的都别做了。", "stop_task", stopped.TaskId);
                for (int i = 0; i < 70; i++) tick();
                var stop = chat.TaskSnapshot(stopped.TaskId);
                Require(stop.State == "cancelled" && stop.Attempts.Count == 1 && stop.Attempts[0].Completed == 2 && Silt() == 5,
                    "an explicit stop records old native debits and never starts the original tail");
                var next = Start("", 1);
                var done = chat.Finish(260);
                Require(done.TaskId == next.TaskId && done.State == "succeeded" && Silt() == 4,
                    "the same chat can independently admit a new extraction with exactly its one debit");
                Console.WriteLine("PASS object-first native extraction, actual named-task pause and resume, forged inquiry and wrong task rejected, natural-word cancel leaves tail unexecuted.");

                for (int bookedAtDeath = 1; bookedAtDeath <= 2; bookedAtDeath++)
                {
                    Refill();
                    var prior = Start("，然后原地等我", 2);
                    WaitHandReleased(7 - bookedAtDeath, prior.TaskId);
                    var originalAttempt = chat.TaskSnapshot(prior.TaskId).Attempts.Last().AttemptId;
                    body.KillMe(PlayerDeathReason.ByCustomReason("isolated extraction body retirement"), 999, 0);
                    Require(body.dead, "a genuine vanilla softcore death retired the work controller");
                    body.respawnTimer = 1;
                    NativeQuickItemChecks.Until(() => { tick(); return !body.dead; });
                    CompanionTaskSnapshot continued = chat.Current;
                    for (int tickIndex = 0; tickIndex < 760 && (continued.TaskId == prior.TaskId || continued.IsActive); tickIndex++)
                    {
                        tick();
                        continued = chat.Current;
                    }
                    var oldReceipt = chat.TaskSnapshot(prior.TaskId).Attempts.Single();
                    Require(continued.GoalId == prior.GoalId && continued.TaskId != prior.TaskId && continued.State == "succeeded" &&
                        continued.Attempts.Last().Operation == "stand_by" && continued.Attempts.Last().State == "succeeded" &&
                        Silt() == 5 && oldReceipt.AttemptId == originalAttempt && oldReceipt.Completed == bookedAtDeath &&
                        continued.Attempts.Count == (bookedAtDeath == 1 ? 2 : 1),
                        "native recovery preserves the original target/attempt, does only the genuinely unspent remainder and then the tail: " +
                        continued.State + " / " + continued.Detail + " silt=" + Silt() + " original=" + oldReceipt.Completed);
                    if (bookedAtDeath == 1)
                        Require(continued.Attempts[0].Operation == "extract_item" && continued.Attempts[0].Completed == 2,
                            "the continuation displays two actually consumed inputs cumulatively under the stable original effect");
                    Console.WriteLine("R6 WORK DEATH initial=" + bookedAtDeath + " total=2 explicit-tail=stand_by original-attempt-preserved=True");
                    Call(host, "StopTask", profile.OwnerId, profile.Id, continued.TaskId);
                }

                Refill();
                body.inventory[11] = new Item(ItemID.Wood);
                body.inventory[12] = new Item();
                var conditionalJob = Start("，然后等背包里有凝胶再原地等我", 2, conditioned: true);
                WaitHandReleased(5, conditionalJob.TaskId);
                var conditionedReceipt = chat.TaskSnapshot(conditionalJob.TaskId).Attempts.Single();
                body.KillMe(PlayerDeathReason.ByCustomReason("验证有条件的已结算原版提炼"), 999, 0);
                Require(body.dead, "conditioned extraction retires on a real softcore death");
                body.inventory[11] = new Item();
                body.respawnTimer = 1;
                NativeQuickItemChecks.Until(() => { tick(); return !body.dead; });
                for (int frame = 0; frame < 45; frame++) tick();
                var waitingTail = chat.Current;
                Require(waitingTail.TaskId != conditionalJob.TaskId && waitingTail.GoalId == conditionalJob.GoalId &&
                    waitingTail.State == "waiting" && waitingTail.Attempts.Count == 0 && Silt() == 5,
                    "the old condition does not retry a settled debit, and the original tail still waits for its own material: " + waitingTail.Detail);
                var tailAccounts = Accounts(waitingTail.TaskId);
                Require(tailAccounts?.Length == 1 && tailAccounts[0].Single() == Accounts(conditionalJob.TaskId)[1].Single() &&
                    tailAccounts[0].Single() != Accounts(conditionalJob.TaskId)[0].Single(),
                    "original softcore recovery that omits the settled extraction keeps only the original tail account");
                body.inventory[12] = new Item(ItemID.Gel);
                var conditionedDone = chat.Finish(100);
                Require(conditionedDone.State == "succeeded" && conditionedDone.Attempts.Single().Operation == "stand_by" &&
                    chat.TaskSnapshot(conditionalJob.TaskId).Attempts.Single().AttemptId == conditionedReceipt.AttemptId && Silt() == 5,
                    "only the original tail settles after its actual material appears, keeping the original debit and attempt");
                Console.WriteLine("PASS FOLLOWUP extraction conditional debit=2, old condition now false, original tail waited then succeeded, paid again=0.");
                Call(host, "StopTask", profile.OwnerId, profile.Id, conditionedDone.TaskId);

                Refill();
                body.inventory[0].stack = 2;
                body.inventory[12] = new Item();
                var partialCondition = Start("，然后等背包里有凝胶再原地等我", 2, conditioned: true, materialMinimum: true, repeat: 2);
                WaitHandReleased(1, partialCondition.TaskId);
                var debitBeforeDeath = chat.TaskSnapshot(partialCondition.TaskId).Attempts.Single();
                body.KillMe(PlayerDeathReason.ByCustomReason("验证实际耗料改变提炼开工条件"), 999, 0);
                Require(body.dead && Silt() == 1 && debitBeforeDeath.Completed == 1,
                    "real debit changes the original condition from two available units to one");
                body.respawnTimer = 1;
                NativeQuickItemChecks.Until(() => { tick(); return !body.dead; });
                for (int frame = 0; frame < 320 && (Silt() != 0 || chat.Current.Attempts.Count < 1 ||
                    chat.Current.Attempts[0].State != "succeeded"); frame++) tick();
                var waiting = chat.Current;
                var oldDebit = chat.TaskSnapshot(partialCondition.TaskId).Attempts.Single();
                Require(waiting.TaskId != partialCondition.TaskId && waiting.GoalId == partialCondition.GoalId &&
                    waiting.IsActive && waiting.Attempts.Count == 1 && waiting.Attempts[0].Operation == "extract_item" &&
                    waiting.Attempts[0].State == "succeeded" && waiting.Attempts[0].Completed == 2 &&
                    oldDebit.AttemptId == debitBeforeDeath.AttemptId && oldDebit.Completed == 1 && Silt() == 0,
                    "resume spends only the last unit in the already started iteration, keeping the old receipt");
                var resumedAccounts = Accounts(waiting.TaskId);
                var originalAccounts = Accounts(partialCondition.TaskId);
                Require(resumedAccounts?.Length == 2 && originalAccounts.Length == 2 &&
                    resumedAccounts[0].SequenceEqual(originalAccounts[0]) && resumedAccounts[1].SequenceEqual(originalAccounts[1]) &&
                    resumedAccounts[0].Single() != resumedAccounts[1].Single(),
                    "the actual restarted original iteration and independent tail keep their distinct native accounts");
                Console.WriteLine("PASS native softcore recovery retains the original extraction and tail accounting rows, skipping only already settled steps.");
                body.inventory[0] = new Item(ItemID.SiltBlock) { stack = 1 };
                for (int frame = 0; frame < 22; frame++) tick();
                Require(Silt() == 1 && chat.Current.Attempts.Count == 1,
                    "an untouched later iteration still requires its original two-unit condition");
                body.inventory[0].stack = 2;
                for (int frame = 0; frame < 350 && (Silt() != 0 || chat.Current.Attempts.Count < 2 ||
                    chat.Current.Attempts[1].State != "succeeded"); frame++) tick();
                Require(chat.Current.Attempts.Count == 2 && chat.Current.Attempts[1].Iteration == 1 &&
                    chat.Current.Attempts[1].Completed == 2 && Silt() == 0,
                    "the next native iteration starts after its own gate and reports no debit carried from the earlier iteration");
                body.inventory[12] = new Item(ItemID.Gel);
                var partialFinished = chat.Finish(100);
                Require(partialFinished.State == "succeeded" && partialFinished.Attempts.Last().Operation == "stand_by" && Silt() == 0,
                    "the original independent tail still needs its own material before completing");
                Console.WriteLine("PASS native debit changes start condition; softcore revival spends only its remaining one, new iteration and tail keep their own conditions.");
                Call(host, "StopTask", profile.OwnerId, profile.Id, partialFinished.TaskId);

                Refill();
                var interrupted = Start("，然后原地等我", 2);
                var nativeUse = AccessTools.Method(typeof(Player), "PlaceThing_ItemInExtractinator");
                var originalControl = new Harmony("JueMingR.Tests.WorldRepair.ExtractionWithoutReceipt");
                bool submitted = false;
                try
                {
                    unobservedExtractionBody = body;
                    originalControl.Patch(nativeUse, prefix: new HarmonyMethod(typeof(NativeCompanionFieldChatChecks), nameof(InterruptExtractionAtNativeUse)));
                    for (int frame = 0; frame < 160 && !submitted; frame++)
                    {
                        tick();
                        submitted = GetOptional(chat.Actor, "TaskWorldHand") is object hand && (bool)Get(hand, "Submitted");
                    }
                    Require(submitted && Silt() == 7, "original native ItemCheck was entered but released its use, so no original debit is observed");
                    body.KillMe(PlayerDeathReason.ByCustomReason("isolated extraction without original receipt"), 999, 0);
                }
                finally
                {
                    originalControl.UnpatchAll(originalControl.Id);
                    unobservedExtractionBody = null;
                }
                Require(body.dead, "the submitted but unconfirmed native hand retired on an actual softcore death");
                body.respawnTimer = 1;
                NativeQuickItemChecks.Until(() => { tick(); return !body.dead; });
                for (int frame = 0; frame < 120; frame++) tick();
                var unreconciled = chat.TaskSnapshot(interrupted.TaskId);
                Require(unreconciled.State == "cancelled" && unreconciled.Attempts.Single().State == "unconfirmed" &&
                    unreconciled.Attempts.Single().Issued && Silt() == 7 && chat.Current.TaskId == interrupted.TaskId,
                    "a closed uncertain original attempt never resubmits that unit or starts the original tail");
                var authorizedFresh = Start("", 1);
                Require(chat.Finish(260).TaskId == authorizedFresh.TaskId && Silt() == 6,
                    "an independent explicit new native attempt remains available after the old observation window closed");
                Console.WriteLine("R6 WORK CLOSED-UNKNOWN old-autoresubmit=0 old-tail=0 separately-authorized=1");
            }
        }
    }
}
