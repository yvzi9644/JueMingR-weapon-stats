using System;
using System.Collections.Generic;
using JueMingR.Platform.Companions;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private bool AuthorizeKnownTaskPayments(ChatRun run, IReadOnlyList<CompanionTaskStep> steps,
            PlayerEffect[][] accounting, ChatAuthority.Cost cost)
        {
            if (cost.Payments.Count == 0 || !actors.TryGetValue(run.Boundary.Profile, out var actor)) return true;
            // The same authority produced Cost.Payments. A background run
            // already carries its original goal's authority and actual debits.
            var authority = run.Authority;
            long knownOrder = 0;
            var knownAccounts = new Dictionary<int, long>();
            foreach (var entry in cost.Payments)
            {
                int index = entry.Key.Step, iteration = entry.Key.Iteration;
                var step = steps[index];
                // Conditional effects and references returned by later native
                // observations may not have a payable quote until execution.
                if (step.Condition != null) continue;
                var args = step.Each.Count == 0 ? step.Arguments : MergeTaskArguments(step.Arguments, step.Each[iteration]);
                var row = accounting?[index];
                var target = iteration < (row?.Length ?? 0) ? row[iteration]?.TradeTarget : null;
                if (!TryReadKnownTaskPayment(actor, step.Operation, args, target, out long quote)) continue;
                int repeats = step.Each.Count == 0 ? step.Repeat : 1;
                long amount = quote * repeats;
                var limit = entry.Value;
                knownAccounts.TryGetValue(limit.ActionAccount, out long account);
                int maximum = (int)args["budget_copper"];
                if (quote > maximum || knownOrder + amount > authority.OrderCopperRemaining ||
                    account + amount > authority.ActionCopperRemaining(limit))
                {
                    cost.Denial = "按当前原版报价，此计划会超出这笔或整单剩余预算。没有提交任务，也没有扣款。";
                    return false;
                }
                knownOrder += amount;
                knownAccounts[limit.ActionAccount] = account + amount;
            }
            return true;
        }

        private bool TryReadKnownTaskPayment(Actor actor, string operation, IReadOnlyDictionary<string, object> args,
            TradeTarget target, out long quote)
        {
            quote = 0;
            string reference = StepText(args, "npc");
            if (IsStepReference(reference)) return false;
            int type = args.TryGetValue("item_type", out var itemType) && itemType is int id ? id : 0;
            NPC npc;
            if (operation == "buy_item")
            {
                if (target != null || reference != null)
                {
                    if (!TryCurrentTradeVendor(target, reference, out npc)) return false;
                }
                else npc = NearestServiceNpc(actor, vendor => IsServiceVendor(vendor) && VendorMayStock(actor, vendor, type));
                if (npc == null || ReadShopQuote(actor, npc, type, out long unit) != null) return false;
                quote = unit * (int)args["amount"];
                return unit >= 0;
            }
            int serviceType = operation == "nurse_heal" ? NPCID.Nurse : NPCID.GoblinTinkerer;
            npc = reference == null ? NearestServiceNpc(actor, resident => resident.type == serviceType) : ReadTaskNpc(reference);
            if (!ServiceNpcUsable(npc) || npc.type != serviceType || !TaskNpcObserved(npc) || !AtServiceNpc(actor, npc) ||
                !RefreshActorEnvironment(actor) || !NurseHousingKnown(npc)) return false;
            var body = actor.Body;
            var previous = body.currentShoppingSettings;
            using (CompanionHooks.Enter(actor, actor.Aim))
            try
            {
                body.currentShoppingSettings = NurseShoppingSettings(actor, npc);
                if (operation == "nurse_heal")
                {
                    if (!actor.Preferences.AllowNurse || !NurseNeedsService(body) || !ReferenceEquals(FindNurse(actor), npc)) return false;
                    quote = Main.GetNurseHealCost();
                    return quote > 0;
                }
                int preferred = args.TryGetValue("slot", out var value) && value is int slot ? slot : -1;
                int eligible = FindServiceItem(actor, type, preferred, 1, true);
                if (eligible < 0) return false;
                var item = body.inventory[eligible];
                if (args.TryGetValue("stop_prefix", out var stop) && stop is int prefix && item.prefix == prefix) return true;
                // Only the first reforge quote is known before the item changes.
                quote = CurrentReforgeQuote(body, item);
                return quote >= 0;
            }
            finally { body.currentShoppingSettings = previous; }
        }

        private readonly struct TaskServicePayment
        {
            internal readonly ChatAuthority Authority;
            internal readonly ChatAuthority.PaymentLimit Limit;
            internal TaskServicePayment(ChatAuthority authority, ChatAuthority.PaymentLimit limit)
            { Authority = authority; Limit = limit; }

            internal void Record(ServiceVisit visit, long paid)
            {
                if (paid <= 0) return;
                visit.Spent += paid;
                // Actual payment is recorded at its one native debit, before
                // product delivery, UI publication or later receipt retries.
                Authority?.RecordCopper(Limit, paid);
            }
        }

        private bool TryTaskServicePayment(TaskExecution execution, long quote, out TaskServicePayment payment)
        {
            payment = default;
            if (quote < 0 || !TryTaskPlayerEffect(execution, out var goal, out var effect)) return false;
            if (goal == null) return true;
            var authority = goal.Permission;
            if (authority == null || !authority.TryReadPaymentLimit(execution.Operation, effect,
                    effect?.Source ?? goal.PlayerPermission?.Evidence, out var limit) ||
                quote > authority.RemainingCopper(limit)) return false;
            payment = new TaskServicePayment(authority, limit);
            return true;
        }
    }
}
