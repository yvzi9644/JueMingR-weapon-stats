using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.ItemBrowser;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.Localization;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private static bool IsTrade(string operation) => operation == "buy_item" || operation == "sell_item";

        private sealed partial class ChatAuthority
        {
            private static readonly Regex SaleRecipient = new Regex(
                @"(?:在|到|去|找|向|跟|给)\s*(?<npc>.+?)(?:那里|那儿|手里|手上|店里|处)?\s*(?:卖|出售)|" +
                @"(?:给\s*|\bto\s+(?:the\s+)?)(?<npc>[^。；!?！？]+?)(?:\s*(?:换成?(?:些|点)?钱|换些钱|换点钱))?$",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex PurchaseSeller = new Regex(
                @"(?:在|从|向|跟|找|到|去)\s*(?<npc>.+?)(?:那里|那儿|手里|手上|店里|处)?\s*(?:买|购入|采购)|" +
                @"(?:从\s*|向\s*|\bfrom\s+(?:the\s+)?)(?<npc>[^。；!?！？]+)$",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex OpenTradeChoice = new Regex(
                @"^(?:随便|任意|随意|任何|任选)(?:一个|一家)?(?:合格的|在场的)?(?:商人|商家|店铺)?$|" +
                @"^(?:(?:any|a|an|the nearest)\s+)?(?:eligible\s+)?(?:vendor|shopkeeper|shop)$",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex TradeNameQualifier = new Regex(
                @"^(?:(?:附近|最近|在场)的?|一个|一家|(?:a|an|any|the|nearby|nearest)\s+)+",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

            internal bool TryReadTradeTarget(string operation, string source, IReadOnlyDictionary<string, object> scope,
                CompanionTaskCondition condition, IEnumerable<NPC> vendors, out TradeTarget target)
            {
                target = null;
                if (!IsTrade(operation)) return true;
                bool sale = operation == "sell_item";
                var roles = AuthoredEffectParts(source)
                    .Where(part => !part.ReadOnly && !part.Prohibited && !part.BudgetOnly && (condition != null) == (part.Gate != null) &&
                        (condition == null || ConditionMatchesGate(part.Gate, condition)) &&
                        (sale ? DescribesSale(part.Directive) && DescribesSale(part.Original) :
                            DescribesPurchase(part.Directive) && DescribesPurchase(part.Original)))
                    .Select(part => part.Original).Take(2).ToArray();
                if (roles.Length == 0) return true;
                if (roles.Length != 1) return false;

                // Read the recipient from the entire original action role.
                // Quoting just the item/quantity cannot discard whom the player named.
                string role = roles[0].TrimEnd('。', '！', '!', '.', '；', ';').Trim();
                var match = (sale ? SaleRecipient : PurchaseSeller).Match(role);
                if (!match.Success) return TryNamedTradeTarget(role, scope, vendors, out target);
                string name = match.Groups["npc"].Value.Trim().Trim('“', '”', '「', '」', '《', '》', '"');
                if (name.Length > 0 && !OpenTradeChoice.IsMatch(name))
                {
                    string qualifiedName = TradeNameQualifier.Replace(name, "").Trim();
                    name = qualifiedName.Length == 0 ? name : qualifiedName;
                    target = new TradeTarget(name, TradeNpcTypes().Select(type => (int?)type)
                        .FirstOrDefault(type => TradeNpcTypeNames(type.Value).Any(alias =>
                            String.Equals(alias, name, StringComparison.OrdinalIgnoreCase))));
                }
                return true;
            }
        }

        private sealed class TradeTarget
        {
            internal TradeTarget(string name, int? type) { Name = name; Type = type; }
            internal string Name { get; }
            internal int? Type { get; }
        }

        private static readonly Lazy<LanguageManager[]> TradeNpcLanguages = new Lazy<LanguageManager[]>(() =>
            new[] { ReadTradeNpcLanguage("zh-Hans"), ReadTradeNpcLanguage("en-US") });

        private static LanguageManager ReadTradeNpcLanguage(string culture)
        {
            using (var stream = typeof(Main).Assembly.GetManifestResourceStream("Terraria.Localization.Content." + culture + ".NPCs.json"))
            {
                if (stream == null) return null;
                using (var reader = new StreamReader(stream))
                {
                    // Use the original localization asset without changing the
                    // player's current language or turning a lab alias into a name.
                    var language = (LanguageManager)Activator.CreateInstance(typeof(LanguageManager), nonPublic: true);
                    language.LoadLanguageFromFileTextJson(reader.ReadToEnd(), canCreateCategories: true);
                    return language;
                }
            }
        }

        private static IEnumerable<int> TradeNpcTypes() => NPCInteractions.All.OfType<NPCInteractions.Actions.OpenShop>()
            .Select(shop => ServiceShopNpc(shop)).Distinct();

        private static IEnumerable<string> TradeNpcTypeNames(int type)
        {
            var localized = Lang.GetNPCName(type);
            yield return localized.Value;
            yield return NPCID.Search.GetName(type);
            foreach (var language in TradeNpcLanguages.Value)
                if (language != null && language.Exists(localized.Key)) yield return language.GetTextValue(localized.Key);
        }

        private static bool TryNamedTradeTarget(string role, IReadOnlyDictionary<string, object> scope,
            IEnumerable<NPC> vendors, out TradeTarget target)
        {
            target = null;
            if (scope.TryGetValue("item_type", out var value) && value is int itemType && itemType > 0 && itemType < ItemID.Count)
            {
                // A vendor name inside the authorized item's actual name is
                // part of the goods. Search the remaining authored action.
                var item = Lang.GetItemName(itemType);
                foreach (string itemName in NativeItemAliases.Names(item.Key).Append(item.Value)
                    .Where(name => !String.IsNullOrWhiteSpace(name)).OrderByDescending(name => name.Length))
                {
                    int namedItem = role.IndexOf(itemName, StringComparison.OrdinalIgnoreCase);
                    if (namedItem < 0) continue;
                    role = role.Remove(namedItem, itemName.Length).Insert(namedItem, " ");
                    break;
                }
            }
            var aliases = TradeNpcTypes().SelectMany(type => TradeNpcTypeNames(type).Select(name => new TradeTarget(name, type)))
                .Concat((vendors ?? Enumerable.Empty<NPC>()).SelectMany(npc =>
                    new[] { new TradeTarget(npc.GivenName, null), new TradeTarget(npc.FullName, null) }));
            var mentions = new List<(TradeTarget Target, int Start, int End)>();
            foreach (var alias in aliases)
            {
                if (String.IsNullOrWhiteSpace(alias.Name)) continue;
                for (int start = role.IndexOf(alias.Name, StringComparison.OrdinalIgnoreCase); start >= 0;
                    start = role.IndexOf(alias.Name, start + 1, StringComparison.OrdinalIgnoreCase))
                {
                    int end = start + alias.Name.Length;
                    if ((start == 0 || !LatinWord(role[start - 1]) || !LatinWord(alias.Name[0])) &&
                        (end == role.Length || !LatinWord(role[end]) || !LatinWord(alias.Name[alias.Name.Length - 1])))
                        mentions.Add((alias, start, end));
                }
            }
            var identified = mentions.Where(match => !mentions.Any(other => other.Start <= match.Start && other.End >= match.End &&
                (other.Start < match.Start || other.End > match.End || other.Target.Type.HasValue && !match.Target.Type.HasValue)))
                .GroupBy(match => match.Target.Type.HasValue ? (object)match.Target.Type.Value : match.Target.Name.ToUpperInvariant())
                .Select(group => group.First().Target).Take(2).ToArray();
            if (identified.Length > 1) return false;
            target = identified.FirstOrDefault();
            return true;

            bool LatinWord(char c) => c < 128 && (Char.IsLetterOrDigit(c) || c == '_');
        }

        private static bool MatchesTradeTarget(NPC npc, TradeTarget target) => target == null ||
            (target.Type.HasValue ? npc.type == target.Type.Value :
                String.Equals(npc.GivenName, target.Name, StringComparison.OrdinalIgnoreCase) ||
                String.Equals(npc.FullName, target.Name, StringComparison.OrdinalIgnoreCase));

        private bool TryCurrentTradeVendor(TradeTarget target, string reference, out NPC vendor)
        {
            vendor = null;
            if (reference != null)
            {
                vendor = ReadTaskNpc(reference);
                return Matches(vendor);
            }
            var matches = TaskNpcTable?.Where(Matches).Take(2).ToArray();
            if (matches?.Length != 1) return false;
            vendor = matches[0];
            return true;

            bool Matches(NPC npc) => ServiceNpcUsable(npc) && TaskNpcObserved(npc) && IsServiceVendor(npc) && MatchesTradeTarget(npc, target);
        }

        private bool AuthorizeTradeTargets(IReadOnlyList<CompanionTaskStep> steps, PlayerEffect[][] accounting, ChatAuthority.Cost cost)
        {
            if (accounting == null) return true;
            for (int index = 0; index < steps.Count; index++)
            {
                var row = accounting[index];
                var step = steps[index];
                if (row == null || !IsTrade(step.Operation)) continue;
                for (int iteration = 0; iteration < row.Length; iteration++)
                {
                    var target = row[iteration]?.TradeTarget;
                    if (target == null) continue;
                    string reference = StepText(step.Each.Count == 0 ? step.Arguments :
                        MergeTaskArguments(step.Arguments, step.Each[iteration]), "npc");
                    // An earlier native result can supply a reference later. The
                    // same authored target is checked when this actual step runs.
                    if (IsStepReference(reference) || TryCurrentTradeVendor(target, reference, out _)) continue;
                    cost.Denial = "当前引用与原话指定的交易对象不一致，或还不能唯一核实该对象。请先查看原话所指的商人。";
                    return false;
                }
            }
            return true;
        }

        private bool ReadTaskTradeTarget(TaskExecution execution, out TradeTarget target)
        {
            target = null;
            if (!IsTrade(execution.Operation)) return true;
            if (!TryTaskPlayerEffect(execution, out var goal, out var effect)) return false;
            target = effect?.TradeTarget;
            // Replanning must never fall back to an unfiltered vendor when the
            // original commission names one and the per-effect binding is missing.
            return effect != null || goal?.PlayerPermission?.Effects.Any(grant => grant.TradeTarget != null) != true;
        }

        private bool TryTaskPlayerEffect(TaskExecution execution, out ChatGoal goal, out PlayerEffect effect)
        {
            goal = null;
            effect = null;
            var job = execution.Job;
            if (job == null || job.GoalId == Guid.Empty) return true;
            if (!chats.TryGetValue((job.Identity.OwnerId, job.Identity.ProfileId), out var chat) || chat.Goal?.Id != job.GoalId)
                return job.AccountingEffects == null && !job.ChatProcess.HasValue;
            goal = chat.Goal;
            var permission = goal.PlayerPermission;
            var row = execution.StepIndex < (job.AccountingEffects?.Length ?? 0) ? job.AccountingEffects[execution.StepIndex] : null;
            int rowIndex = row?.Length == 1 ? 0 : execution.Iteration;
            if (rowIndex < (row?.Length ?? 0) && row[rowIndex] is int ordinal && ordinal >= 0 && ordinal < (permission?.Effects.Count ?? 0))
                effect = permission.Effects[ordinal];
            return effect == null || effect.Effect == execution.Operation;
        }
    }
}
