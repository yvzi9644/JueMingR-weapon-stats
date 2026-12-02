using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using JueMingR.Features.Llm;
using JueMingR.Infrastructure.Llm;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Llm;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionContinuityChecks
    {
        internal static void Shimmer(object context, object host, Player human, Player body, Player sibling, Action step, Rectangle pool)
        {
            const string where = "你知道微光在哪么", go = "你去找找";
            Guid finishedTask;
            CompanionProfile first;
            (string Reference, Point Anchor) sharedPool;
            var surveyOrigin = body.Bottom;
            using (var chat = new PhysicalChat(context, host, body))
            {
                first = chat.Profile;
                CheckPriorPlaceStandby(host, chat, body, step, pool);
                CheckSurveyStay(host, chat, body, step, pool);
                var previous = chat.Task?.TaskId;
                var acceptedBefore = chat.TaskIds();
                var origin = body.Bottom;
                void Ask(bool testStart = false) => chat.Send(where, (_, round) => round != 1 ? Reply("有待查线索。要我现在去那边实地看看吗？") :
                    testStart ? Tools(Locate("微光", "shimmer"), Sites(), Start("where-cannot-start")) : Tools(Locate("微光", "shimmer"), Sites()));
                Ask(testStart: true);
                Require(chat.Result("sites").Output.Contains("微光") && chat.Result("where-cannot-start").IsError &&
                    chat.Task?.TaskId == previous && body.Bottom == origin && chat.NewTasks(acceptedBefore) == 0,
                    "an exact screenshot question observes original Shimmer without admitting work");

                chat.Send(go, "investigate_site", (_, round) => Malformed());
                Require(chat.Task?.TaskId == previous && chat.NewTasks(acceptedBefore) == 0 && chat.Requests.Count <= 4 &&
                    chat.Text.Contains("还没出发") && !chat.Text.Contains("DSML"),
                    "body-only markup before admission leaves the adjacent proposal visible and reports that the actor has not left: " + chat.Text);

                chat.SetLimits(3);
                Ask();
                chat.Send(go, "investigate_site", (_, round) => round == 1 ? Tools(Investigate(go, "去找找"), Sites()) : Malformed());
                Require(chat.NewTasks(acceptedBefore) == 0 && chat.Task?.TaskId == previous && chat.Requests.Count == 2 &&
                    chat.Requests.Last().TextOnly && chat.Text.Contains("还没出发"),
                    "an interpretation with no remaining tool budget cannot trigger the local recovery submit: " + chat.Text);
                // A final eligible exchange can carry the actual structured admission.
                // The runner then closes from the resulting game receipt without another model call.
                chat.SetLimits(8, modelTurns: 3);
                Ask();

                chat.Send(go, "investigate_site", (_, round) => round == 1 ? Tools(Investigate(go, "去找找")) : Tools(Start()));
                var accepted = chat.Task;
                Require(accepted?.State == "accepted" && accepted.TaskId != previous && chat.NewTasks(acceptedBefore) == 1 &&
                    chat.Requests.Count == 2 && !chat.Requests.Last().TextOnly &&
                    chat.Requests.Last().Tools.Any(tool => tool.Name == "start_local_task") &&
                    chat.Text.Contains("已接单") && !chat.Text.Contains("DSML"),
                    "the final allowed structure admits exactly one grounded task with no extra model request: " + chat.Text);
                chat.Close();
                var arrived = Finish(chat, step, 620);
                Require(arrived.TaskId == accepted.TaskId && arrived.State == "succeeded" && Math.Abs(body.Bottom.X - origin.X) >= 16 &&
                    Math.Abs(body.Center.X / 16f - pool.Left) < 11 && Main.tile[pool.X, pool.Y].shimmer() &&
                    chat.ActionContains("微光") && chat.Text.Contains("已到"),
                    "closed chat leaves actual investigation running to an original dry bank and a visible on-site fact: " + Details(arrived) + " / " + chat.Text);
                finishedTask = arrived.TaskId;
                chat.Open();
                chat.Send("找到了吗？", (request, round) => round == 1 ? Tools(Tool("interpret_goal", "status", ("intent", "status"))) :
                    Reply("根据现场回执，" + request.Messages.Last(message => message.Kind == LlmMessageKind.ToolResults)
                        .Results.Single(result => result.Id == "status").Output));
                var follow = chat.Result("status");
                Require(!follow.IsError && follow.Output.Contains("微光") && chat.Task?.TaskId == arrived.TaskId &&
                    chat.AssistantContains(follow.Output) && chat.NewTasks(acceptedBefore) == 1 &&
                    (int)Call(host, "EffectiveFollow", chat.Profile) == (chat.Profile.Behavior.Follow ? 1 : 0),
                    "follow-up reads the same checked liquid and footing receipt and ordinary completion restores original Follow: " + follow.Output);

                chat.Send("沙漠水池在哪儿？", (_, round) => round == 1 ? Tools(Tool("interpret_goal", "locate", ("intent", "locate"),
                    ("subject", "沙漠水池"), ("biome", "沙漠"), ("liquid", "water")), Sites()) : Reply());
                chat.Send(go, "investigate_site", (_, round) => round == 1 ? Tools(Investigate(go, "去找找")) : Reply());
                chat.Send("这次出发了吗？", (request, round) => round == 1 ? Tools(Tool("interpret_goal", "status", ("intent", "status"))) :
                    Reply(request.Messages.Last(message => message.Kind == LlmMessageKind.ToolResults).Results.Single(result => result.Id == "status").Output));
                var pending = chat.Result("status");
                Require(!pending.IsError && pending.Output.Contains("沙漠水池") && pending.Output.Contains("还没出发") &&
                    chat.AssistantContains(pending.Output) && chat.Task?.TaskId == arrived.TaskId && chat.NewTasks(acceptedBefore) == 1,
                    "status names the newer pending desert survey without reusing the finished Shimmer result: " + pending.Output);
                Console.WriteLine("PASS newer unadmitted survey status after earlier completion: " + pending.Output);

                Ask();
                Require((bool)Call(host, "SetManualFollow", first.OwnerId, first.Id, first.Behavior.Follow),
                    "the original manual owner can take back a proposed investigation even if the selected Follow setting is unchanged");
                chat.Send(go, "investigate_site", (_, round) => round == 1 ? Tools(Investigate(go, "去找找"), Start()) : Reply());
                Require(chat.NewTasks(acceptedBefore) == 1 && chat.Task?.TaskId == finishedTask && chat.Result("start").IsError,
                    "stale chat consent cannot reopen a proposal retired by the original manual control path");
                var completed = chat.TaskCard;
                Require(completed?.TaskId == finishedTask && completed.State == "succeeded" &&
                    completed.Attempts.Select(row => row.AttemptId).SequenceEqual(arrived.Attempts.Select(row => row.AttemptId)) &&
                    (int)Call(host, "EffectiveFollow", chat.Profile) == (first.Behavior.Follow ? 1 : 0),
                    "manual Follow takes real control and retains the successful native card and exact attempt identities");

                Ask();
                chat.Send(go, "investigate_site", (_, round) => round == 1 ? Tools(Investigate(go, "去找找"), Start()) : Reply());
                var original = chat.Task;
                Require(original?.State == "accepted" && original.TaskId != finishedTask, "a fresh observation and instruction can start another investigation");
                const string revise = "把半径改成四格内。";
                LlmToolCall Radius(string id, int tiles) => Tool("interpret_goal", id, ("intent", "revise"), ("evidence", revise),
                    ("action_evidence", "改成"), ("radius", tiles));
                var radiusMeaning = Tools(Tool("interpret_player_request", "revise-radius-meaning", ("act", "revise"), ("evidence", revise),
                    ("effects", new[] { new Dictionary<string, object> { ["effect"] = "investigate_site",
                        ["scope"] = new Dictionary<string, object> { ["radius"] = 4 } } })));
                chat.Send(revise, radiusMeaning, (_, round) => round == 1 ? Tools(Radius("too-wide", 40), Radius("four-tiles", 4), Start()) : Reply());
                var corrected = chat.Task;
                Require(chat.Result("too-wide").IsError && !chat.Result("four-tiles").IsError && corrected?.State == "accepted" &&
                    corrected.TaskId != original.TaskId && chat.TaskById(original.TaskId)?.State == "cancelled",
                    "F5 correction can replace only the anchored current investigation and rejects a model-expanded radius: " + chat.Text);

                chat.Send("回来", "move_to", (_, round) => round == 1 ? Tools(Tool("interpret_goal", "return", ("intent", "return")), Start()) : Reply());
                Require(chat.Task?.State == "accepted" && chat.Task.TaskId != corrected.TaskId && chat.TaskById(corrected.TaskId)?.State == "cancelled",
                    "explicit return replaces the corrected in-flight task through the real same-conversation scope: " + chat.Text);
                var returned = Finish(chat, step, 480);
                Require(returned.State == "succeeded" && Math.Abs(body.Center.X - human.Center.X) < 16 * 5,
                    "the real body returns to the owner, with its own return receipt: " + Details(returned));
                sharedPool = CheckChangedPool(host, chat, body, surveyOrigin, step, pool, arrived.Attempts.Last().Value, go);
                Console.WriteLine("PASS continuation exact Shimmer F5: pure query, malformed before/after grounding, tool limit, one accepted job after close and status: " + follow.Output);
                Console.WriteLine("PASS continuation on the same actor: manual withdrawal, exact four-tile revision replacing prior task, and native return: " + Details(returned));
            }

            using (var chat = new PhysicalChat(context, host, sibling))
            {
                var before = chat.Task?.TaskId;
                chat.Send("这世界记过哪个微光池？", (_, round) => round == 1 ? Tools(Tool("find_game", "shared",
                    ("kind", "tool"), ("operation", "find_world_memory"),
                    ("arguments", new Dictionary<string, object> { ["kind"] = "shimmer" }))) : Reply());
                var shared = chat.Result("shared");
                var ownerTask = (CompanionTaskSnapshot)Call(host, "GetTask", first.OwnerId, first.Id, finishedTask);
                Require(!shared.IsError && shared.Output.Contains(sharedPool.Reference) &&
                    shared.Output.Contains("(" + sharedPool.Anchor.X + ", " + sharedPool.Anchor.Y + ")") &&
                    chat.Task?.TaskId == before && ownerTask?.State == "succeeded",
                    "another actor can read the newly verified shared Shimmer position without borrowing the first actor's task: " + shared.Output);
                Console.WriteLine("PASS checked original Shimmer pool is subsequently readable by a second actor without its own task starting.");
            }
        }

        private static void CheckPriorPlaceStandby(object host, PhysicalChat chat, Player body, Action step, Rectangle pool)
        {
            const string where = "微光在哪?", wait = "你去那里等我";
            const string observation = "先把这片待查的微光区域记下来。";
            var origin = body.Bottom;
            var velocity = body.velocity;
            var before = chat.TaskIds();
            void Ask() => chat.Send(where, (_, round) => round == 1 ? Tools(Locate("微光", "shimmer"), Sites()) : Reply(observation));
            LlmToolCall PriorStandby() => Tool("interpret_goal", "prior-standby",
                ("intent", "commission"), ("target", "previous"), ("action", "stay"));

            Ask();
            Require(!chat.Result("sites").IsError && chat.Result("sites").Output.Contains("微光") &&
                chat.AssistantContains(observation) && !chat.AssistantContains("要我到现场核实吗") &&
                chat.NewTasks(before) == 0 && body.Bottom == origin,
                "the original F5 query returns a game observation and leaves the independent model reply intact: " + chat.Text);

            const string craft = "制作三支火把。";
            foreach (string cue in new[] { null, "制作" })
            {
                var arguments = new Dictionary<string, object>
                { ["intent"] = "commission", ["target"] = "previous", ["action"] = "arrive" };
                if (cue != null) arguments["action_evidence"] = cue;
                chat.Send(craft, "craft_item", (_, round) => round == 1 ?
                    Tools(new LlmToolCall("substituted-place", "interpret_goal", "{}", arguments), Start()) : Reply());
                Require(chat.Result("substituted-place").IsError && chat.Result("start").IsError &&
                    chat.NewTasks(before) == 0 && body.Bottom == origin,
                    "a verified single Shimmer pool supplies no travel authority for the new craft instruction: " + chat.Text);
            }

            const string quoted = "刚才那句‘你去那里等我’是什么意思？";
            chat.Send(quoted, (_, round) => round == 1 ? Tools(PriorStandby(), Start()) : Reply());
            Require(chat.Result("prior-standby").IsError && chat.Result("start").IsError && chat.NewTasks(before) == 0 && body.Bottom == origin,
                "quoting the same commission inside a question does not inherit the prior location's authority: " + chat.Text);
            var inventory = body.inventory.ToArray();
            var actor = Call(host, "Owned", body);
            int selected = body.selectedItem;
            var held = body.HeldItem;
            int torches = inventory.Where(item => item.type == ItemID.Torch).Sum(item => item.stack);
            try
            {
                // Keep the native held item and hotbar setup of the fishing scene. Crafting
                // can fill the first empty slot and would otherwise equip a new light source.
                var materialSlots = Enumerable.Range(10, 40).Where(slot => inventory[slot].IsAir && slot != selected).Take(2).ToArray();
                Require(!held.IsAir && materialSlots.Length == 2, "the crafting specimen has a real held item and two empty bag slots");
                for (int slot = 0; slot < inventory.Length; slot++)
                    if (inventory[slot].type == ItemID.Wood || inventory[slot].type == ItemID.Gel || inventory[slot].type == ItemID.Torch)
                        body.inventory[slot] = inventory[slot].Clone();
                body.inventory[materialSlots[0]] = new Item(ItemID.Wood);
                body.inventory[materialSlots[1]] = new Item(ItemID.Gel);
                chat.Send(craft, "craft_item", (_, round) => round == 1 ? Tools(Tool("start_local_task", "exact-craft",
                    ("operation", "craft_item"), ("arguments", new Dictionary<string, object>
                    { ["item_type"] = (int)ItemID.Torch, ["amount"] = 3 }))) : Reply());
                chat.Close();
                var crafted = Finish(chat, step, 40);
                Require(!chat.Result("exact-craft").IsError && crafted?.State == "succeeded" && chat.NewTasks(before) == 1 &&
                    crafted.Attempts.Single().Operation == "craft_item" && crafted.Attempts.Single().Completed == 3 &&
                    body.inventory.Where(item => item.type == ItemID.Torch).Sum(item => item.stack) == torches + 3,
                    "the same fresh instruction still executes its exact original three-torch recipe: " + Details(crafted));
                Require(body.active && !body.dead && !(bool)Get(actor, "Faulted") &&
                    body.selectedItem == selected && ReferenceEquals(body.HeldItem, held),
                    "the same body remains available after crafting: " + GetOptional(actor, "TerminalFailure") + " / " + GetOptional(actor, "Status") +
                    " / selected " + body.selectedItem + " / feet " + body.Bottom);
            }
            finally
            {
                Array.Copy(inventory, body.inventory, inventory.Length);
            }
            var afterCraft = chat.TaskIds();
            chat.Open();

            // The structured reply only identifies the previous target and requested action. No
            // coordinate, liquid kind or survey directive is supplied by the controlled provider.
            chat.Send(wait, "stand_by", (_, round) => round == 1 ? Tools(PriorStandby(), Start()) : Reply());
            var accepted = chat.Task;
            Require(!chat.Result("prior-standby").IsError && !chat.Result("start").IsError && accepted?.State == "accepted" &&
                chat.NewTasks(afterCraft) == 1, "the explicit previous-place request still reuses the real same-world clue after intervening turns: " + chat.Text);
            chat.Close();
            var arrival = Finish(chat, step, 780);
            var bank = body.Bottom;
            var travel = Get(Call(host, "Owned", body), "TaskTravel");
            Require(arrival?.State == "succeeded" && arrival.TaskId == accepted.TaskId &&
                arrival.Attempts.Any(attempt => attempt.Operation == "investigate_site" && attempt.State == "succeeded" && attempt.Detail.Contains("微光")) &&
                arrival.Attempts.Any(attempt => attempt.Operation == "stand_by" && attempt.State == "succeeded") &&
                Math.Abs(bank.X - origin.X) >= 16 && Math.Abs(body.Center.X / 16f - pool.Left) < 11 && !body.wet &&
                Main.tile[pool.X, pool.Y].liquid > 0 && Main.tile[pool.X, pool.Y].shimmer() && chat.ActionContains("该处等候"),
                "the earlier actual Shimmer site is visited and the final native receipt confirms standby: " + Details(arrival) +
                " / feet " + origin + " -> " + bank + " target " + (travel == null ? "none" : Get(travel, "Feet")) + " / " + chat.Text);
            for (int frame = 0; frame < 24; frame++) step();
            Require(Vector2.DistanceSquared(bank, body.Bottom) < 16 * 16 && (int)Call(host, "EffectiveFollow", chat.Profile) == 0,
                "the original actor actually stays at the confirmed site");
            Console.WriteLine("PASS F5 prior-place Shimmer wait after separate actual craft, substituted travel refused, quote and clean reply preserved: " + Details(arrival));
            Require((bool)Call(host, "SetManualFollow", chat.Profile.OwnerId, chat.Profile.Id, chat.Profile.Behavior.Follow),
                "original manual input takes over the completed wait before the other scenario");
            Require(chat.TaskCard?.TaskId == arrival.TaskId && chat.TaskCard.State == "succeeded" &&
                chat.TaskCard.Attempts.Select(row => row.AttemptId).SequenceEqual(arrival.Attempts.Select(row => row.AttemptId)),
                "taking manual control releases the completed native standby while preserving its successful card and attempts");
            body.Bottom = origin; body.velocity = velocity;
            Call(Get(Call(host, "Owned", body), "Behavior"), "PositionChanged", body);
            chat.Open();
        }

        private static void CheckSurveyStay(object host, PhysicalChat chat, Player body, Action step, Rectangle pool)
        {
            const string where = "微光在哪", work = "你去那里确认一下，然后在那等我";
            const string refused = "先别去那里确认，也不用在那等我。";
            var origin = body.Bottom;
            var velocity = body.velocity;
            var before = chat.TaskIds();
            void Ask() => chat.Send(where, (_, round) => round == 1 ? Tools(Locate("微光", "shimmer"), Sites(), Start("read-only")) :
                Reply("要我到那一带实地确认并找个落脚点吗？"));
            Ask();
            Require(!chat.Result("sites").IsError && chat.Result("read-only").IsError && chat.NewTasks(before) == 0 && body.Bottom == origin &&
                chat.Result("sites").Output.Contains("以队友为参照"), "F5 where question preserves the actual observer and only gathers clues: " + chat.Text);
            chat.Send(refused, (_, round) => round == 1 ? Tools(Investigate(refused, "去那里确认"), Start()) : Reply());
            Require(chat.Result("start").IsError && chat.NewTasks(before) == 0 && body.Bottom == origin,
                "negative compound wording cannot authorize either travel or standby: " + chat.Text);
            Ask();
            // The prior observation still binds the site. The player interpretation
            // supplies the survey and wait independently of the malformed prose.
            chat.SetLimits(8, modelTurns: 5);
            chat.Send(work, SurveyAndStayMeaning(work), (request, round) =>
            {
                if (round == 1) return Tools(Investigate(work, "去那里确认一下"));
                if (round == 2) return Malformed();
                if (round != 3) return Reply();
                Require(request.Instructions.Contains("上次工具格式无效") &&
                    !request.Messages.Any(message => message.Turn?.SuppressedToolMarkup == true),
                    "a single bounded recovery round offers structured admission without replaying malformed text");
                return Tools(Start());
            });
            chat.SetLimits(8, modelTurns: 4);
            var accepted = chat.Task;
            Require(accepted?.State == "accepted" && accepted.StepCount == 2 && chat.NewTasks(before) == 1 && chat.Requests.Count == 4 &&
                !chat.Result("start").IsError && !chat.Text.Contains("DSML"),
                "the corrected structured submit admits the compound order with both steps exactly once: " + chat.Text);
            chat.Close();
            var arrived = Finish(chat, step, 780);
            Vector2 ground = body.Bottom;
            Require(arrived?.State == "succeeded" && arrived.TaskId == accepted.TaskId &&
                arrived.Attempts.Any(attempt => attempt.Operation == "investigate_site" && attempt.State == "succeeded" && attempt.Detail.Contains("微光")) &&
                arrived.Attempts.Any(attempt => attempt.Operation == "stand_by" && attempt.State == "succeeded") &&
                Math.Abs(ground.X - origin.X) >= 16 && Math.Abs(body.Center.X / 16f - pool.Left) < 11 && !body.wet &&
                Main.tile[pool.X, pool.Y].liquid > 0 && Main.tile[pool.X, pool.Y].shimmer() &&
                (int)Call(host, "EffectiveFollow", chat.Profile) == 0 && chat.ActionContains("正在该处等候"),
                "the compound mandate is checked against real Shimmer and closes in actual retained standby: " + Details(arrived) + " / " + chat.Text);
            for (int frame = 0; frame < 24; frame++) step();
            Require(Vector2.DistanceSquared(ground, body.Bottom) < 16 * 16 && chat.NewTasks(before) == 1,
                "the original actor stays at the field position after reply closure with one task identity");
            Console.WriteLine("PASS v2 exact F5 compound Shimmer reaches checked liquid and retains standby: " + Details(arrived));
            Require((bool)Call(host, "SetManualFollow", chat.Profile.OwnerId, chat.Profile.Id, chat.Profile.Behavior.Follow),
                "original manual input can take over the retained standby before the next scenario");
            body.Bottom = origin; body.velocity = velocity;
            Call(Get(Call(host, "Owned", body), "Behavior"), "PositionChanged", body);
            chat.Open();
        }

        private static (string Reference, Point Anchor) CheckChangedPool(object host, PhysicalChat chat, Player body, Vector2 departure,
            Action step, Rectangle pool, string reference, string go)
        {
            var memory = Get(host, "SharedWorldMemory");
            var actor = Call(host, "Owned", body);
            ulong tick = Main.GameUpdateCount;
            Point Anchor()
            {
                object[] args = { reference, null };
                Require((bool)Call(memory, "TryGetPlace", args), "the actual survey supplied a shared native memory reference: " + reference);
                return (Point)Get(args[1], "Point");
            }
            CompanionTaskOutcome Read() => (CompanionTaskOutcome)Call(host, "ReadWorldMemory", reference);
            void Pump(Func<bool> ready) => NativeQuickItemChecks.Until(() => { Call(memory, "Update", ++tick); return ready(); });

            Require(!String.IsNullOrWhiteSpace(reference), "completed original Shimmer survey has a durable place reference");
            Pump(() => Read().State == "succeeded");
            int oldRevision = Read().Completed;
            var original = Anchor();
            Require(pool.Contains(original), "the shared version is anchored in the original connected pool");

            var changed = new Rectangle(original.X, pool.Top, 1, pool.Height);
            var cells = Enumerable.Range(pool.Top, pool.Height).Select(y => Main.tile[original.X, y]).ToArray();
            var amounts = cells.Select(tile => tile.liquid).ToArray();
            try
            {
                // Drain the recorded wet column while retaining the rest of
                // its connected footprint. The next actual visit must reuse
                // the record and adopt a currently wet reference tile.
                foreach (var tile in cells) tile.liquid = 0;
                Call(memory, "Mark", changed, true);
                int totalCells = Main.maxTilesX * Main.maxTilesY;
                Pump(() => ((string)Get(memory, "SiteCoverage")).Contains(totalCells + "/" + totalCells));
                body.Bottom = departure;
                body.velocity = Vector2.Zero;
                Call(Get(actor, "Behavior"), "PositionChanged", body);
                chat.Close(); chat.Open();
                chat.Send("微光池在哪儿？", (_, round) => round == 1 ? Tools(Locate("微光池"), Sites()) : Reply());
                Require(!chat.Result("sites").IsError && chat.Result("sites").Output.Contains(reference),
                    "a named saved resource lookup gives the real memory reference before the new terrain inspection: " + chat.Text);
                chat.Send(go, "investigate_site", (_, round) => round == 1 ? Tools(Investigate(go, "去找找"), Start()) : Reply());
                Require(!chat.Result("start").IsError && chat.Task?.State == "accepted", "actual changed pool is received for fresh native survey: " + chat.Text);
                var survey = chat.Task.TaskId;
                chat.Close();
                for (int i = 0; i < 480 && chat.Task.IsActive && !Travelling(); i++) step();
                Require(Travelling(),
                    "the named saved reference is a lead for actual native travel before certification: " + Details(chat.Task));
                var worldSession = Get(memory, "live");
                var saved = Get(worldSession, "Saved");
                Require(GetOptional(worldSession, "Pending") == null && GetOptional(worldSession, "Queued") == null,
                    "the controlled document gate starts with no previous write to settle");
                try
                {
                    // Simulate a temporarily unreadable document only after
                    // original travel has resolved the fixed survey location.
                    // The game still moves, checks liquid, and attempts to save.
                    Set(worldSession, "Saved", null);
                    for (int i = 0; i < 500 && chat.Task.IsActive && !chat.Task.Detail.Contains("正在等世界文档接收地点"); i++) step();
                    Require(chat.Task.IsActive && chat.Task.Detail.Contains("正在等世界文档接收地点"),
                        "the actual checked pool waits with no fabricated document receipt: " + Details(chat.Task));
                }
                finally { Set(worldSession, "Saved", saved); }
                var revised = Finish(chat, step, 740);
                Require(revised?.State == "succeeded" && revised.TaskId == survey && revised.Attempts.Last().Value == reference &&
                    Vector2.DistanceSquared(body.Bottom, departure) > 16 * 16,
                    "one overlapping pool retains its durable ID after a new original survey: " + Details(revised));
                Pump(() => Read().State == "succeeded" && Read().Completed > oldRevision);
                var updated = Anchor();
                Require(updated.X != original.X && pool.Contains(updated) && Main.tile[updated.X, updated.Y].liquid > 0 && Main.tile[updated.X, updated.Y].shimmer(),
                    "revised shared reference names real connected wet terrain after the old anchor column dries: " + Read().Detail);
                Console.WriteLine("PASS named Shimmer re-survey: original wet column dried, native save wait recovered, shared record updated in place: " + Read().Detail);
                return (reference, updated);

                bool Travelling() => chat.Task?.TaskId == survey && chat.Task.IsActive && (Guid)Get(actor, "TaskControlId") == survey &&
                    GetOptional(actor, "TaskTravel") is object travel && !(bool)Get(travel, "Arrived") && !(bool)Get(travel, "Temporary") &&
                    Vector2.DistanceSquared((Vector2)Get(travel, "Feet"), departure) > 16 * 16;
            }
            finally
            {
                for (int i = 0; i < cells.Length; i++) cells[i].liquid = amounts[i];
                Call(memory, "Mark", changed, true);
            }
        }

        internal static void Material(object context, object host, Player human, Player body, Action step)
        {
            const string where = "Any ore close by?", ambiguous = "Go look at that one.", go = "Go and take a look at the closest one.";
            const string mine = "挖一块钴矿石（Cobalt Ore），挖完回来。";
            const int x = 96, copperX = 101, otherX = 105, y = 81;
            var nearTile = Main.tile[x, y]; var farTile = Main.tile[otherX, y]; var localTile = Main.tile[copperX, y];
            var inventory = body.inventory.ToArray();
            var drops = new HashSet<WorldItem>(Main.item.Where(item => item?.active == true));
            var memory = Get(host, "SharedWorldMemory");
            var dirt = new Rectangle(x, y, otherX - x + 1, 1);
            ulong tick = Main.GameUpdateCount;
            bool observeCobaltPickup = false, controlledCobaltPickup = false;
            uint pickupFrames = 0;
            WorldItem cobaltDrop = null;
            float cobaltBirthX = 0, cobaltTravel = 0;
            var pickupTrace = new List<string>();
            void Index() => Call(memory, "Update", ++tick);
            void WorldTick()
            {
                step();
                if (observeCobaltPickup)
                {
                    pickupFrames++;
                    var previousDrop = cobaltDrop;
                    cobaltDrop = cobaltDrop ?? Main.item.FirstOrDefault(item => item?.active == true &&
                        item.type == ItemID.CobaltOre && !drops.Contains(item));
                    if (cobaltDrop != null && previousDrop == null)
                    {
                        cobaltBirthX = cobaltDrop.Center.X;
                        // Select an ordinary end of the native throw range for
                        // this exact real drop. Keep collision, reuse and pickup native.
                        if (controlledCobaltPickup) cobaltDrop.velocity = new Vector2(-3f, -4f);
                    }
                    else if (cobaltDrop?.active == true) cobaltTravel = Math.Max(cobaltTravel, Math.Abs(cobaltDrop.Center.X - cobaltBirthX));
                    if (pickupTrace.Count < 24 && (previousDrop != cobaltDrop || pickupFrames % 12 == 0))
                    {
                        var actor = Call(host, "Owned", body);
                        var travel = GetOptional(actor, "TaskTravel");
                        var hand = GetOptional(actor, "TaskWorldHand");
                        pickupTrace.Add($"t={pickupFrames} feet={body.Bottom} actor={body.whoAmI} target=" +
                            (travel == null ? "none" : $"{Get(travel, "Feet")}/{Get(travel, "Arrived")}") +
                            $" hand={hand != null} ore={Ore()} blocked={body.preventAllItemPickups}" +
                            (cobaltDrop == null ? " drop=none" : $" drop={cobaltDrop.whoAmI}/{cobaltDrop.active}/{cobaltDrop.Center}/{cobaltDrop.velocity}" +
                            $" reserve={cobaltDrop.playerIndexTheItemIsReservedFor} delay={cobaltDrop.grabDelayPlayer}/{cobaltDrop.grabDelayTime}" +
                            $" age={cobaltDrop.timeSinceItemSpawned} intersect={body.Hitbox.Intersects(cobaltDrop.Hitbox)}"));
                    }
                }
                for (int i = 0; i < Main.maxItems; i++) if (Main.item[i]?.active == true && !drops.Contains(Main.item[i])) Main.item[i].UpdateItem(i);
                Index();
            }
            int Ore(int type = ItemID.CobaltOre) => body.inventory.Where(item => item?.type == type).Sum(item => item.stack);
            void Put(int tileX)
            {
                body.Bottom = new Vector2(tileX * 16 + 8, (y + 1) * 16);
                body.velocity = Vector2.Zero;
                Call(Get(Call(host, "Owned", body), "Behavior"), "PositionChanged", body);
            }
            void Refresh() => Call(memory, "Mark", dirt, true);
            try
            {
                Main.tile[x, y] = OreTile(); Main.tile[otherX, y] = OreTile();
                body.inventory[1] = new Item(ItemID.MoltenPickaxe);
                Refresh();
                int cells = Main.maxTilesX * Main.maxTilesY;
                void FullIndex() => NativeQuickItemChecks.Until(() => { Index(); return ((string)Get(memory, "SiteCoverage")).Contains(cells + "/" + cells); });
                FullIndex();
                int beforeOre = Ore();
                Vector2 origin = body.Bottom;
                using (var chat = new PhysicalChat(context, host, body))
                {
                    var before = chat.TaskIds();
                    void Ask(string wording, string subject, string material) => chat.Send(wording, (_, round) =>
                        round == 1 ? Tools(Locate(subject, material: material), Sites()) : Reply());
                    Ask("附近哪儿有矿", "矿", "ore");
                    Require(chat.Result("sites").Output.Contains("(" + x + "," + y + ")") &&
                        chat.Result("sites").Output.Contains("(" + otherX + "," + y + ")"),
                        "normal F5 lookup uses the two actual mineral coordinates: " + chat.Result("sites").Output);
                    chat.Send("先别去", "stop_task", (_, round) => round == 1 ? Tools(Tool("start_local_task", "stop", ("operation", "stop_task"))) : Reply());
                    Require(!chat.Result("stop").IsError && chat.Result("stop").Output.Contains("调查已取消"),
                        "the owner gets an actual withdrawal acknowledgement before departure: " + chat.Text);
                    chat.Send(go, "investigate_site", (_, round) => round == 1 ? Tools(Investigate(go, "Go", "nearest"), Start()) : Reply());
                    Require(chat.NewTasks(before) == 0 && chat.Result("start").IsError && body.Bottom == origin,
                        "explicit stop retires the unstarted proposal and late objectless approval cannot revive it");

                    Ask(where, "ore", "ore");
                    chat.Send(ambiguous, "investigate_site", (request, round) => round == 1 ? Tools(Investigate(ambiguous, "Go"), Start()) :
                        Reply(request.Messages.Last(message => message.Kind == LlmMessageKind.ToolResults).Results
                            .Single(result => result.Id == "investigate").Output.Substring("rejected：".Length)));
                    Require(chat.NewTasks(before) == 0 && body.Bottom == origin && chat.Result("start").IsError && chat.AssistantContains("你是指哪一处"),
                        "two live mineral sites require a specific visible clarification before starting: " + chat.Text);
                    const string compound = "Go and take a look at the closest one, then wait there for me.";
                    chat.Send(compound, SurveyAndStayMeaning(compound), (_, round) => round == 1 ? Tools(Tool("interpret_goal", "investigate", ("intent", "commission"),
                        ("target", "previous"), ("action", "survey"),
                        ("evidence", compound), ("action_evidence", "Go"), ("selection", "nearest"),
                        ("finish", "stay"), ("finish_evidence", "wait there for me")), Start(), Start("repeat-admission")) : Malformed());
                    Require(chat.Task?.State == "accepted" && chat.NewTasks(before) == 1 && chat.Requests.Count == 2 &&
                        !chat.Result("start").IsError && chat.Result("repeat-admission").Repeated && chat.Text.Contains("已接单") && !chat.Text.Contains("DSML"),
                        "after ordinary admission a repeated call and malformed body cause no second job or request: " + chat.Text);
                    chat.Close();
                    var visited = Finish(chat, WorldTick, 850);
                    Require(visited?.State == "succeeded" && chat.NewTasks(before) == 1 &&
                        visited.Attempts.Any(attempt => attempt.Operation == "stand_by" && attempt.State == "succeeded") &&
                        Math.Abs(body.Center.X / 16f - x) < Math.Abs(body.Center.X / 16f - otherX) && Math.Abs(body.Bottom.X - origin.X) >= 16 &&
                        Main.tile[x, y].active() && Main.tile[otherX, y].active() && Ore() == beforeOre &&
                        chat.ActionContains("（" + x + "，" + y + "）") && chat.ActionContains(Lang.GetItemNameValue(ItemID.CobaltOre)) &&
                        (int)Get(chat.TaskJob(visited.TaskId), "SurveyOre") == Main.tile[x, y].type,
                        "the new phrasing visits the nearer live mineral before any tile or inventory changes: " + Details(visited) + " / " + body.Bottom + " / " + chat.Text);

                    void SendMine(string text, LlmTurn meaning, int tile, int item, bool returnToOwner = false) => chat.Send(text, meaning, (_, round) =>
                    {
                        if (round != 1) return Reply();
                        var mining = Node("mine_area", ("destination", "companion"), ("tile_type", tile), ("product_type", item),
                            ("amount", 1), ("mode", "collect"));
                        var actions = new List<object> { mining };
                        if (returnToOwner) actions.Add(Node("move_to", ("destination", "owner")));
                        return Tools(Tool("start_local_task", "mine", ("operation", "submit_task"), ("arguments",
                            new Dictionary<string, object> { ["title"] = text, ["steps"] = Array.AsReadOnly(actions.ToArray()) })));
                    });

                    void RecheckCobalt()
                    {
                        Put(x - 6);
                        Refresh(); FullIndex();
                        chat.Close(); chat.Open();
                        Ask("Where is Cobalt Ore?", "Cobalt Ore", "Cobalt Ore");
                        chat.Send(go, "investigate_site", (_, round) => round == 1 ? Tools(Investigate(go, "Go", "nearest"), Start()) : Reply());
                        Require(!chat.Result("start").IsError && chat.Task?.State == "accepted", "a fresh Cobalt survey has an actual admission: " + chat.Text);
                        chat.Close();
                        var surveyed = Finish(chat, WorldTick, 600);
                        Require(surveyed?.State == "succeeded" && chat.ActionContains("（" + x + "，" + y + "）"),
                            "the nearer live Cobalt face is checked again before a new mine mandate: " + Details(surveyed));
                        Put(otherX - 3);
                        chat.Open();
                    }

                    // Give the later request a different nearest tile from its
                    // current body position. Only the checked visit may supply
                    // the location meant by the new, explicit mining order.
                    Put(otherX - 3);
                    chat.Open();
                    Main.tile[x, y] = new Tile(); Refresh();
                    const string changedOre = "挖一块刚才核实的那个矿点的矿石。";
                    SendMine(changedOre, NativeCompanionCommandSemanticsChecks.PlayerMeaning(changedOre, "mine_area", ("amount", 1)),
                        TileID.Cobalt, ItemID.CobaltOre);
                    Require(chat.Result("mine").IsError && chat.Result("mine").Output.Contains("矿点已变化") &&
                        chat.Task?.TaskId == visited.TaskId && Main.tile[otherX, y].active() && Ore() == beforeOre,
                        "a definite prior reference cannot retarget a different nearby Cobalt tile after the visited one disappears: " + chat.Result("mine").Output);
                    Main.tile[x, y] = OreTile();
                    Main.tile[copperX, y] = OreTile(TileID.Copper); Refresh();
                    int beforeCopper = Ore(ItemID.CopperOre);
                    const string copperOrder = "挖一块铜矿（Copper Ore）。";
                    SendMine(copperOrder, NativeCompanionCommandSemanticsChecks.PlayerMeaning(copperOrder, "mine_area",
                        ("tile_type", (int)TileID.Copper), ("amount", 1)), TileID.Copper, ItemID.CopperOre);
                    Require(!chat.Result("mine").IsError && chat.Task?.State == "accepted", "a fresh material name supplies its own ordinary command");
                    chat.Close();
                    var copper = Finish(chat, WorldTick, 620);
                    Require(copper?.State == "succeeded" && !Main.tile[copperX, y].active() && Main.tile[x, y].active() && Main.tile[otherX, y].active() &&
                        Ore(ItemID.CopperOre) == beforeCopper + 1 && Ore() == beforeOre,
                        "fresh explicit Copper works without following the older Cobalt binding: " + Details(copper));

                    RecheckCobalt();
                    SendMine(mine, NativeCompanionChatChecks.SemanticGrant(mine, "mine_area", "move_to"),
                        TileID.Cobalt, ItemID.CobaltOre, returnToOwner: true);
                    Require(!chat.Result("mine").IsError && chat.Task?.State == "accepted", "the live checked Cobalt order is admitted: " + chat.Text);
                    chat.Close();
                    Main.tile[x, y] = OreTile(TileID.Copper); Refresh();
                    var late = Finish(chat, WorldTick, 120);
                    Require(late?.State == "failed" && late.Detail.Contains("矿点已变化") && Main.tile[x, y].type == TileID.Copper &&
                        Main.tile[x, y].active() && Main.tile[otherX, y].active() && Ore() == beforeOre && Ore(ItemID.CopperOre) == beforeCopper + 1,
                        "a tile changed between actual admission and the first native frame cannot move mining to a different specimen: " + Details(late));

                    CompanionTaskSnapshot CheckCobaltPickup(bool controlled, int oreBeforePickup)
                    {
                        Main.tile[x, y] = OreTile();
                        RecheckCobalt();
                        var checkedId = chat.Task.TaskId;
                        SendMine(mine, NativeCompanionChatChecks.SemanticGrant(mine, "mine_area", "move_to"),
                            TileID.Cobalt, ItemID.CobaltOre, returnToOwner: true);
                        Require(!chat.Result("mine").IsError && chat.Task?.State == "accepted" && chat.Task.TaskId != checkedId,
                            "the explicit mining order is admitted after the fresh visit: " + chat.Result("mine").Output);
                        chat.Close();
                        pickupFrames = 0;
                        cobaltDrop = null;
                        cobaltTravel = 0;
                        pickupTrace.Clear();
                        observeCobaltPickup = true;
                        controlledCobaltPickup = controlled;
                        var finished = Finish(chat, WorldTick, 1000);
                        observeCobaltPickup = false;
                        bool sameMovingDropCollected = !controlled || cobaltDrop?.active == false && cobaltTravel >= 16f;
                        if (finished?.State != "succeeded" || !sameMovingDropCollected)
                            Console.WriteLine("COBALT native pickup: " + String.Join("\n", pickupTrace));
                        Require(finished?.State == "succeeded" && finished.TaskId != visited.TaskId && !Main.tile[x, y].active() &&
                            Main.tile[otherX, y].active() && sameMovingDropCollected && Ore() == oreBeforePickup + 1 &&
                            finished.Attempts.Any(receipt => receipt.Operation == "mine_area" && receipt.Completed == 1) &&
                            finished.Attempts.Any(receipt => receipt.Operation == "move_to" && receipt.State == "succeeded") &&
                            Math.Abs(body.Center.X - human.Center.X) < 16 * 5,
                            "only the later explicit work breaks and picks up exactly one original tile and returns to the real owner: " +
                            Details(finished) + " / " + chat.Text);
                        return finished;
                    }

                    var done = CheckCobaltPickup(false, beforeOre);
                    Console.WriteLine("PASS continuation held-out Cobalt F5: ambiguity and withdraw, nearest actual visit preserving two tiles: " + Details(visited));
                    Console.WriteLine("PASS native binding: stale old Cobalt does not retarget, newer explicit Copper is collected, and changing checked Cobalt after admission stops native mining: " + Details(late));
                    Console.WriteLine("PASS continuation separate explicit Cobalt world edit: one native collected ore, distant tile untouched, native owner return: " + Details(done));
                    var moving = CheckCobaltPickup(true, beforeOre + 1);
                    Console.WriteLine("PASS same native Cobalt drop moved " + cobaltTravel + " pixels and was collected before returning: " + Details(moving));
                }
            }
            finally
            {
                Main.tile[x, y] = nearTile; Main.tile[otherX, y] = farTile; Main.tile[copperX, y] = localTile;
                Array.Copy(inventory, body.inventory, inventory.Length);
                Call(memory, "Mark", dirt, true);
                foreach (var item in Main.item) if (item?.active == true && !drops.Contains(item)) item.TurnToAir();
            }
            Tile OreTile(ushort type = TileID.Cobalt) { var tile = new Tile { type = type }; tile.active(true); return tile; }
        }

        private static CompanionTaskSnapshot Finish(PhysicalChat chat, Action step, int frames)
        {
            for (int frame = 0; frame < frames && chat.Task?.IsActive == true; frame++) step();
            return chat.Task;
        }

        private static string Details(CompanionTaskSnapshot task) => task == null ? "(no task)" : task.State + " / " + task.Detail + " / " +
            String.Join(" | ", task.Attempts.Select(attempt => attempt.Detail));
        private static LlmToolCall Locate(string subject, string liquid = null, string material = null) => Tool("interpret_goal", "locate",
            ("intent", "locate"), ("subject", subject), ("liquid", liquid), ("material", material));
        private static LlmToolCall Investigate(string evidence, string action, string selection = null) => Tool("interpret_goal", "investigate",
            ("intent", "investigate"), ("evidence", evidence), ("action_evidence", action), ("selection", selection));
        private static LlmToolCall Sites() => Tool("find_game", "sites", ("kind", "sites"));
        private static LlmToolCall Start(string id = "start") => Tool("start_local_task", id);
        private static LlmTurn SurveyAndStayMeaning(string evidence) => Tools(Tool("interpret_player_request", "survey-and-wait-meaning",
            ("act", "commission"), ("evidence", evidence), ("effects", new[]
            {
                new Dictionary<string, object> { ["effect"] = "investigate_site" },
                new Dictionary<string, object> { ["effect"] = "stand_by", ["scope"] = new Dictionary<string, object> { ["destination"] = "site" } }
            })));
        private static Dictionary<string, object> Node(string operation, params (string Key, object Value)[] args) =>
            new Dictionary<string, object> { ["operation"] = operation, ["arguments"] = args.ToDictionary(field => field.Key, field => field.Value) };
        private static LlmToolCall Tool(string name, string id, params (string Key, object Value)[] args) =>
            new LlmToolCall(id, name, "{}", args.Where(field => field.Value != null).ToDictionary(field => field.Key, field => field.Value));
        private static LlmTurn Tools(params LlmToolCall[] tools) => new LlmTurn("", tools, "{}");
        private static LlmTurn Reply(string text = "我看到了游戏回执。") => new LlmTurn(text, Array.Empty<LlmToolCall>(), "{}");

        internal static LlmTurn Malformed() => ProtocolReply("<｜DSML｜function_calls><｜DSML｜invoke name=\"start_local_task\"></｜DSML｜invoke></｜DSML｜function_calls>");

        internal static LlmTurn ProtocolReply(string content, params LlmToolCall[] calls)
        {
            var infrastructure = typeof(LlmHttpTransport).Assembly;
            var protocol = Activator.CreateInstance(infrastructure.GetType("JueMingR.Infrastructure.Llm.ChatCompletionsProtocol", true), new object[] { false });
            var json = infrastructure.GetType("JueMingR.Infrastructure.Llm.LlmJson", true);
            string Write(object value) => (string)json.GetMethod("Write").Invoke(null, new[] { value });
            var packet = new Dictionary<string, object> { ["role"] = "assistant", ["content"] = content };
            if (calls.Length != 0)
                packet["tool_calls"] = calls.Select(call => new Dictionary<string, object>
                {
                    ["id"] = call.Id, ["type"] = "function", ["function"] = new Dictionary<string, object>
                    { ["name"] = call.Name, ["arguments"] = Write(call.Arguments) }
                }).ToArray();
            var body = Write(new Dictionary<string, object> { ["choices"] = new[] { new Dictionary<string, object>
                { ["index"] = 0, ["message"] = packet, ["finish_reason"] = calls.Length == 0 ? "stop" : "tool_calls" } } });
            var decoded = (LlmTurn)Call(protocol, "Decode", json.GetMethod("Parse").Invoke(null, new object[] { body }));
            Require(decoded.ToolCalls.Count == calls.Length && (content?.Contains("DSML") != true || decoded.SuppressedToolMarkup &&
                String.IsNullOrWhiteSpace(decoded.Text)), "actual Chat Completions decoding separates tool calls from body markup");
            return decoded;
        }

        private sealed class PhysicalChat : IDisposable
        {
            private readonly object host, window, renderer, input, state;
            private readonly object nativeText, originalIme, key, previousSession, draftKey, previousDraft;
            private readonly FieldInfo imeField;
            private readonly ReLogic.Content.Asset<ReLogic.Graphics.DynamicSpriteFont> originalFont;
            private readonly IDictionary sessions, drafts;
            private readonly (NativeCompanionChatChecks.Transport Remote, NativeCompanionChatChecks.Store Store, Action Restore) fixture;
            private readonly Vector2 screen = new Vector2(960, 640);
            private readonly List<LlmToolResult> results = new List<LlmToolResult>();
            // The transport separates semantic interpretation from the gameplay exchanges inspected below.
            internal readonly List<LlmRequest> Requests = new List<LlmRequest>();
            internal CompanionProfile Profile { get; }

            internal PhysicalChat(object context, object host, Player body)
            {
                this.host = host;
                Profile = (CompanionProfile)Get(Call(host, "Owned", body), "Profile");
                sessions = (IDictionary)Get(host, "chats");
                key = (Profile.OwnerId, Profile.Id);
                previousSession = sessions[key];
                sessions.Remove(key);
                fixture = NativeCompanionChatChecks.Attach(host);
                var shell = Get(context, "Shell");
                state = Get(shell, "State"); window = Get(shell, "CompanionUi"); renderer = Get(shell, "renderer");
                Close();
                // An earlier native UI case deliberately leaves a draft. The
                // continuity replay owns a fresh editor, then gives it back.
                drafts = (IDictionary)Get(window, "chatDrafts");
                draftKey = Tuple.Create(Profile.OwnerId, Profile.Id);
                previousDraft = drafts[draftKey];
                drafts.Remove(draftKey);
                input = Get(context, "Input");
                nativeText = Get(Get(window, "aiInput"), "input");
                imeField = nativeText.GetType().GetField("ime", BindingFlags.Instance | BindingFlags.NonPublic);
                originalIme = imeField.GetValue(nativeText);
                originalFont = FontAssets.MouseText;
                if (originalFont?.Value == null) FiniteCostChecks.SetCpuFont(8);
                Call(renderer, "RefreshResources"); Call(renderer, "Prepare", state, screen.X, screen.Y, 1f);
                imeField.SetValue(nativeText, new NativeCompanionUiChecks.InputIme(imeField.FieldType).GetTransparentProxy());
                Open();
            }

            private object View => Call(host, "GetChat", Profile.OwnerId, Profile.Id);
            internal HashSet<Guid> TaskIds() => new HashSet<Guid>(((IDictionary)Get(host, "taskLedger")).Keys.Cast<Guid>());
            internal int NewTasks(HashSet<Guid> before) => TaskIds().Count(id => !before.Contains(id));
            internal object TaskJob(Guid id) => ((IDictionary)Get(host, "taskLedger"))[id];
            internal CompanionTaskSnapshot TaskById(Guid id) => (CompanionTaskSnapshot)Call(host, "GetTask", Profile.OwnerId, Profile.Id, id);
            internal CompanionTaskSnapshot Task => (CompanionTaskSnapshot)Call(host, "GetTask", Profile.OwnerId, Profile.Id, null);
            internal CompanionTaskSnapshot TaskCard => (CompanionTaskSnapshot)GetOptional(View, "Task");
            private IReadOnlyList<LlmHistoryEntry> Entries => (IReadOnlyList<LlmHistoryEntry>)Get(View, "Entries");
            private IEnumerable<LlmHistoryEntry> Latest => Entries.Reverse().TakeWhile(entry => entry.Kind != "user");
            internal string Text => String.Join(" | ", Latest.Reverse().Select(entry => entry.Text));
            internal bool ActionContains(string value) => Latest.Any(entry => entry.Kind == "action" && entry.Text.Contains(value));
            internal bool AssistantContains(string value) => Latest.Any(entry => entry.Kind == "assistant" && entry.Text.Contains(value));
            internal LlmToolResult Result(string id) => results.LastOrDefault(value => value.Id == id) ??
                throw new InvalidOperationException("No result for " + id + ": " + Text);

            internal void SetLimits(int tools, int? modelTurns = null)
            {
                var owner = (LlmConnections)Get(host, "ChatConnections");
                var draft = owner.Edit(owner.DefaultId);
                draft.MaxToolCalls = tools;
                if (modelTurns.HasValue) draft.MaxModelTurns = modelTurns.Value;
                owner.SaveAsync(draft).GetAwaiter().GetResult();
            }

            internal void Send(string raw, Func<LlmRequest, int, LlmTurn> replay) => Send(raw, (LlmTurn)null, replay);
            internal void Send(string raw, string effect, Func<LlmRequest, int, LlmTurn> replay) =>
                Send(raw, NativeCompanionChatChecks.SemanticGrant(raw, effect), replay);

            internal void Send(string raw, LlmTurn meaning, Func<LlmRequest, int, LlmTurn> replay)
            {
                results.Clear(); Requests.Clear();
                fixture.Remote.FixturePlayerText = raw;
                fixture.Remote.FixtureMeaning = meaning ?? NativeCompanionChatChecks.SemanticGrant(raw);
                int planningRequests = 0;
                var observed = new HashSet<LlmToolResult>();
                fixture.Remote.Reply = request =>
                {
                    if (request.PlayerText == null && request.Messages.Any(message => message.Kind == LlmMessageKind.User &&
                        message.Text?.StartsWith("本机事件：", StringComparison.Ordinal) == true))
                    {
                        // A settled obstruction can request its own follow-up before
                        // the editor sends the next message. Do not borrow its tool round.
                        System.Threading.Interlocked.Increment(ref planningRequests);
                        return System.Threading.Tasks.Task.FromResult(Reply("保留原任务的实际回执。"));
                    }
                    Requests.Add(request);
                    results.AddRange(request.Messages.Where(message => message.Kind == LlmMessageKind.ToolResults)
                        .SelectMany(message => message.Results).Where(observed.Add));
                    return System.Threading.Tasks.Task.FromResult(replay(request, Requests.Count));
                };
                Pump(() => (bool)Get(View, "CanSend"));
                Prepare();
                var draft = Click("chat-draft");
                int capacity = Math.Min(Main.keyInt.Length, Main.keyString.Length);
                for (int i = 0; i < raw.Length; i += capacity) Sample(draft, text: raw.Substring(i, Math.Min(capacity, raw.Length - i)));
                Require((string)Get(Get(Get(window, "aiInput"), "Editor"), "Text") == raw, "native F5 draft preserves the exact player text");
                Click("chat-send");
                Pump(() => !(bool)Get(View, "IsRunning"));
                Require(Requests.Count > 0 && Requests.All(request => request.PlayerText == raw) &&
                    Entries.Last(entry => entry.Kind == "user").Text == raw,
                    "physical F5 send reached ordinary Host with the original player's words: " + raw +
                    " / user rounds=" + String.Join(" | ", Requests.Select(request => request.PlayerText ?? "<missing>")) +
                    " / planning rounds=" + System.Threading.Volatile.Read(ref planningRequests));
                if (planningRequests != 0)
                    Console.WriteLine("PASS separate receipt-triggered planning during physical F5 input: " + planningRequests + " / " + raw);
            }

            internal void Open()
            {
                NativeToolsUiChecks.Mouse(Vector2.Zero, false);
                Call(window, "Toggle", Get(Get(state, "Layout"), "Viewport"));
                Prepare(); Click("profile:" + Profile.Id); Click("chat");
            }

            internal void Close() => Call(window, "Close");
            private void Prepare() => Call(window, "PrepareLayout", Matrix.Identity, screen);
            private void Pump(Func<bool> ready) => NativeQuickItemChecks.Until(() => { Call(host, "PumpChat"); return ready(); });

            private void Sample(Vector2 point, bool left = false, string text = "")
            {
                NativeQuickItemChecks.Sample(input, Array.Empty<Keys>());
                NativeToolsUiChecks.Mouse(point, left); Call(window, "BeforeInput", true);
                Main.keyCount = text.Length;
                for (int i = 0; i < text.Length; i++) { Main.keyInt[i] = text[i]; Main.keyString[i] = text[i].ToString(); }
                Call(window, "ProcessLayoutInput", true, new KeyboardState(), point, Matrix.Identity, screen, true, 0);
            }

            private Vector2 Click(string key)
            {
                var hit = ((IEnumerable)Get(window, "controls")).Cast<object>().SingleOrDefault(control =>
                    ((string)Get(control, "Key")).StartsWith(key + "/", StringComparison.Ordinal));
                Require(hit != null, "actual F5 control exists: " + key);
                var point = NativeToolsUiChecks.Point(Get(hit, "Rect"));
                Sample(point); Sample(point, true); Sample(point);
                return point;
            }

            public void Dispose()
            {
                Close(); Call(host, "StopChatReply", Profile.OwnerId, Profile.Id);
                Call(host, "StopTask", Profile.OwnerId, Profile.Id, null); Call(host, "PumpChat");
                imeField.SetValue(nativeText, originalIme); Main.clrInput(); NativeToolsUiChecks.Mouse(Vector2.Zero, false);
                FontAssets.MouseText = originalFont; Call(renderer, "RefreshResources");
                sessions.Remove(key);
                if (previousSession != null) sessions.Add(key, previousSession);
                drafts.Remove(draftKey);
                if (previousDraft != null) drafts.Add(draftKey, previousDraft);
                fixture.Restore();
            }
        }
    }
}
