using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.ItemBrowser;
using Terraria;
using Terraria.Enums;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        // Only the freshly sent player text grants authority. Model output,
        // tool descriptions, history, and observed object names never do.
        // Costly and destructive operations still require the existing exact
        // checks. Benign travel and fishing have a separate, scoped goal path.
        private sealed partial class ChatAuthority
        {
            internal const string Denied = "本条消息没有明确委托这项游戏操作。此次请求未提交。";
            internal const string ScopedSearchRequired = "本条委托限定了搜索距离，需要先按该范围核实地点。";
            private readonly string[] clauses;
            private readonly string raw;
            private readonly string gameRequestText;
            private int? budget;
            private long paidCopper;
            private readonly Dictionary<int, long> paidByAction = new Dictionary<int, long>();
            private readonly Cost committed = new Cost();
            private AuthoredEffectPart[] authoredEffects;

            private readonly struct AuthoredEffectPart
            {
                internal readonly int Start, End;
                internal readonly (int Start, int End)? Gate;
                internal readonly bool ReadOnly, Prohibited, BudgetOnly;

                internal AuthoredEffectPart(int start, int end, (int, int)? gate, bool readOnly, bool prohibited, bool budgetOnly)
                { Start = start; End = end; Gate = gate; ReadOnly = readOnly; Prohibited = prohibited; BudgetOnly = budgetOnly; }
            }

            internal sealed class Cost
            {
                internal string Denial = Denied;
                internal readonly Dictionary<(int Account, string Domain, int Item), long> Items =
                    new Dictionary<(int, string, int), long>();
                internal readonly Dictionary<(int Step, int Iteration), PaymentLimit> Payments =
                    new Dictionary<(int, int), PaymentLimit>();
                internal bool HasCountedMining => Items.Keys.Any(key => key.Domain == "counted terrain break");
                internal List<(int Tile, string Destination, string Reference, int Radius, bool Footprint)> CountedCollections;
            }

            internal readonly struct PaymentLimit
            {
                internal readonly int ActionAccount, LocalCap;
                internal PaymentLimit(int actionAccount, int localCap)
                { ActionAccount = actionAccount; LocalCap = localCap; }
            }
            private static readonly Regex Sentence = new Regex(@"[^。！？?!；;\r\n]+[。！？?!；;]?", RegexOptions.CultureInvariant);
            private static readonly Regex ReadOnly = new Regex(
                @"^(?:请问|想知道|我想知道|去查|去看一下|查|看看|看一下|告诉我|说明|介绍|如果|假如|假设|例如|比如|只是|先别|别|不要|不许|无需|不必|不用|能否|能不能|可以吗|是否|怎么|怎样|如何|要不要|会不会|为什么|什么|how\b|what\b|why\b|if\b|suppose\b|tell me\b|show me\b|check\b|do not\b|don't\b|can\b|could\b|would\b)",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private const string TextChangeVerb = @"(?:翻译|译[成为]|改写|重写|润色|复述|转述|解释|总结|引用|换(?:另)?一种(?:说法|措辞|表达(?:方式)?))";
            private const string TextMaterial = @"(?:攻略|指南|文章|文案|原话|引文|句子|语句|译文|文字|台词|说法|措辞|方法|印象|(?:这|那)(?:段话|句话|段|句))";
            private static readonly Regex TextRequest = new Regex(
                @"^(?:(?:劳驾|替我|给我)\s*)*(?:写|撰写|起草|拟写|描述|模拟|" + TextChangeVerb +
                @"|整理[^，,。！？?!；;\r\n]*?" + TextMaterial +
                @"|(?:给我|发我|发来|提供|分享|推荐|想(?:个|一个)|列出)[^，,。！？?!；;\r\n]*?" + TextMaterial + @"\s*[吧呀呢]?[。.!！]?$" +
                @"|(?:把|将)[^。！？?!；;\r\n]*?" + TextChangeVerb +
                @"|(?:write|draft|translate|rewrite|paraphrase|summari[sz]e|describe|explain|quote)\b)",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex TextObjectFrame = new Regex(
                @"(?:^|(?<=[，,。！？?!；;\r\n]))\s*(?:(?:请|你|先|再|然后|麻烦|劳驾|拜托|帮我|替我|给我)\s*)*(?:把|将)" +
                @"(?:[^，,。！？?!；;\r\n]|[，,](?!\s*(?:请|你|先|再|然后|" + TextChangeVerb + @")))*?" +
                "(?:" + TextMaterial + @"\s*[，,]\s*)?" + TextChangeVerb,
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex TextNominalEnding = new Regex(@"的\s*" + TextMaterial + @"\s*[吧呀呢]?[。！!？?]?$",
                RegexOptions.CultureInvariant);
            private static readonly Regex ClauseText = new Regex(@"[^，,、。！？?!；;\r\n]+[。！？?!；;]?", RegexOptions.CultureInvariant);
            private static readonly Regex Prefix = new Regex(
                @"^(?:(?:那你|那么你|那就|请|麻烦|拜托|帮我|让队友|你先|你|先|然后|再次|再|就|现在|直接|实际|可以|please\b|then\b|go and\b)\s*)+",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex Question = new Regex(
                @"怎么|如何|怎样|是否|有哪些|有没有|能不能|会不会|是不是|要不要|有什么|(?:是谁|是哪(?:一)?位|是哪个人|是什么人)\s*[。！？?!]?\s*$",
                RegexOptions.CultureInvariant);
            private static readonly Regex Hypothesis = new Regex(
                @"^(?:如果|假如|假设|要是|例如|比如|if\b|suppose\b|for example\b)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex Negative = new Regex(@"不要(?!超过)|不允许|不许|不准|不能|禁止|别动|别用|别拿|无需|不必|\bdo not\b|\bdon't\b|\bwithout\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex Advisory = new Regex(
                @"(?:\b(?:example|pretend|hypothetically|what if)\b|说人话|看不懂|只是问|假设|例如|比如|为什么|什么|在哪|哪里|哪儿|如果|假如|要是|举例|别去|先别|别钓|别做|不去了|不需要|别执行)",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex Narration = new Regex(
                @"(?:^|[，,；;。])\s*(?:(?:我(?:自己|刚(?:刚|才)(?![在那的])|刚(?![刚才])|本来|以前|昨天|打算|计划|准备去|想去|会去|要去|去过|记得|(?:现在|正在)(?:去|走|钓))|(?:他|她|队友|朋友)(?:说|提到|打算|去了)|据说)|I\s+(?:went|was|will|intend to|plan to|am (?:going|planning))\b|(?:she|he|they)\s+(?:said|went|plans?)\b)",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex QuotedClause = new Regex(@"“[^”]*”|‘[^’]*’|「[^」]*」|『[^』]*』|""[^""]*""|`[^`]*`", RegexOptions.CultureInvariant);
            private static readonly Regex BareLocalDirective = new Regex(
                @"^(?:去(?!了|过)|到(?!了|过|底)|前往|回(?!了|过|答)|走(?!了|过)|带路|钓|等|待命|留在|站着|(?:go|move|walk|return|come|fish|cast|wait|stay|stand by)\b)",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex TravelEffect = new Regex(
                @"^(?:前往|出发|动身|过去|赶(?:往|到|过去)|走(?:到|过去|向)?|去(?!了|过|除|掉|年)|到(?!了|过|底)|回(?!了|过|答)|(?:go|move|walk|travel|head to|come|return|visit|get to)\b)",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex WaitEffect = new Regex(
                @"^(?:原地\s*)?(?:等(?!于|同|级|距)|稍等|待[命着在]|留[在守下]|停[在留]|站[着住]|歇|休息|(?:wait|stay|remain|rest|hold position|stand by)\b)",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex RevisionEffect = new Regex(
                @"^(?:改[成为到]|换[成到]|(?:改|换|调整)\s*(?:范围|距离|半径|参照|目标)|(?:把(?:范围|距离|半径|参照|目标)\s*)?(?:改[成为到]|调[到成]|限[在于]|锁在|缩[小短]|扩大|拉近|挪到|移到)|(?:change|switch|adjust|move|narrow|expand|use instead)\b)",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly string[] AttackDirectives =
                { "攻击", "打", "战斗", "守", "保卫", "attack", "fight", "guard", "defend" };
            private static readonly string[] ProhibitedAttackVerbs = { "攻击", "战斗", "attack", "fight" };
            private static readonly Regex CeaseFireProhibition = new Regex(
                @"^(?:别|不要|不许|do not\b|don't\b)\s*(?:再\s*)?(?<action>.*)$",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly string[] FollowDirectives = { "跟我", "跟着我", "跟随我", "跟随主人", "跟上", "follow", "come with me" };
            private static readonly Regex EffectProhibition = new Regex(
                @"不用|(?<![特区分性识辨判差告离送惜辞个级])别(?![的处人家名])",
                RegexOptions.CultureInvariant);
            private static readonly Regex EffectContrast = new Regex(@"而是|但是|\bbut\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex EffectRoleBoundary = new Regex(
                @"(?<deny>而不是|而非|并非|不是|\bbut not\b)|而是|但是|并且|(?<![合兼吞归可连])并(?=\p{IsCJKUnifiedIdeographs})|然后|随后|接着(?!做|干|继续)|\b(?:but|and then|and|then)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex ExampleLead = new Regex(@"^(?:例如|比如|举例|举个例子|例句|示例|假设|for example\b|suppose\b)",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex ExplicitConditionLead = new Regex(
                @"^(?:(?:随后|接着|接下来)\s*)?(?:如果|假如|要是|若|只要|一旦|当(?![前地时然作心])|if\b|when\b|once\b|after\b)",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex GateLead = new Regex(
                @"^(?:(?:随后|接着|接下来)\s*)?(?:如果|假如|要是|若|只要|一旦|等(?:到|背包|行囊|拿|有|完成|收到)|当|(?:你的|你)?(?:背包|行囊)|(?:拿|取|得|收)到|if\b|when\b|once\b|after\b)",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex GateBoundary = new Regex(
                @"以后|之后|的时候|时(?=$|[，,。；;]|就|再|才|把|将|先)|(?<![随然之以最前稍背向其而])后(?![天日方期])|就|才|即可|那么|(?<!一)再(?=把|将|提|卖|开|去|留|站|原地|开始)|\bthen\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex InventoryFact = new Regex(
                @"背包|行囊|(?:还有|尚有|留有|余有|存有|持有|拥有|剩下|没带)|(?:拿|取|得|收)到|\b(?:inventory|backpack|has|have|holds|contains|carry|possess|without)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex BelowInventoryLimit = new Regex(
                @"(?<!不)(?:少于|低于|小于)|不足|不到|不满|\b(?:less than|fewer than|below|under)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex InventoryAbsence = new Regex(
                @"没有|没带|不含|\b(?:without|does not have|don't have|no(?! more| fewer))\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex AtMostInventoryLimit = new Regex(
                @"至多|最多|不超过|不多于|不大于|小于(?:或)?等于|≤|<=|\b(?:at most|up to|no more than)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex AtLeastInventoryLimit = new Regex(
                @"至少|不少于|不低于|不小于|大于(?:或)?等于|≥|>=|\b(?:at least|no fewer than)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex AboveInventoryLimit = new Regex(
                @"(?<!不)(?:多于|大于|超过)|(?<!no )\b(?:more than|greater than|over)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex ExactInventoryLimit = new Regex(
                @"刚好|正好|恰好|恰有|恰恰|只有|等于|(?<![<>])={1,2}|\b(?:exactly|only|equals?)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex TemporalBoundary = new Regex(
                @"以后|之后|的时候|(?<![同及届当平临准按瞬现随])时(?![间钟候代段光机区])", RegexOptions.CultureInvariant);
            private static readonly Regex ReferencedSubset = new Regex(
                @"其中\s*(?<count>[0-9]+|[零〇一二两兩三四五六七八九十百千]+)\s*(?:份|块|塊|件|个|個|组|組|支|袋|枚|颗|顆|根|瓶|条|只|把)\s*(?=$|[。！!，,；;]|用|投入)",
                RegexOptions.CultureInvariant);
            private const string ResourceNumber = @"(?<count>[0-9]+|[零〇一二两兩三四五六七八九十百千]+)";
            private const string ResourceUnit = @"(?:份|块|塊|件|个|個|组|組|支|袋|枚|颗|顆|根|瓶|条|只|把|×)";
            private static readonly Regex ExplicitResourceQuantity = new Regex(
                @"(?<![A-Za-z0-9])" + ResourceNumber + @"\s*" + ResourceUnit + @"|(?<![A-Za-z0-9])(?<count>[0-9]+)(?![A-Za-z0-9]|\s*次)",
                RegexOptions.CultureInvariant);
            private static readonly Regex ResourceQuantityAfterName = new Regex(
                @"^\s*(?:(?:的)?(?:数量|个数|总数)\s*)?(?:(?:至少|至多|最多|有|为|是|剩|留|达|达到|还|不少于|不低于|不超过|少于|低于|等于|超过|(?:at least|at most|equals?|is|are)\b|[x×=<>≤≥])\s*)*" +
                ResourceNumber + @"\s*" + ResourceUnit + "?",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex EnsuingAction = new Regex(@"^(?:就|则|那么|那就|then\b)\s*",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex PredictedAction = new Regex(
                @"^(?:(?:我|他|她|队友|我们|你)\s*)?(?:会(?!同)|可能|也许|大概|应该会)|\b(?:would probably|might)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex FishingVerb = new Regex(@"钓(?!竿|位|点|场|具)|\b(?:fish(?:ing)?|cast)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex FishingEquipment = new Regex(@"竿|浮漂|鱼饵|\b(?:rod|bobber|bait)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex FishingEquipmentName = new Regex(@"^(?:(?:钓鱼?|鱼)?竿|浮漂|鱼饵|(?:fishing )?rod|bobber|bait)$",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex LocalCourtesy = new Regex(
                @"^(?:(?:劳驾|替我|给我|(?:kindly|you should|you must|you need to)\b)\s*)+",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex SiteLead = new Regex(
                @"^(?:就在|在|去(?:找)?|到|前往|走到|赶到|于)\s*(?:(?:离|距)\s*(?:我|你)\s*)?" +
                @"(?:(?:最|更)?近(?:些|一点|一些)?的?|附近的?|(?:周围|半径|最多|至多|不超过)?\s*" + LocalRadiusNumber +
                @"\s*(?:图格|格)\s*(?:以内|之内|内)?的?)?\s*(?:(?:这|那)(?:个|处|片))?\s*$", RegexOptions.CultureInvariant);
            private static readonly Regex SiteLink = new Regex(
                @"^(?:\s|的?(?:水池边|水面旁|水边|岸边|边上|旁边|附近|一带|周围|那里|那儿|里面|边|旁|里)|到达后|之后|然后|就|再|先|去)*$",
                RegexOptions.CultureInvariant);
            private const string FishingPrincipalPattern =
                @"(?:钓(?!竿|位|点|场|具)|垂钓|\b(?:fish|cast)\b|(?:把|将)\s*(?:(?:这|那)[根支]|你(?:自己)?的|手里(?:的)?)?\s*(?:鱼|钓鱼?)?竿\s*(?:支|架|甩|抛|放)|(?:支|架|甩|抛|下)(?:[一二两三四五六七八九十0-9]+\s*)?(?:鱼|钓鱼?)?竿)";
            private static readonly Regex FishingPrincipals = new Regex(FishingPrincipalPattern, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex FishingLocationAsAction = new Regex(@"^(?:看|听|问|学|教|指导|观察|提醒|通知|劝|叫|陪|帮|跟)",
                RegexOptions.CultureInvariant);
            private static readonly Regex FishingNominalTail = new Regex(
                @"^\s*(?:鱼(?:台|场|点|位|具|竿|池|区|方法|计划|的(?:地方|地点|办法))|(?:pond|tank|spot|rod|bait|equipment)\b)",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex SiteAppraisal = new Regex(
                @"(?:很|真|挺|太|比较|特别|非常|确实|最)(?:有趣|好玩|无聊|舒服|漂亮|有意思|适合|值得|容易|难)|(?:is|was|would be)\s+(?:really\s+|very\s+)?(?:fun|interesting|easy|hard|nice|beautiful)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex SurveyEffect = new Regex(
                @"调查|探查|勘察|勘查|查勘|核实|确认|找找|看看|看一看|查看|瞧瞧|\b(?:survey|inspect|investigate|scout|look around|take a look|check out)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex SurveyOnSite = new Regex(
                @"^(?:实地|现场|到场后?|亲自|(?:on site|in person)\b)|^(?:在|就地|(?:at|by|near)\b)",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex LocativeWait = new Regex(
                @"^(?:在|就地|原地|留在|去|到|前往|走到|(?:at|by|near|go to|head to)\b).+?(?:等候?|待命|待着|留守|歇|休息|站着|\b(?:wait|stay|remain|rest|stand by)\b)",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex ObserveOrWaitOnly = new Regex(
                @"^(?:只|就|先)?(?:看|观察|核对|等|待命|待着|留在|站着|停在|(?:look|check|observe|watch|wait|stay|remain|stand by)\b)",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex ObserveOrWaitCue = new Regex(
                @"看看|看一下|观察|核对|等我|等候|待命|待着|留在|站着|歇一会|休息|\b(?:look|check|observe|watch|wait|stay|remain|stand by)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly char[] LocalClauseStops = { '，', ',', '、', '。', '！', '!', '？', '?', '；', ';', '\r', '\n' };
            private static readonly Regex StandDown = new Regex(
                @"^\s*(?:(?:请|你|先)\s*)*(?:别去|别动|别钓|不要去|不要动|不要钓|do not go|don't go|don't move|don't fish)[。.!！\s]*$",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex SurveyDirective = new Regex(
                @"^\s*(?:(?:你|请|先|现在|然后|劳驾|麻烦|拜托|替我|帮我)\s*)*" +
                @"(?:去|过去|前往|到(?:那边|那里|那儿))\s*(?:(?:最近(?:的|那处|那个)?|那(?:边|里|儿|一处|处|一个|个)|这(?:边|里|儿|一处|处|一个|个))\s*)?" +
                @"(?:找找?看?|看看?|瞧瞧|查看|调查|探查|核实|确认|实地看一看)" +
                @"(?:\s*(?:一下|看看|看|最近(?:的|那处|那个)?|那(?:边|里|儿|一处|处|一个|个)|这(?:边|里|儿|一处|处|一个|个)))*[。！!.\s]*$|" +
                @"^\s*(?:(?:please|you|then|kindly)\b\s*)*(?:go|head over|walk over)(?:\s+to\s+(?:the\s+)?(?:closest|nearest)(?:\s+(?:one|spot|site))?)?(?:\s+and)?\s+" +
                @"(?:look|take a look|check|inspect|investigate|scout|see)(?:\s+(?:at|over|out))?" +
                @"(?:\s+(?:the\s+)?(?:closest|nearest)(?:\s+(?:one|spot|site))?|\s+(?:that|this)(?:\s+(?:one|spot|site))?|\s+(?:there|it))?[.!\s]*$",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex SurveyWaitTail = new Regex(
                @"(?:(?:[，,、；;]\s*(?:(?:然后|之后|接着|再|就|确认后|看完后?|查完后?)\s*)?|\s*(?:然后|之后|接着|再|就)\s*)" +
                @"(?:在(?:那儿?|那里|那边|当地|原地)\s*(?:等(?:着|候)?(?:我)?|待命|歇(?:一会儿?)?)|(?:留|待|停)[在于](?:那儿?|那里|那边|当地|原地)(?:\s*等(?:着|候)?(?:我)?)?|原地(?:等(?:着|候)?(?:我)?|待命))|" +
                @"(?:\s*,?\s+(?:and\s+)?then|\s*,?\s+and)\s+(?:wait|stay|remain|hold position)(?:\s+(?:there|on site|in place|for me|until I (?:arrive|return|get there)))*)[。！!\.\s]*$",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex SurveyNearest = new Regex(@"最近|\b(?:nearest|closest)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex SurveyPointsAtOne = new Regex(@"那个|那一个|那处|那一处|这个|这一个|这处|这一处|\b(?:that|this)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex PreviousSiteWords = new Regex(
                @"第(?<ordinal>[一二12])处|(?:这|那)(?:里|儿|边|一带|一?处|一?个)|当地|上次(?:的|说的)|刚才(?:说的|那(?:处|个))|\b(?:there|that (?:place|spot|site))\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex BareSiteChoice = new Regex(@"^\s*(?:(?:就|选|就选)\s*)?第(?<ordinal>[一二12])处[。！!.\s]*$",
                RegexOptions.CultureInvariant);
            private static readonly Regex ReturnDirective = new Regex(
                @"^\s*(?:(?:你|请|先|现在|劳驾|麻烦)\s*)*(?:回来|回到我(?:身边|这里|这儿)|回我(?:身边|这里|这儿)|(?:please\s+)?(?:come|head|return|go)\s+back(?:\s+to\s+me)?)[。！!.\s]*$",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex Social = new Regex(
                @"^(?:\s|[。！!,.，])*?(?:你好(?:呀|啊|哦)?|早上好|晚上好|嗨|哈喽|您好|谢了|谢谢|hi|hello|hey|thanks)(?:\s|[。！!,.，])*$",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private const int NoBudget = -1, UnresolvedBudget = -2;
            private const string CoinAmount = @"(?:[0-9一二两三四五六七八九十百千零]+\s*(?:个)?(?:铂金币|金币|银币|铜币|铂金|[金银铜](?!\p{IsCJKUnifiedIdeographs})|(?:platinum|gold|silver|copper)\b)(?:\s+coins?)?\s*)+";
            private const string SpendingLimit = @"(?:预算(?:是|为)?|花费上限|上限|最多|(?:不能|不得|不可|不许|不准|不要|别|不)\s*(?:花费|支付|花|付|用)?\s*超过|\b(?:at most|up to|must not (?:spend more than|exceed)|cannot (?:spend more than|exceed))\b)";
            private const string BudgetSeparator = @"\s*[:：]?\s*";
            private const string ExpenseSubject = @"(?:(?:总)?(?:花费|支出|费用|金额)\s*)?";
            private static readonly Regex BudgetPhrase = new Regex(
                @"(?:(?<whole>总预算|\b(?:total|overall) budget\b)\s*(?:" + SpendingLimit + @")?|" +
                @"(?:(?<whole>整单|(?:[0-9一二两三四五六七八九十百]+\s*笔\s*)?(?:合计|总共))|这(?:一)?笔|本笔|本次|这一项|该项|单笔|这回|\bfor this (?:purchase|visit)\b)\s*" + ExpenseSubject + @"(?:" +
                    SpendingLimit + @"|(?=" + BudgetSeparator + CoinAmount + @"))|" +
                @"(?:预算(?:是|为)?|花费上限|\bbudget(?: of)?\b)\s*(?:" + SpendingLimit + @")?|" +
                SpendingLimit + @"(?=" + BudgetSeparator + CoinAmount + @"))" + BudgetSeparator + @"(?<coins>" + CoinAmount + @")?",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex NonGrantingBudget = new Regex(
                @"没有(?:设定|设|定)?预算|没(?:有)?(?:设定|设|定)预算|未(?:设定|设|定)预算|(?:写着|提到|听说|据说).*(?:预算|花费上限|最多|不超过)|\b(?:no budget|without a budget|not the budget)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex Currency = new Regex(
                @"([0-9一二两三四五六七八九十百千零]+)\s*(?:个)?(铂金币|金币|银币|铜币|铂金|金|银|铜|platinum|gold|silver|copper)",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private const string QuantityPattern = @"(?<count>[0-9一二两三四五六七八九十百零]+)\s*(?:个|块|根|支|瓶|颗|份|只|条|组|把)?\s*";
            private static readonly Regex OwnerTake = new Regex(
                @"^(?:从我(?:的)?(?:背包|身上)\s*(?:拿|取出?|搬|转移)\s*" + QuantityPattern + @"(?<name>[^。！？]+?)(?:给队友|给你|到队友背包)?|"
                    + @"(?:take|transfer|withdraw)\s+" + QuantityPattern + @"(?<name>.+?)\s+from my (?:inventory|backpack))[。.!]?$",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static bool DescribesOwnerTake(string clause) => OwnerSpawnInventory.IsMatch(clause) &&
                EffectDirection(clause, @"拿|取出?|搬|转移|\b(?:take|transfer|withdraw)\b");
            private static readonly Regex NamedUse = new Regex(QuantityPattern + @"(?<name>[^。！？]+?)[。.!]?$",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex WormholePayment = new Regex(
                @"(?:使用|用|喝下?)\s*(?:(?:我|你|队友|玩家)的\s*)?(?:" + QuantityPattern +
                @")?(?:(?:这|那)(?:瓶|个)?\s*)?虫洞(?:药水)?|\b(?:use|drink)\s+(?:(?<count>[0-9]+)|one|a|an|the|your)?\s*wormhole(?:\s+potion)?\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly char[] PaymentNegation = { '不', '未', '没', '别', '禁', '停' };
            private static readonly Regex PermissionOrAdvice = new Regex(
                @"允许|准许|建议|考虑|\b(?:allow|permit|suggest|recommend|consider)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static bool DescribesSale(string clause) => EffectDirection(clause,
                @"卖(?![家方场])|出售|换(?:成|些|点)?(?:钱|铂金币|金币|银币|铜币)|\b(?:sell|vend)\b");
            private static bool DescribesReforge(string clause) =>
                EffectDirection(clause, @"重铸|重锻|\breforge\b");
            private static readonly Regex ReforgeAttempts = new Regex(ResourceNumber + @"\s*次|(?<one>\bonce\b)",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex QuantityClosesOperand = new Regex(@"^\s*(?:$|[。！!，,；;]|给|交给|\bto\b)",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static bool DescribesPurchase(string clause) => EffectDirection(clause,
                @"买(?![家方卖])|购入|采购|\b(?:buy|purchase)\b");
            private static bool DescribesNursing(string clause) =>
                !DescribesPurchase(clause) && !DescribesSale(clause) && !DescribesReforge(clause) &&
                EffectDirection(clause, @"治疗|疗伤|回血|找护士|去护士|护士.*补|\b(?:heal|visit the nurse)\b");
            private static bool DescribesContainerOpen(string clause) => EffectDirection(clause,
                @"打开|拆开|拆袋|开(?:袋|匣|箱)|\bopen\b");
            private static bool DescribesShimmer(string clause) => EffectDirection(clause,
                @"(?:投入|放进|丢进).*(?:微光|shimmer)|(?:微光|shimmer).*(?:投入|放进|丢进)|\bshimmer\b");
            private static bool DescribesItemUse(string clause) => EffectDirection(clause,
                @"喝|吃|吞服|使用|挥|用(?:掉|一下|一次)|\b(?:consume|drink|eat|use|swing)\b") || StartsWith(clause, "用");
            private static readonly Regex Coast = new Regex(@"^(?:去|到|在)?(?:左|右)?海(?:岸|边)(?:就)?(?<action>钓|等|待命)",
                RegexOptions.CultureInvariant);
            private static readonly Regex NamedOcean = new Regex(
                @"(?:左|右)(?:侧|边)?(?:的)?海(?:岸|边|洋|滩)|\b(?:(?<left>left|west)|(?<right>right|east))(?:ern)?\s+(?:ocean|coast|beach)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex QuestCatch = new Regex(
                @"钓(?<words>[^钓，,、。！？?!；;\r\n]*?)任务鱼|\b(?:catch|fish for)\s+(?:(?<count>\d+|one|two|three)\s+|(?:the|an?)\s+)?(?:angler |quest )fish\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex QuestDate = new Regex(@"(?:当天|当日|今日|今天)的?\s*", RegexOptions.CultureInvariant);
            private static readonly Regex QuestCount = new Regex(@"^(?<count>\S+?)\s*[条尾]$", RegexOptions.CultureInvariant);
            private static readonly Regex RadiusPhrase = new Regex(@"(?:半径|周围|附近)\s*(?<count>[0-9一二两三四五六七八九十百零]+)\s*(?:图格|格)",RegexOptions.CultureInvariant);
            private const string LocalRadiusNumber = @"(?<count>\d+(?:[.．]\d+)?|[零一二两三四五六七八九十百千万]+)";
            private static readonly Regex LocalRadiusPhrase = new Regex(
                @"(?:半径|周围|附近|最多|至多|不超过)\s*" + LocalRadiusNumber + @"\s*(?:图格|格)|" +
                LocalRadiusNumber + @"\s*(?:图格|格)\s*(?:以内|之内|内)|\bwithin\s+(?:(?:a )?radius of\s+)?" + LocalRadiusNumber + @"\s+tiles?\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex WorkCount = new Regex(@"(?<count>[0-9一二两三四五六七八九十百零]+)\s*(?:块|格|面|棵|根|件)",RegexOptions.CultureInvariant);
            private static readonly Regex SurveyedOreObject = new Regex(
                @"(?:刚才|方才|刚)(?:你)?(?:找到|看见|看到|核实|确认|查到)?的?(?:(?:这|那)(?:个|处|块|片))?(?:矿(?:点|石|脉)?|[\p{L}]{1,4}矿石)|(?:这|那)(?:个|处|块|片)(?:矿(?:点|石|脉)?|[\p{L}]{1,4}矿石)|\b(?:(?:this|that)\s+(?:ore|(?:ore|mineral)\s+(?:site|deposit))|the (?:ore|one) you (?:just )?(?:found|checked|confirmed))\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex LocalMiningPlace = new Regex(
                @"原地|这里|这儿|[你我](?:脚边|脚下|身边|旁边|附近)|\b(?:right here|(?:near|next to) (?:you|me)|at your feet|where you stand)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex FootprintReference = new Regex(
                @"(?:(?<owner>我)(?:的)?|你(?:的)?|队友(?:的)?)?(?:脚下|脚底|立足处|站立(?:点|的地方)(?:下面|下方)?)|" +
                @"\b(?:under|beneath|below|at)\s+(?:(?<owner>my)|your)\s+(?:feet|footing)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex WholeMiningPredicate = new Regex(
                @"(?:挖|铲|刨|凿|清)(?:个)?(?:干净|光|空|净)|(?:清|铲|挖)除殆尽|" +
                @"(?:全(?:部|都|数)?|都|统统|一概)\s*(?:挖|铲|刨|凿|清)(?!矿)|" +
                @"\b(?:remove|mine|dig out|break|clear)\s+(?:out\s+)?(?:all|every|the entire)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex LocativeActionLink = new Regex(@"^\s*(?:(?:的|那边|那里|附近|一带|先|就|再)\s*)*$",
                RegexOptions.CultureInvariant);
            private static readonly Regex NonCommissionEffect = new Regex(
                @"被|已经|曾经|昨天|之前|(?:^|[^要])别|不用|无需|不要|不必|不许|禁止|能不能|如何|怎么|我(?:觉得|看到|看见|发现|听说|认为)|看来|看上去|" +
                @"\b(?:was|were|already|have been|cannot|do not|don't|never|if|whether)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex SpawnReturnPredicate = new Regex(
                @"^(?:(?:用|使用|喝下?)(?<method>[^，,。！？!?;；]{1,32}?)(?:来|然后)?\s*)?(?:返回|回到|回去|回(?=家|出生点|重生点|世界出生点|自己的)|传送(?:回|至|到)|(?:前往|去)(?=世界(?:出生|重生)点))\s*" +
                @"(?:自己的|自己(?:的)?|队友(?:的)?|你(?:的)?)?\s*(?<site>世界出生点|世界重生点|出生点|重生点|家)|" +
                @"^(?:(?:use|drink)\s+(?<method>.{1,32}?)\s+to\s+)?(?:return|go back|go|head back|teleport)\s+(?:to\s+)?" +
                @"(?:(?:the|your|own)\s+)*(?<site>world spawn(?: point)?|spawn(?: point)?|home)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex ShellphoneFamily = new Regex(
                @"^(?:(?:你(?:的)?|队友(?:的)?)?(?:主)?背包(?:里(?:面)?|中)?(?:的)?\s*)?(?:(?:这|那)(?:一)?部\s*)?贝壳手机$|^(?:the |your )?shellphone$",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex OwnerSpawnInventory = new Regex(
                @"(?:我(?:的)?|主人(?:的)?|玩家(?:的)?)\s*(?:主)?背包|\bmy\s+(?:main\s+)?(?:inventory|backpack)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex MiningVerbWithObject = new Regex(@"(?:挖掉|铲掉|铲除|挖除|清除|清掉|拆掉|凿掉)",
                RegexOptions.CultureInvariant);
            private const RegexOptions MiningWords = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;
            private static readonly Regex CountedMiningVerb = new Regex(
                @"挖掉|挖除|挖开|铲掉|铲除|凿掉|清掉|清除|拆掉|破坏|\b(?:break|remove|dig out|mine out)\b", MiningWords);
            private const string CountedMiningPlace =
                @"(?<owner>以我为中心|我的?(?:周围|附近|旁边|身边|脚边)|这里|这儿|(?:around|near|next to) me|right here)" +
                @"|(?<companion>以(?:你|队友)为中心|(?:你|队友)(?:的)?(?:周围|附近|旁边|身边|脚边)|原地|(?<nearby>附近)|(?:around|near|next to) you)";
            private static readonly Regex CountedMiningLocalArea = new Regex(
                @"(?:(?<feet>" + FootprintReference + @")|" + CountedMiningPlace + @")\s*" +
                @"(?:的?(?:(?:周围|半径|within\b)\s*)?" + LocalRadiusNumber + @"\s*(?:图格|格|tiles?\b)\s*(?:以内|之内|内)?)?(?:的)?|" +
                @"\bwithin\s+(?:a radius of\s+)?" + LocalRadiusNumber + @"\s+tiles?\s+(?:of|around)\s+(?:(?<owner>me)|you)\b",
                MiningWords);
            private const string CountedBlockQuantity = @"(?<count>[0-9一二两三四五六七八九十百零]+)";
            private static readonly Regex CountedMiningObject = new Regex(
                @"^(?:这|那)?\s*(?:" + CountedBlockQuantity + @"\s*(?:(?:个|块|格)(?:的)?\s*|(?<=\s)))?" +
                @"(?<object>.+?)(?:\s*" + CountedBlockQuantity + @"\s*(?:个|块|格))?\s*[。.!！]?$", MiningWords);
            private static readonly Regex CountedMiningQuantityCue = new Regex(CountedBlockQuantity +
                @"\s*(?:个|块|格|tiles?\b|blocks?\b)|\b\d+\s+[A-Za-z]", MiningWords);
            private static readonly Regex CountedMiningScopeCue = new Regex(
                @"半径|以内|之内|范围内|周围\s*" + LocalRadiusNumber + @"|(?<=[图方])格内|\b(?:within|radius)\b", MiningWords);
            private static readonly Regex MiningRangeLead = new Regex(@"^\s*(?:只在|限在|限于|在|从|到|去)?\s*$", MiningWords);
            private static readonly Regex MiningRangeEnd = new Regex(@"^\s*(?:以内|之内|范围内|内|一带)?\s*$", MiningWords);
            private static readonly Regex MiningDropPurpose = new Regex(
                @"(?:并|然后)?\s*(?:带回|拿到|收集|捡起)(?:这些|那些|挖出的|地上的)?(?:掉落物?|方块|矿石)?\s*[。.!！]?$|\b(?:and |then )?(?:collect|pick up|bring back) the drops\s*[.!]?$",
                MiningWords);
            private static readonly Regex WholeMiningObject = new Regex(@"(?:全部|所有|尽数|一整片|整片)(?:的)?",
                RegexOptions.CultureInvariant);
            private static readonly Regex MiningObjectLead = new Regex(
                @"^\s*(?:(?>把|将|在内|在|从|内|的|这些|那些|这|那|一|处|片|堆|层|块|全(?:部|都|数)?|所有|尽数|整|就|先|再|" +
                @"\b(?:the|a|all|every|entire|of|at|in|within|around|from|under|these|those)\b)\s*)*$",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex MiningObjectEnd = new Regex(
                @"^\s*(?:(?>块|们|全(?:部|都|数)?|都|尽数|统统|一概|也|吧|掉|走|\b(?:tiles?|blocks?|out|away)\b|[。.!！])\s*)*$",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex MiningActionEnd = new Regex(
                @"^\s*(?:(?:干净|掉|除|走|出来|了|吧|光|空|净)\s*|[。.!！])*$",
                RegexOptions.CultureInvariant);
            private static readonly Regex WorkReturnClause = new Regex(
                @"(?:^\s*(?:(?:完成|结束|挖完|采完|开采完|做完|完事)(?:后|之后|以后)?|然后|再)?|然后|之后)\s*(?:回来(?:跟我|跟着我|找我)?|回到我身边)\s*[。！!]*$|(?:^\s*|\b(?:then|afterwards|after that|once done)\s+)(?:come back|return)\s+to\s+me\s*[.!]*$",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex CatchCount = new Regex(@"(?<count>[0-9一二两三四五六七八九十百零]+)\s*(?:条鱼?|(?:pieces of )?fish\b)",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex SpatialWork = new Regex(
                @"^(?:前往|去|到|在)\s*(?<site>.+?)\s*(?:帮我|给我)?\s*(?<verb>开采|采矿|挖|安放|放|摆|铺|拆墙|敲墙|砍|锤|涂|布线|倒水|舀)(?<object>.*)$",
                RegexOptions.CultureInvariant);

            internal ChatAuthority(string raw)
            {
                this.raw = raw;
                // Keep object-first instructions to rewrite or translate out
                // of the legacy clause reader even if the object has a comma.
                gameRequestText = ClauseText.Replace(TextObjectFrame.Replace(raw, ""), clause =>
                    IsTextClause(Prefix.Replace(clause.Value.Trim(), "")) ? "" : clause.Value);
                var statements = Sentence.Matches(gameRequestText).Cast<Match>().Select(match => match.Value.Trim())
                    .Where(line => !line.EndsWith("?", StringComparison.Ordinal) && !line.EndsWith("？", StringComparison.Ordinal) &&
                        !line.EndsWith("吗", StringComparison.Ordinal) && !line.EndsWith("吗。", StringComparison.Ordinal) &&
                        !Hypothesis.IsMatch(Prefix.Replace(line, "")));
                var asserted = statements.SelectMany(line => line.Split('，', ',', '、')).Select(line => line.Trim())
                    .Where(line => line.Length > 0 && !ReadOnly.IsMatch(line)).ToArray();
                clauses = asserted.Select(line => Prefix.Replace(line, ""))
                    .Where(line => !ReadOnly.IsMatch(line) && !Question.IsMatch(line) && !Negative.IsMatch(line)).ToArray();
                if (InventoryFact.IsMatch(gameRequestText) ||
                    ClauseText.Matches(gameRequestText).Cast<Match>().Any(clause => GateLead.IsMatch(Prefix.Replace(clause.Value.Trim(), ""))))
                    NativeItemAliases.IsPending(gameRequestText);
                foreach (var direction in CraftStatements())
                {
                    // Resolve alternate native language names off the game thread while the model reads the commission.
                    NativeItemAliases.IsPending(direction.CountedItem ?? direction.Item);
                    break;
                }
                // Start loading Terraria's alternate native item names while
                // the chat transport is still interpreting the player's order.
                foreach (var clause in EffectSourceClauses(null))
                    if (TryReadCountedMining(clause, out var mining) && NativeItemAliases.IsPending(mining.Material)) break;
                if (CanInterpretLocalAction)
                {
                    foreach (Match match in QuestCatch.Matches(raw))
                    {
                        string coast = CoastalFishingLead(match.Index);
                        if (coast == null) continue;
                        int quantity = ReadQuestFishingQuantity(match);
                        if (QuestFishingOcean == null) { QuestFishingOcean = coast; QuestFishingQuantity = quantity; }
                        else if (QuestFishingOcean != coast || QuestFishingQuantity != quantity) QuestFishingQuantity = -1;
                    }
                }
            }

            private static int ReadQuestFishingQuantity(Match target)
            {
                // The quest-fish object is already recognized. Unknown or
                // vague quantity words must not turn it into regular fishing.
                var wording = target.Groups["words"];
                if (wording.Success)
                {
                    string quantity = QuestDate.Replace(wording.Value, "").Trim();
                    if (quantity.Length == 0) return 1;
                    var chinese = QuestCount.Match(quantity);
                    return chinese.Success ? CoinNumber(chinese.Groups["count"].Value) : -1;
                }
                var count = target.Groups["count"];
                return !count.Success || String.Equals(count.Value, "one", StringComparison.OrdinalIgnoreCase) ? 1 : CoinNumber(count.Value);
            }

            // A recent live lookup may resolve an anaphor or an ordinal.
            // This validates the current message's reference separately from
            // the action interpretation, with no dependency on model cue spans.
            internal bool GroundPreviousSite(string evidence, string action, string finish, string ordinal = null)
            {
                if (!GroundSiteIntent(evidence, action, finish) || Use || Recall || Mine || Transfer) return false;
                foreach (Match target in PreviousSiteWords.Matches(raw))
                {
                    if (IsQuoted(target.Index) || IsTextObject(target.Index) ||
                        ordinal != null && ChoiceOrdinal(target) != ordinal) continue;
                    if (ClauseText.Matches(raw).Cast<Match>().Any(clause => clause.Index + clause.Length < target.Index &&
                        BareLocalDirective.IsMatch(RemoveLocalCourtesy(clause.Value)) && !PreviousSiteWords.IsMatch(clause.Value) &&
                        !IsTextClause(RemoveLocalCourtesy(clause.Value)))) continue;
                    return true;
                }
                return false;
            }

            private static string ChoiceOrdinal(Match target) => !target.Groups["ordinal"].Success ? null :
                target.Groups["ordinal"].Value == "一" || target.Groups["ordinal"].Value == "1" ? "first" : "second";

            internal bool NamesPreviousOrdinal => NamesSiteChoice("first") || NamesSiteChoice("second");

            internal bool NamesSiteChoice(string ordinal) => PreviousSiteWords.Matches(raw).Cast<Match>().Any(target =>
                ChoiceOrdinal(target) == ordinal && !IsQuoted(target.Index) && !IsTextObject(target.Index));

            internal string BarePreviousOrdinal => ChoiceOrdinal(BareSiteChoice.Match(raw));

            internal bool MayContinueSite => CanInterpretLocalAction && PreviousSiteWords.IsMatch(raw) &&
                (GroundPreviousSite(null, "stay", null) || GroundPreviousSite(null, "arrive", null));

            internal bool IsPreviousSitePhrase(string label)
            {
                if (!ContainsRaw(label)) return false;
                var match = PreviousSiteWords.Match(label);
                return match.Success && match.Length == label.Length;
            }

            private string LocalClauseLead(int position)
            {
                int start = raw.LastIndexOfAny(LocalClauseStops, position) + 1;
                return raw.Substring(start, position - start);
            }

            private static string RemoveLocalCourtesy(string value) =>
                Prefix.Replace(LocalCourtesy.Replace(Prefix.Replace(value.Trim(), ""), ""), "");

            private static bool IsTextClause(string directive) => TextRequest.IsMatch(directive) || TextNominalEnding.IsMatch(directive);

            private static bool GroundFishingAction(string directive, string cue)
            {
                if (ObserveOrWaitOnly.IsMatch(directive) || ObserveOrWaitOnly.IsMatch(cue)) return false;
                if (FishingVerb.IsMatch(cue)) return true;
                if (ObserveOrWaitCue.IsMatch(directive)) return false;
                return FishingEquipment.IsMatch(cue) && !FishingEquipmentName.IsMatch(cue);
            }

            private static readonly Regex FishingProhibition = new Regex(
                @"^(?:(?:先|也|再|暂时|千万)\s*)*(?:别|不要|不许|不准|不允许|禁止|不能|不必|无需|\bdo not\b|\bdon't\b|\bno\b)\s*(?:(?:再|去|开始|继续)\s*)*(?:" + FishingPrincipalPattern + @")",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

            // Prohibitions come from the current player even when the
            // affirmative-clause reader drops them before interpreting actions.
            internal bool ForbidsFishing => SiteSpeechClauses().Any(FishingProhibition.IsMatch);

            private IEnumerable<string> SiteSpeechClauses()
            {
                // Mask quoted and transformed operands before splitting. The
                // unquoted occurrence in this clause is the evidence, even
                // when the same words appeared in an earlier quote.
                var speech = QuotedClause.Replace(TextObjectFrame.Replace(raw, ""), " ");
                foreach (Match sentence in Sentence.Matches(speech))
                {
                    string statement = RemoveLocalCourtesy(sentence.Value);
                    if (Hypothesis.IsMatch(statement) || statement.EndsWith("?", StringComparison.Ordinal) ||
                        statement.EndsWith("？", StringComparison.Ordinal) || statement.EndsWith("吗。", StringComparison.Ordinal)) continue;
                    foreach (Match part in ClauseText.Matches(statement))
                    {
                        string clause = RemoveLocalCourtesy(part.Value);
                        if (!IsTextClause(clause) && !Narration.IsMatch(clause)) yield return clause;
                    }
                }
            }

            private IEnumerable<string> SiteActionClauses() => SiteSpeechClauses().Where(clause =>
                !ReadOnly.IsMatch(clause) && !Question.IsMatch(clause) && !Advisory.IsMatch(clause) &&
                !NonCommissionEffect.IsMatch(clause) && !SiteAppraisal.IsMatch(clause));

            internal bool GroundsFishingDirective() => !ForbidsFishing && FishingEffectClauses().Any();

            private IEnumerable<string> FishingEffectClauses()
            {
                foreach (var directive in SiteActionClauses())
                {
                    foreach (Match effect in FishingPrincipals.Matches(directive))
                    {
                        if (!GroundFishingAction(directive, effect.Value)) continue;
                        if ((effect.Value == "钓" || effect.Value.Equals("fish", StringComparison.OrdinalIgnoreCase)) &&
                            FishingNominalTail.IsMatch(directive.Substring(effect.Index + effect.Length))) continue;
                        string lead = directive.Substring(0, effect.Index);
                        if (ObserveOrWaitCue.IsMatch(lead) || FishingLocationAsAction.IsMatch(lead)) continue;
                        // Identify the independently named effect, not its word
                        // order relative to a location or a model display label.
                        yield return directive;
                        break;
                    }
                }
            }

            internal string[] FishingProductClauses() => FishingEffectClauses().ToArray();

            private string LocalCueClause(int cueStart)
            {
                int start = raw.LastIndexOfAny(LocalClauseStops, cueStart) + 1;
                int end = raw.IndexOfAny(LocalClauseStops, cueStart);
                return raw.Substring(start, (end < 0 ? raw.Length : end) - start).Trim();
            }

            private bool IsQuoted(int position) => QuotedClause.Matches(raw).Cast<Match>()
                .Any(quote => position >= quote.Index && position < quote.Index + quote.Length);

            private bool IsTextObject(int position) => TextObjectFrame.Matches(raw).Cast<Match>()
                .Any(frame => position >= frame.Index && position < frame.Index + frame.Length);

            internal bool ContainsRaw(string text) => !String.IsNullOrWhiteSpace(text) && raw.IndexOf(text, StringComparison.Ordinal) >= 0;

            // The model proposes the action. Only the current player's own
            // words may ground it, and quoted or text transformation operands
            // never confer permission. A restriction clause is not a veto.
            internal bool GroundGoalSource(string evidence, string cue = null)
            {
                if (IsSocial || clauses.Length == 0 || !String.IsNullOrWhiteSpace(evidence) && !ContainsRaw(evidence)) return false;
                if (!clauses.Any(clause => !ReadOnly.IsMatch(Prefix.Replace(clause, "")) && !Question.IsMatch(clause) &&
                    !Advisory.IsMatch(clause) && !Narration.IsMatch(clause) && !IsTextClause(clause) &&
                    (!QuotedClause.IsMatch(clause) || IsDirectedQuotedObject(clause)))) return false;
                if (String.IsNullOrWhiteSpace(cue) || cue == raw || cue == evidence) return true;
                int position = raw.IndexOf(cue, StringComparison.Ordinal);
                if (evidence != null)
                {
                    int local = evidence.IndexOf(cue, StringComparison.Ordinal);
                    if (local < 0) return false;
                    position = raw.IndexOf(evidence, StringComparison.Ordinal) + local;
                }
                return position >= 0 && !IsQuoted(position) && !IsTextObject(position);
            }

            internal bool GroundsPlayerEffectSource(string evidence) => TryGroundPlayerEffectSource(evidence, out _);
            internal bool DeclinesDeparture => StandDown.IsMatch(raw);

            internal bool GroundsSealedEffect(string effect, string source, CompanionTaskCondition condition,
                bool restriction = false, bool? pauseDirection = null)
            {
                bool stops = effect == "stop_task" || effect == "stop_activity";
                if (IsSocial || !ContainsRaw(source)) return false;
                if (stops && StandDown.IsMatch(raw)) return true;
                bool deferredContinuation = (stops || pauseDirection.HasValue) && AuthoredEffectParts(null).Any(part =>
                    !part.ReadOnly && !part.Prohibited && DeferredTaskContinuation.IsMatch(part.Directive));
                bool? observedPause = null;
                foreach (var part in AuthoredEffectParts(source))
                {
                    if (part.BudgetOnly) continue;
                    string directive = part.Directive;
                    if ((condition != null) != (part.Gate != null) || condition != null && !ConditionMatchesGate(part.Gate, condition)) continue;
                    if (effect == "cease_fire")
                    {
                        if (new ChatAuthority(directive).ExplicitCeaseFire) return true;
                        continue;
                    }
                    if (restriction && part.Prohibited) return true;
                    if (part.ReadOnly) continue;
                    if (pauseDirection.HasValue)
                    {
                        if (part.Prohibited || NegatesTaskControl.IsMatch(part.Original) || NegatesPauseDirection.IsMatch(part.Original)) continue;
                        var hold = PauseIntentCue.Match(directive);
                        var resume = ResumeIntentCue.Match(directive);
                        bool resumesNow = resume.Success && !DeferredResume.IsMatch(directive);
                        if (resumesNow && (!hold.Success || resume.Index > hold.Index)) observedPause = false;
                        else if (hold.Success || deferredContinuation && StopIntentCue.IsMatch(directive)) observedPause = true;
                        continue;
                    }
                    if (stops)
                    {
                        if (StopIntentCue.IsMatch(directive) && !NegatesTaskControl.IsMatch(part.Original) &&
                            (!deferredContinuation || FinalCancellation.IsMatch(directive)) &&
                            (!PauseIntentCue.IsMatch(part.Original) || DefiniteCancellation.IsMatch(directive)) &&
                            !new ChatAuthority(part.Original).ExplicitCeaseFire) return true;
                        continue;
                    }
                    if (!part.Prohibited && (effect != "extract_item" || EffectDirection(directive, ExtractionMention.ToString())))
                        return true;
                }
                return pauseDirection.HasValue && pauseDirection == observedPause;
            }

            private static readonly Regex ExtractionMention = new Regex(@"提炼|萃取|\bextract(?:ion)?\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex StopIntentCue = new Regex(
                @"(?<!暂)停(?:止|掉|了|下)?|取消|结束|作废|撤销|中止|终止|到此为止|算了|不(?:做|继续)了?|别(?:再|继续)?做|\b(?:stop|cancel|abort|end)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex DefiniteCancellation = new Regex(
                @"停掉|停止(?:任务|活动|钓鱼|采矿)|取消|结束|作废|撤销|中止|终止|到此为止|算了|\b(?:cancel|abort|end)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex FinalCancellation = new Regex(
                @"取消|结束|作废|撤销|中止|终止|到此为止|算了|\b(?:cancel|abort|end|abandon)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex PauseIntentCue = new Regex(
                @"暂停|先停|停一(?:停|下|会儿?)|搁|缓一缓|稍后|待会|等.+再|\b(?:pause|hold off|stop (?:briefly|for now))\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex ResumeIntentCue = new Regex(
                @"继续|接着做|恢复|接上|接下来做|\b(?:resume|continue|carry on)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex DeferredResume = new Regex(
                @"等.+(?:再|才能)|回来(?:后|再)|(?:稍后|待会|晚点|下次|之后)\s*(?:再)?(?:继续|接着|恢复)|\b(?:later|after|until|when I)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex DeferredTaskContinuation = new Regex(
                @"(?:等.+(?:再|才能)|回来(?:后|再)|(?:稍后|待会|晚点|下次|之后)\s*(?:再)?)\s*(?:继续|恢复|接着)(?:做|钓鱼|提炼|这(?:个|项)任务|原来的任务)?[吧呀。！!.\s]*$|" +
                @"\b(?:resume|continue|carry on)(?: the (?:task|work))? (?:later|when I (?:get back|return))[.!\s]*$",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex NegatesTaskControl = new Regex(
                @"(?:不要|不用|无需|别|不必|do not\b|don't\b)\s*(?:再\s*)?(?:停|暂停|取消|中止|结束|作废|搁置|stop\b|pause\b|cancel\b)",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex NegatesPauseDirection = new Regex(
                @"(?:不要|不用|无需|不必|不再|禁止|不许|别)\s*(?:再\s*)?(?:继续|接着做|恢复|接上|接下来做|暂停|搁一搁|停一停)|" +
                @"\b(?:do not|don't|never)\s+(?:resume|continue|carry on)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

            private bool TryGroundPlayerEffectSource(string evidence, out string directive)
            {
                directive = null;
                if (String.IsNullOrWhiteSpace(evidence) || !GroundGoalSource(evidence)) return false;
                // One occurrence in one authored clause preserves the clause's
                // role. Stripping a prohibition from the quote cannot make it
                // an affirmative command. A different clause retains its own effect.
                int start = raw.IndexOf(evidence, StringComparison.Ordinal);
                if (start < 0 || raw.IndexOf(evidence, start + 1, StringComparison.Ordinal) >= 0 ||
                    IsQuoted(start) || IsTextObject(start)) return false;
                int end = start + evidence.Length;
                foreach (Match statement in Sentence.Matches(raw))
                {
                    if (statement.Index > start || statement.Index + statement.Length < end) continue;
                    string sentence = statement.Value.Trim();
                    if (sentence.EndsWith("?", StringComparison.Ordinal) || sentence.EndsWith("？", StringComparison.Ordinal) ||
                        sentence.EndsWith("吗", StringComparison.Ordinal) || sentence.EndsWith("吗。", StringComparison.Ordinal) ||
                        Hypothesis.IsMatch(Prefix.Replace(sentence, ""))) return false;
                    foreach (Match clause in ClauseText.Matches(statement.Value))
                    {
                        int position = statement.Index + clause.Index;
                        if (position > start || position + clause.Length < end) continue;
                        string text = Prefix.Replace(clause.Value.Trim(), "");
                        if (Narration.IsMatch(text) || IsTextClause(text) ||
                            QuotedClause.IsMatch(text) && !IsDirectedQuotedObject(text)) return false;
                        // An explicit contrast starts another effect even when
                        // the player omits punctuation. Quoted contrast is still text.
                        int from = 0, to = clause.Length;
                        foreach (Match turn in EffectContrast.Matches(clause.Value))
                        {
                            if (IsQuoted(position + turn.Index)) continue;
                            int after = turn.Index + turn.Length;
                            if (position + after <= start) from = after;
                            else if (position + turn.Index >= end) { to = turn.Index; break; }
                            else return false;
                        }
                        text = Prefix.Replace(clause.Value.Substring(from, to - from).Trim(), "");
                        if (ReadOnly.IsMatch(text) || Question.IsMatch(text) || Negative.IsMatch(text) ||
                            Advisory.IsMatch(text) || EffectProhibition.IsMatch(text)) return false;
                        directive = text;
                        return true;
                    }
                }
                return false;
            }

            // These are player-message facts. Model labels and optional display
            // evidence cannot contribute new native entities or permissions.
            internal IEnumerable<string> SiteSources(bool fishing = false)
            {
                var sources = clauses.Where(clause => !Narration.IsMatch(clause) && !Advisory.IsMatch(clause) &&
                    !IsTextClause(clause)).Select(clause => QuotedClause.Replace(clause, "")).ToArray();
                if (!fishing) return sources;
                // An independent place mentioned in background is not the
                // fishing destination. If the request itself joins a known
                // entity to the effect, prefer that clause. For contextual or
                // idiomatic requests keep the available entity mentions.
                var linked = sources.Where(clause => FishingVerb.IsMatch(clause) &&
                    (SiteBiomes.Any(row => NamesBiome(clause, row)) || NamedChatLiquid(clause) != null)).ToArray();
                return linked.Length == 0 ? sources : linked;
            }

            internal string CoastForSiteAction(string action) => action == "fish" ?
                FishingVerb.Matches(raw).Cast<Match>().Select(cue => CoastalFishingLead(cue.Index)).FirstOrDefault(value => value != null) :
                NamedCoast;

            internal string LocationText => raw;

            internal bool DescribesNativeSite() => SiteSources().Any(clause =>
                SiteBiomes.Any(row => NamesBiome(clause, row)) || NamedChatLiquid(clause) != null ||
                NamesSite(clause, "水") || NamesSite(clause, "pool") || NamesSite(clause, "bank") ||
                NamesSite(clause, "shore") || NamesSite(clause, "pond") || NamesSite(clause, "river") || NamesSite(clause, "lake"));

            internal bool GroundsLocationQuery(string subject) => !IsSocial && (ContainsRaw(subject) ||
                SiteBiomes.Any(biome => NamesBiome(subject ?? "", biome) && NamesBiome(raw, biome)) ||
                NamedChatLiquid(subject ?? "") is string liquid && NamedChatLiquid(raw) == liquid);

            internal bool GroundSiteIntent(string evidence, string action, string finish, bool retainsAcceptedEffect = false)
            {
                if (!GroundGoalSource(evidence)) return false;
                // All writable site intents need the player's own effect.
                // An identified location by itself grants no movement, stay,
                // fishing, or survey with a world-memory write.
                if (!retainsAcceptedEffect && (action != "fish" && GroundsFishingDirective() && MayCommissionFishing ||
                    !GroundsSiteEffect(action))) return false;
                if (finish == "stay" && action != "stay")
                {
                    var sources = SiteSources().ToArray();
                    int lastWait = Array.FindLastIndex(sources, clause => ObserveOrWaitCue.IsMatch(clause));
                    if (lastWait < 0 || sources.Skip(lastWait + 1).Any(clause => TravelEffect.IsMatch(RemoveLocalCourtesy(clause))))
                        return false;
                }
                return true;
            }

            private bool GroundsSiteEffect(string action)
            {
                switch (action)
                {
                    case "fish": return GroundsFishingDirective();
                    case "arrive": return SiteActionClauses().Any(clause => TravelEffect.IsMatch(clause) || IsSiteWait(clause));
                    case "stay": return SiteActionClauses().Any(IsSiteWait);
                    case "survey": return SiteActionClauses().Any(clause => SurveyEffect.IsMatch(clause) &&
                        (TravelEffect.IsMatch(clause) || SurveyOnSite.IsMatch(clause)));
                    default: return false;
                }
            }

            private static bool IsSiteWait(string clause) => WaitEffect.IsMatch(clause) || LocativeWait.IsMatch(clause);

            private static readonly Regex BaitExhausted = new Regex(
                @"(?:没(?:有)?|缺(?:少)?)\s*(?:可用的?)?(?:鱼饵|钓饵|饵)|(?:鱼饵|钓饵|饵料|饵)[^，,。！？]{0,12}(?:用完|用光|耗尽|耗光|见底|没了)|\b(?:out of bait|bait\s+(?:runs out|is gone))\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex FishingOverflow = new Regex(
                @"(?:背包|鱼获|渔获|收获|钓获|\binventory\b|\bcatch\b).*(?:满|装不下|容不下|full|cannot fit)|(?:装不下|容不下).*(?:背包|鱼获|渔获|收获|钓获)",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

            private static readonly Regex FishingEndAction = new Regex(
                @"停|结束|收竿|收线|回来|回到我|\b(?:stop|finish|reel in|return|come back|until)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            private static readonly Regex FishingReturnAction = new Regex(
                @"回来|回到我身边|\b(?:return|come back)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

            // The model chooses the action and ending. Player-origin facts
            // identify the resources that may actually trigger that ending.
            internal string FishingFinishCondition
            {
                get
                {
                    var source = SiteSources().ToArray();
                    bool bait = source.Any(clause => BaitExhausted.IsMatch(clause) && FishingEndAction.IsMatch(clause));
                    bool capacity = source.Any(clause => FishingOverflow.IsMatch(clause) && FishingEndAction.IsMatch(clause));
                    return bait ? (capacity ? "either" : "bait") : capacity ? "inventory" : null;
                }
            }

            internal bool ForbidsWormhole => Sentence.Matches(raw).Cast<Match>().Any(statement =>
                !IsQuoted(statement.Index) && statement.Value.Split('，', ',', '、').Any(clause =>
                    (Negative.IsMatch(clause.Trim()) ||
                        StartsWith(Prefix.Replace(clause.Trim(), ""), "禁用") || StartsWith(Prefix.Replace(clause.Trim(), ""), "停用")) &&
                    (clause.IndexOf("虫洞", StringComparison.Ordinal) >= 0 ||
                        clause.IndexOf("wormhole", StringComparison.OrdinalIgnoreCase) >= 0)));

            private static bool IsDirectedQuotedObject(string clause)
            {
                var quote = QuotedClause.Match(clause);
                return quote.Success && quote.Index > 0 && !Advisory.IsMatch(clause) && !Narration.IsMatch(clause) && !IsTextClause(clause);
            }

            internal string NamedCoast => clauses.Select(ChatOceanDestination).FirstOrDefault(coast => coast != null);

            internal static string ChatOceanDestination(string text)
            {
                if (String.IsNullOrEmpty(text)) return null;
                var match = NamedOcean.Match(text);
                return !match.Success ? null : match.Groups["left"].Success || match.Value[0] == '左' ? "left_ocean" : "right_ocean";
            }
            internal string GameRequestText => gameRequestText;

            internal bool IsSocial => Social.IsMatch(raw);

            private string SurveyHead
            {
                get
                {
                    var tail = SurveyWaitTail.Match(raw);
                    return tail.Success ? raw.Substring(0, tail.Index) : raw;
                }
            }
            internal bool RequestsSurvey => CanInterpretLocalAction && SurveyDirective.IsMatch(SurveyHead);
            internal bool RequestsNearestSurvey => SurveyNearest.IsMatch(SurveyHead);
            internal bool ChoosesNearestPreviousSite => RequestsSurvey && RequestsNearestSurvey ||
                SurveyNearest.Matches(raw).Cast<Match>().Any(near => !IsQuoted(near.Index) && !IsTextObject(near.Index) &&
                TravelEffect.IsMatch(RemoveLocalCourtesy(LocalCueClause(near.Index))) && PreviousSiteWords.IsMatch(LocalCueClause(near.Index)));
            internal bool PointsAtSurveyCandidate => SurveyPointsAtOne.IsMatch(SurveyHead);
            internal bool MayCommissionFishing => CanInterpretLocalAction &&
                (clauses.Any(clause => TravelEffect.IsMatch(RemoveLocalCourtesy(clause)) && FishingVerb.IsMatch(clause)) ||
                 FishingVerb.Matches(raw).Cast<Match>().Any(cue => CoastalFishingLead(cue.Index) != null));

            internal bool MayPresentFieldWork => CanInterpretLocalAction && !Use && !Recall &&
                clauses.Any(clause => TravelEffect.IsMatch(RemoveLocalCourtesy(clause)) && ObserveOrWaitCue.IsMatch(clause));

            internal string FindRequestedStandbySite(Func<string, bool> isWorldSite)
            {
                if (!CanInterpretLocalAction || Use || Recall || Mine || Transfer) return null;
                foreach (Match cue in ObserveOrWaitCue.Matches(raw))
                {
                    if (IsQuoted(cue.Index) || IsTextObject(cue.Index) || !WaitEffect.IsMatch(cue.Value) ||
                        CoastalFishingLead(cue.Index) != null) continue;
                    string clause = RemoveLocalCourtesy(LocalCueClause(cue.Index));
                    if (ReadOnly.IsMatch(clause) || Question.IsMatch(clause) || IsTextClause(clause)) continue;
                    string lead = RemoveLocalCourtesy(LocalClauseLead(cue.Index));
                    if ((TravelEffect.IsMatch(lead) || lead.StartsWith("在", StringComparison.Ordinal)) && isWorldSite(lead)) return lead;
                }
                return null;
            }

            private string CoastalFishingLead(int cue, string subject = null)
            {
                // Only the location immediately governing this fishing cue
                // can name the fixed coast. Background sentences carry no route.
                if (IsQuoted(cue) || IsTextObject(cue)) return null;
                string directive = RemoveLocalCourtesy(LocalCueClause(cue));
                if (ReadOnly.IsMatch(directive) || Question.IsMatch(directive) || IsTextClause(directive)) return null;
                string lead = RemoveLocalCourtesy(LocalClauseLead(cue));
                var coast = NamedOcean.Match(lead);
                if (!coast.Success || subject != null && !String.Equals(subject.Trim(), coast.Value, StringComparison.OrdinalIgnoreCase) ||
                    !SiteLead.IsMatch(lead.Substring(0, coast.Index)) || !SiteLink.IsMatch(lead.Substring(coast.Index + coast.Length))) return null;
                return coast.Groups["left"].Success || coast.Value[0] == '左' ? "left_ocean" : "right_ocean";
            }
            internal string QuestFishingOcean { get; }
            internal int QuestFishingQuantity { get; }
            internal bool RequestsCoastalQuestFishing => QuestFishingOcean != null;
            internal bool RequestsQuestReturn => ReturnsToOwner || WaitAfterReturn || clauses.Any(WorkReturnClause.IsMatch) ||
                Contains("然后回来", "再回来", "然后回到我身边", "then come back", "then return") ||
                SiteSources().Any(clause => FishingReturnAction.IsMatch(clause) &&
                    (BaitExhausted.IsMatch(clause) || FishingOverflow.IsMatch(clause)));
            internal bool RequestsQuestWait => Wait;
            internal bool WaitAfterReturn => Contains("回来等我", "回到我身边等", "come back and wait", "return and wait", "return to me and wait");
            internal bool RequestsReturn => CanInterpretLocalAction && ReturnDirective.IsMatch(raw);

            internal bool GroundsSurvey(string evidence, string cue, string finish, string finishCue, out bool stays)
            {
                var tail = SurveyWaitTail.Match(raw);
                stays = tail.Success;
                evidence = evidence ?? raw;
                if (!RequestsSurvey || !ContainsRaw(evidence)) return false;
                if (!String.IsNullOrWhiteSpace(cue))
                {
                    int index = evidence.IndexOf(cue, StringComparison.OrdinalIgnoreCase);
                    int position = raw.IndexOf(evidence, StringComparison.Ordinal) + index;
                    if (index < 0 || IsQuoted(position) || position + cue.Length > (stays ? tail.Index : raw.Length) && cue != evidence) return false;
                }
                if (finish == null && finishCue == null) return true;
                if (finish == "stay" && finishCue == null) return stays;
                return finish == "stay" && stays && !String.IsNullOrWhiteSpace(finishCue) &&
                    tail.Value.IndexOf(finishCue, StringComparison.OrdinalIgnoreCase) >= 0 && ObserveOrWaitCue.IsMatch(finishCue);
            }

            private bool CanInterpretLocalAction => GroundGoalSource(null);

            internal bool WriteMemory => CanInterpretLocalAction && Starts("记", "保存", "补记", "标记", "记录", "更新", "save", "remember", "record", "update");

            internal int RequestedFishingQuantity()
            {
                var counts = FishingEffectClauses().SelectMany(clause => CatchCount.Matches(clause).Cast<Match>())
                    .Select(match => CoinNumber(match.Groups["count"].Value)).Distinct().Take(2).ToArray();
                return counts.Length == 0 ? 0 : counts.Length == 1 && counts[0] > 0 ? counts[0] : -1;
            }

            internal int FishingLimit(PlayerSemantics player)
            {
                // Distinct grants carry distinct quotas, even when the player
                // repeats the same number for two places. Their native plans
                // must still match the per-effect quantities.
                if (player?.Effects.Count(effect => effect.Effect == "fish_at") > 1)
                    return player.FishingQuantity ?? -1;
                int known = RequestedFishingQuantity();
                return known > 0 ? known : player?.FishingQuantity ?? known;
            }

            internal bool FishingQuantity(int requested, PlayerSemantics player = null) => requested >= 0 && requested == FishingLimit(player);

            internal int? LocalSearchRadius => LocalRadiusPhrase.Matches(raw).Cast<Match>()
                .Where(match => !IsQuoted(match.Index) && !IsTextObject(match.Index) &&
                    !IsTextClause(Prefix.Replace(LocalCueClause(match.Index), "")))
                .Select(match => (int?)CoinNumber(match.Groups["count"].Value)).Min();

            internal bool RequestsStandby => Wait || SiteSources().Any(clause => ObserveOrWaitCue.IsMatch(clause) && !TravelEffect.IsMatch(clause));

            internal bool GroundsSiteRevision => clauses.Any(RevisionEffect.IsMatch) || RequestsStandby;

            private bool Starts(params string[] words) => clauses.Any(clause => words.Any(word => StartsWith(clause, word)));

            private static bool StartsWith(string clause, string word) =>
                clause.StartsWith(word, StringComparison.OrdinalIgnoreCase) &&
                (word[0] > 127 || clause.Length == word.Length || !Char.IsLetterOrDigit(clause[word.Length]));

            private bool Contains(params string[] words) =>
                clauses.Any(clause => words.Any(word => !String.IsNullOrEmpty(word) &&
                    clause.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0));

            internal bool Stop => Starts("停", "取消", "结束", "收线", "stop", "cancel", "end") || StandDown.IsMatch(raw);
            private bool CoastAction(string action) => clauses.Any(clause => Coast.Match(clause).Groups["action"].Value == action);
            private bool Fish => Starts("钓", "fish", "cast", "去钓", "到这里钓") || CoastAction("钓") ||
                Contains("改成钓鱼", "到了就钓", "到了钓", "在这里钓", "在这钓", "开始钓");
            private bool Move => Starts("去", "到", "回", "走", "跟", "带路", "go", "move", "walk", "return", "follow", "come") ||
                Contains("停止后回来", "停下后回来", "完成后回来", "结束后回来", "回来跟我", "回来跟着我");
            private bool Follow => Starts(FollowDirectives) || ReturnsToOwner;
            private bool Wait => Starts("等", "待命", "留在", "站着", "wait", "stay", "stand by") || CoastAction("等") || CoastAction("待命") ||
                Contains("在这里等", "在那里等", "位置等我", "到达后等", "到达后待命", "回来等我");
            private bool Attack => Starts(AttackDirectives);
            internal bool ExplicitCeaseFire => Starts("停火", "cease fire", "hold fire") ||
                Sentence.Matches(gameRequestText).Cast<Match>().Any(statement =>
                {
                    string sentence = statement.Value.Trim();
                    if (sentence.EndsWith("?", StringComparison.Ordinal) || sentence.EndsWith("？", StringComparison.Ordinal) ||
                        Hypothesis.IsMatch(Prefix.Replace(sentence, ""))) return false;
                    return ClauseText.Matches(sentence).Cast<Match>().Any(clause =>
                    {
                        string directive = Prefix.Replace(clause.Value.Trim(), "");
                        if (Question.IsMatch(directive) || QuotedClause.IsMatch(directive)) return false;
                        var prohibit = CeaseFireProhibition.Match(directive);
                        // A negative request to avoid bothering someone does
                        // not give the independent combat-control authority.
                        return prohibit.Success && ProhibitedAttackVerbs.Any(word => StartsWith(prohibit.Groups["action"].Value, word));
                    });
                });
            private bool ClearArea => Contains("清场","clear out") || Contains("怪","敌人","生物") &&
                Contains("清掉","清理","杀了","杀掉","打掉");
            private bool IncludeFriendly => Contains("包括友好","连同友好","连友好","也打友好","including friendly");
            private bool Mine => Starts("挖","采矿","开采","mine","dig") || Move && Contains("挖","采矿","开采") ||
                Starts("用","使用") && Contains("挖掉","挖开","开采") || HasSpatialWork("挖","采矿","开采");
            private bool Prepare => Starts("准备打", "准备挑战", "备战", "prepare for");
            private bool Use => Starts("用", "使用", "喝", "吃", "挥", "丢", "投", "use", "drink", "eat", "swing", "consume") ||
                Contains("连续用", "连续使用");
            private bool Summon => Starts("召唤", "开启事件", "触发", "开血月", "开南瓜月", "summon", "trigger");
            private bool Deliver => Starts("给我", "交给我", "送给我", "give", "deliver") || Contains("成品给我", "成品交给我", "交给我", "带给我");
            private bool Transfer => Deliver || Starts("转移", "搬", "存", "取", "拿", "从", "transfer", "store", "take", "withdraw");
            private bool SpendNearby => Contains("附近箱", "旁边的箱", "附近储存", "nearby chest", "nearby storage");
            internal bool Recall => (Starts("召回", "传送到我", "回我身边", "recall") || Use) && Contains("虫洞", "wormhole");

            private bool GroundsWormholePayment(PlayerSemantics player)
            {
                if (player == null || player.Act == "read" || player.WormholePermission == "forbid") return false;
                foreach (var effect in player.Effects)
                {
                    if (effect.Effect != "recall_to_owner" || effect.Condition != null) continue;
                    string source = effect.Source ?? player.Evidence;
                    if (!ContainsRaw(source)) continue;
                    var payment = WormholePayment.Match(source);
                    if (payment.Success)
                    {
                        // The sealed effect already identifies the action and
                        // destination. Verify just its actual single-bottle
                        // authority in the player's original authored clause.
                        if (payment.NextMatch().Success || !TryGroundPlayerEffectSource(payment.Value, out var clause)) continue;
                        int at = clause.IndexOf(payment.Value, StringComparison.Ordinal);
                        if (at < 0) continue;
                        // A named potion in a permission, recommendation,
                        // or disabled-use directive cannot authorize payment.
                        string lead = clause.Substring(0, at);
                        if (lead.IndexOfAny(PaymentNegation) >= 0 || PermissionOrAdvice.IsMatch(lead) ||
                            NonCommissionEffect.IsMatch(clause) || StartsWith(clause, "取消") || StartsWith(clause, "cancel")) continue;
                        var count = payment.Groups["count"];
                        if (!count.Success || CoinNumber(count.Value) == 1) return true;
                    }
                    else if (GroundsPlayerEffectSource(source))
                    {
                        // Keep established direct recall requests that name
                        // Wormhole as the native method instead of saying use.
                        var original = effect.SourceAuthority ?? new ChatAuthority(source);
                        if (original.Starts("召回", "传送到我", "回我身边", "recall") &&
                            original.Contains("虫洞", "wormhole")) return true;
                    }
                }
                return false;
            }
            internal bool FishActivity => Fish && GroundsFishingDirective() && (!Move || Contains("这里", "这儿", "here")) && !LocalSearchRadius.HasValue;
            internal bool ReferencesHeld => Contains("这件物品", "这件东西", "手里这件", "手上这件", "this item");
            internal bool NamesActorHand => Contains("你手里", "你手上", "你拿着", "you are holding");
            internal bool ReferencesLastShimmer => Contains("上次那个微光", "上次的微光", "之前那个微光", "last shimmer");
            internal bool ReturnsToOwner => Contains("回来跟我","回来跟着我","完成后回来","挖完回来","come back to me","return to me");
            private bool ReturnsAfterWork => CanInterpretLocalAction && clauses.Any(clause => WorkReturnClause.IsMatch(clause));
            internal ChatWorldSite WorldSite;
            internal int SurveyOreType = -1;
            internal bool RefersSurveyedOre => Mine && clauses.Any(IsSurveyOreObject);
            internal bool NamesLocalMiningPlace => Mine && clauses.Any(clause => LocalMiningPlace.IsMatch(clause)) ||
                EffectSourceClauses(null).Any(clause => TryReadCountedMining(clause, out var mining) && mining.Destination != null);
            internal static bool IsSurveyOreObject(string text) => SurveyedOreObject.IsMatch(text);
            internal bool NamesSurveyOre(int tileType) => Mine && ContentSamples.ItemsByType.Values.Any(item => item.createTile == tileType &&
                new[] { Lang.GetItemNameValue(item.type), ItemID.Search.GetName(item.type),
                    Regex.Replace(ItemID.Search.GetName(item.type) ?? "", "(?<=[a-z])(?=[A-Z])", " ") }
                    .Any(name => !String.IsNullOrWhiteSpace(name) && clauses.Any(clause => NamesSite(clause, name))));
            internal string PriorShimmer;
            internal Microsoft.Xna.Framework.Point? PriorShimmerPoint;

            internal string WorkLocation()
            {
                foreach (var clause in clauses)
                {
                    // Counted local work carries a verified origin even when a radius
                    // makes the legacy spatial reader see an apparent named place.
                    if (TryReadCountedMining(clause, out var mining) && mining.Destination != null) continue;
                    var feet = FootprintReference.Match(clause);
                    if (feet.Success && (WholeMiningPredicate.IsMatch(clause) ||
                        MiningVerbWithObject.IsMatch(clause) && WholeMiningObject.IsMatch(clause)))
                        return feet.Groups["owner"].Success ? "我脚下" : "你脚下";
                    var spatial=SpatialWork.Match(clause);
                    if (spatial.Success) return spatial.Groups["site"].Value.Trim().Trim('“','”','"','「','」','『','』');
                    if (feet.Success && clause.IndexOf("挖", StringComparison.Ordinal) >= 0)
                        return feet.Groups["owner"].Success ? "我脚下" : "你脚下";
                }
                // A comma may separate the travel clause from the mining verb.
                if (Mine)
                    foreach (var clause in clauses)
                        if (clause.StartsWith("去",StringComparison.Ordinal) && clause.EndsWith("矿点",StringComparison.Ordinal))
                            return clause.Substring(1).Trim();
                return null;
            }

            private bool HasSpatialWork(params string[] verbs) => clauses.Any(clause=>verbs.Contains(SpatialWork.Match(clause).Groups["verb"].Value));

            private string SpatialPlacementMaterial()
            {
                foreach (var clause in clauses)
                {
                    var spatial=SpatialWork.Match(clause);
                    if (!spatial.Success || !new[]{"放","摆","铺","安放"}.Contains(spatial.Groups["verb"].Value)) continue;
                    return NamedUse.Match(spatial.Groups["object"].Value.Trim()).Groups["name"].Value;
                }
                return null;
            }

            internal void PreparePlacementName()
            {
                string material=SpatialPlacementMaterial();
                if (!String.IsNullOrEmpty(material)) NativeItemAliases.IsPending(material);
            }

            private bool AuthorizedPlacementMaterial(IReadOnlyDictionary<string,object> args)
            {
                string material=SpatialPlacementMaterial();
                return material==null || args.TryGetValue("item_type",out var raw) && raw is int id && NameMatches(id,material);
            }

            internal bool Setting(string label,int value)
            {
                if (value==0) return HasSettingDirective(label,"关闭","关掉","关上","关了","停用","禁用");
                if (label=="生命恢复") return value==2?HasSettingDirective(label,"设为智能","改为智能","切到智能"):
                    HasSettingDirective(label,"设为快速","改为快速","切到快速");
                if (label=="自动存放鱼") return value==2?HasSettingDirective(label,"设为任务鱼","改为任务鱼","只存任务鱼"):
                    HasSettingDirective(label,"设为所有","改为所有","存放所有");
                return HasSettingDirective(label,"开启","打开","启用","设为普通","改为普通");
            }

            private bool HasSettingDirective(string label,params string[] verbs) => clauses.Any(clause =>
                clause.IndexOf(label,StringComparison.Ordinal)>=0 &&
                (StartsWith(clause,"以后") || StartsWith(clause,"把") || StartsWith(clause,label) ||
                 verbs.Any(verb=>StartsWith(clause,verb))) &&
                verbs.Any(verb=>clause.IndexOf(verb,StringComparison.Ordinal)>=0));
            internal bool StandHere => Wait && !Move;

            internal bool Mode(string movement, bool? attack) => (movement == null || movement == "follow" && Follow ||
                movement == "stay" && Wait) && (!attack.HasValue ||
                (attack.Value ? Attack : Stop || Starts("停火", "cease fire", "hold fire")));

            internal bool GroundsFutureFinish(string operation) => operation == "follow_owner" ? Follow :
                operation == "stand_by" && (Wait || clauses.Any(WaitEffect.IsMatch));

            internal bool Item(int type, bool sealedItem = false)
            {
                if (!ContentSamples.ItemsByType.TryGetValue(type, out var item)) return false;
                if (SpawnDestination is string destination)
                {
                    bool named = !Use || NamesSpawnItem(type, destination);
                    return (ItemTeleportKind(type) == ChatItemTeleport.Home || destination == "world" &&
                        ItemTeleportKind(type) == ChatItemTeleport.WorldSpawn) &&
                        (!item.consumable || type == ItemID.RecallPotion || Use && named) && named;
                }
                bool boundName = sealedItem;
                if (!Use && !boundName) return false;
                if (EventLabel(type) != null || type == ItemID.MechdusaSummon) return false;
                // Rare consumables and permanent upgrades need the actual
                // item name, rather than an inferred item or substitute.
                return !IsRareUse(item) || boundName ||
                    Contains(item.Name, ItemID.Search.GetName(type)) ||
                    clauses.Any(clause => NameMatches(type, NamedUse.Match(clause).Groups["name"].Value)) ||
                    type == ItemID.LifeCrystal && Contains("生命水晶", "life crystal") ||
                    type == ItemID.ManaCrystal && Contains("魔力水晶", "mana crystal") ||
                    type == ItemID.LifeFruit && Contains("生命果", "life fruit");
            }

            internal string SpawnDestination
            {
                get
                {
                    string destination = null;
                    foreach (var action in SpawnReturnClauses())
                    {
                        string next = SpawnClauseDestination(action);
                        if (destination != null && destination != next) return null;
                        destination = next;
                    }
                    return destination;
                }
            }

            private static string SpawnClauseDestination(Match action)
            {
                string site = action.Groups["site"].Value;
                return site.StartsWith("世界", StringComparison.Ordinal) || site.StartsWith("world ", StringComparison.OrdinalIgnoreCase)
                    ? "world" : "self";
            }

            private IEnumerable<Match> SpawnReturnClauses()
            {
                foreach (var clause in EffectClauses())
                {
                    var action = SpawnReturnPredicate.Match(clause);
                    if (!action.Success) continue;
                    string follow = clause.Substring(action.Length).Trim().TrimEnd(LocalClauseStops).Trim();
                    if (follow.Length == 0 || WaitEffect.IsMatch(RemoveLocalCourtesy(follow.TrimStart('后')))) yield return action;
                }
            }

            private bool NamesSpawnItem(int type, string destination)
            {
                // The family name describes which real tool to use. Its
                // explicit destination selects the native World Spawn form.
                if (destination == "world" && SpawnReturnClauses().Any(action => SpawnClauseDestination(action) == destination &&
                    ShellphoneFamily.IsMatch(action.Groups["method"].Value.Trim())))
                    return type == ItemID.ShellphoneSpawn;
                return NamedItem(type);
            }

            private bool AuthorizeSpawnInventory(Cost cost)
            {
                if (!SpawnReturnClauses().Any(action => OwnerSpawnInventory.IsMatch(action.Groups["method"].Value))) return true;
                cost.Denial = "你指定的是玩家自己的背包。请先把道具交给队友，队友才能从自己的主背包使用。";
                return false;
            }

            private IEnumerable<string> EffectClauses()
            {
                if (!GroundGoalSource(null)) yield break;
                foreach (var value in clauses)
                {
                    var clause = RemoveLocalCourtesy(value);
                    if (!Narration.IsMatch(clause) && !Advisory.IsMatch(clause) && !IsTextClause(clause) &&
                        !ReadOnly.IsMatch(clause) && !ObserveOrWaitOnly.IsMatch(clause) && !NonCommissionEffect.IsMatch(clause) &&
                        (!QuotedClause.IsMatch(clause) || IsDirectedQuotedObject(clause))) yield return clause;
                }
            }

            private static bool IsRareUse(Item item) => item.consumable && (item.rare >= (int)ItemRarityColor.LightRed4 ||
                item.type == ItemID.LifeCrystal || item.type == ItemID.LifeFruit || item.type == ItemID.ManaCrystal);

            private static bool NameMatches(int type, string name)
            {
                if (String.IsNullOrWhiteSpace(name) || type <= 0 || type >= ItemID.Count) return false;
                name = name.Trim();
                return name == "#" + type.ToString(CultureInfo.InvariantCulture) ||
                    String.Equals(Lang.GetItemNameValue(type), name, StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(ItemID.Search.GetName(type), name, StringComparison.OrdinalIgnoreCase) ||
                    NativeItemAliases.MatchesExact(Lang.GetItemName(type).Key, name) ||
                    type == ItemID.LifeCrystal && String.Equals(name, "生命水晶", StringComparison.Ordinal) ||
                    type == ItemID.ManaCrystal && String.Equals(name, "魔力水晶", StringComparison.Ordinal) ||
                    type == ItemID.LifeFruit && String.Equals(name, "生命果", StringComparison.Ordinal);
            }

            private bool Reserve(Cost cost, string domain, int type, long amount, int cap, int actionAccount = 0)
            {
                // Message-wide grants share a ledger entry. Only a separately
                // checked authored action may supply an account for its own cap.
                var key = (actionAccount, domain, type);
                cost.Items.TryGetValue(key, out long current);
                committed.Items.TryGetValue(key, out long prior);
                if (amount <= 0 || prior + current + amount > cap) return false;
                cost.Items[key] = current + amount;
                return true;
            }

            private int AuthorizedCount(Regex pattern, int type, int fallback = 0)
            {
                int answer = fallback;
                foreach (string clause in clauses)
                {
                    var match = pattern.Match(clause);
                    if (!match.Success || !NameMatches(type, match.Groups["name"].Value)) continue;
                    answer = Math.Max(answer, CoinNumber(match.Groups["count"].Value));
                }
                return answer;
            }

            private IEnumerable<AuthoredEffectPart> ReadAuthoredEffects()
            {
                foreach (Match sentence in Sentence.Matches(raw))
                {
                    string speech = Prefix.Replace(sentence.Value.Trim(), "");
                    var narration = Narration.Match(speech);
                    if (speech.EndsWith("?", StringComparison.Ordinal) || speech.EndsWith("？", StringComparison.Ordinal) ||
                        speech.TrimEnd('。', '.').EndsWith("吗", StringComparison.Ordinal) || ExampleLead.IsMatch(speech) ||
                        narration.Success && narration.Index == 0) continue;
                    (int Start, int End)? pendingGate = null;
                    foreach (Match clause in ClauseText.Matches(sentence.Value))
                    {
                        int position = sentence.Index + clause.Index;
                        string original = clause.Value;
                        string directive = Prefix.Replace(original.TrimStart(), "");
                        position += original.Length - directive.Length;
                        if (IsQuoted(position) || IsTextObject(position) || Narration.IsMatch(directive) ||
                            Question.IsMatch(directive) || IsTextClause(directive)) { pendingGate = null; continue; }
                        var gate = pendingGate;
                        pendingGate = null;
                        bool introducedGate = GateLead.IsMatch(directive);
                        var boundary = (introducedGate ? GateBoundary : TemporalBoundary).Matches(directive).Cast<Match>()
                            .FirstOrDefault(match => !IsQuoted(position + match.Index) &&
                                (introducedGate || InventoryFact.IsMatch(directive.Substring(0, match.Index))));
                        if (boundary != null)
                        {
                            int action = boundary.Index + boundary.Length;
                            gate = (position, position + boundary.Index);
                            directive = directive.Substring(action);
                            position += action;
                            if (directive.TrimEnd(LocalClauseStops).Trim().Length == 0)
                            { pendingGate = gate; continue; }
                        }
                        else if (introducedGate && ExplicitConditionLead.IsMatch(directive))
                        { pendingGate = (position, position + directive.Length); continue; }
                        var connective = EnsuingAction.Match(directive);
                        if (connective.Success && gate != null)
                        { directive = directive.Substring(connective.Length); position += connective.Length; }
                        if (gate != null && PredictedAction.IsMatch(Prefix.Replace(directive.TrimStart(), ""))) continue;

                        int from = 0;
                        bool allowed = true;
                        foreach (Match turn in EffectRoleBoundary.Matches(directive))
                        {
                            if (IsQuoted(position + turn.Index)) continue;
                            if (allowed && turn.Index > from)
                                yield return MakeAuthoredEffect(position + from, position + turn.Index, gate);
                            from = turn.Index + turn.Length;
                            allowed = !turn.Groups["deny"].Success;
                        }
                        if (allowed && from < directive.Length)
                            yield return MakeAuthoredEffect(position + from, position + directive.Length, gate);
                    }
                }
            }

            private AuthoredEffectPart MakeAuthoredEffect(int from, int to, (int Start, int End)? gate)
            {
                string words = raw.Substring(from, to - from).Trim();
                string visible = QuotedClause.Replace(words, quote => new string(' ', quote.Length));
                bool budgetOnly = StandaloneBudget(visible);
                bool readOnly = words.Length == 0 || ReadOnly.IsMatch(words) || Advisory.IsMatch(words) || Narration.IsMatch(words) ||
                    IsTextClause(words) || QuotedClause.IsMatch(words) && !IsDirectedQuotedObject(words);
                // Expense limits can contain a negative expression while still
                // restricting this action. They never qualify as actions themselves.
                var action = BudgetPhrase.Replace(visible, " ");
                bool prohibited = !budgetOnly && (Negative.IsMatch(action) || EffectProhibition.IsMatch(action));
                return new AuthoredEffectPart(from, to, gate, readOnly && !budgetOnly, prohibited, budgetOnly);
            }

            private static bool StandaloneBudget(string visible)
            {
                var match = BudgetPhrase.Match(visible);
                if (!match.Success || match.Index != 0 || NonGrantingBudget.IsMatch(visible)) return false;
                string suffix = visible.Substring(match.Length);
                // A fronted cap can modify a real paid action in the same
                // clause, such as a price ceiling immediately before buying.
                return !DescribesPurchase(suffix) && !DescribesReforge(suffix) && !DescribesNursing(suffix) && !DescribesSale(suffix);
            }

            private IEnumerable<(string Directive, string Original, string Gate, bool ReadOnly, bool Prohibited, int Start, bool BudgetOnly)> AuthoredEffectParts(string source)
            {
                int start = source == null ? 0 : raw.IndexOf(source, StringComparison.Ordinal);
                if (start < 0 || source != null && (raw.IndexOf(source, start + 1, StringComparison.Ordinal) >= 0 ||
                    IsQuoted(start) || IsTextObject(start))) yield break;
                int end = start + (source?.Length ?? raw.Length);
                // The immutable message owns the role spans. Both the seal and
                // subsequent resource decisions use the same roles; clipping to
                // a model's verbatim evidence never drops the role of its context.
                var parts = authoredEffects ?? (authoredEffects = ReadAuthoredEffects().ToArray());
                foreach (var part in parts)
                {
                    int from = Math.Max(start, part.Start), to = Math.Min(end, part.End);
                    if (from >= to || (from != part.Start || to != part.End) &&
                        QuotedClause.Matches(raw).Cast<Match>().Any(quote => quote.Index < to && quote.Index + quote.Length > from &&
                            (quote.Index < from || quote.Index + quote.Length > to))) continue;
                    string action = raw.Substring(from, to - from).Trim();
                    if (action.Length == 0) continue;
                    string gate = part.Gate is ValueTuple<int, int> span ? raw.Substring(span.Item1, span.Item2 - span.Item1) : null;
                    yield return (action, raw.Substring(part.Start, part.End - part.Start).Trim(), gate, part.ReadOnly, part.Prohibited,
                        part.Start, part.BudgetOnly);
                }
            }

            private IEnumerable<string> EffectSourceClauses(string source, CompanionTaskCondition condition = null) =>
                AuthoredEffectParts(source).Where(part => (condition != null) == (part.Gate != null) &&
                    (condition == null || ConditionMatchesGate(part.Gate, condition)) && !part.ReadOnly &&
                    !part.Prohibited && !part.BudgetOnly).Select(part => part.Directive);

            private static bool ConditionMatchesGate(string gate, CompanionTaskCondition condition)
            {
                if (condition == null) return false;
                if (condition.Observation != "has_item") return !InventoryFact.IsMatch(gate);
                int type = (int)condition.Arguments["item_type"];
                int quantity = condition.Arguments.TryGetValue("quantity", out var count) ? (int)count : 1;
                // Native has_item means count >= threshold. A strict lower
                // bound inverts that result; an inclusive upper bound uses
                // the inverse of the next threshold. Equality needs two tests.
                string predicate = QuotedClause.Replace(gate, "");
                bool atMost = AtMostInventoryLimit.IsMatch(predicate);
                bool atLeast = AtLeastInventoryLimit.IsMatch(predicate);
                if (ExactInventoryLimit.IsMatch(predicate) && !atMost && !atLeast) return false;
                bool below = !atMost && !atLeast && BelowInventoryLimit.IsMatch(predicate);
                bool above = !atMost && !atLeast && AboveInventoryLimit.IsMatch(predicate);
                bool absence = InventoryAbsence.IsMatch(predicate);
                if (atMost && atLeast || above && below || absence && (atMost || above || below)) return false;
                int threshold = ItemAmount(type, new[] { gate }, requireCount: false, excludeBudget: false);
                return threshold > 0 && condition.Expected == !(atMost || below || absence) &&
                    quantity == (long)threshold + (atMost || above ? 1 : 0);
            }

            private static bool EffectDirection(string clause, string pattern) => Regex.IsMatch(QuotedClause.Replace(clause, ""), pattern,
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

            private int NamedResourceAmount(int type, Func<string, bool> acceptsClause = null, string source = null,
                bool requireCount = false, CompanionTaskCondition condition = null)
            {
                var directives = EffectSourceClauses(source, condition).Where(clause => acceptsClause == null || acceptsClause(clause)).ToArray();
                int amount = ItemAmount(type, directives, requireCount, predicate: acceptsClause);
                if (amount > 0 || condition?.Observation != "has_item" || !Equals(condition.Arguments["item_type"], type)) return amount;
                // A pronoun may use the unique item identity already verified
                // in its gate. Its number still comes from the action itself.
                var subsets = directives.Select(clause => QuotedClause.Replace(clause, ""))
                    .Where(clause => ExplicitResourceQuantity.Matches(clause).Count == 1)
                    .SelectMany(clause => ReferencedSubset.Matches(clause).Cast<Match>())
                    .Select(match => CoinNumber(match.Groups["count"].Value)).Distinct().Take(2).ToArray();
                return subsets.Length == 1 ? subsets[0] : 0;
            }

            private static int ItemAmount(int type, IEnumerable<string> sources, bool requireCount, bool excludeBudget = true,
                Func<string, bool> predicate = null)
            {
                if (!ContentSamples.ItemsByType.TryGetValue(type, out var item)) return 0;
                var names = new[] { item.Name, ItemID.Search.GetName(type) }.Concat(NativeItemAliases.Names(Lang.GetItemName(type).Key))
                    .Concat(type == ItemID.Wood ? new[] { "木头", "木材" } :
                        type == ItemID.SlushBlock ? new[] { "雪泥" } : Array.Empty<string>())
                    .Where(name => !String.IsNullOrWhiteSpace(name)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                var amounts = new HashSet<int>();
                bool named = false;
                foreach (string source in sources)
                {
                    string instruction = QuotedClause.Replace(source, quote =>
                        names.Contains(quote.Value.Substring(1, quote.Length - 2), StringComparer.OrdinalIgnoreCase) ?
                            " " + quote.Value.Substring(1, quote.Length - 2) + " " : " ");
                    if (excludeBudget) instruction = BudgetPhrase.Replace(instruction, match => match.Groups["coins"].Success ? " " : match.Value);
                    var quantities = ExplicitResourceQuantity.Matches(instruction).Cast<Match>().ToArray();
                    bool mentionsItem = false;
                    var attached = new Dictionary<int, int>();
                    foreach (string name in names)
                    {
                        string pattern = @"(?<![A-Za-z0-9])(?:" + ResourceNumber + @"\s*" + ResourceUnit + @"?\s*)?" +
                            Regex.Escape(name) + "(?![A-Za-z0-9])";
                        foreach (Match mention in Regex.Matches(instruction, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                        {
                            var count = mention.Groups["count"];
                            if (count.Success) attached[count.Index] = CoinNumber(count.Value);
                            int end = mention.Index + mention.Length;
                            var following = ResourceQuantityAfterName.Match(instruction.Substring(end)).Groups["count"];
                            if (following.Success) attached[end + following.Index] = CoinNumber(following.Value);
                            // An object-first instruction may put its own action
                            // between the item and its quantity. A named object
                            // after that quantity belongs to a different operand.
                            if (!count.Success && !following.Success && predicate != null && quantities.Length == 1)
                            {
                                var quantity = quantities[0];
                                if (quantity.Index > end && QuantityClosesOperand.IsMatch(instruction.Substring(quantity.Index + quantity.Length)) &&
                                    predicate(instruction.Substring(end, quantity.Index - end)))
                                    attached[quantity.Groups["count"].Index] = CoinNumber(quantity.Groups["count"].Value);
                            }
                            mentionsItem = true;
                        }
                    }
                    // If the authored action includes another unbound amount,
                    // it needs narrower evidence for its operand before we spend.
                    // An explicit but unbound count never authorizes the default of one.
                    if (quantities
                        .Any(quantity => !attached.ContainsKey(quantity.Groups["count"].Index))) continue;
                    amounts.UnionWith(attached.Values);
                    named |= mentionsItem;
                }
                return amounts.Count == 1 ? amounts.Single() : amounts.Count == 0 && named && !requireCount ? 1 : 0;
            }

            private bool ReserveFishing(IReadOnlyDictionary<string, object> args, Cost cost, int total)
            {
                int requested = args.TryGetValue("quantity", out var count) && count is int quantity ? quantity : 0;
                if (total < 0 || (total == 0 ? requested != 0 : requested <= 0)) return false;
                return Reserve(cost, "fishing", 0, total == 0 ? 1 : requested, Math.Max(1, total));
            }

            internal bool Plan(IReadOnlyList<CompanionTaskStep> steps, out Cost cost, bool declared = false, bool staged = false,
                bool remainingEffect = false, PlayerSemantics player = null, PlayerEffect[][] accounting = null)
            {
                cost = new Cost();
                if ((player == null || player.Effects.Count <= 1) && LocalSearchRadius.HasValue &&
                    (steps.Any(step => step.Operation == "move_to" || step.Operation == "fish_at" && StepText(step.Arguments, "destination") != "site") ||
                    steps.All(step => step.Operation == "stand_by" || step.Operation == "follow_owner")))
                {
                    cost.Denial = ScopedSearchRequired;
                    return false;
                }
                bool mined = false, returned = false;
                bool needsWorkReturn = Mine && ReturnsAfterWork;
                for (int index = 0; index < steps.Count; index++)
                {
                    var step = steps[index];
                    var bound = accounting?[index];
                    // Returning after a separately authorized mining action
                    // grants one normal owner-bound leg, without granting free travel.
                    if (!returned && (mined && needsWorkReturn || RequestsQuestReturn && (declared || Fish || Move)) &&
                        step.Operation == "move_to" && step.Repeat == 1 && step.Each.Count == 0 &&
                        StepText(step.Arguments, "destination") == "owner")
                    { returned = true; continue; }
                    if (step.Each.Count == 0)
                    {
                        if (!Step(step.Operation, step.Arguments, step.Repeat, cost, declared, remainingEffect, player,
                            bound?.FirstOrDefault(), index, 0)) return false;
                    }
                    else for (int iteration = 0; iteration < step.Each.Count; iteration++)
                        if (!Step(step.Operation, MergeTaskArguments(step.Arguments, step.Each[iteration]), 1, cost, declared,
                            remainingEffect, player, bound != null && iteration < bound.Length ? bound[iteration] : null,
                            index, iteration)) return false;
                    mined |= step.Operation == "mine_area";
                }
                if (!staged && !remainingEffect && cost.Items.TryGetValue((0, "fishing", 0), out long plannedCatch) &&
                    plannedCatch != Math.Max(1, FishingLimit(player))) return false;
                if (Mine && steps.Any(step=>step.Operation=="mine_area" || step.Operation=="world_use"))
                {
                    if (!staged && mined && needsWorkReturn && !returned) return false;
                    if (!staged && Contains("在那里等","在那等","留在那里") && steps.Last().Operation!="stand_by") return false;
                    if (!staged && Contains("回来跟我","回来跟着我") && (steps.Count<2 || steps.Last().Operation!="follow_owner" ||
                        steps[steps.Count-2].Operation!="move_to" || !steps[steps.Count-2].Arguments.TryGetValue("destination",out var back) ||
                        (back as string)!="owner")) return false;
                }
                return true;
            }

            internal void Commit(Cost cost)
            {
                foreach (var item in cost.Items)
                {
                    committed.Items.TryGetValue(item.Key, out long count);
                    committed.Items[item.Key] = count + item.Value;
                }
            }

            internal void Release(Cost cost)
            {
                foreach (var item in cost.Items) committed.Items[item.Key] -= item.Value;
            }

            private bool Step(string operation, IReadOnlyDictionary<string, object> args, int repeats, Cost cost, bool declared,
                bool remainingEffect, PlayerSemantics player, PlayerEffect bound, int step, int iteration)
            {
                int actionAccount = 0;
                switch (operation)
                {
                    case "move_to":
                        string destinationKind = StepText(args, "destination");
                        if (destinationKind == "world_spawn")
                            return SpawnDestination == "world" && !Use && Reserve(cost, "spawn travel", 0, repeats, 1);
                        return SpawnDestination == null && (declared || Move || Fish || Prepare) &&
                            (NamedCoast == null || destinationKind == NamedCoast);
                    case "follow_owner": return declared || Follow;
                    case "stand_by": return declared || GroundsFutureFinish("stand_by");
                    case "fish_at": return (remainingEffect || !ForbidsFishing && (player?.FishingEffect == true || GroundsFishingDirective())) && repeats == 1 &&
                        (Flag(args, "quest_fish") ? RequestsCoastalQuestFishing && QuestFishingQuantity == 1 &&
                            StepText(args, "destination") == QuestFishingOcean &&
                            (!args.TryGetValue("quantity", out var questCount) || Equals(questCount, 1)) &&
                            (remainingEffect || Reserve(cost, "quest fishing", 0, 1, 1)) :
                            !RequestsCoastalQuestFishing && (NamedCoast == null || StepText(args, "destination") == NamedCoast) &&
                            (remainingEffect || ReserveFishing(args, cost, FishingLimit(player))));
                    case "investigate_site":
                        string siteFinish = StepText(args, "finish");
                        if (siteFinish == "fish")
                            return (remainingEffect || !ForbidsFishing && (player?.FishingEffect == true || GroundsFishingDirective())) &&
                                !RequestsCoastalQuestFishing && repeats == 1 &&
                                (remainingEffect || ReserveFishing(args, cost, FishingLimit(player)));
                        return declared && (siteFinish == "observe" || player?.Act != null && player.Act != "read");
                    case "attack_npc": return (declared || Attack) && !ClearArea;
                    case "guard": return (Attack && !ClearArea || Sealed("destination")) && RadiusWithin(args,"leash_tiles");
                    case "clear_area":
                        bool clearsTargets = EffectSourceClauses(EffectEvidence("radius"), EffectGrant("radius")?.Condition).Any(clause =>
                            EffectDirection(clause, @"清场|\bclear out\b") ||
                            EffectDirection(clause, @"清掉|清理|杀了|杀掉|打掉|消灭|除掉|解决掉|处理掉|\b(?:defeat|eliminate|kill|remove)\b") &&
                            EffectDirection(clause, @"怪|敌[人怪对军]|生物|\b(?:enemies|monsters|hostiles|mobs|creatures)\b"));
                        return clearsTargets && (ClearArea || Sealed("radius")) && repeats==1 && RadiusWithin(args,"radius",require:true) &&
                            Flag(args,"include_friendly")==IncludeFriendly && Reserve(cost,"area clear",0,1,1);
                    case "cease_fire": return Stop || ExplicitCeaseFire || Sealed();
                    case "recall_to_owner":
                        return SpawnDestination == null && !ForbidsWormhole && GroundsWormholePayment(player) &&
                            Reserve(cost, "recall", 0, repeats, 1);
                    case "return_to_spawn":
                        return SpawnDestination != null && StepText(args, "destination") == SpawnDestination &&
                            AuthorizeSpawnInventory(cost) &&
                            (!args.TryGetValue("item_type", out var spawnMethod) ? !Use :
                                spawnMethod is int requestedItem && Item(requestedItem) && NamesSpawnItem(requestedItem, SpawnDestination)) &&
                            Reserve(cost, "spawn travel", 0, repeats, 1);
                    case "use_item":
                        if (!AuthorizeSpawnInventory(cost) || !args.TryGetValue("item_type", out var item) || !(item is int type)) return false;
                        var useGrant = EffectGrant("item_type");
                        int useAmount = useGrant == null || SpawnDestination != null ? AuthorizedCount(NamedUse, type, 1) :
                            ResourceAmount(type, DescribesItemUse, false);
                        return Item(type, useGrant != null && useAmount > 0) &&
                            (SpawnDestination == null || Reserve(cost, "spawn travel", 0, repeats, 1)) &&
                            Reserve(cost, "use", type, repeats, useAmount, actionAccount);
                    case "summon_duke": return (Summon || Sealed("destination") && Acted(SummonDirection, "destination")) &&
                        Contains("猪鲨", "duke fishron") && Reserve(cost, "event", 0, repeats, 1);
                    case "trigger_event": return (Summon || Sealed("event") && Acted(SummonDirection, "event") ||
                        Sealed("item_type") && Acted(SummonDirection, "item_type")) && Event(args) && Reserve(cost, "event", 0, repeats, 1);
                    case "transfer_item":
                        if (!args.TryGetValue("source", out var source) || !(source is string from) ||
                            !args.TryGetValue("destination", out var destination) || !(destination is string to)) return false;
                        bool sealedTransfer = SealedResource("source", "destination");
                        if (!declared && !Transfer && !sealedTransfer)
                            return Prepare && from.StartsWith("self_", StringComparison.Ordinal) && to == "self_inventory" && PreparationSupply(args);
                        if (from == "owner_inventory" &&
                            (!args.TryGetValue("item_type", out var transferred) || !(transferred is int transferType) ||
                             !args.TryGetValue("amount", out var quantity) || !(quantity is int requested) ||
                             !Reserve(cost, "owner", transferType, (long)repeats * requested, OwnerTakeAmount(transferType))))
                        {
                            cost.Denial = "本条消息没有明确委托取用这一物品或数量。请写明主人背包中的原版物品名和最多可取数量。";
                            return false;
                        }
                        return !from.StartsWith("$", StringComparison.Ordinal) && !to.StartsWith("$", StringComparison.Ordinal) &&
                            (to != "owner_inventory" || Deliver || declared && args.TryGetValue("item_type", out var delivery) &&
                                delivery is int deliveryType && (NamedItem(deliveryType) || sealedTransfer));
                    case "equip_item": return ScopedEquipment(args, equip: true) || SealedEquipment(args, player, equip: true);
                    case "unequip_item": return ScopedEquipment(args, equip: false) || SealedEquipment(args, player, equip: false);
                    case "switch_loadout":
                        return args.TryGetValue("loadout", out var loadout) && loadout is int group &&
                            clauses.Any(clause => (Sealed("loadout") || StartsWith(clause, "切换配装") || StartsWith(clause, "切换到") ||
                                StartsWith(clause, "switch loadout")) && EquipmentGroup(clause) == group);
                    case "craft_item":
                        return (declared || Starts(CraftVerbs) ? ScopedCraft(args, repeats, cost) ||
                            SealedResource() && Acted(@"制作|合成|制造|做(?:出|好)|\b(?:craft|make)\b", "item_type", "amount") &&
                            Reserve(cost, "craft output", (int)args["item_type"], (long)(int)args["amount"] * repeats,
                                ResourceAmount((int)args["item_type"], clause => EffectDirection(clause,
                                    @"制作|合成|制造|做(?:出|好)|\b(?:craft|make)\b"), false), actionAccount) :
                            (Use || Transfer) && Contains("制作", "合成", "craft") || Prepare && PreparationSupply(args)) &&
                            (!args.TryGetValue("allow_nearby", out var nearby) || nearby is bool permitted && (!permitted || SpendNearby));
                    case "buy_item": return (Starts("买", "购买", "buy", "purchase") || Sealed("item_type", "amount", "budget_copper")) &&
                        args.TryGetValue("item_type", out var purchase) && purchase is int purchasedType &&
                        args.TryGetValue("amount", out var purchaseCount) && purchaseCount is int purchaseUnits &&
                        Reserve(cost, "purchase", purchasedType, (long)purchaseUnits * repeats,
                            ResourceAmount(purchasedType, DescribesPurchase, false, "budget_copper"), actionAccount) &&
                        SpendForEffect("item_type", "amount", "budget_copper");
                    case "sell_item":
                        // Sale can permanently remove a companion asset. The
                        // NPC payout does not authorize changing type or selling more.
                        if (!args.TryGetValue("item_type", out var sold) || !(sold is int saleType) ||
                            !args.TryGetValue("amount", out var saleAmount) || !(saleAmount is int sellCount) ||
                            !Reserve(cost, "sale", saleType, (long)sellCount * repeats,
                                ResourceAmount(saleType, DescribesSale, true), actionAccount))
                        {
                            cost.Denial = "本条消息没有明确委托出售这一物品或数量。请写明原版物品名和最多可卖数量。";
                            return false;
                        }
                        return true;
                    case "reforge_item":
                        int attempts = args.TryGetValue("attempts", out var attemptCount) && attemptCount is int rolls ? rolls : 1;
                        int maximum = ReforgeLimit();
                        return args.TryGetValue("item_type", out var reforge) && reforge is int reforgeType &&
                            ResourceAmount(reforgeType, DescribesReforge, false, "budget_copper") > 0 &&
                            Reserve(cost, "reforge", reforgeType, (long)attempts * repeats, maximum, actionAccount) &&
                            SpendForEffect("budget_copper", "item_type");
                    case "nurse_heal": return repeats == 1 &&
                        (Starts("治疗", "找护士", "去找护士", "去护士", "heal", "visit the nurse") || Sealed()) && SpendForEffect();
                    case "turn_in_angler":
                        return Acted(@"交任务鱼|交鱼|交给渔夫|提交.*(?:任务鱼|渔夫)|(?:任务鱼|渔夫).*(?:提交|交付|交上)|\bturn in\b") &&
                            (!args.ContainsKey("npc") || Sealed("npc") || Starts("交任务", "交鱼", "提交", "找渔夫", "turn in") ||
                                Contains("交给渔夫", "提交给渔夫"));
                    case "build_projection": return Starts("建", "施工", "照蓝图", "按蓝图", "build", "construct") ||
                        Sealed("reference") && Acted(@"施工|建造|搭建|照蓝图|按蓝图|\b(?:build|construct)\b", "reference");
                    case "mine_area": return AuthorizedMining(args,repeats,cost,declared,remainingEffect, player, bound);
                    case "world_use":
                        return args.TryGetValue("action",out var action) && action is string verb &&
                            (verb != "mine" || !HasCountedMiningDirective()) &&
                            (World(verb) || Sealed("action", "target") && EffectSourceClauses(EffectEvidence("action", "target"))
                                .Any(clause => DescribesWorldEdit(clause, verb))) &&
                            (verb!="place_tile" && verb!="place_wall" || AuthorizedPlacementMaterial(args)) &&
                            Reserve(cost,"world edit",0,repeats,RequestedNumber(WorkCount,1));
                    case "open_container":
                        return (Starts("打开", "开袋", "开匣", "拆袋", "open") || Sealed("item_type", "amount")) &&
                            args.TryGetValue("item_type", out var container) && container is int containerType &&
                            args.TryGetValue("amount", out var number) && number is int count &&
                            Reserve(cost, "container", containerType, (long)count * repeats,
                                ResourceAmount(containerType, DescribesContainerOpen, false), actionAccount) &&
                            (!args.TryGetValue("allow_key", out var key) || key is bool useKey && (!useKey || Contains("钥匙", "key")));
                    case "extract_item": return Sealed("target", "item_type", "amount") &&
                        Reserve(cost, operation, (int)args["item_type"], (long)(int)args["amount"] * repeats,
                            ResourceAmount((int)args["item_type"], clause => EffectDirection(clause, ExtractionMention.ToString()), false, "target"),
                            actionAccount);
                    case "shimmer_item": return AuthorizedShimmer(args,repeats,cost,
                        Sealed("target", "item_type", "amount") || ReferencesHeld && Sealed("target", "amount", "held_at_send"),
                        EffectEvidence("target"), EffectGrant("target")?.Condition);
                    case "use_furniture":
                        string furnitureAction = StepText(args, "action");
                        return furnitureAction == "stand" ?
                            (Starts("起身", "stand up") || Sealed("action")) &&
                            Acted(@"起身|站(?:起|起来)|离(?:开|了)(?:座位|椅子|凳子|床)|从.+(?:下来|起来)|下床|\b(?:stand up|get up|rise|leave (?:the|your) seat)\b", "action") :
                            Starts("坐", "睡", "设置床", "sit", "sleep", "set spawn") || Sealed("action", "target");
                    case "catch_critter": return declared || Starts("捕捉", "捉", "抓", "catch");
                    case "query_sites": case "observe_tiles": case "observe_npcs": case "observe_destinations":
                    case "has_item": case "shop_quote": case "craft_availability": case "resource_sources": case "event_status":
                    case "housing_status": case "observe_blueprints": case "observe_settings": return declared;
                    default: return false;
                }

                bool Sealed(params string[] fields) => player?.Binds(operation, args, repeats, fields) == true;
                PlayerEffect EffectGrant(params string[] fields) => bound ?? player?.BoundEffect(operation, args, repeats, fields) ??
                    (player?.Effects.Count == 1 ? player.BoundEffect(operation, args, repeats) : null);
                string EffectEvidence(params string[] fields) => EffectGrant(fields)?.Source ?? player?.Evidence;
                string ResourceGrantSource(params string[] fields) => EffectEvidence(fields.Concat(new[] { "item_type", "amount" }).ToArray());
                int OwnerTakeAmount(int type)
                {
                    if (player == null) return AuthorizedCount(OwnerTake, type);
                    var grant = EffectGrant("item_type", "amount", "source", "destination");
                    if (grant == null) return 0;
                    string source = grant.Source ?? player.Evidence;
                    return AuthoredActionAccount(DescribesOwnerTake, source, grant.Condition) == 0 ? 0 :
                        NamedResourceAmount(type, DescribesOwnerTake, source, requireCount: true, condition: grant.Condition);
                }
                int ReforgeLimit()
                {
                    var effect = EffectGrant("item_type", "budget_copper");
                    var counts = EffectSourceClauses(effect?.Source ?? player?.Evidence, effect?.Condition).Where(DescribesReforge)
                        .SelectMany(clause => ReforgeAttempts.Matches(QuotedClause.Replace(clause, "")).Cast<Match>())
                        .Select(row => row.Groups["one"].Success ? 1 : CoinNumber(row.Groups["count"].Value)).Distinct().Take(2).ToArray();
                    return counts.Length == 1 ? counts[0] : counts.Length == 0 ? 1 : 0;
                }
                int ResourceAmount(int type, Func<string, bool> direction, bool requireCount, params string[] fields)
                {
                    var resourceGrant = EffectGrant(fields.Concat(new[] { "item_type", "amount" }).ToArray());
                    var source = resourceGrant?.Source ?? player?.Evidence;
                    var gate = resourceGrant?.Condition;
                    if (resourceGrant != null && !BindActionAccount(resourceGrant, direction)) return 0;
                    return NamedResourceAmount(type, direction, source, requireCount, gate);
                }
                bool BindActionAccount(PlayerEffect effect, Func<string, bool> direction)
                {
                    actionAccount = AuthoredActionAccount(direction, effect?.Source ?? player?.Evidence, effect?.Condition);
                    return actionAccount != 0;
                }
                bool SpendForEffect(params string[] fields)
                {
                    var effect = EffectGrant(fields);
                    if (!TryReadPaymentLimit(operation, effect, effect?.Source ?? player?.Evidence, out var payment) ||
                        (actionAccount != 0 && payment.ActionAccount != actionAccount)) return false;
                    if (operation == "nurse_heal")
                    {
                        // Only one visit per authored effect, not a license to
                        // repeat an uncapped charge whenever the body is hurt.
                        if (!Reserve(cost, "nurse visit", 0, 1, 1, payment.ActionAccount)) return false;
                    }
                    else if (!args.TryGetValue("budget_copper", out var proposed) || !(proposed is int ceiling) || ceiling < 0 ||
                        (payment.LocalCap >= 0 && ceiling > payment.LocalCap)) return false;
                    cost.Payments[(step, iteration)] = payment;
                    return true;
                }
                bool Acted(string pattern, params string[] fields) => pattern != null &&
                    EffectSourceClauses(EffectEvidence(fields), EffectGrant(fields)?.Condition).Any(clause => EffectDirection(clause, pattern));
                bool SealedResource(params string[] fields) =>
                    Sealed(fields.Concat(new[] { "item_type", "amount" }).ToArray()) &&
                    args.TryGetValue("item_type", out var resource) && resource is int resourceType &&
                    args.TryGetValue("amount", out var units) && units is int requestedUnits &&
                    (long)requestedUnits * repeats <= NamedResourceAmount(resourceType, source: ResourceGrantSource(fields));
            }

            private static bool Flag(IReadOnlyDictionary<string,object> args,string name) =>
                args.TryGetValue(name,out var value) && value is bool flag && flag;

            private bool AuthorizedShimmer(IReadOnlyDictionary<string,object> args,int repeats,Cost cost, bool sealedEffect,
                string source, CompanionTaskCondition condition)
            {
                bool implicitPool = Move && Contains("微光");
                bool Deposits(string clause) => DescribesShimmer(clause) || implicitPool &&
                    EffectDirection(clause, @"(?:丢|投|放)进去|处理这件|\b(?:put|throw|drop).+\bin(?:side|to)?\b");
                if (repeats!=1 || !(sealedEffect || Starts("微光","投入微光","丢进微光","shimmer") ||
                    implicitPool && EffectSourceClauses(source, condition).Any(Deposits)) ||
                    !args.TryGetValue("item_type",out var item) || !(item is int type) ||
                    !args.TryGetValue("amount",out var raw) || !(raw is int count)) return false;
                if (ReferencesHeld) return count==1 && Flag(args,"held_at_send") &&
                    EffectSourceClauses(source, condition).Any(Deposits) && Reserve(cost,"held shimmer",0,1,1);
                return !Flag(args,"held_at_send") && Reserve(cost,"shimmer",type,count,
                    NamedResourceAmount(type, Deposits, source, condition: condition));
            }

            private int RequestedNumber(Regex pattern,int fallback)
            {
                foreach(string clause in clauses)
                {
                    var match=pattern.Match(clause);
                    if (match.Success) return CoinNumber(match.Groups["count"].Value);
                }
                return fallback;
            }

            private bool RadiusWithin(IReadOnlyDictionary<string,object> args,string name,bool require=false)
            {
                int radius=RequestedNumber(RadiusPhrase,-1);
                return args.TryGetValue(name,out var raw) ? raw is int requested && (radius<0 ? !require && requested<=18 : requested==radius) :
                    radius<0 && !require;
            }

            private bool NamedItem(int type) => type > 0 && type < ItemID.Count &&
                Contains(Lang.GetItemNameValue(type), ItemID.Search.GetName(type), type == ItemID.CopperOre ? "铜矿" : null);

            internal bool NamesMethod(CompanionTaskStep step) =>
                step.Arguments.TryGetValue("item_type", out var value) && value is int type && NamedItem(type);

            internal bool NamesSpawnMethod => Use;

            private static readonly string[] EquipWords = { "装上", "装备", "换上", "equip" };
            private static readonly string[] UnequipWords = { "卸下", "unequip" };
            private static readonly Regex LoadoutNumber = new Regex(@"第?\s*(?<group>[123一二三])\s*(?:组|套)|配装\s*(?:第\s*)?(?<group>[123一二三])|\bloadout\s+(?<group>[123])\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            private static readonly Regex EquipmentSlot = new Regex(@"^(?:装备|护甲|armor\s+)?(?:槽位?|slot)\s*(?<slot>[0-9]{1,2})$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            private static readonly Regex EquipmentSlotMention = new Regex(@"(?:槽位?|\bslot)\s*(?<slot>[0-9]{1,2})\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            private static int EquipmentGroup(string directive)
            {
                var match = LoadoutNumber.Match(directive);
                return match.Success ? CoinNumber(match.Groups["group"].Value) - 1 : -1;
            }

            private bool ScopedEquipment(IReadOnlyDictionary<string, object> args, bool equip)
            {
                var verbs = equip ? EquipWords : UnequipWords;
                bool explicitEquipment = false;
                foreach (string clause in clauses)
                {
                    string verb = verbs.FirstOrDefault(word => StartsWith(clause, word));
                    if (verb == null) continue;
                    explicitEquipment = true;
                    string item = ObjectName(clause.Substring(verb.Length).TrimEnd(LocalClauseStops));
                    int group = EquipmentGroup(item);
                    if (group >= 0)
                    {
                        if (!equip || !args.TryGetValue("loadout", out var loadout) || !Equals(loadout, group)) continue;
                        item = ObjectName(item.Substring(0, LoadoutNumber.Match(item).Index).TrimEnd('到', '在'));
                    }
                    var slot = EquipmentSlot.Match(item);
                    if (!equip && (!args.TryGetValue("area", out var area) || Equals(area, "armor")) &&
                        args.TryGetValue("slot", out var chosen) && chosen is int index &&
                        (slot.Success && Int32.TryParse(slot.Groups["slot"].Value, out int namedSlot) && namedSlot == index ||
                         index == 0 && (item == "头盔" || String.Equals(item, "helmet", StringComparison.OrdinalIgnoreCase))))
                        return true;
                    if (args.TryGetValue("item_type", out var value) && value is int type && NameMatches(type, item)) return true;
                }
                // General combat preparation may choose appropriate equipment, but it grants no removal or loadout switch.
                return equip && !explicitEquipment && Prepare;
            }

            private bool SealedEquipment(IReadOnlyDictionary<string, object> args, PlayerSemantics player, bool equip)
            {
                if (player?.Binds(equip ? "equip_item" : "unequip_item", args, 1, args.Keys.ToArray()) != true) return false;
                if (args.TryGetValue("loadout", out var loadout) && !clauses.Any(clause => Equals(EquipmentGroup(clause), loadout)))
                    return false;
                if (equip) return args.TryGetValue("item_type", out var item) && item is int type && NamedResourceAmount(type) > 0;
                if (!args.TryGetValue("slot", out var selected) || !(selected is int slot)) return false;
                return clauses.Any(clause => EquipmentSlotMention.Matches(clause).Cast<Match>()
                    .Any(match => Int32.TryParse(match.Groups["slot"].Value, out int namedSlot) && slot == namedSlot)) ||
                    slot == 0 && (!args.TryGetValue("area", out var area) || Equals(area, "armor")) && Contains("头盔", "helmet");
            }

            private static readonly string[] CraftVerbs = { "制作", "合成", "制造", "做", "craft", "make" };

            private IEnumerable<(string Item, string CountedItem, int Amount)> CraftStatements()
            {
                foreach (string clause in clauses)
                {
                    string verb = CraftVerbs.FirstOrDefault(word => StartsWith(clause, word));
                    if (verb == null) continue;
                    string item = clause.Substring(verb.Length).Trim().TrimEnd(LocalClauseStops);
                    int then = item.IndexOf("然后", StringComparison.Ordinal);
                    if (then > 0) item = item.Substring(0, then).TrimEnd();
                    var count = NamedUse.Match(item);
                    yield return count.Success && count.Index == 0
                        ? (ObjectName(item), ObjectName(count.Groups["name"].Value), CoinNumber(count.Groups["count"].Value))
                        : (ObjectName(item), null, 0);
                }
            }

            private static string ObjectName(string text) =>
                text.Trim().Trim('"', '\'', '“', '”', '‘', '’', '「', '」', '『', '』', '`');

            private bool ScopedCraft(IReadOnlyDictionary<string, object> args, int repeats, Cost cost)
            {
                if (!args.TryGetValue("item_type", out var item) || !(item is int type) ||
                    !args.TryGetValue("amount", out var units) || !(units is int amount)) return false;
                var directions = CraftStatements().ToArray();
                if (directions.Length == 0) return NamedItem(type) || Prepare && PreparationSupply(args);
                if (directions.Any(direction => NameMatches(type, direction.Item))) return true;
                int requested = directions.Where(direction => NameMatches(type, direction.CountedItem))
                    .Select(direction => direction.Amount).DefaultIfEmpty().Max();
                return requested > 0 && Reserve(cost, "craft output", type, (long)amount * repeats, requested);
            }

            // Only the original complete plan is checked for the full quantity. A subsequent
            // native phase or recovery can legitimately complete just its outstanding share.
            internal bool CompletesCraftRequirements(IReadOnlyList<CompanionTaskStep> plan, Cost cost)
            {
                var directions = CraftStatements().Where(direction => direction.Amount > 0).ToArray();
                if (directions.Length == 0) return true;
                var products = plan.Where(step => step.Operation == "craft_item")
                    .SelectMany(step => step.Each.Count == 0 ? new[] { step.Arguments } :
                        step.Each.Select(binding => MergeTaskArguments(step.Arguments, binding)))
                    .Select(args => args.TryGetValue("item_type", out var value) && value is int type ? type : 0)
                    .Where(type => type > 0).Distinct().ToArray();
                foreach (var direction in directions)
                {
                    // A name can start with a number without specifying a count (e.g. a timer).
                    if (products.Any(type => NameMatches(type, direction.Item))) continue;
                    if (!products.Any(type => NameMatches(type, direction.CountedItem) &&
                        cost.Items.Where(item => item.Key.Domain == "craft output" && item.Key.Item == type)
                            .Sum(item => item.Value) >= direction.Amount)) return false;
                }
                return true;
            }

            private bool AuthorizedMining(IReadOnlyDictionary<string,object> args,int repeats,Cost cost,bool declared,bool remainingEffect,
                PlayerSemantics player, PlayerEffect bound)
            {
                if (repeats!=1 || !args.TryGetValue("tile_type",out var tile) || !(tile is int tileType)) return false;
                bool collect=args.TryGetValue("mode",out var mode) && (mode as string)=="collect";
                bool all = StepText(args, "extent") == "all";
                if (all)
                {
                    string destination = StepText(args, "destination");
                    string scopeRef = StepText(args, "scope_evidence");
                    string materialRef = StepText(args, "material_evidence");
                    string effectRef = StepText(args, "effect_evidence");
                    if ((destination != "here" && destination != "companion") || collect || args.ContainsKey("amount") ||
                        !GroundWholeMiningEffect(args, destination, tileType, scopeRef, materialRef, effectRef))
                    {
                        cost.Denial = "请确认要全部挖除的方块和局部范围。脚下按发话时站位附近处理，较大的区域请给出不超过 12 格的半径。";
                        return false;
                    }
                    return Reserve(cost, "whole local area", tileType, 1, 1);
                }
                if (!collect)
                    return AuthorizeCountedMining(args, tileType, cost, remainingEffect, player, bound);

                string source = bound?.Source ?? player?.Evidence;
                bool countedDirective = HasCountedMiningDirective();
                var collection = countedDirective && !HasCountedMiningDirective(source) ? bound?.SourceAuthority : this;
                if (collection == null) return false;
                int requested = collection.RequestedNumber(WorkCount,1);
                if (!declared && !collection.Mine || !args.TryGetValue("amount",out var raw) || !(raw is int amount) ||
                    (remainingEffect ? amount > requested : amount != requested)) return false;
                bool bringsDrops = collection.Contains("带回","拿到","收集","入包","捡起","collect the drops","pick up the drops");
                bool wantsBlocks=CountedMiningVerb.IsMatch(UnquotedMiningText(collection.raw)) && !bringsDrops;
                if (wantsBlocks) return false;
                if (!args.TryGetValue("product_type",out var item) || !(item is int product) ||
                    !MiningProductMatches(tileType,product) || tileType != SurveyOreType && !collection.Contains(Lang.GetItemNameValue(product),
                        ItemID.Search.GetName(product), product==ItemID.CopperOre ? "铜矿" : null)) return false;
                // Asking to take the drops can accompany a destructive
                // directive. Changing the accounting mode cannot widen it.
                if (countedDirective && collection == this)
                {
                    if (!bringsDrops) return false;
                    if (!AuthorizeCountedMining(args, tileType, cost, remainingEffect, player, bound)) return false;
                    if (cost.CountedCollections == null)
                        cost.CountedCollections = new List<(int, string, string, int, bool)>();
                    cost.CountedCollections.Add(CountedCollectionScope(tileType, args));
                    return true;
                }
                return Reserve(cost,"world edit",0,amount,amount) &&
                    (!args.TryGetValue("radius",out var radius) || radius is int r && r<=collection.RequestedNumber(RadiusPhrase,8));
            }

            private sealed class CountedMiningEffect
            {
                internal string Material, Destination, NamedPlace;
                internal int Amount;
                internal int? Radius;
                internal bool Footprint;
            }

            private const string CountedMiningDenied =
                "挖除方案须与这次指定的原版方块、数量和范围一致。请确认要挖的方块以及从哪里起算。";

            private bool AuthorizeCountedMining(IReadOnlyDictionary<string, object> args, int tileType, Cost cost,
                bool remainingEffect, PlayerSemantics player, PlayerEffect bound)
            {
                cost.Denial = CountedMiningDenied;
                if (!args.TryGetValue("amount", out var rawAmount) || !(rawAmount is int amount)) return false;
                string destination = StepText(args, "destination");
                bool hasRadius = args.TryGetValue("radius", out var radius);
                var matching = new List<(int Account, int Amount)>();
                foreach (var part in AuthoredEffectParts(bound?.Source ?? player?.Evidence))
                {
                    if (part.ReadOnly || part.Prohibited || part.BudgetOnly ||
                        (bound?.Condition != null) != (part.Gate != null) ||
                        part.Gate != null && !ConditionMatchesGate(part.Gate, bound.Condition) ||
                        !TryReadCountedMining(part.Original, out var effect)) continue;
                    if (remainingEffect ? amount > effect.Amount : amount != effect.Amount) continue;
                    if (effect.Destination != null && destination != effect.Destination ||
                        effect.NamedPlace != null && !String.Equals(effect.NamedPlace, WorkLocation(), StringComparison.Ordinal) ||
                        effect.NamedPlace == null && effect.Destination == null && WorldSite != null ||
                        effect.Radius.HasValue && (!hasRadius || !Equals(radius, effect.Radius.Value)) ||
                        !effect.Radius.HasValue && hasRadius && (!(radius is int tiles) || tiles > 8) ||
                        effect.Footprint != CountedMiningFootprint(args)) continue;
                    // A separate range fragment cannot become the legacy default.
                    // A different complete mining directive owns its own range.
                    if (HasUnboundMiningRange(part.Start)) continue;
                    if (effect.Destination == null && effect.NamedPlace == null && IsSurveyOreObject(effect.Material) ?
                        SurveyOreType != tileType : !NamesCountedMiningTile(effect.Material, tileType)) continue;
                    // Book the original clause rather than a model evidence ID
                    // so alternatives and partial retries share the authored cap.
                    matching.Add((part.Start + 1, effect.Amount));
                }
                if (matching.Count != 1) return false;
                var authorized = matching[0];
                if (!Reserve(cost, "counted terrain break", tileType, amount, authorized.Amount, authorized.Account)) return false;
                cost.Denial = Denied;
                return true;
            }

            private bool HasCountedMiningDirective(string source = null) => AuthoredEffectParts(source).Any(part =>
            {
                string text = UnquotedMiningText(part.Original);
                return !part.ReadOnly && !part.Prohibited && CountedMiningVerb.IsMatch(text) &&
                    (CountedMiningQuantityCue.IsMatch(text) || CountedMiningScopeCue.IsMatch(text));
            });

            private bool HasUnboundMiningRange(int actionStart)
            {
                var parts = AuthoredEffectParts(null).ToArray();
                int action = Array.FindIndex(parts, part => part.Start == actionStart);
                if (action < 0) return false;
                // A comma can separate the player's own range or point
                // from the work it limits. Do not borrow it into a plan or
                // silently discard it in favor of a different default.
                return action > 0 && IsDetachedRange(action - 1, action - 1) ||
                    action + 1 < parts.Length && IsDetachedRange(action + 1, action);

                bool IsDetachedRange(int scopeIndex, int firstIndex)
                {
                    var scope = parts[scopeIndex];
                    if (scope.ReadOnly || scope.Prohibited || scope.BudgetOnly || scope.Gate != parts[action].Gate) return false;
                    int end = parts[firstIndex].Start + parts[firstIndex].Original.Length;
                    string between = raw.Substring(end, parts[firstIndex + 1].Start - end).Trim();
                    if (between.Length == 0 || ",，、".IndexOf(between[0]) < 0 ||
                        Prefix.Replace(between.Substring(1).TrimStart(), "").Length != 0) return false;
                    string words = UnquotedMiningText(scope.Original).TrimEnd(LocalClauseStops);
                    var range = CountedMiningLocalArea.Match(words);
                    if (!range.Success) range = LocalRadiusPhrase.Match(words);
                    return range.Success && MiningRangeLead.IsMatch(words.Substring(0, range.Index)) &&
                        MiningRangeEnd.IsMatch(words.Substring(range.Index + range.Length));
                }
            }

            private static string UnquotedMiningText(string text) =>
                QuotedClause.Replace(text, quote => new string(' ', quote.Length));

            internal static bool CountedMiningFootprint(IReadOnlyDictionary<string, object> args) =>
                !args.ContainsKey("radius") && StepText(args, "scope_evidence") is string evidence &&
                FootprintReference.Match(evidence) is Match match && match.Success && match.Length == evidence.Length;

            internal static (int, string, string, int, bool) CountedCollectionScope(int tileType,
                IReadOnlyDictionary<string, object> args) =>
                (tileType, StepText(args, "destination"), StepText(args, "reference"), ChatSiteRadius(args), CountedMiningFootprint(args));

            private static bool TryReadCountedMining(string directive, out CountedMiningEffect effect)
            {
                effect = null;
                string clause = RemoveLocalCourtesy(directive).Trim();
                string visible = UnquotedMiningText(clause);
                var verbs = CountedMiningVerb.Matches(visible);
                if (verbs.Count != 1 || WholeMiningPredicate.IsMatch(visible) || WholeMiningObject.IsMatch(visible)) return false;
                var verb = verbs[0];
                string lead = clause.Substring(0, verb.Index).Trim();
                string operand = clause.Substring(verb.Index + verb.Length).Trim();
                var spatial = SpatialWork.Match(clause);
                string namedPlace = null;
                var areas = CountedMiningLocalArea.Matches(visible).Cast<Match>().Where(area =>
                    // A bare 附近 must be a separate locative, not the end
                    // of a different person's or object's named location.
                    !area.Groups["nearby"].Success || visible.Substring(0, area.Index).TrimEnd() is string prefix &&
                    (prefix.Length == 0 || "在从到去".IndexOf(prefix[prefix.Length - 1]) >= 0 ||
                        area.Index >= verb.Index + verb.Length &&
                        String.IsNullOrWhiteSpace(visible.Substring(verb.Index + verb.Length, area.Index - verb.Index - verb.Length))))
                    .ToArray();
                if (areas.Length > 1) return false;
                var areaMatch = areas.SingleOrDefault();
                string destination = null;
                int? radius = null;
                bool footprint = false;
                if (areaMatch != null)
                {
                    var count = areaMatch.Groups["count"];
                    radius = count.Success ? CoinNumber(count.Value) : (int?)null;
                    if (radius.HasValue && (radius.Value < 1 || radius.Value > 12)) return false;
                    var feet = areaMatch.Groups["feet"];
                    destination = areaMatch.Groups["owner"].Success ? "here" : "companion";
                    footprint = feet.Success && !radius.HasValue;
                    if (areaMatch.Index < verb.Index)
                        lead = clause.Substring(0, areaMatch.Index) +
                            clause.Substring(areaMatch.Index + areaMatch.Length, verb.Index - areaMatch.Index - areaMatch.Length);
                    else
                        operand = clause.Substring(verb.Index + verb.Length, areaMatch.Index - verb.Index - verb.Length) +
                            clause.Substring(areaMatch.Index + areaMatch.Length);
                    if (areaMatch.Index >= verb.Index) operand = Regex.Replace(operand, @"^\s*(?:在|从|位于)\s*", "");
                    if (!count.Success && LocalRadiusPhrase.IsMatch(visible) ||
                        count.Success && LocalRadiusPhrase.IsMatch(visible.Remove(areaMatch.Index, areaMatch.Length))) return false;
                }
                else if (spatial.Success && spatial.Groups["verb"].Index == verb.Index)
                {
                    namedPlace = spatial.Groups["site"].Value.Trim().Trim('“', '”', '"', '「', '」', '『', '』');
                    lead = "";
                }
                if (CountedMiningScopeCue.IsMatch(UnquotedMiningText(lead + " " + operand)) ||
                    namedPlace != null && (LocalRadiusPhrase.IsMatch(namedPlace) || CountedMiningScopeCue.IsMatch(namedPlace))) return false;
                // A verb can follow its 把/将 object. Any other unrecognized
                // prefix could be an unverified location or another action.
                lead = lead.Trim();
                if (areaMatch != null)
                    lead = Regex.Replace(lead, @"^(?:(?:在|从|到|去|位于|内|的|先|就)\s*)+", "");
                if (lead.StartsWith("把", StringComparison.Ordinal) || lead.StartsWith("将", StringComparison.Ordinal))
                {
                    if (!MiningActionEnd.IsMatch(operand)) return false;
                    operand = lead.Substring(1);
                }
                else if (lead.Length != 0) return false;
                var material = CountedMiningObject.Match(MiningDropPurpose.Replace(operand, "").Trim());
                if (!material.Success || material.Groups["count"].Captures.Count > 1) return false;
                string name = ObjectName(material.Groups["object"].Value);
                if (String.IsNullOrWhiteSpace(name)) return false;
                int amount = material.Groups["count"].Success ? CoinNumber(material.Groups["count"].Value) : 1;
                if (amount <= 0) return false;
                effect = new CountedMiningEffect { Material = name, Amount = amount, Destination = destination,
                    NamedPlace = namedPlace, Radius = radius, Footprint = footprint };
                return true;
            }

            private static bool NamesCountedMiningTile(string name, int tileType)
            {
                string singular = Regex.Replace(name, @"\b(block|tile)s$", "$1", MiningWords);
                return ContentSamples.ItemsByType.Values.Any(item => item.createTile == tileType &&
                    (NameMatches(item.type, name) || singular != name && NameMatches(item.type, singular)));
            }

            // The operation, full quantity, native material and region must
            // converge in the same player directive. Evidence fields can
            // point out words, but neither a reference nor plan registration
            // can authorize a different predicate or a larger footprint.
            private bool GroundWholeMiningEffect(IReadOnlyDictionary<string, object> args, string destination,
                int tileType, string scopeRef, string materialRef, string effectRef)
            {
                foreach (var clause in EffectClauses())
                {
                    var effect = WholeMiningPredicate.Match(clause);
                    if (!effect.Success && WholeMiningObject.IsMatch(clause))
                        effect = MiningVerbWithObject.Match(clause);
                    if (!effect.Success || QuotedClause.Matches(clause).Cast<Match>().Any(quote =>
                        effect.Index >= quote.Index && effect.Index < quote.Index + quote.Length)) continue;
                    int citedAt = effectRef == null ? effect.Index : clause.IndexOf(effectRef, StringComparison.OrdinalIgnoreCase);
                    if (citedAt < 0 || effectRef != null && (citedAt >= effect.Index + effect.Length ||
                        citedAt + effectRef.Length <= effect.Index)) continue;
                    var existingScope = FootprintReference.Match(clause);
                    var radius = LocalRadiusPhrase.Match(clause);
                    if (effect.Index != 0 && !clause.StartsWith("把", StringComparison.Ordinal) && !clause.StartsWith("将", StringComparison.Ordinal))
                    {
                        var origin = existingScope.Success ? existingScope : radius;
                        int end = origin.Index + origin.Length;
                        if (!origin.Success || end > effect.Index ||
                            !clause.StartsWith("在", StringComparison.Ordinal) && !clause.StartsWith("从", StringComparison.Ordinal)) continue;
                        string link = clause.Substring(end, effect.Index - end).Trim();
                        if (!LocativeActionLink.IsMatch(link) && !link.StartsWith("把", StringComparison.Ordinal) &&
                            !link.StartsWith("将", StringComparison.Ordinal)) continue;
                    }
                    if (WorkCount.IsMatch(LocalRadiusPhrase.Replace(clause, ""))) continue;
                    string lead = clause.Substring(0, effect.Index), tail = clause.Substring(effect.Index + effect.Length);
                    bool objectFirst = lead.IndexOf('把') >= 0 || lead.IndexOf('将') >= 0;
                    if (objectFirst && !MiningActionEnd.IsMatch(tail)) continue;
                    string directObject = objectFirst ? lead : tail;
                    directObject = FootprintReference.Replace(LocalRadiusPhrase.Replace(directObject, ""), "");
                    if (!ContentSamples.ItemsByType.Values.Any(item => item.createTile == tileType &&
                        (materialRef == null ? new[] { Lang.GetItemNameValue(item.type), ItemID.Search.GetName(item.type) }
                            .Any(name => NamesMiningObject(directObject, name)) :
                            NameMatches(item.type, materialRef) && NamesMiningObject(directObject, materialRef)))) continue;
                    if (args.TryGetValue("radius", out var requested))
                    {
                        if (!radius.Success || !Equals(requested, CoinNumber(radius.Groups["count"].Value))) continue;
                    }
                    else if (radius.Success || !existingScope.Success) continue;
                    if (scopeRef != null && (!clueNamed(clause, scopeRef) ||
                        !FootprintReference.IsMatch(scopeRef) && !LocalRadiusPhrase.IsMatch(scopeRef))) continue;
                    string anchor = existingScope.Groups["owner"].Success || radius.Success &&
                        (clause.Contains("我周围") || clause.Contains("以我为中心")) ? "here" : "companion";
                    if (anchor == destination) return true;
                }
                return false;

                bool clueNamed(string line, string label) => line.IndexOf(label, StringComparison.OrdinalIgnoreCase) >= 0;
            }

            // A material used to locate another object grants no authority
            // over that material. Require it to be the noun of the affected
            // object after removing the separately verified footprint.
            private static bool NamesMiningObject(string directObject, string name)
            {
                if (String.IsNullOrWhiteSpace(name)) return false;
                int index = directObject.IndexOf(name, StringComparison.OrdinalIgnoreCase);
                return index >= 0 && MiningObjectLead.IsMatch(directObject.Substring(0, index)) &&
                    MiningObjectEnd.IsMatch(directObject.Substring(index + name.Length));
            }

            private bool NamedWithoutCount(int type) => clauses.Any(clause => new[] { "打开", "开袋", "开匣", "拆袋", "open" }
                .Any(prefix => StartsWith(clause, prefix) && NameMatches(type, clause.Substring(prefix.Length).Trim().TrimEnd('。', '.'))));

            private static bool PreparationSupply(IReadOnlyDictionary<string, object> args) =>
                args.TryGetValue("item_type", out var value) && value is int type &&
                ContentSamples.ItemsByType.TryGetValue(type, out var item) && item.rare < (int)ItemRarityColor.LightRed4 &&
                EventLabel(type) == null && (item.healLife > 0 || item.healMana > 0 || item.ammo > 0);

            private bool Event(IReadOnlyDictionary<string, object> args)
            {
                if (args.TryGetValue("event", out var natural))
                    return natural is string name && (name == "martian" && Contains("火星", "martian") ||
                        name == "empress" && Contains("光之女皇", "光女", "empress"));
                return args.TryGetValue("item_type", out var item) && item is int type &&
                    EventLabel(type) is string label && Contains(label, ItemID.Search.GetName(type));
            }

            private const string SummonDirection = @"召唤|触发|开启(?:事件|入侵)|\b(?:summon|trigger|start the event)\b";

            private static bool DescribesWorldEdit(string clause, string action)
            {
                var label = WorldActions.FirstOrDefault(entry => entry.Id == action).Label;
                if (label == null) return false;
                string words = QuotedClause.Replace(clause, "");
                return label.Split('、').Any(name => words.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            private bool World(string action)
            {
                switch (action)
                {
                    case "mine": return Mine;
                    case "axe": return Starts("砍","伐","cut") || Move && Contains("砍树","伐木");
                    case "hammer": return Starts("敲","锤","hammer");
                    case "remove_wall": return Starts("拆墙","拆这段墙","敲墙","去掉墙","remove wall");
                    case "place_tile": case "place_wall":
                        return Starts("放", "摆", "铺", "建", "搭", "place", "build", "lay") || HasSpatialWork("放","摆","铺","安放");
                    case "paint_tile": case "paint_wall": case "coat_tile": case "coat_wall":
                        return Starts("涂", "染", "上漆", "paint", "coat");
                    case "scrape_tile": case "scrape_wall": return Starts("刮", "去漆", "scrape");
                    case "place_wire": case "place_actuator": return Starts("布线", "接线", "安装制动器", "wire", "install actuator");
                    case "cut_wire": return Starts("剪线", "剪电线", "拆线路", "cut wire");
                    case "actuate": case "switch": return Starts("拨", "拉开关", "启动制动器", "flip", "actuate", "toggle");
                    case "liquid": return Starts("倒水", "舀", "排水", "灌", "倒熔岩", "倒蜂蜜", "pour", "drain", "fill");
                    default: return false;
                }
            }

            private int AuthoredActionAccount(Func<string, bool> direction, string source, CompanionTaskCondition gate)
            {
                var accounts = AuthoredEffectParts(source).Where(part => !part.ReadOnly && !part.Prohibited && !part.BudgetOnly &&
                    (gate != null) == (part.Gate != null) && (gate == null || ConditionMatchesGate(part.Gate, gate)) &&
                    direction(part.Directive) && direction(part.Original)).Select(part => part.Start + 1).Distinct().Take(2).ToArray();
                return accounts.Length == 1 ? accounts[0] : 0;
            }

            private int WholeOrderBudget => budget ?? (budget = ReadBudget(AuthoredEffectParts(null)
                .Where(part => part.Gate == null && !part.ReadOnly && !part.Prohibited).Select(part => part.Directive), whole: true)).Value;

            internal bool TryReadPaymentLimit(string operation, PlayerEffect effect, string source, out PaymentLimit limit)
            {
                limit = default;
                Func<string, bool> direction;
                switch (operation)
                {
                    case "buy_item": direction = DescribesPurchase; break;
                    case "reforge_item": direction = DescribesReforge; break;
                    case "nurse_heal": direction = DescribesNursing; break;
                    default: return false;
                }
                int account = AuthoredActionAccount(direction, source, effect?.Condition);
                if (account == 0) return false;
                int order = WholeOrderBudget;
                if (order == UnresolvedBudget) return false;
                // The authored visit supplies authority to buy one complete
                // native treatment. Only an explicit order-wide ceiling still
                // limits it; the actual debit remains in that order's ledger.
                if (operation == "nurse_heal")
                {
                    limit = new PaymentLimit(account, NoBudget);
                    return true;
                }
                int local = ReadEffectBudget(account, effect?.Condition);
                if (local == UnresolvedBudget || (local == NoBudget && order == NoBudget)) return false;
                limit = new PaymentLimit(account, local);
                return true;
            }

            // A ceiling is permission to pay, never a quote or a debit. The
            // original commission owns settled payments through every stage.
            internal bool HasWholeOrderBudget => WholeOrderBudget != NoBudget;
            internal long OrderCopperRemaining => CopperRemaining(WholeOrderBudget, paidCopper);
            internal long ActionCopperRemaining(PaymentLimit limit) => CopperRemaining(limit.LocalCap,
                paidByAction.TryGetValue(limit.ActionAccount, out long amount) ? amount : 0L);
            internal long RemainingCopper(PaymentLimit limit) => Math.Min(OrderCopperRemaining, ActionCopperRemaining(limit));

            internal void RecordCopper(PaymentLimit limit, long actual)
            {
                if (actual <= 0) return;
                paidCopper += actual;
                paidByAction.TryGetValue(limit.ActionAccount, out long amount);
                paidByAction[limit.ActionAccount] = amount + actual;
            }

            private static long CopperRemaining(int cap, long paid) => cap == NoBudget ? Int64.MaxValue : Math.Max(0L, cap - paid);

            private int ReadEffectBudget(int account, CompanionTaskCondition condition)
            {
                var spans = AuthoredEffectParts(null).ToArray();
                int start = Array.FindIndex(spans, part => part.Start + 1 == account);
                if (start < 0)
                {
                    var payable = spans.Where(part => !part.ReadOnly && !part.Prohibited && !part.BudgetOnly && part.Gate == null &&
                        (DescribesPurchase(part.Directive) || DescribesReforge(part.Directive) ||
                            DescribesNursing(part.Directive))).Take(2).ToArray();
                    if (payable.Length != 1) return NoBudget;
                    start = Array.FindIndex(spans, part => part.Start == payable[0].Start);
                }
                var action = spans[start];
                if (action.ReadOnly || action.Prohibited || (condition != null) != (action.Gate != null) ||
                    condition != null && !ConditionMatchesGate(action.Gate, condition)) return NoBudget;
                var budgetWords = new List<string> { action.Directive };
                // A trailing standalone cap modifies the nearest authored
                // purchase/service. A different action starts a different account.
                for (int next = start + 1; next < spans.Length; next++)
                {
                    var clause = spans[next];
                    if (clause.ReadOnly || clause.Prohibited || clause.Gate != null || !clause.BudgetOnly) break;
                    budgetWords.Add(clause.Directive);
                }
                return ReadBudget(budgetWords, whole: false);
            }

            private static int ReadBudget(IEnumerable<string> words, bool whole)
            {
                int cap = NoBudget;
                // A limit with an unresolved amount cannot be treated as
                // permission to fall back to some other part of the message.
                foreach (string clause in words.Select(text => QuotedClause.Replace(text, " ")))
                {
                    if (NonGrantingBudget.IsMatch(clause)) continue;
                    foreach (Match amount in BudgetPhrase.Matches(clause))
                    {
                        if (amount.Groups["whole"].Success != whole) continue;
                        var coinsText = amount.Groups["coins"];
                        if (!coinsText.Success) return UnresolvedBudget;
                        long total = 0;
                        foreach (Match coins in Currency.Matches(coinsText.Value))
                        {
                            int number = CoinNumber(coins.Groups[1].Value);
                            if (number < 0) return UnresolvedBudget;
                            string unit = coins.Groups[2].Value.ToLowerInvariant();
                            total += (long)number * (unit.StartsWith("铂", StringComparison.Ordinal) || unit == "platinum" ? 1000000 :
                                unit.StartsWith("金", StringComparison.Ordinal) || unit == "gold" ? 10000 :
                                unit.StartsWith("银", StringComparison.Ordinal) || unit == "silver" ? 100 : 1);
                        }
                        if (total > Int32.MaxValue) return UnresolvedBudget;
                        cap = cap == NoBudget ? (int)total : Math.Min(cap, (int)total);
                    }
                }
                return cap;
            }

            private static int CoinNumber(string value)
            {
                if (Int32.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number)) return number;
                const string digits = "零一二三四五六七八九";
                int total = 0, digit = 0;
                foreach (char character in value)
                {
                    if (character == '十' || character == '百' || character == '千')
                    { total += Math.Max(1, digit) * (character == '十' ? 10 : character == '百' ? 100 : 1000); digit = 0; }
                    else
                    {
                        digit = character == '两' ? 2 : digits.IndexOf(character);
                        if (digit < 0) return -1;
                    }
                }
                return total + digit;
            }
        }
    }
}
