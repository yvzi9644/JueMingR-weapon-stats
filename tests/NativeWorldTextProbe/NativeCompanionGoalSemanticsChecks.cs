using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using JueMingR.Features.Llm;
using JueMingR.Features.MapMarkers;
using JueMingR.Infrastructure.Llm;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Llm;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.NetModules;
using Terraria.ID;
using Terraria.Net;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionGoalSemanticsChecks
    {
        private const string ProviderUnavailable = "[fixture HTTP 503]";

        internal static void Run(object context)
        {
            string followup = Environment.GetEnvironmentVariable("JUEMINGR_COMPANION_GOAL_FOLLOWUP");
            if (followup == "work-control")
            {
                NativeCompanionTaskControlChecks.Run(context);
                return;
            }
            PrepareWorld();
            var host = Get(context, "Companions");
            var archive = Get(host, "profiles");
            NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return (bool)Get(archive, "Ready"); });
            const int source = 46, exit = 65, floor = 73, pylonRow = floor - 4, pool = 82;
            const int westWater = 56, westWidth = 20, eastWater = 108, eastWidth = 16, namedFloor = 98;
            bool compareOldSiteStay = Environment.GetEnvironmentVariable("JUEMINGR_SITE_STAY_COMPARE_378") == "1";
            Main.maxTilesX = Main.maxTilesY = 160;
            Main.rightWorld = Main.bottomWorld = 160 * 16;
            Main.Map = new Terraria.Map.WorldMap(160, 160);
            Main.PylonSystem = new TeleportPylonsSystem();
            Main.worldSurface = pylonRow - 12;
            if (NetManager.Instance.GetModule<NetTeleportPylonModule>() == null) NetManager.Instance.Register<NetTeleportPylonModule>();
            var player = Main.LocalPlayer;
            using (var scene = new NativeCompanionVerticalFollowChecks.Scenario(host, archive, player, "改法验证",
                source * 16 + 8, floor, () =>
                {
                    for (int x = 40; x <= 104; x++) NativeToolsChecks.Tile(x, floor, TileID.Stone);
                    for (int x = pool; x < pool + 5; x++)
                        for (int y = floor - 3; y < floor; y++)
                        {
                            Main.tile[x, y].liquid = 255;
                            Main.tile[x, y].liquidType(3);
                        }
                    if (!compareOldSiteStay)
                    {
                        for (int x = 40; x <= 130; x++) NativeToolsChecks.Tile(x, namedFloor, TileID.Stone);
                        foreach (int x in Enumerable.Range(westWater, westWidth).Concat(Enumerable.Range(eastWater, eastWidth)))
                        {
                            Main.tile[x, namedFloor].ClearEverything();
                            for (int y = namedFloor; y < namedFloor + 6; y++)
                            {
                                Main.tile[x, y].liquid = 255;
                                Main.tile[x, y].liquidType(0);
                            }
                            NativeToolsChecks.Tile(x, namedFloor + 6, TileID.Stone);
                        }
                    }
                }))
            {
                var profile = (CompanionProfile)Get(scene.Actor, "Profile");
                Guid profileId = profile.Id;
                var presets = LlmPresetCatalog.Load();
                var preset = presets.Single(row => row.Id == "deepseek_official_chat");
                var options = new LlmConnectionSettings
                {
                    PresetId = preset.Id, Protocol = preset.Protocol, BaseUrl = preset.BaseUrl, InferencePath = preset.InferencePath,
                    AuthMode = preset.AuthMode, DisplayName = "本地协议夹具", Model = "fixture-model",
                    CredentialKind = preset.CredentialKinds[0],
                    Stream = false, GameActionsEnabled = true, InputBudget = 22000, MaxModelTurns = 12, MaxToolCalls = 18
                };
                var connectionId = Guid.NewGuid();
                var secretVersion = Guid.NewGuid();
                var store = new NativeCompanionChatChecks.Store
                    { Configuration = new LlmStoredConfiguration { Enabled = true, DefaultId = connectionId } };
                store.Configuration.Secrets.Add(secretVersion, new LlmConnectionSecrets("isolated-fixture-token", "", ""));
                store.Configuration.Connections.Add(connectionId, new LlmStoredConnection(connectionId, options, secretVersion));
                var response = new Queue<Func<string, string>>();
                Func<string, string> continuationFixture = null;
                Exception fixtureFailure = null;
                using (var transport = new LlmHttpTransport(_ => new LocalResponse(body =>
                {
                    try
                    {
                        if ((followup == "goal-lifecycle" || followup == "goal-continuation" || followup == "combat-takeover" ||
                            followup == "trade-accounts" || followup == "trade-targets") &&
                            body.Contains("\"role\":\"user\",\"content\":\"本机事件："))
                            return Volatile.Read(ref continuationFixture)?.Invoke(body) ?? Text("等待玩家选择交通办法。");
                        Func<string, string> exchange;
                        lock (response) exchange = response.Dequeue();
                        return exchange(body);
                    }
                    catch (Exception failure) { lock (response) fixtureFailure = failure; throw; }
                })))
                {
                    var connections = new LlmConnections(presets, store, transport);
                    Call(host, "ConfigureChat", connections, transport, store);
                    object View() => Call(host, "GetChat", profile.OwnerId, profileId);
                    void PumpUntil(Func<bool> check) => NativeQuickItemChecks.Until(() => { Call(host, "PumpChat"); return check(); });
                    void Send(string text, params Func<string, string>[] provider) => SendPending(text, null, provider);
                    void SendPending(string text, Action whilePending, params Func<string, string>[] provider)
                    {
                        lock (response) foreach (var step in provider) response.Enqueue(step);
                        var send = new object[] { profile.OwnerId, profileId, text, null };
                        Require((bool)Call(host, "SendChat", send), "production chat accepts " + text + " " + send[3]);
                        whilePending?.Invoke();
                        PumpUntil(() => !(bool)Get(View(), "IsRunning"));
                        lock (response)
                        {
                            if (fixtureFailure != null) throw new InvalidOperationException("Fixture exchange failed: " + text, fixtureFailure);
                            Require(response.Count == 0, "production request consumed all expected exchanges: " + text +
                                " (left=" + response.Count + ")");
                        }
                    }
                    CompanionTaskSnapshot TaskView() => (CompanionTaskSnapshot)GetOptional(View(), "Task");
                    PumpUntil(() => (bool)Get(View(), "CanSend"));

                    const string weather = "天气真好";
                    Send(weather,
                        body =>
                        {
                            Require(body.Contains("\"name\":\"interpret_player_request\"") && !body.Contains("\"name\":\"start_local_task\""),
                                "semantic transport has no action tool");
                            return Turn(Use("read", "interpret_player_request", Fields(("act", "read"))),
                                Use("same-group", "start_local_task", Fields(("operation", "stand_by"))));
                        },
                        body => Turn(Use("false-declaration", "interpret_goal", Fields(("intent", "plan"), ("subject", weather), ("evidence", weather),
                            ("requirements", new[] { Fields(("id", "fake"), ("steps", new[] { Fields(("operation", "stand_by")) })) })))),
                        body =>
                        {
                            Require(body.Contains("player_semantics"), "false plan rejected by the sealed read interpretation");
                            return Text("今天天气不错。");
                        });
                    Require(TaskView() == null, "unrequested native stand-by never entered the ledger");
                    var honest = (LlmChatProgress)Get(View(), "Progress");
                    Require(honest.Exchanges[0].Completion.StructuredCalls == 2 && honest.Exchanges[0].Dispatched == 1 &&
                        honest.Exchanges[1].Refused == 1 && !honest.Exchanges.Any(exchange => exchange.HostAdmitted),
                        "production diagnostics distinguish structured calls, refused host plans, and task admission");
                    const string staleRevision = "把它改成走陆路。";
                    string InvalidRevision() => Turn(Use(Guid.NewGuid().ToString("N"), "interpret_player_request",
                        Fields(("act", "revise"), ("evidence", staleRevision), ("travel", "walk"))));
                    Send(staleRevision,
                        _ => InvalidRevision(),
                        body =>
                        {
                            Require(body.Contains("semantic_revision_state"), "missing current goal has a precise revision-state reason");
                            return InvalidRevision();
                        },
                        _ => InvalidRevision(),
                        body =>
                        {
                            Require(body.Contains("\"tool_choice\":\"none\""), "repeating the same rejection stops tools despite new call IDs");
                            return Text("当前没有可改的目标。");
                        });
                    Require(TaskView() == null, "a stale revision never admits native work");

                    var ledger = (System.Collections.IDictionary)Get(host, "taskLedger");
                    object Grant(string effect, params (string Key, object Value)[] scope) =>
                        Fields(("effect", effect), ("scope", Fields(scope)));
                    string Meaning(string raw, params object[] grants) => Turn(Use("scoped-meaning", "interpret_player_request",
                        Fields(("act", "commission"), ("evidence", raw), ("effects", grants))));
                    object Task(string id, params object[] steps) => Use(id, "start_local_task", Fields(("title", id), ("steps", steps)));
                    object Fish(int quantity) => Fields(("operation", "fish_at"),
                        ("arguments", Fields(("destination", "here"), ("quantity", quantity))));
                    if (followup == "trade-language")
                    {
                        CheckTradeLanguage(host, profile, scene, SendPending, TaskView);
                        return;
                    }
                    if (followup == "trade-accounts")
                    {
                        CheckTradeAccounts(host, scene, SendPending, TaskView, handler => Volatile.Write(ref continuationFixture, handler));
                        return;
                    }
                    if (followup == "trade-targets")
                    {
                        CheckTradeTargets(host, scene, SendPending, TaskView);
                        return;
                    }
                    if (followup == "combat-takeover")
                    {
                        CheckCombatTakeover(host, profile, scene, SendPending, TaskView,
                            handler => Volatile.Write(ref continuationFixture, handler));
                        return;
                    }
                    if (followup == "goal-lifecycle" || followup == "goal-continuation")
                    {
                        CheckGoalLifecycle(host, profile, player, scene, source, exit, floor, SendPending, TaskView,
                            followup == "goal-continuation" ? handler => Volatile.Write(ref continuationFixture, handler) :
                                (Action<Func<string, string>>)null);
                        return;
                    }
                    CheckObservationArbitration();

                    void CheckObservationArbitration()
                    {
                        var actor = scene.Body;
                        var priorInventory = actor.inventory.Take(37).ToArray();
                        int priorLife = actor.statLife, priorMaximum = actor.statLifeMax;
                        int type = ItemID.LifeCrystal;
                        const string request = "用一颗生命水晶。";
                        string typeFilter = "#" + type;
                        string localized = Lang.GetItemNameValue(type);
                        string stableName = ItemID.Search.GetName(type);
                        actor.statLifeMax = 100;
                        for (int slot = 0; slot <= 36; slot++) actor.inventory[slot] = new Item(type);
                        try
                        {
                            object Inventory(string id, string filter, int offset = 0, string kind = "observe") => Use(id, "find_game",
                                Fields(("kind", kind), ("operation", "query_inventory"),
                                    ("arguments", Fields(("filter", filter), ("offset", offset)))));
                            object Has(string id, int item) => Use(id, "find_game", Fields(("kind", "observe"),
                                ("operation", "has_item"), ("arguments", Fields(("item_type", item)))));
                            object UseSlot(string input, int slot)
                            {
                                var slotSource = Regex.Matches(input, "槽 " + slot + @" · [^\r\n]{0,100}?source=([0-9a-f]{32})")
                                    .Cast<Match>().LastOrDefault();
                                Require(slotSource != null, "use the actual available source for slot " + slot);
                                return Use("apply", "start_local_task", Fields(("operation", "use_item_once"),
                                    ("arguments", Fields(("source", slotSource.Groups[1].Value)))));
                            }
                            string Commission() => Meaning(request, Grant("use_item", ("item_type", type), ("quantity", 1)));
                            bool TextOnly(string wire) => wire.Contains("\"tool_choice\":\"none\"");
                            bool Advertised(string wire, string name)
                            {
                                int toolsAt = wire.LastIndexOf("\"tools\":[", StringComparison.Ordinal);
                                return toolsAt >= 0 && wire.IndexOf("\"name\":\"" + name + "\"", toolsAt, StringComparison.Ordinal) >= 0;
                            }

                            Send(request,
                                _ => Commission(),
                                _ => Turn(Has("wood", ItemID.Wood)),
                                _ => Turn(Has("stone", ItemID.StoneBlock)),
                                _ => Turn(Has("dirt", ItemID.DirtBlock)),
                                input =>
                                {
                                    Require(!TextOnly(input) && Advertised(input, "find_game"),
                                        "three original observations with the same count remain distinct by actual item");
                                    return Turn(Inventory("page-1", typeFilter));
                                },
                                _ => Turn(Inventory("page-2", typeFilter, 12)),
                                _ => Turn(Inventory("page-3", typeFilter, 24)),
                                input =>
                                {
                                    Require(!TextOnly(input) && Advertised(input, "find_game"),
                                        "three equal public inventory summaries leave the ordinary tools available");
                                    return Turn(UseSlot(input, 24));
                                },
                                _ => Text("已受理使用。"));
                            for (int tick = 0; tick < 200 && TaskView()?.IsActive == true; tick++) scene.StepOwner(Vector2.Zero);
                            Require(actor.statLifeMax == 120 && actor.inventory[24].IsAir && actor.inventory[0].stack == 1,
                                "the third page's source selects and consumes the exact observed original slot");

                            Send("看看生命水晶。", _ => Turn(Use("read-only", "interpret_player_request", Fields(("act", "read")))),
                                _ => Turn(Inventory("first", typeFilter)),
                                _ => Turn(Inventory("localized-alias", localized, kind: "tool")),
                                _ => Turn(Inventory("stable-alias", stableName)),
                                input =>
                                {
                                    Require(TextOnly(input), "same original slots across parameter and wrapper aliases close a read-only run");
                                    return Text("已查看当前物品。");
                                });

                            Send(request, _ => Commission(),
                                _ => Turn(Inventory("first", typeFilter)),
                                _ => Turn(Inventory("localized-alias", localized, kind: "tool")),
                                _ => Turn(Inventory("stable-alias", stableName)),
                                input =>
                                {
                                    Require(!TextOnly(input) && Advertised(input, "start_local_task") && !Advertised(input, "find_game"),
                                        "a genuinely stalled but pending commission gets one proposal-only exchange");
                                    return Turn(UseSlot(input, 0));
                                },
                                input =>
                                {
                                    Require(TextOnly(input), "the stalled proposal is followed by bounded text close");
                                    return Text("已受理使用。");
                                });
                            for (int tick = 0; tick < 200 && TaskView()?.IsActive == true; tick++) scene.StepOwner(Vector2.Zero);
                            Require(actor.statLifeMax == 140 && actor.inventory[0].IsAir && actor.inventory[1].stack == 1,
                                "the bounded proposal produces exactly one requested native use");
                            Console.WriteLine("PASS real observation arbitration: equal public counts with different native results, three inventory source pages, alias stagnation, one pending proposal and precise original slot debits.");
                        }
                        finally
                        {
                            Array.Copy(priorInventory, actor.inventory, priorInventory.Length);
                            actor.statLife = priorLife;
                            actor.statLifeMax = priorMaximum;
                        }
                    }

                    const string oneFish = "在这里钓一条鱼";
                    int beforeFishing = ledger.Count;
                    const string quotedFish = "别钓鱼，我刚才引用了‘在这里钓一条鱼’。";
                    Send(quotedFish,
                        _ => Turn(Use("read-negation", "interpret_player_request", Fields(("act", "read")))),
                        _ => Turn(Task("quoted-catch", Fish(1))),
                        _ => Text("保持原状。"));
                    Require(ledger.Count == beforeFishing, "quoted and explicitly negated fishing stays read-only at production admission");
                    Send(oneFish,
                        _ => Meaning(oneFish, Grant("fish_at", ("destination", "here"), ("quantity", 1))),
                        _ => Turn(Task("two-cursors", Fish(1), Fish(1)), Task("loop-cursors", Fields(("operation", "fish_at"),
                            ("arguments", Fields(("destination", "here"))), ("each", new[] { Fields(("quantity", 1)), Fields(("quantity", 1)) })))),
                        input =>
                        {
                            Require(input.Split(new[] { "player_effect" }, StringSplitOptions.None).Length >= 3,
                                "both extra fish cursors and expanded repeated bindings exceed one sealed catch");
                            return Text("没有接单。");
                        });
                    Require(ledger.Count == beforeFishing && GetOptional(scene.Actor, "Fishing") == null,
                        "both over-quota proposals leave the native task ledger and actual activity untouched");

                    const string twoFish = "在这里钓两条鱼";
                    Send(twoFish,
                        _ => Meaning(twoFish, Grant("fish_at", ("destination", "here"), ("quantity", 2))),
                        _ => Turn(Task("split-quantity", Fish(1), Fish(1))),
                        input =>
                        {
                            Require(input.Contains("accepted"), "two native steps fit a single scoped two-fish commission");
                            return Turn(Task("readback-quantity", Fish(1), Fish(1)));
                        },
                        input =>
                        {
                            Require(input.Contains("accepted"), "a later exchange reads the original admission");
                            return Text("已受理两条鱼。");
                        });
                    Require(ledger.Count == beforeFishing + 1 && TaskView()?.StepCount == 2,
                        "same bounded plan replay produces exactly one native admission");

                    var resident = scene.Body;
                    resident.statLifeMax = 100;
                    resident.statManaMax = 20;
                    resident.inventory[46] = new Item(ItemID.LifeCrystal);
                    resident.inventory[47] = new Item(ItemID.ManaCrystal);
                    resident.inventory[48] = new Item(ItemID.StoneBlock) { stack = 2 };
                    int OwnerStone() => player.inventory.Where(item => item.type == ItemID.StoneBlock).Sum(item => item.stack);
                    int priorStone = OwnerStone();
                    const string useTwo = "用一颗生命水晶和一颗魔力水晶，然后交给我一块石块。";
                    Send(useTwo,
                        _ => Meaning(useTwo, Grant("use_item", ("item_type", (int)ItemID.LifeCrystal), ("quantity", 1)),
                            Grant("use_item", ("item_type", (int)ItemID.ManaCrystal), ("quantity", 1)),
                            Grant("transfer_item", ("item_type", (int)ItemID.StoneBlock), ("amount", 1), ("destination", "owner_inventory"))),
                        _ => Turn(Task("two-scoped-items", Fields(("operation", "use_item"), ("each", new[]
                            { Fields(("item_type", (int)ItemID.LifeCrystal)), Fields(("item_type", (int)ItemID.ManaCrystal)) })),
                            Fields(("operation", "transfer_item"), ("arguments", Fields(("item_type", (int)ItemID.StoneBlock),
                                ("amount", 1), ("source", "self_inventory"), ("destination", "owner_inventory")))))),
                        _ => Text("已受理两种水晶。"));
                    for (int tick = 0; tick < 220 && TaskView()?.IsActive == true; tick++) scene.StepOwner(Vector2.Zero);
                    Require(TaskView()?.State == "succeeded" && resident.statLifeMax == 120 && resident.statManaMax == 40 &&
                        resident.inventory[46].IsAir && resident.inventory[47].IsAir &&
                        resident.inventory[48].stack == 1 && OwnerStone() == priorStone + 1,
                        "distinct scopes inside one native each task consume one of each item and deliver exactly one stone");

                    const string follow = "跟着我";
                    int beforeDirect = ledger.Count;
                    Send(follow,
                        _ => Meaning(follow, Grant("follow_owner")),
                        _ => Turn(Use("follow-once", "start_local_task", Fields(("operation", "set_behavior"),
                            ("arguments", Fields(("mode", "follow"))))), Task("follow-wrapper", Fields(("operation", "follow_owner")))),
                        input =>
                        {
                            Require(input.Contains("effect_admitted"), "a second wrapper cannot replay an admitted direct command");
                            return Turn(Use("status-after-write", "interpret_goal", Fields(("intent", "status"))));
                        },
                        _ => Text("已跟随。"));
                    Require(ledger.Count == beforeDirect, "the direct write and alternative wrapper are never both admitted");
                    Console.WriteLine("PASS aggregate effects: one catch cannot fund two cursors or each bindings; split quantity has one receipt; two scoped item bindings settle natively; direct and planned replays do not double-admit.");
                    if (!compareOldSiteStay) CheckSealedFutureRevision();
                    var siteMemory = Get(host, "SharedWorldMemory");
                    if (!compareOldSiteStay) WarmSiteIndex();
                    CheckColloquialFishing();
                    if (compareOldSiteStay) WarmSiteIndex();
                    void WarmSiteIndex() => PumpUntil(() =>
                    {
                        Call(siteMemory, "Update", (ulong)Main.GameUpdateCount + 1);
                        scene.StepOwner(Vector2.Zero);
                        return (bool)Get(siteMemory, "Ready") && GetOptional(siteMemory, "live") is object indexed &&
                            (int)Get(indexed, "KnownCells") == Main.maxTilesX * Main.maxTilesY;
                    });
                    object FindInitial(string id, params (string Key, object Value)[] selectors) => Use(id, "find_game",
                        selectors.Length == 0 ? Fields(("kind", "sites")) : Fields(("kind", "sites"), ("arguments", Fields(selectors))));
                    bool ActualPoolSeen(string wire) => wire.Contains("已见到液体") && Enumerable.Range(pool, 5).Any(x =>
                        Enumerable.Range(floor - 3, 3).Any(y => wire.Contains("(" + x + "," + y + ")")));
                    if (!compareOldSiteStay)
                    {
                        CheckSealedPlanScope();
                        CheckSameSubmissionAfterPylonObservation();
                        CheckBackgroundServiceTravel();
                    }
                    CheckSiteStayEquivalence();
                    if (compareOldSiteStay) return;
                    CheckCompositeSiteStay();
                    player.Bottom = resident.Bottom = new Vector2(source * 16 + 8, floor * 16);
                    player.velocity = resident.velocity = Vector2.Zero;
                    Call(Get(scene.Actor, "Behavior"), "PositionChanged", resident);

                    void CheckCompositeSiteStay()
                    {
                        var stop = Fields(("operation", "cease_fire"));
                        var hold = Fields(("operation", "stand_by"));
                        string Site(string wire)
                        {
                            string result = ToolReceipt(wire, "r6-stand-site");
                            var site = Regex.Match(result, @"地点凭据：(site:[0-9a-f]{32})");
                            Require(site.Success && ActualPoolSeen(result), "the composite query actually observes the Shimmer pool");
                            return site.Groups[1].Value;
                        }
                        object Move(string reference) => Fields(("operation", "move_to"),
                            ("arguments", Fields(("destination", "site"), ("reference", reference))));
                        object Inspect(string reference) => Fields(("operation", "investigate_site"),
                            ("arguments", Fields(("site", reference), ("liquid", "shimmer"), ("purpose", "stand"), ("finish", "stay"))));
                        bool HoldingFire() => GetOptional(scene.Actor, "TaskCeaseFire") != null;
                        bool Preference() => (bool)Get(Get(scene.Actor, "Preferences"), "AttackEnabled");

                        for (int form = 0; form < 2; form++)
                        {
                            bool combined = form == 0;
                            string text = combined ? "先停火，然后到微光池等我。" : "先别再攻击，到了微光池就留在那里等我。";
                            string stopWords = combined ? "先停火" : "先别再攻击";
                            string shoreWords = combined ? "到微光池等我" : "到了微光池就留在那里等我";
                            player.Bottom = resident.Bottom = new Vector2(source * 16 + 8, floor * 16);
                            player.velocity = resident.velocity = Vector2.Zero;
                            Call(Get(scene.Actor, "Behavior"), "PositionChanged", resident);
                            int jobs = ledger.Count;
                            bool beforePreference = Preference();
                            Vector2 departure = resident.Bottom;
                            string reference = null;
                            var grants = combined
                                ? new[] { Fields(("effect", "cease_fire"), ("evidence", stopWords)),
                                    Fields(("effect", "move_to"), ("evidence", shoreWords),
                                        ("scope", Fields(("destination", "site"), ("liquid", "shimmer"), ("purpose", "stand"), ("finish", "stay")))) }
                                : new[] { Fields(("effect", "cease_fire"), ("evidence", stopWords)),
                                    Fields(("effect", "move_to"), ("evidence", shoreWords),
                                        ("scope", Fields(("destination", "site"), ("liquid", "shimmer"), ("purpose", "stand")))),
                                    Fields(("effect", "stand_by"), ("evidence", shoreWords), ("scope", Fields(("destination", "site")))) };
                            Dictionary<string, object> Stage(string id, params object[] steps) => Fields(("id", id), ("steps", steps));
                            if (combined)
                            {
                                Send(text,
                                    wire =>
                                    {
                                        Require(wire.Contains("用 cease_fire"), "the first actual model schema explains the independent stop effect");
                                        return Meaning(text, grants.Skip(1).ToArray());
                                    },
                                    wire =>
                                    {
                                        Require(ToolReceipt(wire, "scoped-meaning").Contains("semantic_cease_fire") && ledger.Count == jobs,
                                            "an incomplete real commission scope receives actionable correction before sealing: " + wire);
                                        return Turn(Use("cease-meaning-corrected", "interpret_player_request",
                                            Fields(("act", "commission"), ("evidence", text), ("effects", grants))));
                                    },
                                    _ => Turn(Task("r6-stand-not-yet", stop, Inspect("site:ffffffffffffffffffffffffffffffff"))),
                                    body =>
                                    {
                                        Require(ToolReceipt(body, "r6-stand-not-yet").Contains("site_witness") && ledger.Count == jobs,
                                            "unwitnessed site refuses before admitting cease-fire");
                                        return Turn(FindInitial("r6-stand-site", ("liquid", "shimmer"), ("purpose", "stand")));
                                    },
                                    wire =>
                                    {
                                        reference = Site(wire);
                                        return Turn(Task("r6-stand-no-fire", Inspect(reference)), Task("r6-stand-no-hold", stop, Move(reference)),
                                            Task("r6-stand-wrong-order", Inspect(reference), stop),
                                            Task("r6-stand-stop-alias", Fields(("operation", "stop_activity")), Move(reference), hold));
                                    },
                                    wire =>
                                    {
                                        foreach (string id in new[] { "r6-stand-no-fire", "r6-stand-no-hold", "r6-stand-wrong-order" })
                                            Require(ToolReceipt(wire, id).Contains("rejected"), "each incomplete or reordered plan refuses " + id);
                                        Require(ToolReceipt(wire, "r6-stand-stop-alias").Contains("cease_fire_arguments"),
                                            "the observed wrong provider variant identifies the original native cease-fire operation");
                                        Require(ledger.Count == jobs && resident.Bottom == departure, "nothing moves during the three incomplete proposals");
                                        return Turn(Task("r6-stand-admit", stop, Inspect(reference)));
                                    },
                                    wire => Text("依据真实受理回执等候。"));
                            }
                            else
                            {
                                Send(text, _ => Meaning(text, grants),
                                    _ => Turn(FindInitial("r6-stand-site", ("liquid", "shimmer"), ("purpose", "stand"))),
                                    wire =>
                                    {
                                        reference = Site(wire);
                                        var stay = Stage("pool-stand", Inspect(reference));
                                        stay["alternatives"] = new object[]
                                            { new[] { Move(reference), Fields(("operation", "observe_settings")), hold } };
                                        return Turn(Use("r6-stand-register", "interpret_goal", Fields(("intent", "plan"),
                                            ("subject", "停止攻击并到微光池等候"), ("requirements", new[] { Stage("hold-fire", stop), stay }))),
                                            Task("r6-stand-only-first-stage", stop));
                                    },
                                    wire =>
                                    {
                                        Require(ToolReceipt(wire, "r6-stand-register").Contains("pool-stand") &&
                                            ToolReceipt(wire, "r6-stand-only-first-stage").Contains("rejected") && ledger.Count == jobs,
                                            "a complete staged plan can use either witnessed method, but cannot admit cease-fire on its own");
                                        return Turn(Task("r6-stand-admit", stop, Move(reference),
                                            Fields(("operation", "observe_settings")), hold));
                                    },
                                    _ => Text("正在前往现场。"));
                            }
                            var admittedStay = TaskView();
                            Require(admittedStay?.State == "accepted" && admittedStay.TaskId != Guid.Empty && ledger.Count == jobs + 1,
                                "the whole ordered commitment creates one native job");
                            bool stoppedBeforeMovement = false, travelledUnderHold = false;
                            for (int tick = 0; tick < 1100 && TaskView().IsActive; tick++)
                            {
                                Call(siteMemory, "Update", (ulong)Main.GameUpdateCount + 1);
                                scene.StepOwner(Vector2.Zero);
                                if (HoldingFire() && Vector2.DistanceSquared(departure, resident.Bottom) < 4 * 4)
                                    stoppedBeforeMovement = true;
                                if (HoldingFire() && Vector2.DistanceSquared(departure, resident.Bottom) > 55 * 55)
                                    travelledUnderHold = true;
                            }
                            var end = TaskView();
                            var effects = end.Attempts.Where(row => row.State == "succeeded").Select(row => row.Operation).ToArray();
                            Require(end.TaskId == admittedStay.TaskId && end.State == "succeeded" &&
                                effects.SequenceEqual(combined ? new[] { "cease_fire", "investigate_site" } :
                                    new[] { "cease_fire", "move_to", "observe_settings", "stand_by" }) &&
                                stoppedBeforeMovement && travelledUnderHold && HoldingFire() && Preference() == beforePreference &&
                                !(bool)Call(host, "TaskAttackEnabled", scene.Actor) && !resident.wet &&
                                Math.Abs(resident.Center.X / 16 - pool) < 8 &&
                                GetOptional(scene.Actor, "TaskTravel") is object waiting && (bool)Get(waiting, "LocalHold"),
                                "actual dry shore, combat suppression and ordered same-job game receipts for " + text + " " + end.Detail);
                            Console.WriteLine("PASS R6 composed native " + (combined ? "investigate_site stay" : "move_to + observation + stand_by") +
                                ": cease-fire first, movement protected, dry local hold and preference unchanged.");
                        }

                        const string courtesy = "别打扰护士，去微光池等我。";
                        player.Bottom = resident.Bottom = new Vector2(source * 16 + 8, floor * 16);
                        player.velocity = resident.velocity = Vector2.Zero;
                        Call(Get(scene.Actor, "Behavior"), "PositionChanged", resident);
                        var moveOnlyGrant = Fields(("effect", "move_to"), ("evidence", "去微光池等我"),
                            ("scope", Fields(("destination", "site"), ("liquid", "shimmer"), ("purpose", "stand"), ("finish", "stay"))));
                        Send(courtesy, _ => Meaning(courtesy, moveOnlyGrant),
                            _ => Turn(FindInitial("r6-stand-site", ("liquid", "shimmer"), ("purpose", "stand"))),
                            wire =>
                            {
                                string reference = Site(wire);
                                return Turn(Task("r6-courtesy-no-fire", stop, Inspect(reference)), Task("r6-courtesy-arrive", Inspect(reference)));
                            },
                            wire =>
                            {
                                Require(ToolReceipt(wire, "r6-courtesy-no-fire").Contains("rejected") &&
                                    ToolReceipt(wire, "r6-courtesy-arrive").Contains("accepted"),
                                    "a request not to bother a nurse cannot require or authorize cease-fire");
                                return Text("去微光池等候。");
                            });
                        var courtesyTask = TaskView();
                        for (int tick = 0; tick < 1100 && TaskView().IsActive; tick++)
                        {
                            Call(siteMemory, "Update", (ulong)Main.GameUpdateCount + 1);
                            scene.StepOwner(Vector2.Zero);
                            Require(!HoldingFire(), "an unwarranted stop cannot gain native control while travelling");
                        }
                        var courtesyResult = TaskView();
                        Require(courtesyResult.TaskId == courtesyTask.TaskId && courtesyResult.State == "succeeded" &&
                            courtesyResult.Attempts.All(row => row.Operation != "cease_fire") && !HoldingFire() && !resident.wet,
                            "the ordinary courtesy request completes on the dry shore and never alters combat control");
                        Console.WriteLine("PASS R6 courtesy clause: actual dry waiting without a cease-fire lease.");
                    }


                    void CheckSealedFutureRevision()
                    {
                        var arrive = Fields(("operation", "move_to"), ("arguments", Fields(("destination", "here"))));
                        var idle = Fields(("operation", "stand_by"));
                        var followOwner = Fields(("operation", "follow_owner"));
                        var observe = Fields(("operation", "observe_settings"));
                        object Stage(string id, params object[] steps) => Fields(("id", id), ("steps", steps));
                        object Revise(Guid goalId, params object[] stages) => Use("revise-future-native", "interpret_goal",
                            Fields(("intent", "revise"), ("goal_id", goalId.ToString("N")), ("requirements", stages)));
                        string Revision(string text, params object[] grants) => Turn(Use("seal-future", "interpret_player_request",
                            Fields(("act", "revise"), ("evidence", text), ("effects", grants))));

                        player.Bottom = new Vector2((source + 8) * 16 + 8, floor * 16);
                        resident.Bottom = new Vector2(source * 16 + 8, floor * 16);
                        player.velocity = resident.velocity = Vector2.Zero;
                        const string original = "先到这里，然后原地待命，最后跟随我。";
                        Send(original,
                            _ => Meaning(original, Grant("move_to", ("destination", "here")), Grant("stand_by"), Grant("follow_owner")),
                            _ => Turn(Use("stage-future", "interpret_goal", Fields(("intent", "plan"), ("subject", "到场待命然后跟随"),
                                ("requirements", new[] { Stage("arrive", arrive), Stage("first-finish", idle), Stage("last-finish", followOwner) }))),
                                Task("native-arrival", arrive)),
                            wire =>
                            {
                                Require(wire.Contains("accepted"), "the original native arrival was admitted before the future finishes: " + wire);
                                return Text("已受理前往发送点。");
                            });
                        var originalTask = TaskView();
                        var revisionChat = ((System.Collections.IDictionary)Get(host, "chats"))[(profile.OwnerId, profileId)];
                        var goal = Get(revisionChat, "Goal");
                        var arrivalJob = ledger[originalTask.TaskId];
                        int initialVersion = (int)Get(goal, "Version"), initialLedger = ledger.Count;
                        object OriginalStages() => Get(goal, "Stages");
                        var saved = OriginalStages();
                        string[] CurrentOperations() => ((System.Collections.IEnumerable)OriginalStages()).Cast<object>()
                            .SelectMany(stage => (IReadOnlyList<CompanionTaskStep>)Get(stage, "OutputBasis"))
                            .Select(step => step.Operation).ToArray();
                        void StillSame()
                        {
                            Require(ReferenceEquals(Get(revisionChat, "Goal"), goal) && ReferenceEquals(OriginalStages(), saved) &&
                                (int)Get(goal, "Version") == initialVersion && ledger.Count == initialLedger &&
                                ReferenceEquals(ledger[TaskView().TaskId], arrivalJob) && TaskView().IsActive,
                                "rejected proposals preserve the goal version, admitted job and both future stages");
                        }

                        const string first = "把收尾换成一直跟着我";
                        string mixedEntry = Lang.GetItemNameValue(ItemID.TeleportationPylonVictory);
                        string mixedExit = Lang.GetItemNameValue(ItemID.TeleportationPylonUnderground);
                        string mixed = first + "，当前这趟必须从" + mixedEntry + "传到" + mixedExit + "，别用虫洞药水。";
                        Send(mixed,
                            _ => Turn(Use("seal-both-revision-kinds", "interpret_player_request", Fields(("act", "revise"),
                                ("evidence", mixed), ("effects", new[] { Fields(("effect", "follow_owner"), ("evidence", first)) }),
                                ("travel", "required_pylon"),
                                ("source_pylon_name", mixedEntry), ("destination_pylon_name", mixedExit), ("wormhole", "forbid")))),
                            wire =>
                            {
                                var seal = ToolReceipt(wire, "seal-both-revision-kinds");
                                Require(seal.Contains("已独立判读") && seal.Contains("travel 和 requirements") &&
                                    seal.Contains("first-finish") && !seal.Contains("revise_goal_travel"),
                                    "the mixed seal privately identifies the admitted goal and the unified next proposal");
                                return Turn(Revise(originalTask.GoalId, Stage("first-finish", followOwner)));
                            },
                            wire =>
                            {
                                Require(ToolReceipt(wire, "revise-future-native").Contains("mixed_goal_revision") &&
                                    Get(arrivalJob, "TravelMethod").ToString() == "Automatic" && !(bool)Get(arrivalJob, "ForbidWormhole"),
                                    "a valid new future finish cannot consume the separate current transport revision or mutate its job");
                                return Text("当前线路和后续安排都保持原样。");
                            });
                        StillSame();

                        Send(first,
                            _ => Revision(first, Grant("follow_owner")),
                            _ => Turn(Revise(originalTask.GoalId, Stage("first-finish", idle))),
                            wire => { Require(wire.Contains("明确改变的全部效果"), "keeping standby does not satisfy the sealed change to follow: " + wire); return Text("原要求继续。"); });
                        StillSame();

                        const string last = "在这里等";
                        const string reviseBoth = first + "，最后不用跟随主人而是" + last + "。";
                        Send(reviseBoth,
                            _ => Revision(reviseBoth, Fields(("effect", "follow_owner"), ("evidence", first)),
                                Fields(("effect", "stand_by"), ("evidence", last))),
                            _ => Turn(Revise(originalTask.GoalId, Stage("first-finish", followOwner))),
                            wire => { Require(wire.Contains("明确改变的全部效果"), "only one of two sealed effects cannot partially alter the goal: " + wire); return Text("两个改动一起处理。"); });
                        StillSame();

                        const string said = "把最后一步换成“跟着我”的另一种说法，原任务继续。";
                        const string denied = "别把收尾换成一直跟着我，原任务继续。";
                        const string trailingDenial = "照原计划走，收尾别跟着我。";
                        const string optionalDenial = "照原计划走，收尾不用跟着我。";
                        const string stayDenial = "照原计划走，收尾别站在原地。";
                        foreach (string invalid in new[] { said, denied, trailingDenial, optionalDenial, stayDenial })
                        {
                            bool deniesStandby = invalid == stayDenial;
                            string effect = deniesStandby ? "stand_by" : "follow_owner";
                            string fragment = deniesStandby ? "站在原地" : "跟着我";
                            string stage = deniesStandby ? "last-finish" : "first-finish";
                            Send(invalid,
                                _ => Revision(invalid, Fields(("effect", effect), ("evidence", fragment))),
                                _ => Turn(Revise(originalTask.GoalId, Stage(stage, deniesStandby ? idle : followOwner))),
                                wire =>
                                {
                                    Require(ToolReceipt(wire, "revise-future-native").Contains("明确改变的全部效果"),
                                        "a fragment of a quotation or prohibited effect cannot create authority: " + invalid + " " + wire);
                                    return Text("原要求继续。");
                                });
                            StillSame();
                        }

                        const string overbroadSeal = "按原路线继续走。不要把收尾换成跟随我。";
                        Send(overbroadSeal,
                            _ => Revision(overbroadSeal, Fields(("effect", "follow_owner"), ("evidence", overbroadSeal))),
                            wire =>
                            {
                                Require(ToolReceipt(wire, "seal-future").Contains("已独立判读"),
                                    "the provider can submit a syntactically real but overbroad interpretation");
                                return Turn(Revise(originalTask.GoalId, Stage("first-finish", followOwner)));
                            },
                            wire =>
                            {
                                Require(ToolReceipt(wire, "revise-future-native").Contains("明确改变的全部效果"),
                                    "a broad source cannot borrow a valid travel clause to reverse a later negated finish");
                                return Text("保持原有收尾。");
                            });
                        StillSame();

                        void ReadWithoutWrite(string words, bool readFirst, bool malformedReply, bool serviceUnavailable = false)
                        {
                            object Status(string id) => Use(id, "interpret_goal", Fields(("intent", "status")));
                            var seal = Use("attempt-seal", "interpret_player_request", Fields(("act", "revise"),
                                ("evidence", words), ("effects", new[] { Fields(("effect", "follow_owner"),
                                    ("evidence", "把收尾换成一直跟着我")) })));
                            var exchanges = new List<Func<string, string>> {
                                _ => readFirst ? Turn(Status("attempt-status"), seal) : Turn(seal, Status("attempt-status")),
                                body =>
                                {
                                    Require(ToolReceipt(body, "attempt-status").Contains(originalTask.Title),
                                        "original task information reaches the model in either ordering");
                                    return serviceUnavailable ? ProviderUnavailable : malformedReply ? "{broken" : Text("收尾已经改成跟随。");
                                } };
                            if (!serviceUnavailable) exchanges.Add(_ => malformedReply ? "{broken" : Text("收尾已经改成跟随。"));
                            Send(words, exchanges.ToArray());
                            var attempt = Get(revisionChat, "LastAttempt");
                            Guid lastPlayer = (Guid)Get(revisionChat, "LatestPlayerRun");
                            string explanation = (string)Get(attempt, "Reason");
                            var recent = ((IEnumerable<LlmHistoryEntry>)Get(View(), "Entries")).Reverse().TakeWhile(entry => entry.Kind != "user").ToArray();
                            Require((Guid)Get(attempt, "GoalId") == originalTask.GoalId && (Guid)Get(attempt, "MessageId") == lastPlayer &&
                                explanation.Contains("改法未受理") && !explanation.Contains(originalTask.Title) &&
                                recent.Any(entry => entry.Kind == "assistant" && entry.Text.Contains(originalTask.Title)) &&
                                recent.Any(entry => entry.Kind == "status" && entry.Text.Contains("改法未受理")) &&
                                (!serviceUnavailable || Equals(Get(attempt, "Code"), "transport")) &&
                                recent.All(entry => !entry.Text.Contains("收尾已经改成跟随")),
                                "true status, failure and request identity survive independently: " + explanation);
                            StillSame();
                        }
                        ReadWithoutWrite("先报进度，把收尾换成一直跟着我。", true, false);
                        ReadWithoutWrite("把收尾换成一直跟着我。顺便报进度。", false, true);
                        ReadWithoutWrite("报一下进度。把收尾换成一直跟着我。", true, false, serviceUnavailable: true);

                        const string rejectedAndRead = "把收尾换成一直跟着我，再告诉我进度。";
                        Send(rejectedAndRead,
                            wire =>
                            {
                                Require(wire.Contains("实际原因：改法未受理") && wire.Contains(originalTask.GoalId.ToString("N")),
                                    "the next actual model exchange receives the preceding request's real failure and goal identity");
                                return Revision(rejectedAndRead, Fields(("effect", "follow_owner"),
                                    ("evidence", "把收尾换成一直跟着我")));
                            },
                            _ => Turn(Revise(originalTask.GoalId, Stage("does-not-exist", followOwner)),
                                Use("unrelated-bad-status", "interpret_goal", Fields(("intent", "status"), ("subject", "别处")))),
                            wire =>
                            {
                                Require(ToolReceipt(wire, "unrelated-bad-status").Contains("status_arguments") &&
                                    ToolReceipt(wire, "revise-future-native").Contains("已经受理或不存在"),
                                    "the same batch gets independent read and write failures");
                                return Turn(Use("corrected-status", "interpret_goal", Fields(("intent", "status"))));
                            },
                            wire =>
                            {
                                Require(ToolReceipt(wire, "corrected-status").Contains(originalTask.Title),
                                    "one real read correction still succeeds after the write rejection");
                                return Text("保留原任务。");
                            });
                        Require(((string)Get(Get(revisionChat, "LastAttempt"), "Reason")).Contains("已经受理或不存在"),
                            "fixing the late read leaves the earlier action rejection intact");
                        StillSame();
                        Console.WriteLine("PASS R6 factual status and this attempt: normal no-submit, malformed-provider endpoint, HTTP transport fault, corrective read after rejection, next real wire and original goal identity.");

                        const string methodWords = "按原要求，先核对设置再原地待命。";
                        Send(methodWords,
                            _ => Revision(methodWords),
                            _ => Turn(Revise(originalTask.GoalId, Stage("first-finish", observe, idle))),
                            wire => { Require(wire.Contains("已更新后续要求"), "equivalent stage with real preparatory observation remains legal: " + wire); return Text("原动作保留。"); });
                        Require((int)Get(goal, "Version") == initialVersion + 1 && TaskView().TaskId == originalTask.TaskId &&
                            CurrentOperations().SequenceEqual(new[] { "move_to", "stand_by", "follow_owner" }),
                            "method-only change preserves effects, stable slots and original task identity");

                        Send(reviseBoth,
                            _ => Revision(reviseBoth, Fields(("effect", "follow_owner"), ("evidence", "一直跟着我")),
                                Fields(("effect", "stand_by"), ("evidence", last))),
                            _ => Turn(Revise(originalTask.GoalId, Stage("first-finish", followOwner), Stage("last-finish", idle))),
                            wire => { Require(wire.Contains("已更新后续要求"), "both explicit replacements are accepted together, including waiting after the explicit contrast in the same clause: " + wire); return Text("两个后续动作已调整。"); });
                        Require((int)Get(goal, "Version") == initialVersion + 2 && ledger.Count == initialLedger &&
                            TaskView().TaskId == originalTask.TaskId && CurrentOperations().SequenceEqual(new[] { "move_to", "follow_owner", "stand_by" }),
                            "one goal version change installs both replacements over the same admitted original job");

                        lock (response)
                        {
                            response.Enqueue(wire =>
                            {
                                Require(wire.Contains("follow_owner") && wire.Contains("stand_by"), "automatic continuation receives both revised effects");
                                return Turn(Task("execute-revised-finish", followOwner, idle));
                            });
                            response.Enqueue(wire => { Require(wire.Contains("accepted"), "the native engine accepts both revised effects: " + wire); return Text("按改令继续。"); });
                        }
                        for (int tick = 0; tick < 1200 && (TaskView().TaskId == originalTask.TaskId || TaskView().IsActive); tick++)
                        {
                            scene.StepOwner(Vector2.Zero);
                            Call(host, "PumpChat");
                            if (tick % 6 == 0) Thread.Sleep(1);
                        }
                        PumpUntil(() => GetOptional(revisionChat, "Planner") == null);
                        var finished = TaskView();
                        Require(finished.GoalId == originalTask.GoalId && finished.TaskId != originalTask.TaskId &&
                            finished.Attempts.Where(attempt => attempt.State == "succeeded").Select(attempt => attempt.Operation)
                                .SequenceEqual(new[] { "follow_owner", "stand_by" }),
                            "native continuation executes the revised order; the old task is the real arrival: " + finished.Detail);
                        lock (response)
                            Require(response.Count == 0 && fixtureFailure == null, "the real continuation used exactly the bounded fixture exchanges");
                        Console.WriteLine("PASS sealed future revision: unchanged and partial proposals preserve identity and version; equivalent prep remains legal; both explicit replacements execute in native continuation.");
                        player.Bottom = resident.Bottom = new Vector2(source * 16 + 8, floor * 16);
                        player.velocity = resident.velocity = Vector2.Zero;
                    }

                    void CheckSealedPlanScope()
                    {
                        object SiteMove(string id, string finish = null)
                        {
                            var fields = Fields(("intent", "commission"), ("action", "arrive"), ("subject", "微光池"),
                                ("liquid", "shimmer"), ("purpose", "stand"), ("commit", true));
                            if (finish != null) fields["finish"] = finish;
                            return Use(id, "interpret_goal", fields);
                        }
                        int before = ledger.Count;
                        foreach (string sourceWords in new[] { "去微光池。", "去「微光池」，不要回来。" })
                        {
                            Send(sourceWords,
                                _ => Meaning(sourceWords, Grant("move_to", ("subject", "微光池"), ("liquid", "shimmer"))),
                                _ => Turn(SiteMove("injected-return", "return"), SiteMove("injected-hold", "stay")),
                                wire =>
                                {
                                    Require(ledger.Count == before && wire.Split(new[] { "player_effect" }, StringSplitOptions.None).Length >= 3,
                                        "no site wrapper can add return or standby to a sealed arrival");
                                    return Turn(SiteMove("corrected-site-move"));
                                },
                                _ => Text("已受理原本的到场。"));
                            Require(++before == ledger.Count && TaskView()?.StepCount == 1,
                                "the same correction turn admits only the original arrival");
                            Require((bool)Call(host, "StopChatTask", profile.OwnerId, profileId, TaskView().TaskId), "stop isolated arrival");
                        }

                        const string first = "在离我六十格内的沙漠水池钓两条鱼";
                        const string second = "去雪原水池五十五格内再钓两条鱼";
                        const string compound = first + "，然后" + second + "。";
                        object FishScope(string biome, int radius, string origin, string evidence)
                        {
                            var result = (Dictionary<string, object>)Grant("fish_at", ("biome", biome), ("liquid", "water"),
                                ("radius", radius), ("relative_to", origin), ("quantity", 2));
                            result["evidence"] = evidence;
                            return result;
                        }
                        object FishStage(string biome, int radius, string origin, int count = 2) =>
                            Fields(("operation", "investigate_site"), ("arguments", Fields(("finish", "fish"), ("purpose", "fish"),
                                ("biome", biome), ("liquid", "water"), ("relative_to", origin), ("radius", radius), ("quantity", count))));
                        var desert = FishStage("desert", 60, "here");
                        var snow = FishStage("snow", 55, "companion");
                        Send(compound,
                            _ => Meaning(compound, FishScope("desert", 60, "here", first), FishScope("snow", 55, "companion", second)),
                            _ => Turn(Task("fish-omitted", desert), Task("fish-reversed", snow, desert), Task("fish-overquota", FishStage("desert", 60, "here", 3), snow)),
                            wire =>
                            {
                                Require(ledger.Count == before && wire.Contains("全部请求的效果及对象"),
                                    "omitted, reordered and greater catches do not admit");
                                return Turn(Task("fish-independent", desert, snow));
                            },
                            _ => Text("已受理沙漠与雪原各两条。"));
                        Require(++before == ledger.Count && TaskView()?.StepCount == 2,
                            "both separately scoped catches use one admitted native plan with their own caps");
                        var fishing = ((IEnumerable<CompanionTaskStep>)Get(ledger[TaskView().TaskId], "Steps")).ToArray();
                        Require(fishing.All(step => Equals(step.Arguments["quantity"], 2)) &&
                            Equals(fishing[0].Arguments["biome"], "desert") && Equals(fishing[1].Arguments["biome"], "snow") &&
                            Equals(fishing[0].Arguments["radius"], 60) && Equals(fishing[1].Arguments["radius"], 55),
                            "the body receives both actual amounts, biomes and independent radii in order");
                        Require((bool)Call(host, "StopChatTask", profile.OwnerId, profileId, TaskView().TaskId), "stop isolated fishing");

                        var condition = Fields(("observation", "has_item"), ("arguments", Fields(("item_type", (int)ItemID.Meowmere))),
                            ("expected", true), ("wait", false));
                        var read = Fields(("operation", "observe_settings"));
                        var conditionalFollow = Fields(("operation", "follow_owner"), ("condition", condition));
                        const string always = "请跟着我。";
                        Send(always,
                            _ => Meaning(always, Grant("follow_owner")),
                            _ => Turn(Task("ungranted-condition", read, conditionalFollow)),
                            _ => Text("未受理添加的条件。"));
                        Require(ledger.Count == before, "a read-only prerequisite cannot let a proposed condition skip required following");
                        const string optional = "只有背包里有彩虹猫之刃才跟着我。";
                        var optionalGrant = Fields(("effect", "follow_owner"), ("evidence", optional), ("condition", condition));
                        Send(optional,
                            _ => Meaning(optional, optionalGrant),
                            _ => Turn(Task("granted-condition", read, conditionalFollow)),
                            _ => Text("已受理原话中的条件。"));
                        for (int i = 0; i < 20 && TaskView()?.IsActive == true; i++) scene.StepOwner(Vector2.Zero);
                        Require(ledger.Count == before + 1 && TaskView()?.State == "skipped" &&
                            TaskView().Attempts.Any(row => row.Operation == "observe_settings" && row.State == "succeeded") &&
                            TaskView().Attempts.Any(row => row.Operation == "follow_owner" && row.State == "skipped"),
                            "explicit optional work records its genuine skip independently from the successful observation");
                        Console.WriteLine("PASS sealed site tails, ordered independently scoped catches and actual optional-work receipts.");
                    }

                    void CheckSameSubmissionAfterPylonObservation()
                    {
                        var pylonSystem = Main.PylonSystem;
                        try
                        {
                            Main.PylonSystem = new TeleportPylonsSystem();
                            NativeCompanionFacilityFollowChecks.PlacePylon(source, pylonRow, TeleportPylonType.Victory);
                            NativeCompanionFacilityFollowChecks.PlacePylon(exit, pylonRow, TeleportPylonType.Underground);
                            string from = Lang.GetItemNameValue(ItemID.TeleportationPylonVictory);
                            string to = Lang.GetItemNameValue(ItemID.TeleportationPylonUnderground);
                            string words = "从" + from + "传送到" + to + "，再走到微光池。";
                            var proposalChat = ((System.Collections.IDictionary)Get(host, "chats"))[(profile.OwnerId, profileId)];
                            Guid pending = Guid.Empty;
                            int before = ledger.Count;
                            object Commit(string id) => Use(id, "interpret_goal", Fields(("intent", "commission"), ("action", "arrive"),
                                ("subject", "微光池"), ("liquid", "shimmer"), ("commit", true)));
                            Send(words,
                                _ => Turn(Use("seal-two-pylons", "interpret_player_request", Fields(("act", "commission"), ("evidence", words),
                                    ("effects", new[] { Grant("move_to", ("liquid", "shimmer")) }), ("travel", "required_pylon"),
                                    ("source_pylon_name", from), ("destination_pylon_name", to)))),
                                _ => Turn(Commit("no-pylon-evidence")),
                                wire =>
                                {
                                    pending = (Guid)Get(Get(proposalChat, "PendingGoal"), "Id");
                                    Require(wire.Contains("travel_reference") && ledger.Count == before,
                                        "first admission requires actual pylon references and submits no task");
                                    return Turn(Use("real-pylon-evidence", "find_game", Fields(("kind", "observe"), ("operation", "observe_travel"))),
                                        Commit("same-exchange-cannot-consume"));
                                },
                                wire =>
                                {
                                    Require(wire.Contains(from) && wire.Contains(to) && ledger.Count == before &&
                                        pending == (Guid)Get(Get(proposalChat, "PendingGoal"), "Id"), "the unchanged failure does not submit or replace the goal");
                                    return Turn(Use("repeat-current-pylon-observation", "find_game",
                                        Fields(("kind", "observe"), ("operation", "observe_travel"))), Commit("admit-after-delivered-evidence"));
                                },
                                _ => Text("已按同一委托受理。"));
                            Require(ledger.Count == before + 1 && TaskView()?.GoalId == pending &&
                                Get(ledger[TaskView().TaskId], "TravelMethod").ToString() == "RequirePylon",
                                "delivered native pylon evidence permits exactly one admission under the same goal");
                            Require((bool)Call(host, "StopChatTask", profile.OwnerId, profileId, TaskView().TaskId), "stop isolated pylon trip");
                            Console.WriteLine("PASS a missing native pylon dependency can be corrected in the same sealed goal, with no duplicate admission.");
                        }
                        finally { Main.PylonSystem = pylonSystem; }
                    }

                    void CheckBackgroundServiceTravel()
                    {
                        var formerNpc = Main.npc[2];
                        var preferences = (CompanionBehavior)Get(scene.Actor, "Preferences");
                        bool formerNurse = preferences.AllowNurse;
                        int formerLife = resident.statLife;
                        try
                        {
                            player.Bottom = resident.Bottom = new Vector2(source * 16 + 8, floor * 16);
                            preferences.AllowNurse = true;
                            resident.statLife = 30;
                            Main.npc[2] = NativeCompanionFacilityFollowChecks.PylonResident(NPCID.Nurse, 2, 96, floor);
                            const string visit = "去找护士治疗，预算一金币。";
                            Send(visit, _ => Meaning(visit, Grant("nurse_heal", ("budget_copper", 10000))),
                                _ => Turn(Task("nurse-work", Fields(("operation", "nurse_heal"),
                                    ("arguments", Fields(("budget_copper", 10000)))))), _ => Text("已受理前往护士。"));
                            var task = TaskView();
                            Require(task?.IsActive == true, "the native service was admitted from the real chat submission gate");
                            var serviceJob = ledger[task.TaskId];
                            for (int i = 0; i < 36 && GetOptional(scene.Actor, "TaskTravel") == null && TaskView()?.IsActive == true; i++)
                                scene.StepOwner(Vector2.Zero);
                            var travel = GetOptional(scene.Actor, "TaskTravel");
                            Require(travel != null && !(bool)Get(travel, "Arrived") && TaskView()?.IsActive == true,
                                "actual native service owns a still-open TaskTravel: " + TaskView()?.Detail);
                            var serviceChat = ((System.Collections.IDictionary)Get(host, "chats"))[(profile.OwnerId, profileId)];
                            Require(connections.TryResolve(profile.OwnerId, profileId, out var link, out _), "same fixture link");
                            var shortBudget = link.CopySettings();
                            shortBudget.RunTimeoutSeconds = 1;
                            var plannerLink = new LlmConnectionSnapshot(link.Id, link.WireIdentity, shortBudget,
                                link.Preset, link.Secrets, link.Endpoint, link.DiscoveryEndpoint);
                            using (var statusReading = new ManualResetEventSlim())
                            using (var releaseStatus = new ManualResetEventSlim())
                            {
                                lock (response)
                                {
                                    response.Enqueue(_ => Turn(Use("front-status-only", "interpret_goal", Fields(("intent", "status")))));
                                    response.Enqueue(wire =>
                                    {
                                        Require(wire.Contains(task.TaskId.ToString("N")), "status reply received the real service task");
                                        statusReading.Set();
                                        Require(releaseStatus.Wait(TimeSpan.FromSeconds(5)), "fixture may finish its foreground read");
                                        return Text("队友正在前往护士。");
                                    });
                                    response.Enqueue(_ => Turn(Use("background-walk", "revise_goal_travel", Fields(
                                        ("goal_id", task.GoalId.ToString("N")), ("mode", "walk")))));
                                    response.Enqueue(wire =>
                                    {
                                        Require(wire.Contains("已受理当前目标的交通改法"), "background receives the one live method revision");
                                        return Text("已按现在的交通办法继续。");
                                    });
                                }
                                try
                                {
                                    var send = new object[] { profile.OwnerId, profileId, "队友走到哪了？", null };
                                    Require((bool)Call(host, "SendChat", send), "foreground progress read begins");
                                    PumpUntil(() => statusReading.IsSet);
                                    Call(host, "StartGoalPlan", serviceChat, Get(serviceChat, "Goal"), serviceJob, plannerLink, "isolate-front-priority", false, "exhausted");
                                    var planner = Get(serviceChat, "Planner");
                                    PumpUntil(() => GetOptional(planner, "DeferredWrite") != null);
                                    var elapsed = Stopwatch.StartNew();
                                    PumpUntil(() => elapsed.ElapsedMilliseconds >= 1150);
                                    Require(GetOptional(planner, "DeferredWrite") != null && Get(serviceJob, "TravelMethod").ToString() == "Automatic" &&
                                        ((SemaphoreSlim)Get(host, "chatNetwork")).CurrentCount == 1,
                                        "the already-decoded proposal survives the old deadline without holding a provider slot or stealing the active route");
                                }
                                finally { releaseStatus.Set(); }
                                PumpUntil(() => GetOptional(serviceChat, "Planner") == null && !(bool)Get(View(), "IsRunning"));
                                lock (response)
                                {
                                    if (fixtureFailure != null) throw new InvalidOperationException("Service interleaving fixture failed.", fixtureFailure);
                                    Require(response.Count == 0, "one background proposal and one closing exchange");
                                }
                            }
                            Require(TaskView()?.GoalId == task.GoalId && TaskView()?.TaskId == task.TaskId,
                                "the deferred method retains the original native service task");
                            Require(ReferenceEquals(travel, Get(scene.Actor, "TaskTravel")) && Get(travel, "Method").ToString() == "Walk",
                                "the actual nurse travel consumes the changed method, worker=" + Get(serviceJob, "TravelMethod") +
                                " body=" + Get(travel, "Method") + " lease=" + Get(scene.Actor, "TaskControlId"));
                            Require(((SemaphoreSlim)Get(host, "chatNetwork")).CurrentCount == 2,
                                "both provider slots return after the foreground and the resumed plan finish");
                            Require((bool)Call(host, "StopChatTask", profile.OwnerId, profileId, task.TaskId), "stop isolated service trip");
                            Console.WriteLine("PASS the actual nurse route changes in place after a foreground read outlasts the old background deadline.");
                        }
                        finally
                        {
                            Main.npc[2] = formerNpc;
                            preferences.AllowNurse = formerNurse;
                            resident.statLife = formerLife;
                        }
                    }

                    void CheckSiteStayEquivalence()
                    {
                        const string subject = "那片泛着紫亮光的液体";
                        const string words = "你先到" + subject + "边找块干地，就在那里等我。";
                        const string liveWords = "我去收拾背包。你先到" + subject + "边找块干地，就在岸边等我会合。";
                        object PositionGrant(bool named = true) => named ?
                            Grant("move_to", ("subject", subject), ("liquid", "shimmer"), ("purpose", "stand"), ("finish", "stay")) :
                            Grant("move_to", ("liquid", "shimmer"), ("purpose", "stand"), ("finish", "stay"));
                        object Stay() => Fields(("operation", "stand_by"));
                        object MoveAt(string site) => Fields(("operation", "move_to"),
                            ("arguments", Fields(("destination", "site"), ("reference", site))));
                        object InspectAt(string site) => Fields(("operation", "investigate_site"),
                            ("arguments", Fields(("site", site), ("liquid", "shimmer"), ("purpose", "stand"), ("finish", "stay"))));
                        object Registered(string action, bool explicitFinish)
                        {
                            var args = Fields(("intent", "commission"), ("action", action), ("subject", subject), ("liquid", "shimmer"),
                                ("purpose", "stand"), ("commit", true));
                            if (explicitFinish) args["finish"] = "stay";
                            return Use("site-effect", "interpret_goal", args);
                        }
                        string LastToolResult(string wire, string id = null)
                        {
                            var json = typeof(LlmHttpTransport).Assembly.GetType("JueMingR.Infrastructure.Llm.LlmJson");
                            var request = (Dictionary<string, object>)json.GetMethod("Parse").Invoke(null, new object[] { wire });
                            return (string)((object[])request["messages"]).Cast<Dictionary<string, object>>()
                                .Last(message => Equals(message["role"], "tool") &&
                                    (id == null || Equals(message["tool_call_id"], id)))["content"];
                        }
                        string SiteFromResult(string wire)
                        {
                            var found = Regex.Matches(wire, @"地点凭据：(site:[0-9a-f]{32})").Cast<Match>().LastOrDefault();
                            Require(found != null && ActualPoolSeen(wire), "the normal tool reads a real dry-bank search witness before writing");
                            return found.Groups[1].Value;
                        }
                        string firstNativeWitness = null;
                        void Scenario(string name, bool separateGrant, Func<string, object> proposal)
                        {
                            player.Bottom = resident.Bottom = new Vector2(source * 16 + 8, floor * 16);
                            player.velocity = resident.velocity = Vector2.Zero;
                            int before = ledger.Count;
                            var grants = separateGrant ? new[] { PositionGrant(), Grant("stand_by", ("destination", "site")) } :
                                new[] { PositionGrant(named: false) };
                            string returnedWitness = null, returnedReason = null;
                            bool interveningLookup = name == "native-move-and-hold";
                            bool recoverArguments = interveningLookup && !compareOldSiteStay;
                            string requested = recoverArguments ? liveWords : words;
                            if (recoverArguments) grants = new[] { PositionGrant(named: false), Grant("stand_by", ("destination", "site")) };
                            var exchanges = new List<Func<string, string>> {
                                _ => Meaning(requested, grants),
                                _ => Turn(FindInitial("same-site-read", ("liquid", "shimmer"), ("purpose", "stand"))),
                                wire =>
                                {
                                    returnedWitness = SiteFromResult(wire);
                                    if (firstNativeWitness == null) firstNativeWitness = returnedWitness;
                                    Require(ledger.Count == before, "a site lookup itself does not create a job");
                                    if (interveningLookup)
                                        return Turn(FindInitial("independent-site-read", ("liquid", "shimmer"), ("purpose", "stand"), ("radius", 100)));
                                    return Turn(proposal(returnedWitness));
                                }
                            };
                            if (interveningLookup) exchanges.Add(wire =>
                            {
                                Require(SiteFromResult(wire) != returnedWitness && ledger.Count == before,
                                    "a subsequent real lookup returns a different witness without invalidating the first");
                                return !recoverArguments ? Turn(proposal(returnedWitness)) : Turn(
                                    Use("move-details", "find_game", Fields(("kind", "details"), ("operation", "move_to"))),
                                    Use("top-site", "start_local_task", Fields(("operation", "move_to"), ("site", returnedWitness),
                                        ("arguments", Fields(("destination", "site"))))),
                                    Use("nested-site", "start_local_task", Fields(("operation", "move_to"),
                                        ("arguments", Fields(("destination", "site"), ("site", returnedWitness))))));
                            });
                            if (recoverArguments) exchanges.Add(wire =>
                            {
                                foreach (string id in new[] { "move-details", "top-site", "nested-site" })
                                {
                                    string reply = LastToolResult(wire, id);
                                    Require(reply.Contains("arguments.reference") && reply.Contains("operation=stand_by") &&
                                        (id == "move-details" || reply.Contains("site_move_arguments")),
                                        "the actual tool response gives the accepted site-reference field and both sealed effects for " + id);
                                }
                                Require(ledger.Count == before, "malformed single actions leave the original task unchanged");
                                return Turn(proposal(returnedWitness));
                            });
                            exchanges.Add(
                                wire =>
                                {
                                    string receipt = LastToolResult(wire);
                                    returnedReason = Regex.Match(receipt, @"原因类别：([a-z_]+)") is Match code && code.Success ?
                                        code.Groups[1].Value : receipt.Contains(" · accepted · ") ? "accepted" : "native-plan-rejected";
                                    if (compareOldSiteStay) return Text(ledger.Count > before ? "已受理。" : "未受理。");
                                    var repeat = (Dictionary<string, object>)proposal(returnedWitness);
                                    repeat["id"] = "repeat-site-effect";
                                    return Turn(repeat);
                                });
                            if (!compareOldSiteStay) exchanges.Add(_ => Text("按当前回执继续。"));
                            Send(requested, exchanges.ToArray());
                            if (compareOldSiteStay)
                            {
                                Require(ledger.Count == before, "378086d9 comparison: the old candidate really fails to admit " + name);
                                Console.WriteLine($"SITE-STAY baseline {name}: real Shimmer witness={returnedWitness != null}; admission={returnedReason}; job delta=0.");
                                return;
                            }
                            var start = TaskView();
                            Require(start?.State == "accepted" && start.GoalId != Guid.Empty && ledger.Count == before + 1,
                                "the production path admits exactly one scoped site goal for " + name + ": " + returnedReason);
                            if (interveningLookup)
                            {
                                const string travelChange = "这趟别用晶塔。";
                                Send(travelChange,
                                    _ => Turn(Use("hold-mode-meaning", "interpret_player_request", Fields(("act", "revise"),
                                        ("evidence", travelChange), ("travel", "forbidden_pylon")))),
                                    _ => Turn(Use("hold-mode-change", "revise_goal_travel", Fields(("goal_id", start.GoalId.ToString("N")),
                                        ("mode", "forbidden_pylon")))),
                                    _ => Text("已改交通。"));
                                Require(TaskView()?.GoalId == start.GoalId && TaskView()?.TaskId == start.TaskId &&
                                    Get(ledger[start.TaskId], "TravelMethod").ToString() == "ForbidPylon",
                                    "ordinary task admission owns a current goal that can revise live travel after an intervening read");
                                Console.WriteLine("PASS native submitted site goal retains its earlier observation and actual task under transport revision.");
                            }
                            for (int tick = 0; tick < 1100 && TaskView()?.IsActive == true; tick++)
                            {
                                Call(siteMemory, "Update", (ulong)Main.GameUpdateCount + 1);
                                scene.StepOwner(Vector2.Zero);
                            }
                            var arrivedAtSite = TaskView();
                            Require(arrivedAtSite?.State == "succeeded" && arrivedAtSite.GoalId == start.GoalId && arrivedAtSite.TaskId == start.TaskId &&
                                !resident.wet && Math.Abs(resident.Center.X / 16 - pool) < 8 &&
                                GetOptional(scene.Actor, "TaskTravel") is object hold && (bool)Get(hold, "Arrived"),
                                "the original body actually walks to a dry Shimmer bank and stays on " + name + ": " + arrivedAtSite?.Detail);
                            Console.WriteLine($"SITE-STAY fixed {name}: result={arrivedAtSite.State}; real site={returnedWitness != null}; dry arrival x={resident.Bottom.X:F2}; one goal and task.");
                        }

                        Scenario("declared-stay-combined", true, _ => Registered("stay", false));
                        Scenario("declared-arrive-and-stay", false, _ => Registered("arrive", true));
                        Scenario("native-move-and-hold", false, site => Task("site-effect", MoveAt(site), Stay()));
                        Scenario("native-investigate-and-hold", true, site => Task("site-effect", InspectAt(site)));
                        if (compareOldSiteStay) return;

                        int closedWithoutWrite = ledger.Count;
                        Send(liveWords, _ => Meaning(liveWords, PositionGrant(named: false), Grant("stand_by", ("destination", "site"))),
                            _ => Turn(FindInitial("standby-public-read", ("liquid", "shimmer"), ("purpose", "stand"))),
                            wire => Turn(Use("standby-public-invalid", "start_local_task", Fields(("operation", "move_to"),
                                ("site", SiteFromResult(wire)), ("arguments", Fields(("destination", "site")))))),
                            _ => Text("我会保留现场记录。"),
                            _ => Text("我会保留现场记录。"));
                        var publicEntries = ((IEnumerable<LlmHistoryEntry>)Get(View(), "Entries")).Reverse().TakeWhile(entry => entry.Kind != "user").ToArray();
                        Require(ledger.Count == closedWithoutWrite && publicEntries.Any(entry => entry.Text.Contains("队友还没有出发")) &&
                            publicEntries.All(entry => !entry.Text.Contains("arguments.reference") && !entry.Text.Contains("operation=stand_by")),
                            "observable player history reports the pending trip without exposing model parameter instructions");

                        const string moveOnly = "去那片泛着紫亮光的液体边找块干地，别留在那里等我。";
                        Send(moveOnly, _ => Meaning(moveOnly, Grant("move_to", ("liquid", "shimmer"), ("purpose", "stand"))),
                            _ => Turn(FindInitial("move-only-site", ("liquid", "shimmer"), ("purpose", "stand"))),
                            _ => Turn(Use("move-only-details", "find_game", Fields(("kind", "details"), ("operation", "move_to")))),
                            wire =>
                            {
                                Require(!LastToolResult(wire, "move-only-details").Contains("operation=stand_by"),
                                    "stronger site hints cannot add a stay to a sealed travel-only request");
                                return Text("只前往指定地点。");
                            }, _ => Text("只前往指定地点。"));
                        Require(ledger.Count == closedWithoutWrite, "read-only details leave travel-only request unsubmitted");
                        Console.WriteLine("PASS native site argument correction sends exact delivery fields only to the model; the held-out real wording still lands on a dry bank.");

                        void Refuse(string name, object[] grants, Func<string, object> proposal, bool correction = false)
                        {
                            int before = ledger.Count;
                            var exchanges = new List<Func<string, string>> { _ => Meaning(words, grants),
                                _ => Turn(FindInitial("same-site-read", ("liquid", "shimmer"), ("purpose", "stand"))),
                                wire => Turn(proposal(SiteFromResult(wire))),
                                wire =>
                                {
                                    string receipt = LastToolResult(wire, "site-effect");
                                    Require(receipt.Contains("rejected") && (!correction || receipt.Contains("site_witness")),
                                        "the host refuses this particular site shape: " + receipt);
                                    return Text("没有接单。");
                                } };
                            if (correction) exchanges.Add(_ => Text("没有接单。"));
                            Send(words, exchanges.ToArray());
                            Require(ledger.Count == before, "native admission refuses " + name);
                        }
                        Refuse("travel without authorized stay", new[] { Grant("move_to", ("liquid", "shimmer"), ("purpose", "stand")) },
                            site => Task("site-effect", MoveAt(site), Stay()));
                        Refuse("an unrelated authorized here hold", new[] { PositionGrant(), Grant("stand_by", ("destination", "here")) },
                            site => Task("site-effect", MoveAt(site), Stay()));
                        Refuse("an invented destination receipt", new[] { PositionGrant() },
                            _ => Task("site-effect", MoveAt("site:" + Guid.NewGuid().ToString("N")), Stay()), correction: true);
                        Refuse("a substituted liquid in the work step", new[] { PositionGrant() }, site =>
                            Task("site-effect", Fields(("operation", "investigate_site"), ("arguments",
                                Fields(("site", site), ("liquid", "honey"), ("purpose", "stand"), ("finish", "stay"))))), correction: true);
                        Refuse("two separate holds from one commission", new[] { PositionGrant() }, site => Task("site-effect", MoveAt(site), Stay(), Stay()));
                        int beforeOtherWitness = ledger.Count;
                        Send(words, _ => Meaning(words, Grant("move_to", ("liquid", "shimmer"), ("purpose", "stand"), ("finish", "stay"),
                                ("reference", firstNativeWitness))),
                            _ => Turn(FindInitial("different-native-witness", ("liquid", "shimmer"), ("purpose", "stand"), ("radius", 100))),
                            wire =>
                            {
                                string other = SiteFromResult(wire);
                                Require(other != firstNativeWitness, "a different native site scope produces its own real witness");
                                return Turn(Task("wrong-explicit-reference", MoveAt(other), Stay()));
                            },
                            _ => Text("地点不符。"));
                        Require(ledger.Count == beforeOtherWitness, "a second real site witness cannot substitute an explicitly granted reference");
                        Console.WriteLine("PASS site-stay counterexamples: no added stay, mismatched hold location, forged reference, altered liquid, or duplicate effect can admit.");
                        player.Bottom = resident.Bottom = new Vector2(source * 16 + 8, floor * 16);
                        player.velocity = resident.velocity = Vector2.Zero;
                    }

                    int beforeSite = ledger.Count;
                    const string readSite = "只看看50格内那片发亮的液体。";
                    Send(readSite,
                        _ => Turn(Use("read-sites-meaning", "interpret_player_request", Fields(("act", "read")))),
                        _ => Turn(FindInitial("invalid-query", ("liquid", "shimmer"), ("finish", "stay")),
                            FindInitial("wide-query", ("liquid", "shimmer"), ("radius", 70))),
                        wire =>
                        {
                            Require(wire.Contains("site_selector") && wire.Contains("site_constraint"),
                                "the public lookup rejects fake task arguments and a widened player search distance");
                            return Turn(FindInitial("read-native-query", ("liquid", "shimmer"), ("purpose", "stand")));
                        },
                        wire =>
                        {
                            Require(ActualPoolSeen(wire) && wire.Contains("radius=50"),
                                "structured selectors observe the real rare liquid and retain the player's search limit");
                            return Turn(Use("read-witness-is-not-admission", "interpret_goal",
                                Fields(("intent", "commission"), ("subject", "微光"), ("action", "stay"), ("liquid", "shimmer"), ("commit", true))));
                        },
                        wire =>
                        {
                            Require(wire.Contains("player_semantics"), "an actual read-only site witness cannot create an execution grant");
                            return Text("已看到微光。");
                        });
                    Require(ledger.Count == beforeSite && GetOptional(scene.Actor, "TaskWork") == null,
                        "the lookup and forged action do not create a native task");

                    const string unbound = "你先到那片泛着紫亮光的液体边找块干地，等我会合。";
                    Send(unbound,
                        _ => Meaning(unbound, Grant("stand_by")),
                        _ => Turn(FindInitial("needs-selector")),
                        wire =>
                        {
                            Require(wire.Contains("site_selector"), "an unresolved description points to the real structured lookup fields");
                            return Turn(FindInitial("structured-selector", ("liquid", "shimmer")));
                        },
                        wire =>
                        {
                            Require(ActualPoolSeen(wire), "a natural description can be investigated using a structured read");
                            return Turn(Use("query-cannot-seal-location", "interpret_goal",
                                Fields(("intent", "commission"), ("subject", "微光"), ("action", "stay"), ("liquid", "shimmer"), ("commit", true))));
                        },
                        wire =>
                        {
                            Require(wire.Contains("site_reference"), "a query's chosen selector cannot add the location to an unscoped written proposal");
                            return Text("地点还需确认。");
                        });
                    Require(ledger.Count == beforeSite && GetOptional(scene.Actor, "TaskWork") == null,
                        "the proposal cannot borrow additional authority from the read result");

                    const string commission = "我指的是微光池。你先在它岸边找块能站的干地等我。";
                    object StandScope(string selector) => Grant("stand_by", ("subject", "微光池"), ("destination", selector),
                        ("finish", "stay"), ("purpose", "stand"), ("liquid", "shimmer"));
                    object CommissionMeaning(string id, string evidence, object scope) => Use(id, "interpret_player_request",
                        Fields(("act", "commission"), ("evidence", evidence), ("effects", new[] { scope })));
                    Send(commission,
                        wire =>
                        {
                            Require(wire.Contains("\"required\":[\"evidence\",\"effects\"]") && wire.Contains("连续逐字引文"),
                                "the actual provider schema makes the evidence requirement discoverable");
                            return Turn(Use("missing-quotation", "interpret_player_request",
                                Fields(("act", "commission"), ("effects", new[] { StandScope("site") }))));
                        },
                        wire =>
                        {
                            Require(wire.Contains("semantic_evidence_missing"), "missing quotation gives the exact correction reason");
                            return Turn(CommissionMeaning("invented-quotation", "我需要你去看一看。", StandScope("site")));
                        },
                        wire =>
                        {
                            Require(wire.Contains("semantic_evidence_source"), "invented evidence is rejected without sealing the scope");
                            return Turn(CommissionMeaning("wrong-scope-type", commission, Grant("stand_by", ("radius", "很近"))));
                        },
                        wire =>
                        {
                            Require(wire.Contains("semantic_scope_type"), "a wrongly typed scope has a different correction");
                            return Turn(CommissionMeaning("uncanonical-selector", commission, StandScope("unresolved")));
                        },
                        wire =>
                        {
                            Require(wire.Contains("semantic_scope_selector"), "an unresolved destination has explicit selector guidance");
                            return Turn(CommissionMeaning("wrong-effect", commission, Grant("observe_tiles")));
                        },
                        wire =>
                        {
                            Require(wire.Contains("semantic_effect"), "a read-only observation cannot be sealed as the commissioned effect");
                            return Turn(CommissionMeaning("corrected-meaning", "你先在它岸边找块能站的干地等我。", StandScope("site")));
                        },
                        wire =>
                        {
                            Require(wire.Contains("已独立判读") && ledger.Count == beforeSite,
                                "the corrected verbatim quotation and canonical scope are sealed without admitting a task");
                            return Turn(FindInitial("sealed-natural-query"));
                        },
                        wire =>
                        {
                            Require(ActualPoolSeen(wire) && wire.Contains("实际查询 query_sites") && wire.Contains("未受理行动") &&
                                ledger.Count == beforeSite, "bare public sites resolves authorized language scope and never admits a task");
                            return Turn(Use("commission-plan", "interpret_goal", Fields(("intent", "commission"), ("subject", "微光池"),
                                ("action", "stay"), ("liquid", "shimmer"), ("commit", true))));
                        },
                        body => Text("已受理去微光等待。"));
                    var admitted = TaskView();
                    Require(admitted != null && admitted.GoalId != Guid.Empty && admitted.TaskId != Guid.Empty,
                        "native task ledger accepted an actual scoped commissioning action");
                    var registeredChat = ((System.Collections.IDictionary)Get(host, "chats"))[(profile.OwnerId, profileId)];
                    var registeredSite = (CompanionTaskOutcome)Get(Get(registeredChat, "Goal"), "SiteObservation");
                    Require(ActualPoolSeen(registeredSite.Detail), "the formal goal consumes the same independently grounded pre-admission native witness");
                    Console.WriteLine("PASS semantic wire and correction: separate quote, type, selector, effect and revision reasons; repeated errors close; a corrected request reaches the native task.");
                    Console.WriteLine("PASS public sites before goal: native rare liquid on ready index, bounded actual selectors, no task before a separate commission, and no authority from a read witness.");

                    var job = ledger[admitted.TaskId];
                    var navigation = Get(Get(scene.Actor, "Behavior"), "Navigator");
                    for (int i = 0; i < 3; i++) scene.StepOwner(Vector2.Zero);
                    Require(TaskView().IsActive && Get(job, "TravelMethod").ToString() == "Automatic" && !(bool)Get(navigation, "PylonConfirmed"),
                        "ongoing original route begins in automatic mode before the player asks for a mandatory pylon");
                    NativeCompanionFacilityFollowChecks.PlacePylon(source, pylonRow, TeleportPylonType.Victory);
                    NativeCompanionFacilityFollowChecks.PlacePylon(exit, pylonRow, TeleportPylonType.Underground);
                    Main.npc[0] = NativeCompanionFacilityFollowChecks.PylonResident(NPCID.Guide, 0, exit + 3, floor);
                    Main.npc[1] = NativeCompanionFacilityFollowChecks.PylonResident(NPCID.Merchant, 1, exit + 4, floor);
                    string entryPylon = Lang.GetItemNameValue(ItemID.TeleportationPylonVictory);
                    string exitPylon = Lang.GetItemNameValue(ItemID.TeleportationPylonUnderground);
                    string change = "走到哪儿了？这趟一定从" + entryPylon + "传到" + exitPylon + "，然后照原计划到岸边等我。别用虫洞药水。";
                    const string pylonHint = "本条消息已封存两座指定晶塔";
                    string entranceRef = "pylon:" + source + ":" + pylonRow + ":" + (int)TeleportPylonType.Victory;
                    string exitRef = "pylon:" + exit + ":" + pylonRow + ":" + (int)TeleportPylonType.Underground;
                    object ReadStatus(string id) => Use(id, "interpret_goal", Fields(("intent", "status")));
                    object SealRoute(string id, string words, params object[] effects) => Use(id, "interpret_player_request",
                        Fields(("act", "revise"), ("evidence", words), ("travel", "required_pylon"), ("wormhole", "forbid"),
                            ("source_pylon_name", entryPylon), ("destination_pylon_name", exitPylon), ("effects", effects)));
                    object ObserveTowers(string id) => Use(id, "find_game", Fields(("kind", "observe"), ("operation", "observe_travel")));
                    object UseTowers(string id, Guid goalId) => Use(id, "revise_goal_travel", Fields(("goal_id", goalId.ToString("N")),
                        ("mode", "required_pylon"), ("source_pylon", entranceRef), ("destination_pylon", exitRef)));
                    void RequireSealHandoff(string body, string sealId, string readId)
                    {
                        string seal = ToolReceipt(body, sealId);
                        string status = ToolReceipt(body, readId);
                        Require(seal.Split(new[] { pylonHint }, StringSplitOptions.None).Length == 2 &&
                            seal.Contains("observe_travel") && seal.Contains("revise_goal_travel") &&
                            seal.Contains("source_pylon") && seal.Contains("destination_pylon") &&
                            !status.Contains(pylonHint) && !status.Contains("rejected") && status.Contains(admitted.Title) &&
                            TaskView().GoalId == admitted.GoalId && TaskView().TaskId == admitted.TaskId &&
                            Get(job, "TravelMethod").ToString() == "Automatic" && !(bool)Get(navigation, "PylonConfirmed"),
                            "exactly one private sealed handoff in either order leaves the genuine status and current native route untouched");
                    }

                    const string statusOnly = "队友走到哪儿了？";
                    Send(statusOnly,
                        _ => Turn(Use("status-only-meaning", "interpret_player_request", Fields(("act", "read"))), ReadStatus("status-only-read")),
                        body =>
                        {
                            Require(!ToolReceipt(body, "status-only-meaning").Contains(pylonHint) &&
                                !ToolReceipt(body, "status-only-read").Contains(pylonHint), "a pure status turn receives no authority or route handoff");
                            return Text("正在前往微光岸。");
                        });

                    string mixedChange = change + "把最后的待命改成跟随我。";
                    Send(mixedChange,
                        _ => Turn(ReadStatus("mixed-status"), SealRoute("mixed-meaning", mixedChange, Grant("follow_owner"))),
                        body =>
                        {
                            Require(ToolReceipt(body, "mixed-meaning").Contains("已独立判读") &&
                                !ToolReceipt(body, "mixed-meaning").Contains(pylonHint), "mixed effects do not advertise the travel-only tool");
                            return Turn(UseTowers("mixed-route-denied", admitted.GoalId));
                        },
                        body =>
                        {
                            string rejection = ToolReceipt(body, "mixed-route-denied");
                            Require(rejection.Contains("mixed_goal_revision") && Get(job, "TravelMethod").ToString() == "Automatic",
                                "mixed effects still cannot apply the travel-only operation: " + rejection);
                            return Text("原任务继续。");
                        });

                    Send(change,
                        _ => Turn(ReadStatus("status-first"), SealRoute("status-then-seal", change)),
                        body =>
                        {
                            RequireSealHandoff(body, "status-then-seal", "status-first");
                            return Turn(ObserveTowers("first-order-observe"), UseTowers("first-order-premature", admitted.GoalId),
                                UseTowers("first-order-wrong-goal", Guid.NewGuid()));
                        },
                        body =>
                        {
                            string observed = ToolReceipt(body, "first-order-observe");
                            Require(observed.Contains(entranceRef) && observed.Contains(exitRef) &&
                                ToolReceipt(body, "first-order-premature").Contains("travel_reference") &&
                                ToolReceipt(body, "first-order-wrong-goal").Contains("goal_stale") &&
                                Get(job, "TravelMethod").ToString() == "Automatic", "guidance never submits or borrows sites before actual delivery, or for another goal");
                            return Turn(UseTowers("first-order-revise", admitted.GoalId));
                        },
                        body =>
                        {
                            Require(ToolReceipt(body, "first-order-revise").Contains("已受理当前目标的交通改法") &&
                                Get(job, "TravelMethod").ToString() == "RequirePylon" && (bool)Get(job, "ForbidWormhole"),
                                "status-before-seal changes the native route only on the later authorized call");
                            return Text("原任务已改用晶塔。");
                        });
                    const string resetMethod = "把交通恢复为自动。";
                    Send(resetMethod,
                        _ => Turn(Use("auto-meaning", "interpret_player_request", Fields(("act", "revise"), ("evidence", resetMethod), ("travel", "auto")))),
                        _ => Turn(Use("auto-route", "revise_goal_travel", Fields(("goal_id", admitted.GoalId.ToString("N")), ("mode", "auto")))),
                        body =>
                        {
                            Require(ToolReceipt(body, "auto-route").Contains("已受理当前目标的交通改法") &&
                                Get(job, "TravelMethod").ToString() == "Automatic" && (bool)Get(job, "ForbidWormhole"),
                                "task keeps the unrevoked restriction while the original player resets its travel method");
                            return Text("已按自动交通继续。");
                        });

                    Send(change,
                        body =>
                        {
                            Require(body.Contains("\"enum\":[\"chat\",\"status\"]") && body.Contains("\"maxProperties\":1"),
                                "the before-sealing schema exposes the same exact status shape the host reads");
                            return Turn(SealRoute("revise-meaning", change), ReadStatus("seal-then-status"));
                        },
                        body =>
                        {
                            RequireSealHandoff(body, "revise-meaning", "seal-then-status");
                            return Turn(Use("read-status-with-location", "interpret_goal", Fields(("intent", "status"), ("subject", "微光池"))));
                        },
                        body =>
                        {
                            string correction = ToolReceipt(body, "read-status-with-location");
                            Require(correction.Contains("status_arguments") && correction.Contains("进度只读查询用 interpret_goal") &&
                                !correction.Contains(pylonHint), "the provider gets the corrected read shape without a duplicate route hint");
                            return Turn(ReadStatus("read-current-status"));
                        },
                        body =>
                        {
                            string correctedStatus = ToolReceipt(body, "read-current-status");
                            Require(correctedStatus.Contains(admitted.Title) && !correctedStatus.Contains(pylonHint) &&
                                (Guid)Get(job, "Id") == admitted.TaskId,
                                "the corrected original status only reports the actual task");
                            return Detail("details-move", "move_to");
                        },
                        body => Detail("details-destination", "observe_destinations"),
                        body => Detail("details-recall", "recall_to_owner"),
                        body => Turn(Use("observe-pylons", "find_game", Fields(("kind", "observe"), ("operation", "observe_travel")))),
                        body =>
                        {
                            Require(!body.Contains("\"tool_choice\":\"none\""), "distinct registry details leave action tools available");
                            return Turn(ReadStatus("read-status"), UseTowers("revise-route", admitted.GoalId));
                        },
                        body => Text("当前目标已改用晶塔，实际传送和抵达仍待核对。"));
                    var revised = TaskView();
                    Require(revised.GoalId == admitted.GoalId && revised.TaskId == admitted.TaskId &&
                        Get(job, "TravelMethod").ToString() == "RequirePylon" && (bool)Get(job, "ForbidWormhole") &&
                        Equals(Get(job, "SourcePylon"), new Point(source, pylonRow)) && Equals(Get(job, "DestinationPylon"), new Point(exit, pylonRow)),
                        "compound status retains the same-goal route revision and its explicit prohibition");
                    Console.WriteLine("PASS private pylon handoff once for status then seal and seal then status; mixed effects, premature references and wrong goals remain read-only or rejected.");
                    var progress = (LlmChatProgress)Get(View(), "Progress");
                    Require(progress.Exchanges.Any(exchange => exchange.Completion.StructuredCalls == 2 && exchange.LocalToolsEnabled &&
                        exchange.AdvertisedTools > 2 && !exchange.WireToolsDisabled && exchange.Dispatched == 2 && exchange.HostAdmitted),
                        "same process records the actual provider tool permission, endpoint and native admission separately");

                    player.Bottom = new Vector2((source + 3) * 16 + 8, floor * 16);
                    resident.inventory[0] = new Item(ItemID.WormholePotion) { stack = 2 };
                    Vector2 oldPosition = resident.position;
                    const string recall = "撤回之前的虫洞限制。现在先用虫洞药水传到我身边，再继续去微光。";
                    Send(recall,
                        input => Turn(Use("recall-meaning", "interpret_player_request", Fields(("act", "revise"), ("evidence", recall),
                            ("wormhole", "allow"), ("effects", new[] { Fields(("effect", "recall_to_owner")) })))),
                        input => Turn(Use("recall-transport", "recall_via_owner", Fields(("goal_id", admitted.GoalId.ToString("N"))))),
                        input => Text("传送已经按游戏回执结算。"));
                    var afterRecall = TaskView();
                    Require(afterRecall?.GoalId == admitted.GoalId && afterRecall.TaskId == admitted.TaskId &&
                        resident.inventory[0].stack == 1 && resident.position != oldPosition && Vector2.Distance(resident.Bottom, player.Bottom) <= 18f,
                        "one verified native wormhole debit and arrival remain associated with the same active goal and task");
                    Console.WriteLine("PASS production chat wire: sealed read, native commission, three distinct real details, compound status and same-goal required-pylon revision.");
                    Console.WriteLine("PASS same-goal native wormhole leg: one actual potion debit, owner vicinity arrival and original goal/task retained.");

                    int transfers = 0;
                    Vector2 actualExit = default;
                    void StepPylon()
                    {
                        Vector2 before = resident.Bottom;
                        scene.StepOwner(Vector2.Zero);
                        if ((bool)Get(navigation, "PylonConfirmed") && actualExit == default) actualExit = resident.Bottom;
                        if (Vector2.DistanceSquared(before, resident.Bottom) > 100 * 100) transfers++;
                    }
                    for (int tick = 0; tick < 1000 && TaskView()?.IsActive == true && actualExit == default; tick++) StepPylon();
                    Require(transfers == 1 && Math.Abs(actualExit.X - (exit * 16 + 18)) <= 3f && TaskView()?.IsActive == true,
                        "the named facilities yield one original pylon receipt before the new site range: " + TaskView()?.Detail);

                    var chats = (System.Collections.IDictionary)Get(host, "chats");
                    var chat = chats.Values.Cast<object>().Single(session => (Guid)Get(session, "Profile") == profileId);
                    var originalGoal = Get(chat, "Goal");
                    var originalPermission = Get(originalGoal, "Permission");
                    var originalOrigins = ((IEnumerable<ValueTuple<Guid, string>>)Get(originalGoal, "PlanOrigins")).ToArray();
                    const string range = "改成60格内找。";
                    Send(range,
                        _ => Turn(Use("range-meaning", "interpret_player_request", Fields(("act", "revise"), ("evidence", range),
                            ("effects", new[] { Grant("stand_by", ("liquid", "shimmer"), ("radius", 60)) })))),
                        _ => Turn(Use("range-revise", "interpret_goal", Fields(("intent", "revise"), ("radius", 60)))),
                        _ => Turn(Use("range-start", "start_local_task", Fields())),
                        _ => Text("已调整现场搜索范围。"));
                    var rangeTask = TaskView();
                    var rangeGoal = Get(chat, "Goal");
                    var rangeJob = ledger[rangeTask.TaskId];
                    var rangeOrigins = ((IEnumerable<ValueTuple<Guid, string>>)Get(rangeGoal, "PlanOrigins")).ToArray();
                    Require(rangeTask.GoalId == admitted.GoalId && rangeTask.TaskId != admitted.TaskId &&
                        ReferenceEquals(originalPermission, Get(rangeGoal, "Permission")) &&
                        ((IEnumerable<Guid>)Get(rangeGoal, "PreviousTasks")).Contains(admitted.TaskId) &&
                        rangeOrigins.Length == originalOrigins.Length + 1 && rangeOrigins.Take(originalOrigins.Length).SequenceEqual(originalOrigins) &&
                        rangeOrigins.Last().Item2 == range &&
                        Get(rangeJob, "TravelMethod").ToString() == "RequirePylon" &&
                        Equals(Get(rangeJob, "SourcePylon"), Get(job, "SourcePylon")) &&
                        Equals(Get(rangeJob, "DestinationPylon"), Get(job, "DestinationPylon")),
                        "a real range-only revision keeps the old permission, admitted task history and both mandatory named facilities");
                    Console.WriteLine("PASS scope-only revision kept the original authority, plan history and mandatory facilities");

                    for (int tick = 0; tick < 1000 && TaskView()?.IsActive == true; tick++) StepPylon();
                    var arrived = TaskView();
                    var rangeTravel = GetOptional(scene.Actor, "TaskTravel");
                    Console.WriteLine($"CHAT PYLON transfers={transfers} candidates={Get(navigation, "PylonCandidates")} " +
                        $"from={Get(rangeJob, "SourcePylon")} to={Get(rangeJob, "DestinationPylon")} target={(rangeTravel == null ? null : Get(rangeTravel, "Feet"))} " +
                        $"exit={actualExit} shore={resident.Bottom} task={arrived?.State}/{arrived?.Detail}");
                    Require(arrived?.GoalId == admitted.GoalId && arrived.TaskId == rangeTask.TaskId && arrived.State == "succeeded" &&
                        transfers == 1 && Math.Abs(actualExit.X - (exit * 16 + 18)) <= 3f && resident.Bottom.X > actualExit.X + 72 &&
                        Math.Abs(resident.Center.X / 16 - pool) < 8 && !resident.wet &&
                        (bool)Get(Get(scene.Actor, "TaskTravel"), "Arrived"),
                        "same player-issued goal consumes the native pylon receipt, walks out, and settles into real dry Shimmer standby");
                    Vector2 stable = resident.Bottom;
                    for (int tick = 0; tick < 16; tick++) scene.StepOwner(Vector2.Zero);
                    Require(!resident.wet && Vector2.DistanceSquared(stable, resident.Bottom) < 16 * 16, "native standby remains on the dry Shimmer shore");
                    Console.WriteLine("PASS same-body complete chain from player chat through required native pylon, onward walk and original Shimmer standby.");

                    CheckNativeMixedRevision();

                    void CheckNativeMixedRevision()
                    {
                        player.Bottom = resident.Bottom = new Vector2(source * 16 + 8, floor * 16);
                        player.velocity = resident.velocity = Vector2.Zero;
                        Call(Get(scene.Actor, "Behavior"), "PositionChanged", resident);
                        const string request = "先去微光池边实查落脚处。收尾：原地待命。";
                        var reach = Fields(("operation", "investigate_site"),
                            ("arguments", Fields(("liquid", "shimmer"), ("purpose", "stand"), ("finish", "arrive"))));
                        var wait = Fields(("operation", "stand_by"));
                        var followStep = Fields(("operation", "follow_owner"));
                        object Stage(string id, params object[] steps) => Fields(("id", id), ("steps", steps));
                        Send(request, _ => Meaning(request, Grant("move_to", ("destination", "site"), ("liquid", "shimmer"),
                                ("purpose", "stand"), ("finish", "arrive")), Grant("stand_by")),
                            _ => Turn(Use("mixed-native-plan", "interpret_goal", Fields(("intent", "plan"), ("subject", "微光岸后收尾"),
                                ("requirements", new[] { Stage("shore", reach), Stage("finish", wait) }))), Task("mixed-native-start", reach)),
                            body =>
                            {
                                Require(ToolReceipt(body, "mixed-native-start").Contains(" · accepted · "),
                                    "the production plan admits only the genuine in-transit first stage: " + body);
                                return Text("已出发寻找微光岸。");
                            });
                        var before = TaskView();
                        var mixedGoal = Get(chat, "Goal");
                        var mixedJob = ledger[before.TaskId];
                        for (int tick = 0; tick < 3; tick++) scene.StepOwner(Vector2.Zero);
                        int version = (int)Get(mixedGoal, "Version");
                        long epoch = (long)Get(chat, "ControlEpoch");
                        int count = ledger.Count, cursor = TaskView().StepIndex;
                        int potions = resident.inventory[0].stack;
                        var stages = Get(mixedGoal, "Stages");
                        var originReceipts = TaskView().Attempts.ToArray();
                        const string tailText = "把收尾换成一直跟着我";
                        string words = "到哪儿了？当前这趟必须从" + entryPylon + "传到" + exitPylon +
                            "，别用虫洞药水。" + tailText + "。";
                        object Mixed(string id, string stage, string from, object finish = null) =>
                            Use(id, "interpret_goal", Fields(("intent", "revise"), ("goal_id", before.GoalId.ToString("N")),
                                ("travel", Fields(("mode", "required_pylon"), ("source_pylon", from), ("destination_pylon", exitRef))),
                                ("requirements", new[] { Stage(stage, finish ?? followStep) })));
                        void NoHalf()
                        {
                            Require(ReferenceEquals(Get(chat, "Goal"), mixedGoal) && ReferenceEquals(Get(mixedGoal, "Stages"), stages) &&
                                (int)Get(mixedGoal, "Version") == version && (long)Get(chat, "ControlEpoch") == epoch &&
                                ledger.Count == count && TaskView().TaskId == before.TaskId && TaskView().StepIndex == cursor &&
                                Get(mixedJob, "TravelMethod").ToString() == "Automatic" && !(bool)Get(mixedJob, "ForbidWormhole") &&
                                resident.inventory[0].stack == potions,
                                "an invalid route or stage has neither half write nor original spending");
                        }

                        Send(words,
                            _ => Turn(ReadStatus("r6-mix-status"), SealRoute("r6-mix-seal", words,
                                Fields(("effect", "follow_owner"), ("evidence", tailText)))),
                            body =>
                            {
                                string seal = ToolReceipt(body, "r6-mix-seal");
                                Require(seal.Contains("observe_travel") && seal.Contains("travel 和 requirements") &&
                                    seal.Contains("finish") && !seal.Contains("revise_goal_travel") &&
                                    ToolReceipt(body, "r6-mix-status").Contains(before.Title), "the genuine composite gets one actionable unified handoff");
                                NoHalf();
                                return Turn(ObserveTowers("r6-mix-observe"), Mixed("r6-mix-premature", "finish", entranceRef));
                            },
                            body =>
                            {
                                Require(ToolReceipt(body, "r6-mix-premature").Contains("travel_reference") &&
                                    ToolReceipt(body, "r6-mix-observe").Contains(entranceRef), "same-group tower result is too early for a write");
                                NoHalf();
                                return Turn(Mixed("r6-mix-bad-stage", "shore", entranceRef));
                            },
                            body =>
                            {
                                Require(ToolReceipt(body, "r6-mix-bad-stage").Contains("已经受理或不存在"),
                                    "valid tower pair cannot consume the already-admitted stage");
                                NoHalf();
                                return Turn(Mixed("r6-mix-accept", "finish", entranceRef));
                            },
                            body =>
                            {
                                string result = ToolReceipt(body, "r6-mix-accept");
                                Require(result.Contains("已受理当前目标的交通改法") && result.Contains("已更新后续要求「finish」") &&
                                    ReferenceEquals(Get(chat, "Goal"), mixedGoal) && ledger.Count == count &&
                                    TaskView().TaskId == before.TaskId && TaskView().StepIndex == cursor &&
                                    (int)Get(mixedGoal, "Version") == version + 1 && (long)Get(chat, "ControlEpoch") == epoch + 1 &&
                                    TaskView().Attempts.Select(entry => entry.AttemptId).SequenceEqual(originReceipts.Select(entry => entry.AttemptId)) &&
                                    Get(mixedJob, "TravelMethod").ToString() == "RequirePylon" && (bool)Get(mixedJob, "ForbidWormhole"),
                                    "one proposal commits both changes over the same native job, receipts, cursor and goal: " + result);
                                return Turn(Mixed("r6-mix-replay", "finish", entranceRef), Mixed("r6-mix-other", "finish", entranceRef, wait));
                            },
                            body =>
                            {
                                Require(ToolReceipt(body, "r6-mix-replay").Contains("已更新后续要求「finish」") &&
                                    ToolReceipt(body, "r6-mix-other").Contains("effect_admitted") &&
                                    (int)Get(mixedGoal, "Version") == version + 1 && (long)Get(chat, "ControlEpoch") == epoch + 1,
                                    "only identical work gets readback and another proposal cannot consume the token");
                                return Text("交通和收尾已一起受理。");
                            });

                        lock (response)
                        {
                            response.Enqueue(body =>
                            {
                                Require(body.Contains("follow_owner") && body.Contains(before.GoalId.ToString("N")),
                                    "the real next-stage scheduler receives the revised future effect under the original goal ID");
                                return Turn(Task("r6-mix-native-tail", followStep));
                            });
                            response.Enqueue(body =>
                            {
                                Require(ToolReceipt(body, "r6-mix-native-tail").Contains(" · accepted · "),
                                    "the new native follow stage is accepted after real shore arrival");
                                return Text("已开始跟随。");
                            });
                        }

                        int jumpCount = 0;
                        Vector2 facilityExit = default;
                        for (int tick = 0; tick < 1300 && (TaskView().TaskId == before.TaskId || TaskView().IsActive); tick++)
                        {
                            Vector2 earlier = resident.Bottom;
                            scene.StepOwner(Vector2.Zero);
                            if (Vector2.DistanceSquared(earlier, resident.Bottom) > 100 * 100)
                            {
                                jumpCount++;
                                facilityExit = resident.Bottom;
                            }
                            Call(host, "PumpChat");
                            if (tick % 6 == 0) Thread.Sleep(1);
                        }
                        PumpUntil(() => GetOptional(chat, "Planner") == null);
                        var finished = TaskView();
                        var originalView = (CompanionTaskSnapshot)Get(mixedJob, "View");
                        Require(finished.GoalId == before.GoalId && finished.TaskId != before.TaskId && finished.State == "succeeded" &&
                            finished.Attempts.Any(entry => entry.Operation == "follow_owner" && entry.State == "succeeded") &&
                            originalView.Attempts.Any(entry => entry.Operation == "investigate_site" && entry.State == "succeeded") &&
                            jumpCount == 1 && Math.Abs(facilityExit.X - (exit * 16 + 18)) <= 3f &&
                            resident.inventory[0].stack == potions &&
                            (bool)Get(Get(scene.Actor, "TaskTravel"), "FollowOwner"),
                            "one original pylon transfer, a real shore arrival and the new body follow settle under the same goal: " + finished.Detail);
                        lock (response)
                        {
                            Require(fixtureFailure == null && response.Count == 0, "mixed native follow-up fully returns from the fixture");
                        }
                        Console.WriteLine("PASS R6 mixed: real tower references, both halves preflight and no-half controls, same identity and one epoch, exact replay, one native tower arrival then shore and FollowOwner. Explicit prohibition preserved two-phase budget.");
                    }

                    void CheckColloquialFishing()
                    {
                        const int water = westWater;
                        const int width = westWidth;
                        for (int x = water; x < water + width; x++)
                            for (int y = floor - 5; y < floor; y++)
                            {
                                Main.tile[x, y].liquid = 255;
                                Main.tile[x, y].liquidType(0);
                            }
                        resident.inventory[44] = new Item(ItemID.WoodFishingPole);
                        resident.inventory[45] = new Item(ItemID.Worm) { stack = 20 };
                        resident.armor[4] = new Item(ItemID.HighTestFishingLine);
                        if (Main.FishDropsDB == null)
                        {
                            Main.FishDropsDB = new Terraria.GameContent.FishDropRules.FishDropRuleList();
                            new Terraria.GameContent.FishDropRules.GameContentFishDropPopulator(Main.FishDropsDB).Populate();
                        }
                        player.Bottom = new Vector2((water - 4) * 16 + 8, floor * 16);
                        int BassCount() => resident.inventory.Where(item => item.type == ItemID.Bass).Sum(item => item.stack);
                        void FishingTick()
                        {
                            NativeQuickItemChecks.BeginWorldStep();
                            NativeCompanionFishingLineChecks.UpdateActorsAndProjectiles(resident);
                            Call(host, "Update", (ulong)Main.GameUpdateCount);
                        }
                        for (int tick = 0; tick < 60; tick++) FishingTick();
                        if (!compareOldSiteStay)
                        {
                            CheckNamedPondCatches();
                            player.Bottom = new Vector2((water - 4) * 16 + 8, floor * 16);
                            for (int tick = 0; tick < 60; tick++) FishingTick();
                        }
                        string colloquial = "竿和饵都在你那儿，从这个池子给我弄一条" + Lang.GetItemNameValue(ItemID.Bass) + "。";
                        int initialBass = BassCount();
                        Send(colloquial,
                            _ => Meaning(colloquial, Grant("fish_at", ("destination", "here"), ("quantity", 1), ("item_type", (int)ItemID.Bass))),
                            _ => Turn(Task("actual-semantics", Fish(1))),
                            input =>
                            {
                                Require(input.Contains("accepted"), "sealed fish request without any fishing verb was admitted: " + input);
                                return Text("已受理从水池弄一条鱼。");
                            });
                        Projectile floatInWater = null;
                        for (int tick = 0; tick < 2400 && floatInWater == null && TaskView()?.IsActive == true; tick++)
                        {
                            FishingTick();
                            var candidate = NativeCompanionFishingLineChecks.WetBobber(resident);
                            var activity = GetOptional(scene.Actor, "Fishing");
                            if (activity != null && (bool)Get(activity, "CastConfirmed") && candidate != null &&
                                candidate.Center.X >= water * 16 && candidate.Center.X < (water + width) * 16)
                                floatInWater = candidate;
                        }
                        Require(floatInWater != null, "wording outside the old directive table uses a real native wet float: " + TaskView()?.Detail);
                        NativeCompanionFishingLineChecks.DefineBite(floatInWater, ItemID.Bass);
                        for (int tick = 0; tick < 260 && TaskView()?.IsActive == true; tick++) FishingTick();
                        Require(BassCount() == initialBass + 1 && TaskView()?.State == "succeeded",
                            "the native catch and bounded chat task settle exactly one requested species");
                        Console.WriteLine("PASS production semantics without a fishing verb: real wet float, one native Bass grant and bounded task settlement.");
                        CheckApproachBinding();
                        for (int x = water; x < water + width; x++)
                            for (int y = floor - 5; y < floor; y++) Main.tile[x, y].liquid = 0;
                        player.Bottom = resident.Bottom = new Vector2(source * 16 + 8, floor * 16);
                        player.velocity = resident.velocity = Vector2.Zero;

                        void CheckNamedPondCatches()
                        {
                            var west = new MarkerRecord(Guid.NewGuid().ToString("N"), water + width + 2, namedFloor, 8, "西边池");
                            var east = new MarkerRecord(Guid.NewGuid().ToString("N"), eastWater - 3, namedFloor, 8, "东边池");
                            var markers = Get(host, "TaskMarkers");
                            double priorRockLayer = Main.rockLayer;
                            Main.rockLayer = namedFloor + 20;
                            Set(host, "TaskMarkers", (Func<IReadOnlyList<MarkerRecord>>)(() => new[] { west, east }));
                            player.Bottom = resident.Bottom = new Vector2((water + width + 3) * 16 + 8, namedFloor * 16);
                            player.velocity = resident.velocity = Vector2.Zero;
                            var behavior = Get(scene.Actor, "Behavior");
                            Call(behavior, "PositionChanged", resident);
                            for (int tick = 0; tick < 30; tick++) FishingTick();
                            int before = ledger.Count, fishBefore = BassCount();
                            resident.inventory[45] = new Item(ItemID.Worm) { stack = 20 };
                            const string first = "去地下西边池十六格内钓两条鱼";
                            const string second = "去地下东边池十六格内钓两条鱼";
                            const string words = first + "，然后" + second + "，最后回到我身边。";
                            const int radius = 16;
                            string Ref(MarkerRecord marker) => "marker:" + marker.Id;
                            object SiteGrant(MarkerRecord marker, string evidence) => Fields(("effect", "fish_at"), ("evidence", evidence),
                                ("scope", Fields(("subject", marker.Name), ("biome", "underground"), ("liquid", "water"),
                                    ("relative_to", "reference"), ("radius", radius), ("quantity", 2))));
                            object FishFrom(MarkerRecord marker, int pondRadius = radius) => Fields(("operation", "investigate_site"),
                                ("arguments", Fields(("biome", "underground"), ("liquid", "water"), ("finish", "fish"), ("purpose", "fish"),
                                    ("relative_to", "reference"), ("reference", Ref(marker)), ("radius", pondRadius), ("quantity", 2))));
                            var returnToOwner = Fields(("operation", "move_to"), ("arguments", Fields(("destination", "owner"))));
                            try
                            {
                                Send(words,
                                    _ => Meaning(words, SiteGrant(west, first), SiteGrant(east, second), Grant("move_to", ("destination", "owner"))),
                                    _ => Turn(Use("named-ponds", "find_game", Fields(("kind", "observe"), ("operation", "observe_destinations")))),
                                    wire =>
                                    {
                                        Require(wire.Contains(Ref(west)) && wire.Contains(Ref(east)), "both same-biome markers are real native observations");
                                        return Turn(Task("pond-reversed", FishFrom(east), FishFrom(west), returnToOwner),
                                            Task("pond-outside-lease", FishFrom(west), FishFrom(east, radius + 1), returnToOwner));
                                    },
                                    wire =>
                                    {
                                        Require(wire.Contains("全部请求的效果及对象") && wire.Contains("site_constraint") && ledger.Count == before &&
                                            GetOptional(scene.Actor, "Fishing") == null, "swapped markers and expanded radius are rejected with no native work: " + wire);
                                        return Turn(Task("ponds-then-return", FishFrom(west), FishFrom(east), returnToOwner));
                                    },
                                    wire => { Require(wire.Contains("accepted"), "both distinct named ponds and final return are admitted: " + wire); return Text("先后去两个池子，每处钓两条再回来。"); });
                                var pondJob = TaskView();
                                Require(ledger.Count == before + 1 && pondJob.StepCount == 3, "two separately bound fishing actions and a return form one native job");
                                for (int n = 0; n < 4; n++)
                                {
                                    Projectile bobber = null;
                                    int left = n < 2 ? water : eastWater, right = left + (n < 2 ? width : eastWidth);
                                    for (int tick = 0; tick < 4800 && bobber == null && TaskView().IsActive; tick++)
                                    {
                                        FishingTick();
                                        var activity = GetOptional(scene.Actor, "Fishing");
                                        if (activity != null && (bool)Get(activity, "CastConfirmed"))
                                            bobber = NativeCompanionFishingLineChecks.WetBobber(resident);
                                    }
                                    Require(bobber != null && bobber.Center.X >= left * 16 && bobber.Center.X < right * 16,
                                        "native cast " + (n + 1) + " reached its own actual water: " + TaskView().Detail +
                                        " body=" + resident.Bottom.ToTileCoordinates() + " route=" +
                                        (GetOptional(scene.Actor, "TaskTravel") is object travel ? Get(travel, "Feet") : null));
                                    Require(resident.ZoneDirtLayerHeight, "each asserted native catch is in the same actual underground layer");
                                    NativeCompanionFishingLineChecks.DefineBite(bobber, ItemID.Bass);
                                    for (int tick = 0; tick < 320 && BassCount() <= fishBefore + n && TaskView().IsActive; tick++) FishingTick();
                                    Require(BassCount() == fishBefore + n + 1, "native catch " + (n + 1) + " reached the companion inventory");
                                }
                                for (int tick = 0; tick < 4800 && TaskView().IsActive; tick++) FishingTick();
                                var settled = TaskView();
                                var catches = settled.Attempts.Where(attempt => attempt.Operation == "investigate_site" && attempt.State == "succeeded").ToArray();
                                var receipts = String.Join(" | ", settled.Attempts.Select(row => row.StepIndex + ":" + row.Operation + ":" + row.State + ":" + row.Completed));
                                Require(settled.TaskId == pondJob.TaskId && settled.GoalId == pondJob.GoalId && settled.State == "succeeded" &&
                                    catches.Select(row => row.StepIndex).SequenceEqual(new[] { 0, 1 }) && catches.All(row => row.Completed == 2) &&
                                    settled.Attempts.Any(row => row.StepIndex == 2 && row.Operation == "move_to" && row.State == "succeeded") &&
                                    Vector2.Distance(resident.Bottom, player.Bottom) < 10 * 16,
                                    "both named places produce two real catches apiece before the same task returns to the owner's actual position: " +
                                    settled.Detail + " / " + receipts + " / body=" + resident.Bottom + " owner=" + player.Bottom);
                                Console.WriteLine("PASS same-biome named ponds: reversed references and expanded radius rejected; distinct wet casts, 2+2 native catches and return under the same native job. " +
                                    receipts + " / body=" + resident.Bottom + " owner=" + player.Bottom);
                            }
                            finally
                            {
                                Main.rockLayer = priorRockLayer;
                                Set(host, "TaskMarkers", markers);
                                resident.Bottom = new Vector2(source * 16 + 8, floor * 16);
                                resident.velocity = Vector2.Zero;
                                Call(behavior, "PositionChanged", resident);
                            }
                        }

                        void CheckApproachBinding()
                        {
                            var far = new MarkerRecord(Guid.NewGuid().ToString("N"), 102, floor, 8, "另一端的远桥");
                            var bank = new MarkerRecord(Guid.NewGuid().ToString("N"), water - 4, floor, 8, "验收岸");
                            var previousMarkers = Get(host, "TaskMarkers");
                            Set(host, "TaskMarkers", (Func<IReadOnlyList<MarkerRecord>>)(() => new[] { far, bank }));
                            try
                            {
                                object Observe(string name) => Use("observe-marker", "find_game", Fields(("kind", "observe"),
                                    ("operation", "observe_destinations"), ("arguments", Fields(("filter", name)))));
                                object Move(string reference) => Fields(("operation", "move_to"),
                                    ("arguments", Fields(("destination", "reference"), ("reference", reference))));
                                object FishReference(string destination, string reference) => Fields(("operation", "fish_at"),
                                    ("arguments", Fields(("destination", destination), ("reference", reference), ("quantity", 1))));

                                int beforeApproach = ledger.Count;
                                string farReference = "marker:" + far.Id;
                                Send(oneFish,
                                    _ => Meaning(oneFish, Grant("fish_at", ("destination", "here"), ("quantity", 1))),
                                    _ => Turn(Observe(far.Name)),
                                    input =>
                                    {
                                        Require(input.Contains(farReference), "the forged approach invokes an existing distant marker");
                                        return Turn(Task("ignored-reference", Move(farReference), FishReference("here", farReference)));
                                    },
                                    input =>
                                    {
                                        Require(input.Contains("player_effect"), "a location ignored by fish_at here cannot authorize a separate trip");
                                        return Text("没有接单。");
                                    });
                                Require(ledger.Count == beforeApproach && GetOptional(scene.Actor, "Fishing") == null,
                                    "the plan created neither a distant travel job nor a fishing activity");

                                string bankRequest = "去验收岸钓一条鱼。";
                                string bankReference = "marker:" + bank.Id;
                                player.Bottom = resident.Bottom = new Vector2(source * 16 + 8, floor * 16);
                                player.velocity = resident.velocity = Vector2.Zero;
                                int fishBefore = BassCount();
                                var workAtBank = FishReference("reference", bankReference);
                                var bankPlan = new[] { Move(bankReference), workAtBank };
                                Send(bankRequest,
                                    _ => Meaning(bankRequest, Grant("fish_at", ("destination", "reference"), ("reference", bankReference), ("quantity", 1))),
                                    _ => Turn(Observe(bank.Name)),
                                    input =>
                                    {
                                        Require(input.Contains(bankReference), "the genuine bank reference was returned by the original marker query");
                                        if (Environment.GetEnvironmentVariable("JUEMINGR_SITE_STAY_COMPARE_378") == "1")
                                            return Turn(Task("shared-reference", bankPlan));
                                        return Turn(Use("bank-alternatives", "interpret_goal", Fields(("intent", "plan"),
                                            ("subject", bank.Name), ("requirements", new[] { Fields(("id", "verified-catch"),
                                                ("steps", new[] { workAtBank }), ("alternatives", new[] { bankPlan })) }))),
                                            Use("bank-approach", "start_local_task", Fields(("steps", bankPlan))));
                                    },
                                    wire =>
                                    {
                                        Require(wire.Contains("accepted"), "the verified same-bank approach and catch are admitted: " + wire);
                                        return Text("已受理岸边钓鱼。");
                                    });
                                Require(ledger.Count == beforeApproach + 1, "the common consumed reference admits the approach and fish task together");
                                if (Environment.GetEnvironmentVariable("JUEMINGR_SITE_STAY_COMPARE_378") != "1")
                                    Require(GetOptional(ledger[TaskView().TaskId], "GoalOutputMap") is IReadOnlyList<int?> outputs &&
                                        outputs.Count == 2 && outputs[0] == null && outputs[1] == 0,
                                        "adding the equivalent approach preserves the catch's stable goal output");
                                Projectile bobber = null;
                                for (int tick = 0; tick < 1600 && bobber == null && TaskView()?.IsActive == true; tick++)
                                {
                                    FishingTick();
                                    var activity = GetOptional(scene.Actor, "Fishing");
                                    if (activity != null && (bool)Get(activity, "CastConfirmed"))
                                        bobber = NativeCompanionFishingLineChecks.WetBobber(resident);
                                }
                                Require(bobber != null && bobber.Center.X >= water * 16 && bobber.Center.X < (water + width) * 16,
                                    "the shared reference moves the real body to the actual bank and casts in this pool: " + TaskView()?.Detail);
                                NativeCompanionFishingLineChecks.DefineBite(bobber, ItemID.Bass);
                                for (int tick = 0; tick < 260 && TaskView()?.IsActive == true; tick++) FishingTick();
                                Require(BassCount() == fishBefore + 1 && TaskView()?.State == "succeeded" &&
                                    TaskView().Attempts.Any(attempt => attempt.Operation == "move_to" && attempt.State == "succeeded"),
                                    "the admitted same-reference native approach and one actual catch both settle");
                                Console.WriteLine("PASS native shared-reference approach: send-point fishing rejects a real distant marker detour; actual same-bank move and catch settle.");
                            }
                            finally { Set(host, "TaskMarkers", previousMarkers); }
                        }
                    }
                }
            }
        }

        internal static void PrepareWorld()
        {
            NativeFishingChecks.InitializeNativeEnvironment();
            new Harmony("JueMingR.Tests.QuickItemOutlets").Unpatch(AccessTools.Method(typeof(Player), "Spawn"),
                HarmonyPatchType.Prefix, "JueMingR.Tests.QuickItemOutlets");
            Main.leftWorld = Main.topWorld = 0;
            Main.rightWorld = Main.maxTilesX * 16;
            Main.bottomWorld = Main.maxTilesY * 16;
            Main.spawnTileX = 40;
            Main.spawnTileY = 43;
            NativeCompanionCoreLifecycleChecks.PrepareHuman();
        }

        private static Dictionary<string, object> Fields(params (string Key, object Value)[] fields) =>
            fields.ToDictionary(pair => pair.Key, pair => pair.Value);

        private static string Detail(string id, string operation) => Turn(Use(id, "find_game", Fields(("kind", "details"), ("operation", operation))));

        private static object Use(string id, string name, object args) => Fields(("id", id), ("type", "function"),
            ("function", Fields(("name", name), ("arguments", Encode(args)))));

        private static string Turn(params object[] tools) => Encode(Fields(("choices", new[]
        {
            Fields(("finish_reason", "tool_calls"), ("message", Fields(("role", "assistant"), ("tool_calls", tools))))
        })));

        private static string Text(string text) => Encode(Fields(("choices", new[]
        {
            Fields(("finish_reason", "stop"), ("message", Fields(("role", "assistant"), ("content", text))))
        })));

        private static string Encode(object value) => (string)typeof(LlmHttpTransport).Assembly.GetType("JueMingR.Infrastructure.Llm.LlmJson")
            .GetMethod("Write").Invoke(null, new[] { value });

        private static string ToolReceipt(string wire, string callId)
        {
            var json = typeof(LlmHttpTransport).Assembly.GetType("JueMingR.Infrastructure.Llm.LlmJson");
            var request = (IReadOnlyDictionary<string, object>)json.GetMethod("Parse").Invoke(null, new object[] { wire });
            return ((IReadOnlyList<object>)request["messages"]).OfType<IReadOnlyDictionary<string, object>>()
                .Where(message => message.TryGetValue("tool_call_id", out var id) && Equals(id, callId))
                .Select(message => (string)message["content"]).LastOrDefault() ?? "";
        }

        private sealed class LocalResponse : HttpMessageHandler
        {
            private readonly Func<string, string> reply;
            internal LocalResponse(Func<string, string> reply) { this.reply = reply; }
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
            {
                string body = await request.Content.ReadAsStringAsync().ConfigureAwait(false);
                string result = reply(body);
                return result == ProviderUnavailable ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) :
                    new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(result, Encoding.UTF8, "application/json") };
            }
        }
    }
}
