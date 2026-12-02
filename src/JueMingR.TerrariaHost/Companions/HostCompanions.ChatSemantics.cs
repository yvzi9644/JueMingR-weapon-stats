using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Llm;
using JueMingR.TerrariaHost.ItemBrowser;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private static class PlayerSiteContract
        {
            internal static readonly TaskField[] Fields =
            {
                new TaskField("subject", min: 1, max: 96),
                new TaskField("biome", min: 1, max: 24),
                new TaskField("liquid", "string", false, 1, 12, "water", "shimmer", "honey", "lava"),
                new TaskField("purpose", "string", false, 1, 12, "stand", "fish", "observe"),
                new TaskField("relative_to", "string", false, 1, 12, "companion", "here", "selected", "reference"),
                new TaskField("reference", min: 1, max: 100),
                new TaskField("radius", "integer", min: 0, max: 8400),
                new TaskField("finish", "string", false, 1, 16, "stay", "return", "return_and_stay", "arrive", "fish", "survey"),
                new TaskField("quantity", "integer", min: 0, max: 100),
                new TaskField("finish_when", min: 1, max: 9, options: new[] { "bait", "inventory", "either" }),
                new TaskField("item_type", "integer", min: 1, max: Terraria.ID.ItemID.Count - 1)
            };
            internal static TaskField Destination(string effect) => new TaskField("destination", "string", false, 1, 24,
                effect == "stand_by" ? new[] { "here", "site" } :
                effect == "investigate_site" ? new[] { "site" } : TravelLocationContract.Destinations);
        }

        private static string SiteScopeSchema(string properties, bool onlyDefined, params string[] effects) =>
            "{\"if\":{\"properties\":{\"effect\":{\"enum\":[" + String.Join(",", effects.Select(SchemaLiteral)) + "]}},\"required\":[\"effect\"]}," +
            "\"then\":{\"properties\":{\"scope\":{\"type\":\"object\"," + (onlyDefined ? "\"additionalProperties\":false," : "") +
            "\"properties\":{" + properties + "}}}}}";

        private static LlmToolDefinition PlayerSemanticsTool => ChatTool("interpret_player_request",
            "只判读最新真实玩家消息及它所指的当前目标，不执行、登记或提出方案。说明、引述、否定假想行为、纯查询和不确定请求用 read。" +
            "让队友停火或停止主动出手用 cease_fire，可放在前往、等候及其他效果之前，不改变保存的战斗偏好。" +
            "明确要求结束当前实际任务或活动才用 stop_task 或 stop_activity。暂停或继续当前任务用 set_task_paused，在 scope 明确 paused 的真假。" +
            "确实委托新效果用 commission；修改现目标用 revise，effects 只列玩家明确调整的效果，未调整的效果自动保留。只改后续做法并保留相同效果时，提交 effects=[]。" +
            "commission 和 revise 必须提供 evidence，逐字复制本条玩家消息中一段连续原文或整条原文。不要转述、拼接、补引号或使用前文。read 可省略 evidence。" +
            "委托用 effects 写需要实际完成的效果：站在当前点 stand_by，跟随 follow_owner，移动 move_to，钓鱼 fish_at，勘察 investigate_site。走回玩家用 move_to 和 destination=owner。明确用虫洞才用 recall_to_owner。" +
            "各效果的 scope 写玩家指定的对象、数量、地点、来源或收尾等条件，例如 biome、liquid、item_type、quantity、amount、target、finish；不要填你打算采用的步骤、工具结果、配方或站位。" +
            "按玩家要求的实际先后填写 effects。多地点或多物品时，每项的 evidence 逐字引用对应原话。同句还有进度、交通或其他要求时，修改收尾的效果单独引用原话中的改令分句。返回或留守是另一个效果，或在地点效果的 finish 中明确给出。只有玩家确实说有条件才填写 condition，写对应的原版布尔观察。" +
            "地点类效果的 destination 是游戏选择器。自然地名或描述用 subject 逐字引用原话；群系和液体用相应字段。选择器尚不明确时可省略 destination，后续用 find_game 查证。不要填写占位词或把自然地名当 destination。" +
            "数量写该对象和范围下的委托总量。分别委托的对象或范围各列一项。" +
            "若指示交通，travel 表示明确指定的 required_pylon、建议的 preferred_pylon、禁止的 forbidden_pylon、只走陆路 walk，或明确恢复自动 auto。" +
            "原话指定了哪座晶塔时，用 source_pylon_name 或 destination_pylon_name 照录其实际名称。" +
            "玩家明确撤销已经指定的晶塔时，分别填写 clear_source_pylon 或 clear_destination_pylon；只改方法时保留原塔。" +
            "玩家明确说禁止虫洞时用 wormhole=forbid，明确撤销原有禁用才用 wormhole=allow。一般执行一次虫洞用 recall_to_owner 效果。" +
            "对已受理目标，含追问的同目标明确交通建议也可判 revise。地点名加引号仍可作为真实委托的一部分。一次只根据玩家原话判读，下一轮才可提交执行。",
            "\"act\":{\"type\":\"string\",\"enum\":[\"read\",\"commission\",\"revise\"]}," +
            "\"evidence\":{\"type\":\"string\",\"minLength\":1,\"maxLength\":" + MaxChatText +
            ",\"description\":\"本条玩家消息中的连续逐字引文或整条原文；commission、revise 必填，read 可省。\"},\"travel\":" + GoalTravelModes + "," +
            "\"source_pylon_name\":{\"type\":\"string\"},\"destination_pylon_name\":{\"type\":\"string\"}," +
            "\"clear_source_pylon\":{\"type\":\"boolean\"},\"clear_destination_pylon\":{\"type\":\"boolean\"}," +
            "\"wormhole\":{\"type\":\"string\",\"enum\":[\"forbid\",\"allow\"]}," +
            "\"effects\":{\"type\":\"array\",\"maxItems\":12,\"items\":{\"type\":\"object\",\"properties\":{" +
            "\"effect\":{\"type\":\"string\",\"minLength\":1,\"maxLength\":64}," +
            "\"scope\":{\"type\":\"object\",\"maxProperties\":16,\"additionalProperties\":{\"anyOf\":[{\"type\":\"boolean\"},{\"type\":\"integer\"},{\"type\":\"string\",\"maxLength\":160}]}}," +
            "\"evidence\":{\"type\":\"string\",\"minLength\":1,\"maxLength\":" + MaxChatText + "}," +
            "\"condition\":{\"type\":\"object\",\"properties\":{\"observation\":{\"type\":\"string\"},\"arguments\":{\"type\":\"object\"}," +
                "\"expected\":{\"type\":\"boolean\"},\"wait\":{\"type\":\"boolean\"}},\"required\":[\"observation\"],\"additionalProperties\":false}}," +
            "\"required\":[\"effect\"],\"additionalProperties\":false,\"allOf\":[" +
            SiteScopeSchema(String.Join(",", PlayerSiteContract.Fields.Select(field => field.Schema).Append(PlayerSiteContract.Destination("move_to").Schema)),
                true, "move_to", "fish_at", "stand_by", "investigate_site") + "," +
            SiteScopeSchema(PlayerSiteContract.Destination("stand_by").Schema, false, "stand_by") + "," +
            SiteScopeSchema(PlayerSiteContract.Destination("investigate_site").Schema, false, "investigate_site") + "]}}",
            ",\"required\":[\"act\"],\"oneOf\":[" +
            "{\"properties\":{\"act\":{\"enum\":[\"read\"]},\"effects\":{\"maxItems\":0}},\"not\":{\"anyOf\":[{\"required\":[\"travel\"]},{\"required\":[\"wormhole\"]},{\"required\":[\"source_pylon_name\"]},{\"required\":[\"destination_pylon_name\"]},{\"required\":[\"clear_source_pylon\"]},{\"required\":[\"clear_destination_pylon\"]}]}}," +
            "{\"properties\":{\"act\":{\"enum\":[\"commission\"]},\"effects\":{\"minItems\":1}},\"required\":[\"evidence\",\"effects\"]}," +
            "{\"properties\":{\"act\":{\"enum\":[\"revise\"]}},\"required\":[\"evidence\"],\"anyOf\":[{\"required\":[\"effects\"]},{\"required\":[\"travel\"]},{\"required\":[\"wormhole\"]},{\"required\":[\"clear_source_pylon\"]},{\"required\":[\"clear_destination_pylon\"]}]}]");

        private sealed class PlayerEffect
        {
            internal PlayerEffect(string effect, IReadOnlyDictionary<string, object> scope, string source,
                ChatAuthority sourceAuthority, CompanionTaskCondition condition, TradeTarget tradeTarget)
            { Effect = effect; Scope = scope; Source = source; SourceAuthority = sourceAuthority; Condition = condition; TradeTarget = tradeTarget; }
            internal string Effect { get; }
            internal IReadOnlyDictionary<string, object> Scope { get; }
            internal string Source { get; }
            internal ChatAuthority SourceAuthority { get; }
            internal CompanionTaskCondition Condition { get; }
            internal TradeTarget TradeTarget { get; }
        }

        private sealed class PlayerSemantics
        {
            internal string Act { get; }
            internal IReadOnlyList<PlayerEffect> Effects { get; }
            internal CompanionTravelMethod? Travel { get; }
            internal string SourcePylonName { get; }
            internal string DestinationPylonName { get; }
            internal string WormholePermission { get; }
            internal bool ClearSourcePylon { get; }
            internal bool ClearDestinationPylon { get; }
            internal bool FishingEffect => Effects.Any(grant => grant.Effect == "fish_at");
            internal int? FishingQuantity
            {
                get
                {
                    var fishing = Effects.Where(grant => grant.Effect == "fish_at").ToArray();
                    if (fishing.Length == 0 || fishing.Any(grant => !grant.Scope.TryGetValue("quantity", out var count) ||
                        !(count is int units) || units < (fishing.Length == 1 ? 0 : 1) || units > 100)) return null;
                    return fishing.Sum(grant => (int)grant.Scope["quantity"]);
                }
            }

            internal string Evidence { get; }

            internal PlayerSemantics(string act, string evidence, IReadOnlyList<PlayerEffect> effects,
                CompanionTravelMethod? travel, string source, string destination, string wormhole, bool clearSource, bool clearDestination)
            {
                Act = act;
                Evidence = evidence;
                Effects = effects;
                Travel = travel;
                SourcePylonName = source;
                DestinationPylonName = destination;
                WormholePermission = wormhole;
                ClearSourcePylon = clearSource;
                ClearDestinationPylon = clearDestination;
            }

            internal bool Allows(string effect, IReadOnlyDictionary<string, object> facts)
            {
                return Act != "read" && Effects.Any(grant => grant.Effect == effect && grant.Condition == null &&
                    ScopeMatches(grant.Scope, facts));
            }

            internal object UniqueScopeValue(string effect, string field)
            {
                var values = Effects.Where(grant => grant.Effect == effect && grant.Scope.ContainsKey(field))
                    .Select(grant => grant.Scope[field]).Distinct().Take(2).ToArray();
                return values.Length == 1 ? values[0] : null;
            }

            // Written actions without an independently verified parameter
            // must carry that parameter in their sealed effect.
            internal bool Binds(string effect, IReadOnlyDictionary<string, object> actual, int repeats, params string[] fields) =>
                BoundEffect(effect, actual, repeats, fields) != null;

            internal PlayerEffect BoundEffect(string effect, IReadOnlyDictionary<string, object> actual, int repeats, params string[] fields)
            {
                if (Act == "read") return null;
                return Effects.FirstOrDefault(grant => grant.Effect == effect && fields.All(grant.Scope.ContainsKey) &&
                    fields.All(field => actual.TryGetValue(field, out var value) &&
                        (field == "amount" && value is int quantity ? Equals((long)quantity * repeats,
                            grant.Scope[field] is int allowed ? (long)allowed : -1L) : Equals(value, grant.Scope[field]))));
            }

            internal static bool ScopeMatches(IReadOnlyDictionary<string, object> scope, IReadOnlyDictionary<string, object> facts) =>
                scope.All(pair => facts.TryGetValue(pair.Key, out var value) && Equals(value, pair.Value));
        }

        private static IReadOnlyList<LlmToolDefinition> SelectPlayerChatTools(ChatRun run, IReadOnlyList<LlmToolDefinition> all)
        {
            // Freeze the offered tool set before sending each provider request.
            // A call in the same assistant group as the semantic read cannot
            // start executing simply because that read just returned.
            var semantics = run == null ? null : Volatile.Read(ref run.Semantics);
            if (semantics != null && semantics.Act != "read") return all.Where(tool => tool.Name != "interpret_player_request").ToArray();
            var sources = all.Where(tool => tool.Name == "find_game" || semantics == null && tool.Name == "interpret_player_request").ToList();
            if (all.Any(tool => tool.Name == "interpret_goal")) sources.Add(ReadOnlyGoalTool);
            return sources;
        }

        private static readonly LlmToolDefinition ReadOnlyGoalTool = ChatTool("interpret_goal",
            "只读追问当前进度用 {\"intent\":\"status\"}。找地点(locate)时填写 subject 和需要查找的地点条件。",
            "\"intent\":{\"type\":\"string\",\"enum\":[\"chat\",\"status\",\"locate\"]},\"subject\":{\"type\":\"string\"}," +
            "\"biome\":{\"type\":\"string\"},\"liquid\":{\"type\":\"string\"},\"relative_to\":{\"type\":\"string\"}," +
            "\"reference\":{\"type\":\"string\"},\"purpose\":{\"type\":\"string\"},\"radius\":{\"type\":\"integer\"}," +
            "\"material\":{\"type\":\"string\"}", ",\"required\":[\"intent\"],\"oneOf\":[" +
                ReadOnlyGoalIntentShape + ",{\"properties\":{\"intent\":{\"enum\":[\"locate\"]}},\"required\":[\"subject\"]}]");

        private void ReadPlayerSemantics(ChatCommand command)
        {
            var args = command.Call.Arguments;
            var run = command.Run;
            if (run.ResumeGoal != null || run.Semantics != null)
            { RejectChatTool(command, "本条玩家判读已结束。"); return; }
            if (!ChatFields(args, "act", "evidence", "effects", "travel", "source_pylon_name", "destination_pylon_name", "wormhole",
                    "clear_source_pylon", "clear_destination_pylon") ||
                !ChatString(args, "act", 10, out var act) || act != "read" && act != "commission" && act != "revise")
            { RejectMeaning(command, "semantic_act", "请用 act=read、commission 或 revise 判读本条玩家消息。"); return; }
            bool validEvidence = ChatString(args, "evidence", MaxChatText, out var evidence);
            if (act != "read" && (!args.ContainsKey("evidence") || validEvidence && String.IsNullOrWhiteSpace(evidence)))
            { RejectMeaning(command, "semantic_evidence_missing", "委托和修订须填写 evidence。可逐字复制本条玩家消息的连续原文或整条原文。"); return; }
            if (!validEvidence || evidence != null && !run.Authority.ContainsRaw(evidence))
            { RejectMeaning(command, "semantic_evidence_source", "evidence 必须与本条玩家消息中的连续原文完全一致，请直接复制。"); return; }
            bool stagedMethod = false;
            if (act == "revise")
            {
                var goal = CurrentChatGoal(run);
                if (goal == null || goal.Cancelled || goal.Id != run.GoalAtSend || goal.Version != run.GoalVersionAtSend ||
                    run.Conversation.ControlEpoch != run.StartingControlEpoch)
                { RejectMeaning(command, "semantic_revision_state", "本条消息没有仍可对应的当前目标版本。请先查询当前目标状态。"); return; }
                stagedMethod = goal.Stages != null && args.ContainsKey("effects");
            }

            if (!ChatString(args, "travel", 24, out var method) || !TryGoalTravelMethod(method, out var travel) ||
                !ChatString(args, "source_pylon_name", 64, out var source) ||
                !ChatString(args, "destination_pylon_name", 64, out var destination) ||
                !ChatBool(args, "clear_source_pylon", out bool? clearSource) ||
                !ChatBool(args, "clear_destination_pylon", out bool? clearDestination) ||
                act != "revise" && (clearSource.HasValue || clearDestination.HasValue) ||
                clearSource == true && source != null || clearDestination == true && destination != null ||
                !ChatString(args, "wormhole", 6, out var wormhole) || wormhole != null && wormhole != "forbid" && wormhole != "allow" ||
                (source != null || destination != null) && travel != CompanionTravelMethod.RequirePylon &&
                    travel != CompanionTravelMethod.PreferPylon ||
                source != null && !run.Authority.ContainsRaw(source) || destination != null && !run.Authority.ContainsRaw(destination))
            { RejectMeaning(command, "semantic_travel", "交通请使用登记的枚举。指定晶塔时使用本条原话中的名称。"); return; }
            var effects = new List<PlayerEffect>();
            if (args.TryGetValue("effects", out var raw))
            {
                if (!(raw is IReadOnlyList<object> rows) || rows.Count > 12)
                { RejectMeaning(command, "semantic_effect", "effects 必须是至多 12 项的已登记效果数组。"); return; }
                foreach (var row in rows)
                {
                    if (!(row is IReadOnlyDictionary<string, object> record) || !ChatFields(record, "effect", "scope", "evidence", "condition") ||
                        !ChatString(record, "effect", 64, out var effect) || effect == null ||
                        !ChatString(record, "evidence", MaxChatText, out var effectSource) ||
                        !ChatCapabilities().TryGetValue(effect, out var operation) || operation.Kind == ChatCapabilityKind.Observation ||
                        effect == "submit_task" || effect == "execute_operation" || effect == "submit_strategy")
                    { RejectMeaning(command, "semantic_effect", "请填写实际受委托的游戏效果 ID。只读能力或通用提交工具不是效果。"); return; }
                    if (effectSource != null && (String.IsNullOrWhiteSpace(effectSource) || !run.Authority.ContainsRaw(effectSource)))
                    { RejectMeaning(command, "semantic_evidence_source", "每项效果的引文须逐字取自本条玩家消息。"); return; }
                    if (!ReadPlayerEffectCondition(record, out var condition) || condition != null && effectSource == null)
                    { RejectMeaning(command, "semantic_condition", "有条件的效果须附对应玩家原文，并填写真实的布尔观察。"); return; }
                    var scope = NoOperationArguments;
                    if (record.TryGetValue("scope", out var declared))
                    {
                        if (!(declared is IReadOnlyDictionary<string, object> map) || map.Count > 16 ||
                            map.Any(pair => !(pair.Value is bool || pair.Value is int ||
                                pair.Value is string value && value.Length <= 160)))
                        { RejectMeaning(command, "semantic_scope_type", "scope 必须是由有限长度文本、整数或布尔值组成的对象。"); return; }
                        if (!ReadPlayerSiteScope(command, effect, map)) return;
                        scope = map;
                        if (map.TryGetValue("item_type", out var item) && item is int type &&
                            type > 0 && type < Terraria.ID.ItemID.Count)
                            NativeItemAliases.IsPending(Terraria.Lang.GetItemNameValue(type));
                    }
                    string effectId = effect == "use_item_once" ? "use_item" : effect == "manual_recall" ? "recall_to_owner" :
                        ProposedEffect(effect, scope);
                    bool? pauseDirection = null;
                    if (effectId == "set_task_paused")
                    {
                        if (!scope.TryGetValue("paused", out var direction) || !(direction is bool paused))
                        { RejectMeaning(command, "semantic_scope_type", "暂停或继续须在 scope 填写 paused。", "paused"); return; }
                        pauseDirection = paused;
                    }
                    if (act != "read" && !run.Authority.GroundsSealedEffect(effectId, effectSource ?? evidence, condition,
                        pauseDirection: pauseDirection))
                    {
                        RejectMeaning(command, "semantic_effect_source", "这项效果须来自本条真实委托。询问、引述和改写不受理游戏动作。");
                        return;
                    }
                    if (stagedMethod && (effectId == "follow_owner" || effectId == "stand_by") &&
                        !run.Authority.GroundsPlayerEffectSource(effectSource ?? evidence))
                    {
                        RejectMeaning(command, "semantic_effect_source",
                            "请在该项后续效果中提供 evidence，逐字引用这条消息中直接修改该后续要求的一个原话分句。");
                        return;
                    }
                    var localAuthority = effectSource == null ? null : new ChatAuthority(effectSource);
                    if (effectId == "fish_at" && localAuthority != null)
                    {
                        int count = localAuthority.RequestedFishingQuantity();
                        int? radius = localAuthority.LocalSearchRadius;
                        if (count > 0 && scope.TryGetValue("quantity", out var declaredCount) && !Equals(count, declaredCount) ||
                            radius.HasValue && scope.TryGetValue("radius", out var declaredRadius) && !Equals(radius.Value, declaredRadius))
                        { RejectMeaning(command, "semantic_scope_selector", "这项钓鱼效果的数量或范围与对应原文不符。"); return; }
                        var known = scope.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
                        if (count > 0) known["quantity"] = count;
                        if (radius.HasValue) known["radius"] = radius.Value;
                        scope = known;
                    }
                    if (!run.Authority.TryReadTradeTarget(effectId, effectSource ?? evidence, scope, condition,
                        TaskNpcTable?.Where(npc => ServiceNpcUsable(npc) && TaskNpcObserved(npc) && IsServiceVendor(npc)), out var tradeTarget))
                    {
                        RejectMeaning(command, "trade_target_source", "请逐字引用这一笔实际买卖的原话；分别指定的交易对象不能共用一段含多笔买卖的引文。");
                        return;
                    }
                    effects.Add(new PlayerEffect(effectId, scope, effectSource, localAuthority, condition, tradeTarget));
                }
            }
            if (act == "read" && (effects.Count != 0 || method != null || wormhole != null) ||
                act == "commission" && effects.Count == 0 || act == "revise" && effects.Count == 0 && !stagedMethod && method == null && wormhole == null &&
                    clearSource != true && clearDestination != true)
            { RejectMeaning(command, "semantic_effect", "read 不附带委托。commission 要写实际效果；revise 写明确变化，只改做法时可提交 effects=[]。"); return; }
            if (act == "revise" && effects.Count == 0 &&
                !run.Authority.GroundsSealedEffect("move_to", evidence, condition: null,
                    restriction: wormhole == "forbid" && run.Authority.ForbidsWormhole ||
                        (travel == CompanionTravelMethod.ForbidPylon || clearSource == true || clearDestination == true) &&
                        (run.Authority.ContainsRaw("晶塔") || evidence.IndexOf("pylon", StringComparison.OrdinalIgnoreCase) >= 0)))
            { RejectMeaning(command, "semantic_effect_source", "交通改令须来自本条玩家自己的实际指令。"); return; }
            if (act == "commission" && run.Authority.ExplicitCeaseFire && effects.All(effect => effect.Effect != "cease_fire"))
            {
                RejectMeaning(command, "semantic_cease_fire",
                    "本条还有明确的停火效果。用 cease_fire 让队友停止主动出手，并按玩家要求与其他效果一起排序。结束已有任务或活动才用 stop_task 或 stop_activity。");
                return;
            }

            // The source is this already-bound game-thread message. Tool
            // outputs cannot add authority or alter a sealed interpretation.
            Volatile.Write(ref run.Semantics, new PlayerSemantics(act, evidence, effects.AsReadOnly(),
                method == null ? (CompanionTravelMethod?)null : travel, source, destination, wormhole, clearSource == true, clearDestination == true));
            string meaning = act == "read" ? "当前玩家消息只读，请查询或回复。" :
                "已独立判读玩家本句的效果范围。接下来可以提出执行方案，由游戏核对目标、条件和资源。";
            // Seal owns this model-only handoff. Status may have read the
            // same goal earlier in the group, before authorization existed.
            string nextStep = SealedGoalRevisionHint(run) ?? SiteStandbySubmissionHint(run, beforeLookup: true);
            CompleteChatQuery(command, nextStep == null ? meaning : meaning + "\n" + nextStep,
                show: false, privateFact: meaning);
        }

        private bool ReadPlayerEffectCondition(IReadOnlyDictionary<string, object> fields, out CompanionTaskCondition condition)
        {
            condition = null;
            if (!fields.TryGetValue("condition", out var raw)) return true;
            if (!(raw is IReadOnlyDictionary<string, object> predicate) ||
                !ChatFields(predicate, "observation", "arguments", "expected", "wait") ||
                !ChatString(predicate, "observation", 64, out var observation) || observation == null ||
                !taskOperations.TryGetValue(observation, out var native) || !native.Observation ||
                !ReadTaskArguments(predicate, out var arguments) || !ChatBool(predicate, "expected", out var expected) ||
                !ChatBool(predicate, "wait", out var wait) || !TaskArgumentsValid(native, arguments, true, out _)) return false;
            condition = new CompanionTaskCondition(observation, arguments, expected ?? true, wait ?? false, 0);
            return true;
        }

        private static bool ReadPlayerSiteScope(ChatCommand command, string effect, IReadOnlyDictionary<string, object> scope)
        {
            if (effect != "stand_by" && effect != "move_to" && effect != "fish_at" && effect != "investigate_site") return true;
            foreach (var pair in scope)
            {
                if (pair.Key == "destination")
                {
                    if (PlayerSiteContract.Destination(effect).Accepts(pair.Value)) continue;
                    RejectMeaning(command, "semantic_scope_selector", "destination 须用该效果的原版地点选择器。" +
                        "自然描述填 subject 并照录本条原话。尚不明确的选择器可以省略，之后用 find_game 核实地点。", "destination");
                    return false;
                }
                var field = PlayerSiteContract.Fields.FirstOrDefault(candidate => candidate.Name == pair.Key);
                if (field == null)
                { RejectMeaning(command, "semantic_scope_selector", "请使用地点范围中已定义的字段。路线和站位留待现场核实。"); return false; }
                if (!field.Accepts(pair.Value))
                { RejectMeaning(command, "semantic_scope_type", "地点范围字段 " + field.Name + " 的类型或取值不符合工具定义。", field.Name); return false; }
                if (field.Name == "subject" && !command.Run.Authority.ContainsRaw((string)pair.Value))
                { RejectMeaning(command, "semantic_scope_selector", "subject 要逐字保留本条消息中的自然地名或地点描述。", "subject"); return false; }
            }
            return true;
        }

        private static void RejectMeaning(ChatCommand command, string code, string reason, string field = null)
        {
            // Only fixed, host-owned reason categories can grant a correction.
            // Changing the call ID or the wrong value cannot buy another turn.
            string key = field == null ? code : code + ":" + field;
            bool repeated = !command.Run.QueryEvidence.Add(key);
            command.Reply.TrySetResult(new LlmToolResult(command.Call.Id, "rejected：" + reason + "\n原因类别：" + code, true,
                recoveryFact: reason, repeated: repeated, evidenceChanged: false, factIdentity: null, correctionIdentity: key));
        }

        private bool PlayerAllowsPlan(ChatRun run, IReadOnlyList<CompanionTaskStep> steps) =>
            PlayerAllowsPlan(run, steps, out _, out _, out _);

        private bool PlayerAllowsPlan(ChatRun run, IReadOnlyList<CompanionTaskStep> steps, out ChatGoal standaloneStay,
            out string denial, out string code, PlayerEffect[][] accounting = null)
        {
            standaloneStay = null;
            denial = null;
            code = null;
            var permission = run.Semantics;
            if (permission == null || permission.Act == "read") return false;
            var work = new List<CompanionTaskStep>();
            var positions = accounting == null ? null : new List<(int Step, int Iteration)>();
            for (int index = 0; index < steps.Count; index++)
            {
                var step = steps[index];
                if (IsGoalObservation(step)) continue;
                if (IsAuxiliaryApproach(steps, index, permission)) continue;
                if (step.Each.Count == 0)
                {
                    work.Add(step);
                    positions?.Add((index, 0));
                }
                else for (int iteration = 0; iteration < step.Each.Count; iteration++)
                {
                    work.Add(new CompanionTaskStep(step.Operation, MergeTaskArguments(step.Arguments, step.Each[iteration]), 1, step.Condition));
                    positions?.Add((index, iteration));
                }
            }

            // A seal is consumed in the player's order. Adjacent bounded catches
            // may share a grant only at the same place and under the same gate.
            int cursor = 0;
            bool siteStay = false;
            for (int index = 0; index < permission.Effects.Count; index++)
            {
                if (cursor >= work.Count) return false;
                if (TryReadSiteStaySegment(work, cursor, out int end))
                {
                    if (!TryBindSiteStaySegment(run, work[cursor], index, out var goal, out int used, out denial, out code))
                        return false;
                    if (cursor == 0 && end == work.Count && work[cursor].Condition == null) standaloneStay = goal;
                    siteStay = true;
                    cursor = end;
                    index += used - 1;
                    continue;
                }
                var grant = permission.Effects[index];
                var first = work[cursor++];
                if (MatchesEffectGrant(run, grant, first))
                {
                    Record(cursor - 1, grant);
                    continue;
                }
                if (grant.Effect != "fish_at" || !(grant.Scope.TryGetValue("quantity", out var cap) && cap is int limit) ||
                    !MatchesEffectGrant(run, grant, first, quantityMaySplit: true)) return false;
                int count = (int)first.Arguments["quantity"];
                Record(cursor - 1, grant);
                while (count < limit)
                {
                    if (cursor >= work.Count) return false;
                    var next = work[cursor++];
                    if (!MatchesEffectGrant(run, grant, next, quantityMaySplit: true) ||
                        !SameFishingScope(first, next)) return false;
                    count += (int)next.Arguments["quantity"];
                    Record(cursor - 1, grant);
                }
                if (count != limit) return false;
            }
            if (cursor != work.Count) return false;
            if (permission.Act != "commission" || !run.RequiresSiteStandby || siteStay) return true;
            denial = SiteStandbyRegistrationRequired;
            code = "site_standby";
            return false;

            void Record(int at, PlayerEffect effect)
            {
                if (positions == null) return;
                var position = positions[at];
                if (accounting[position.Step] == null)
                    accounting[position.Step] = new PlayerEffect[Math.Max(1, steps[position.Step].Each.Count)];
                accounting[position.Step][position.Iteration] = effect;
            }
        }

        private PlayerEffect[][] BindPlanAccounting(ChatRun run, IReadOnlyList<CompanionTaskStep> steps)
        {
            var accounting = new PlayerEffect[steps.Count][];
            return PlayerAllowsPlan(run, steps, out _, out _, out _, accounting) ? accounting : null;
        }

        private static PlayerEffect[][] ProjectPlanAccounting(ChatGoal goal, IReadOnlyList<int?> slots)
        {
            if (goal?.AccountingEffects == null || slots == null) return null;
            return slots.Select(slot => slot.HasValue && slot.Value < goal.AccountingEffects.Length ?
                goal.AccountingEffects[slot.Value] : null).ToArray();
        }

        private static int?[][] NativeAccountingOrdinals(ChatGoal goal, PlayerEffect[][] accounting)
        {
            if (accounting == null || goal.PlayerPermission == null) return null;
            var ordinals = goal.PlayerPermission.Effects.Select((effect, index) => (effect, index))
                .ToDictionary(row => row.effect, row => row.index);
            return accounting.Select(group => group?.Select(effect => effect != null &&
                ordinals.TryGetValue(effect, out int ordinal) ? (int?)ordinal : null).ToArray()).ToArray();
        }

        private static bool SameFishingScope(CompanionTaskStep left, CompanionTaskStep right) =>
            left.Operation == right.Operation && left.Arguments.Count == right.Arguments.Count &&
            left.Arguments.Where(pair => pair.Key != "quantity").All(pair =>
                right.Arguments.TryGetValue(pair.Key, out var value) && Equals(value, pair.Value));

        private bool IsAuxiliaryApproach(IReadOnlyList<CompanionTaskStep> steps, int index, PlayerSemantics permission)
        {
            var move = steps[index];
            if (move.Operation != "move_to" || move.Repeat != 1 || move.Each.Count != 0 || move.Condition != null ||
                permission?.Allows("move_to", move.Arguments) == true) return false;
            int next = index + 1;
            while (next < steps.Count && IsGoalObservation(steps[next])) next++;
            return next < steps.Count && IsApproachForPhysicalWork(move, steps[next]);
        }

        private static bool IsApproachForPhysicalWork(CompanionTaskStep move, CompanionTaskStep work)
        {
            if (work.Each.Count != 0 || work.Repeat != 1 || work.Condition != null) return false;
            string reference = StepText(move.Arguments, "reference");
            string moveDestination = StepText(move.Arguments, "destination");
            if (reference == null)
                return moveDestination == "here" && (work.Operation == "fish_at" &&
                    StepText(work.Arguments, "destination") == "here" && StepText(work.Arguments, "reference") == null ||
                    RunsSiteFishing(work) && work.Operation == "investigate_site" && StepText(work.Arguments, "relative_to") == "here" &&
                        StepText(work.Arguments, "site") == null);
            bool siteMove = IsSiteDestination(moveDestination, reference);

            // Only the selector actually consumed by both native operations
            // can make the approach part of the same effect. A search center
            // or a reference ignored by a send-point destination cannot.
            if (work.Operation == "investigate_site") return siteMove && reference == StepText(work.Arguments, "site");
            if (work.Operation != "fish_at" || reference != StepText(work.Arguments, "reference")) return false;
            string fishingDestination = StepText(work.Arguments, "destination");
            return siteMove ? IsSiteDestination(fishingDestination, reference) : moveDestination == fishingDestination &&
                (moveDestination == "reference" || moveDestination == "marker" || moveDestination == "memory");
        }

        private static string ProposedEffect(string operation, IReadOnlyDictionary<string, object> arguments)
        {
            if (operation != "investigate_site") return operation;
            switch (StepText(arguments, "finish"))
            {
                case "fish": return "fish_at";
                case "stay": return "stand_by";
                case "arrive": return "move_to";
                default: return "investigate_site";
            }
        }

        private bool IsReadPlayerChatCall(LlmToolCall call) => call.Name == "find_game" ||
            call.Name == "interpret_goal" && (StepText(call.Arguments, "intent") == "chat" ||
                StepText(call.Arguments, "intent") == "status" || StepText(call.Arguments, "intent") == "locate") ||
            ChatCapabilities().TryGetValue(call.Name, out var entry) &&
                entry.Effect(call.Arguments) == ChatCapabilityKind.Observation;

        private static bool AllowsDirectPlayerEffect(ChatRun run, string operation, IReadOnlyDictionary<string, object> args)
        {
            var semantic = run.Semantics;
            if (semantic == null) return false;
            if (operation == "append_task" || operation == "replace_task_tail") return semantic.Act != "read";
            if (semantic.Effects.Count == 1 && semantic.Allows(operation == "manual_recall" ? "recall_to_owner" : operation, args)) return true;
            if (operation == "stop_activity" && semantic.Effects.Count == 2)
            {
                string targetMode = StepText(args, "mode");
                var stop = semantic.Effects[0];
                var next = semantic.Effects[1];
                return stop.Effect == "stop_activity" && stop.Condition == null && PlayerSemantics.ScopeMatches(stop.Scope, args) &&
                    next.Condition == null && next.Scope.Count == 0 &&
                    (targetMode == "follow" && next.Effect == "follow_owner" || targetMode == "stay" && next.Effect == "stand_by");
            }
            if (operation == "set_behavior" && !args.ContainsKey("attack"))
            {
                string mode = StepText(args, "mode");
                return semantic.Effects.Count == 1 && (mode == "follow" && semantic.Allows("follow_owner", NoOperationArguments) ||
                    mode == "stay" && semantic.Allows("stand_by", NoOperationArguments));
            }
            if (operation != "start_fishing") return false;
            var here = args.ToDictionary(field => field.Key, field => field.Value);
            here["destination"] = "here";
            here["quantity"] = 0;
            return semantic.Effects.Count == 1 && semantic.Allows("fish_at", here);
        }

        private static bool AllowsSiteEffect(ChatRun run, string action, string subject, string biome, string liquid,
            string finish, int quantity, int radius, string relative, int itemType, bool requireSelector = false,
            string reference = null, string purpose = null, string site = null, string finishWhen = null)
        {
            var facts = new Dictionary<string, object>
            {
                ["subject"] = subject, ["biome"] = biome, ["liquid"] = liquid,
                ["quantity"] = quantity, ["radius"] = radius,
                ["relative_to"] = relative, ["item_type"] = itemType, ["destination"] = "site",
                ["reference"] = reference, ["purpose"] = purpose ?? SiteActionPurpose(action), ["finish_when"] = finishWhen
            };
            return AllowsSiteExpansion(run.Semantics, action, finish, run.RequiresSiteStandby, Matches,
                requireSelector ? (Func<PlayerEffect, bool>)(grant => NamesSiteSelector(grant.Scope)) : null);

            bool Matches(PlayerEffect grant) => grant.Scope.All(pair =>
                pair.Key == "finish" || (pair.Key == "reference" && pair.Value is string target &&
                    target.StartsWith("site:", StringComparison.Ordinal) ? site == target :
                    facts.TryGetValue(pair.Key, out var actual) && Equals(actual, pair.Value)));
        }

        private static bool IsSiteStandby(string action, string finish) => action == "stay" || action == "arrive" && finish == "stay";

        private static bool AllowsSiteGoalEffects(ChatRun run, ChatGoal goal)
        {
            if (goal.Action == "return")
                return goal.PlayerPermission?.Effects.Count == 1 &&
                    goal.PlayerPermission.Allows("move_to", ReturnToOwnerStep().Arguments);
            // The registration already matched the sealed scope to its stable
            // selectors. Admission checks the actual native expansion and every
            // tail; a changed or missing effect cannot be justified by goal.Finish.
            return AllowsSiteExpansion(goal.PlayerPermission, goal.Action, goal.Finish, run.RequiresSiteStandby);
        }

        private static bool AllowsSiteExpansion(PlayerSemantics permission, string action, string finish, bool siteHoldInMessage,
            Func<PlayerEffect, bool> matchesScope = null, Func<PlayerEffect, bool> namesSelector = null) =>
            permission != null && permission.Act != "read" &&
            TrySiteExpansion(permission.Effects, 0, action, finish, siteHoldInMessage, out int next, matchesScope, namesSelector) &&
            next == permission.Effects.Count;

        private static bool TrySiteExpansion(IReadOnlyList<PlayerEffect> effects, int start, string action, string finish,
            bool siteHoldInMessage, out int end, Func<PlayerEffect, bool> matchesScope = null,
            Func<PlayerEffect, bool> namesSelector = null, CompanionTaskCondition condition = null)
        {
            end = start;
            if (start >= effects.Count) return false;
            var primary = effects[start];
            bool holds = IsSiteStandby(action, finish);
            string primaryEffect = SiteSemanticEffect(action);
            if (!MatchesEffectCondition(primary.Condition, condition) ||
                primary.Effect != primaryEffect && !(holds && (primary.Effect == "move_to" || primary.Effect == "stand_by")) ||
                matchesScope?.Invoke(primary) == false) return false;
            string grantedFinish = StepText(primary.Scope, "finish");
            string requestedFinish = finish ?? (holds ? "stay" : null);
            int next = start + 1;
            bool selector = namesSelector == null || namesSelector(primary);
            if (grantedFinish == "return_and_stay" && requestedFinish != grantedFinish ||
                grantedFinish == "return" && !FinishesWithReturn(requestedFinish) ||
                grantedFinish == "stay" && requestedFinish != "stay" ||
                grantedFinish != null && grantedFinish != "return_and_stay" && grantedFinish != "return" && grantedFinish != "stay" &&
                    grantedFinish != (primary.Effect == "move_to" ? "arrive" : SiteSemanticEffect(action) == "investigate_site" ? "survey" : action))
                return false;
            if (holds && primary.Effect != "stand_by" && grantedFinish != "stay" ||
                !holds && requestedFinish == "stay" && grantedFinish != "stay")
            {
                if (!Take("stand_by", HoldsSameSite)) return false;
            }
            else if (requestedFinish == "stay" && grantedFinish == "stay" &&
                next < effects.Count && effects[next].Effect == "stand_by" && HoldsSameSite(effects[next]) &&
                !Take("stand_by", HoldsSameSite)) return false;
            if (FinishesWithReturn(requestedFinish) && grantedFinish != "return_and_stay")
            {
                if ((grantedFinish != "return" || next < effects.Count && IsReturn(effects[next])) &&
                    !Take("move_to", IsReturn)) return false;
                if (requestedFinish == "return_and_stay" && !Take("stand_by", grant =>
                    grant.Scope.Count == 0 || grant.Scope.Count == 1 && StepText(grant.Scope, "destination") == "here"))
                    return false;
            }
            end = next;
            return selector;

            bool IsReturn(PlayerEffect grant) => grant.Effect == "move_to" &&
                PlayerSemantics.ScopeMatches(grant.Scope, ReturnToOwnerStep().Arguments) &&
                StepText(grant.Scope, "destination") == "owner";

            bool HoldsSameSite(PlayerEffect grant) => StepText(grant.Scope, "destination") != "here" &&
                (StepText(grant.Scope, "destination") == "site" || NamesSiteSelector(grant.Scope) ||
                    grant.Scope.ContainsKey("reference") || grant.Scope.ContainsKey("subject") || siteHoldInMessage) &&
                matchesScope?.Invoke(grant) != false;

            bool Take(string effect, Func<PlayerEffect, bool> sameScope)
            {
                if (next >= effects.Count) return false;
                var grant = effects[next++];
                if (grant.Effect != effect || grant.Condition != null || !sameScope(grant)) return false;
                selector |= namesSelector?.Invoke(grant) == true;
                return true;
            }
        }

        private static bool NamesSiteSelector(IReadOnlyDictionary<string, object> scope) =>
            scope.ContainsKey("biome") || scope.ContainsKey("liquid");

        private static string SiteSemanticEffect(string action) => action == "fish" ? "fish_at" : action == "stay" ? "stand_by" :
            action == "survey" ? "investigate_site" : "move_to";

        private static string SiteActionPurpose(string action) => action == "fish" ? "fish" :
            action == "survey" || action == "observe" ? "observe" : "stand";

        private bool MatchesEffectGrant(ChatRun run, PlayerEffect grant, CompanionTaskStep step, bool quantityMaySplit = false)
        {
            string operation = step.Operation;
            var args = step.Arguments;
            int repeat = step.Repeat;
            if (repeat > 1 && operation != "use_item" && operation != "craft_item" && operation != "transfer_item" &&
                operation != "buy_item" && operation != "sell_item" && operation != "world_use" && operation != "extract_item") return false;
            if (!MatchesEffectCondition(grant.Condition, step.Condition)) return false;
            string effect = ProposedEffect(operation, args);
            if (grant.Effect != effect) return false;
            IReadOnlyDictionary<string, object> facts = effect == "fish_at" || operation == "move_to" ||
                operation == "investigate_site" ? NativeSiteFacts(run, step) : args;
            if (repeat > 1 || operation == "use_item" || operation == "investigate_site" || effect == "fish_at" ||
                operation == "stand_by" || operation == "move_to")
            {
                var totals = facts.ToDictionary(field => field.Key, field => field.Value);
                foreach (string field in new[] { "amount", "quantity", "count" })
                    if (args.TryGetValue(field, out var count) && count is int units)
                    {
                        long total = (long)units * repeat;
                        if (total > Int32.MaxValue) return false;
                        totals[field] = (int)total;
                    }
                if (operation == "use_item") totals["quantity"] = repeat;
                if (operation == "investigate_site")
                    totals["destination"] = effect == "fish_at" && StepText(args, "relative_to") == "here" ? "here" : "site";
                if (effect == "fish_at")
                {
                    totals["quantity"] = ChatSiteNumber(args, "quantity");
                    totals["finish"] = "fish";
                    totals["purpose"] = "fish";
                }
                if (operation == "stand_by") totals["destination"] = "here";
                if (operation == "move_to") totals["finish"] = "arrive";
                if ((operation == "move_to" || operation == "investigate_site" || effect == "fish_at") &&
                    StepText(grant.Scope, "subject") is string subject && MatchesNativeSiteSubject(run, step, totals, subject))
                    totals["subject"] = subject;
                facts = WithSealedSiteReference(grant, step, totals);
            }
            if (repeat > 1 && operation == "transfer_item" &&
                (!grant.Scope.TryGetValue("amount", out var authorized) || !(authorized is int))) return false;
            if (quantityMaySplit)
                return grant.Scope.TryGetValue("quantity", out var limit) && limit is int cap && cap > 0 &&
                    facts.TryGetValue("quantity", out var quantity) && quantity is int count && count > 0 && count <= cap &&
                    grant.Scope.Where(field => field.Key != "quantity").All(field =>
                        facts.TryGetValue(field.Key, out var actual) && Equals(field.Value, actual));
            return PlayerSemantics.ScopeMatches(grant.Scope, facts);
        }

        private static bool MatchesEffectCondition(CompanionTaskCondition permission, CompanionTaskCondition actual) =>
            permission == null || actual == null ? permission == actual :
            permission.Observation == actual.Observation && permission.Expected == actual.Expected && permission.Wait == actual.Wait &&
                SameArguments(permission.Arguments, actual.Arguments);
    }
}
