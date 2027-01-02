using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using JueMingR.Features.Announcements;
using JueMingR.Platform.Hotkeys;
using JueMingR.Platform.Settings;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.Chat;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeBrowserCompositionChecks
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private static int local, network;
        private static string last;
        internal static void Run(Assembly assembly,bool queryOnly=false,Action<object> isolatedConsumer=null)
        {
            Main.dedServ = true; try { System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(Terraria.Graphics.Capture.CaptureManager).TypeHandle); } finally { Main.dedServ = false; }
            string root = Path.Combine(Terraria.Program.SavePath, "browser-composition"); Directory.CreateDirectory(root);
            CheckAnnouncementPersistence(assembly, Path.Combine(root, "preferences"));
            Main.gameMenu = Main.hideUI = Main.mapFullscreen = Main.inFancyUI = Main.onlyDrawFancyUI = Main.ingameOptionsWindow = false;
            Main.netMode = Main.myPlayer = 0; Main.LocalPlayer.active = true; Main.LocalPlayer.chest = -1;
            Main.Map = new Terraria.Map.WorldMap(Main.maxTilesX, Main.maxTilesY);
            Main.ActivePlayerFileData = new Terraria.IO.PlayerFileData(Path.Combine(root, "fixture.plr"), false) { Player = Main.LocalPlayer };
            Main.ActiveWorldFileData = new Terraria.IO.WorldFileData(Path.Combine(root, "fixture.wld"), false) { UniqueId = Guid.NewGuid() };
            typeof(Main).GetField("_uiScaleMatrix", Flags).SetValue(null, Matrix.Identity); FiniteCostChecks.SetCpuFont(8);
            // The retired action stays on disk but cannot reserve its chord or
            // demand per-frame hover geometry. Use this isolated profile only.
            string legacyPath = Path.Combine(root, "JueMingRData", "config", "hotkeys.json");
            if (!queryOnly && isolatedConsumer == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(legacyPath));
                File.WriteAllBytes(legacyPath, HotkeyDocument.Encode(new HotkeyDocument(new[] {
                    new System.Collections.Generic.KeyValuePair<string, string>("item-browser.query", "LeftControl+K") })));
            }
            object context = Activator.CreateInstance(assembly.GetType("JueMingR.TerrariaHost.Phase0SHarmonyWorker").GetNestedType("PostfixContext", Flags), Flags, null,
                new object[] { "item-browser-" + new string('9', 40), Path.Combine(root, "evidence.txt"), root }, null);
            var isolation = new Harmony("JueMingR.Tests.AnnouncementOutlets");
            MethodInfo send = typeof(ChatHelper).GetMethod("SendChatMessageFromClient", Flags), incoming = typeof(ChatCommandProcessor).GetMethod("ProcessIncomingMessage", Flags);
            try
            {
                Call(context, "InstallInformationSources"); Call(context, "InitializeRuntime", true);
                object browser = Get(context, "Browser"), announcements = Get(browser, "Announcements");
                var pinRecipe = (Delegate)Get(Get(browser, "page"), "PinRecipe");
                Require(ReferenceEquals(pinRecipe.Target, Get(context, "Shell")), "query pin reaches the original F5 and Notes owner");
                var keys = Get(Get(context, "Shell"), "hotkeys"); var bindings = (HotkeyBindings)Get(keys, "Bindings");
                Until(() => { Call(context, "UpdateRuntime"); bindings.Poll(); return (bool)Get(announcements, "CanConfigure") && bindings.Loaded; });
                foreach (string name in new[] { "Footprints", "MapFeatures", "DeathRecords", "Guidance", "Information", "WorldObjects", "WorldTargets", "Labels", "items", "notes" })
                    Require(GetOptional(context, name) != null, "complete browser package retains " + name);
                Require((bool)Get(Get(browser, "Targets"), "Ready") && (bool)Get(Get(Get(browser, "Locator"), "Receiver"), "Ready"), "complete profile installs both fixed native observation owners");
                if(queryOnly){NativeAnnouncementOutcomeChecks.QueryConsumers(context,()=>local+network);return;}
                if(isolatedConsumer!=null){isolatedConsumer(context);return;}
                var registry = (HotkeyRegistry)Get(keys, "Registry");
                Require(HotkeyChord.TryParse("LeftShift+LeftAlt+Mouse1", out var defaultSend, out _), "documented default announcement gesture");
                Require(registry.Find("item-browser.query") == null && bindings.Get("item-browser.query") == null &&
                    !(bool)Get(Get(browser, "Targets"), "NeedsSnapshot"), "retired query cannot claim a shortcut or demand idle sampling");
                foreach (string id in new[] { "announcement.send", "announcement.toggle", "map-search.toggle", "item-browser.search", "item-browser.pick" })
                    Require(registry.Actions.Any(a => a.Id == id && a.Context == HotkeyContext.Gameplay) &&
                        (id == "announcement.send" ? defaultSend.Equals(bindings.Get(id)) : bindings.Get(id) == null),
                        "shared action is available to both topologies with its own documented default: " + id);
                var native = Get(Get(browser, "Knowledge"), "Native");
                for (int i = 0; i < 120; i++) Call(context, "UpdateRuntime");
                Require((long)Get(native, "ItemReads") == 0 && !(bool)Get(announcements, "Enabled"), "empty outer updates without real mappings grant no preload batches and announcements default off");
                Require(registry.Find("announcement.toggle").Invoke(HotkeyContext.SinglePlayer) && (bool)Get(announcements, "Enabled"), "toggle binding can enable a disabled announcement feature");
                Require(registry.Find("announcement.toggle").Invoke(HotkeyContext.Multiplayer) && !(bool)Get(announcements, "Enabled"), "toggle binding works in ordinary client context without sending");
                CheckSharedBindings(bindings);
                var stored = HotkeyDocument.Decode(File.ReadAllBytes(legacyPath)).Entries.ToDictionary(p => p.Key, p => p.Value);
                Require(stored["item-browser.query"] == "LeftControl+K" && stored["announcement.send"] == "LeftControl+K" &&
                    stored["announcement.toggle"] == "LeftControl+L", "inactive legacy entry survives same-chord reuse, save and reload");
                CheckBindingPresentation(Get(context, "Shell"));
                NativeAnnouncementInputChecks.Run(context);
                // The input fixture left the page closed with a fresh mapping.
                // Exercise the actual generation -> browser -> knowledge pump.
                Call(context, "UpdateRuntime");
                long first = (long)Get(native, "ItemReads");
                Require(first > 0 && first <= 64 && GetOptional(native, "Catalog") == null, "closed world starts one bounded directory batch");
                Call(context, "UpdateRuntime");
                Require((long)Get(native, "ItemReads") == first, "repeated outer update cannot grant the same batch again");
                CheckQueryShortcut(context, bindings);
                NativeTargetCancellationChecks.Run(context);

                // Execute production Submit and native message construction while
                // intercepting both final outlets: no local/public chat is sent.
                isolation.Patch(send, prefix: new HarmonyMethod(typeof(NativeBrowserCompositionChecks).GetMethod(nameof(Network), Flags)));
                isolation.Patch(incoming, prefix: new HarmonyMethod(typeof(NativeBrowserCompositionChecks).GetMethod(nameof(Local), Flags)));
                for (int i = 0; i < Main.combatText.Length; i++) Main.combatText[i] = new CombatText();
                Terraria.GameContent.FontAssets.CombatText[0] = Terraria.GameContent.FontAssets.MouseText;
                NativeTargetMotionInputChecks.Consumers(context, () => local + network, () => last);
                NativeTargetOwnerChecks.Buttons(context, () => local + network);
                NativeAnnouncementOutcomeChecks.QueryConsumers(context,()=>local+network);
                NativeActorGestureChecks.Run(context);
                NativeActorResourceProofChecks.Run(context);
                NativePalmTargetChecks.Consumers(context);
                object value = assembly.GetType("JueMingR.TerrariaHost.ItemBrowser.NativeTargetObservation").GetMethod("UiItem", Flags).Invoke(null, new object[] { 9, 23 });
                Main.hideUI = true; local = network = 0; Call(announcements, "Submit", value);
                Require(local == 0 && network == 0, "disabled announcement has no chat outlet");
                Require((bool)Call(announcements, "SetEnabled", true), "isolated normal preference enables announcement");
                string statusBeforeSend = (string)Get(announcements, "Status");
                Main.netMode = 1; Call(announcements, "Submit", value); Call(announcements, "Submit", value);
                Require(network == 1 && local == 0 && last.Contains("这里有 23 个 " + Lang.GetItemNameValue(9)) && !last.StartsWith("/") && System.Text.Encoding.UTF8.GetByteCount(last) <= 1024, "production client submits the quantity sentence once through ordinary bounded chat");
                NativeAnnouncementIconChecks.AssertMessage(last, "这里有 23 个 " + Lang.GetItemNameValue(9) + " ", 9);
                Main.hideUI = false; Call(announcements, "Submit", value); Call(announcements, "Submit", value);
                Require(Main.combatText.Count(c => c.active && c.text == "宣告冷却ing" && c.color == new Color(255, 217, 102)) == 1 && local == 0 && network == 1, "cooldown gives one real local Legacy floating notice, independently throttled without another chat");
                Set(announcements, "cooldownFeedbackAt", -1L); Call(announcements, "Submit", value);
                Require(Main.combatText.Count(c => c.active && c.text == "宣告冷却ing") == 2 && local == 0 && network == 1, "cooldown notice can rearm independently of message eligibility");
                var combatFont = Terraria.GameContent.FontAssets.CombatText[0];
                try { Terraria.GameContent.FontAssets.CombatText[0] = null; Set(announcements, "cooldownFeedbackAt", -1L); Call(announcements, "Submit", value); }
                finally { Terraria.GameContent.FontAssets.CombatText[0] = combatFont; }
                Require(local == 0 && network == 1, "native floating-text resource failure cannot escape input or replay chat");
                Main.hideUI = true;
                Call(Get(announcements, "cooldown"), "Clear"); Main.netMode = 0; Call(announcements, "Submit", value);
                Require(local == 1 && network == 1, "single player selects the native local processor only");
                Require((string)Get(announcements, "Status") == statusBeforeSend, "normal announcements do not add a success feedback message");
                object empty = assembly.GetType("JueMingR.TerrariaHost.ItemBrowser.NativeTargetObservation").GetMethod("UiItem", Flags).Invoke(null, new object[] { 0, 0 });
                Call(Get(announcements, "cooldown"), "Clear"); Call(announcements, "Submit", empty);
                Require(local == 1 && network == 1, "empty UI slot never falls back to public world text");
                var savedDrops = Main.item;
                using (new NativeAnnouncementObjectChecks.DropFrames())
                try
                {
                    Main.item = new WorldItem[savedDrops.Length]; Main.LocalPlayer.position = new Vector2(800, 800);
                    var drops = new[] { new[] { 9, 3, 20, 20 }, new[] { 8, 7, 20, 20 }, new[] { 9, 5, 21, 20 }, new[] { 8, 4, 20, 21 }, new[] { 9, 99, 23, 20 } };
                    for (int i = 0; i < drops.Length; i++)
                    { var item = new Item(); item.SetDefaults(drops[i][0]); item.stack = drops[i][1]; Main.item[i] = new WorldItem(item) { position = new Vector2(drops[i][2] * 16, drops[i][3] * 16), width = 16, height = 16 }; }
                    foreach (int mode in new[] { 0, 1 })
                    {
                        Main.netMode = mode; Call(Get(announcements, "cooldown"), "Clear"); int beforeLocal = local, beforeNetwork = network;
                        object mixed = assembly.GetType("JueMingR.TerrariaHost.ItemBrowser.NativeTargetObservation").GetMethod("World", Flags).Invoke(null, new object[] { new Vector2(328, 328), native, true });
                        Call(announcements, "Submit", mixed);
                        Require(local == beforeLocal + (mode == 0 ? 1 : 0) && network == beforeNetwork + (mode == 1 ? 1 : 0), "mixed world drops reach the correct intercepted outlet once");
                        NativeAnnouncementIconChecks.AssertMessage(last, "这里有 8 个 " + Lang.GetItemNameValue(9) + " 和11 个 " + Lang.GetItemNameValue(8) + " ", 9, 8);
                        var prior = Main.item;
                        try
                        {
                            Main.item = new WorldItem[savedDrops.Length];
                            Main.item[0] = NativeAnnouncementObjectChecks.Drop(4956, 1, 20, 20);
                            Call(Get(announcements, "cooldown"), "Clear");
                            var world = assembly.GetType("JueMingR.TerrariaHost.ItemBrowser.NativeTargetObservation").GetMethod("World", Flags);
                            Call(announcements, "Submit", world.Invoke(null, new object[] { new Vector2(359, 272), native, true }));
                            Require(local == beforeLocal + (mode == 0 ? 2 : 0) && network == beforeNetwork + (mode == 1 ? 2 : 0),
                                "sword tip outside pickup hitbox reaches exactly the matching outlet");
                            NativeAnnouncementIconChecks.AssertMessage(last, "这里有 1 个 " + Lang.GetItemNameValue(4956) + " ", 4956);
                        }
                        finally { Main.item = prior; }
                    }
                }
                finally { Main.item = savedDrops; }
                Console.WriteLine("PASS: complete ItemBrowser profile, retained consumers, shared action defaults, closed cost and production SP/client chat outlet selection. Outlets intercepted; no network or in-game claim.");
            }
            finally
            {
                isolation.Unpatch(send, HarmonyPatchType.All, isolation.Id); isolation.Unpatch(incoming, HarmonyPatchType.All, isolation.Id);
                Main.netMode = 0; Main.hideUI = false; Main.gameMenu = true; Call(context, "UpdateRuntime");
                var browser = GetOptional(context, "Browser"); if (browser != null) ((IDisposable)browser).Dispose(); StopContext(context); Main.gameMenu = false;
            }
        }
        private static bool Network(ChatMessage __0) { network++; last = __0.Text; return false; }
        private static bool Local(ChatMessage __0) { local++; last = __0.Text; return false; }
        private static void CheckQueryShortcut(object context, HotkeyBindings bindings)
        {
            object shell = Get(context, "Shell"), state = Get(shell, "State"), input = Get(context, "Input");
            object browser = Get(context, "Browser"), page = Get(browser, "page"), popup = Get(shell, "HotkeyPopup");
            object query = Get(page, "query"), locator = Get(page, "locator"), text = Get(page, "TextInput");
            var clock = (System.Diagnostics.Stopwatch)Get(shell, "clickClock");
            var ime = text.GetType().GetField("ime", Flags);
            var previousIme = ime.GetValue(text);
            var source = Get(input, "ReadOnlyKeyboardSource");
            bool layers = (bool)Get(shell, "LayersReady"), ready = (bool)Get(state, "Ready");
            bool hover = Main.LocalPlayer.mouseInterface, inventory = Main.playerInventory;
            var replay = new NativeTargetCancellationChecks.InputReplay(input);
            void Bind(HotkeyChord chord)
            {
                Require(bindings.TrySet("item-browser.search", chord, null, out _, out var reason), "query binding saves: " + reason);
                Until(() => { bindings.Poll(); return !bindings.Busy; });
            }
            void Frame(string queued, params Keys[] keys)
            {
                Call(shell, "BeforeInput");
                replay.Sample(false, keys);
                Main.LocalPlayer.mouseInterface = true;
                if (queued != null) { Main.keyCount = 1; Main.keyString[0] = queued; Main.keyInt[0] = queued[0]; }
                Call(browser, "ProcessInput"); Call(shell, "ProcessInput");
                Require(!(bool)Get(shell, "Failed"), "query dispatch preserves the shell");
            }
            try
            {
                Set(shell, "LayersReady", true); Set(state, "Ready", true);
                ime.SetValue(text, new NativeCompanionUiChecks.InputIme(ime.FieldType).GetTransparentProxy());
                Call(state, "Navigate", 3); Call(state, "RestoreVisible");
                Call(Get(shell, "renderer"), "Prepare", state, 960f, 640f, 1f);
                Set(page, "View", Call(Get(Get(state, "Layout"), "Viewport"), "Offset", Get(state, "X"), Get(state, "Y")));
                Set(page, "row", 30f); Set(page, "shownStatus", "准备中"); Call(page, "Build");
                clock.Stop();
                foreach (var id in new[] { "item-browser.search", "item-browser.pick" })
                {
                    var part = ((System.Collections.IEnumerable)Get(page, "Parts")).Cast<object>()
                        .Single(p => (string)GetOptional(Get(p, "Element"), "HotkeyTarget") == id);
                    var point = NativeToolsUiChecks.Point(Get(Get(part, "Element"), "Rect"));
                    var hit = Call(page, "Hit", point);
                    Require(ReferenceEquals(hit, part), "browser header has a dedicated binding hit " + id);
                    Call(page, "Execute", hit, false);
                    Require(!(bool)Get(popup, "Visible"), "single click waits for double click");
                    Call(page, "Execute", hit, false);
                    Require((bool)Get(popup, "Visible") && (string)Get(popup, "Target") == id &&
                        !(bool)Get(Get(browser, "Targets"), "Busy") && GetOptional(page, "Editor") == null && !(bool)Get(page, "confirmed"),
                        "binding gesture reaches only the shared popup " + id);
                    Call(popup, "Close");
                }
                clock.Start(); Call(shell, "CloseAndSubmitPosition");
                Require(HotkeyChord.TryParse("J", out var chord, out _), "query shortcut parses");
                Bind(chord);
                Require(bindings.Validate("item-browser.pick", chord) != null, "pick and query share conflict checks");
                Main.playerInventory = true; Frame(null); Frame(null);
                Call(query, "Insert", "旧词"); Call(page, "Filter", 0); Call(locator, "Insert", "箱内"); Set(page, "locatorView", 1);
                Frame("j", Keys.J);
                Require((bool)Get(state, "Visible") && (int)Get(state, "Page") == 3 && (bool)Get(page, "OwnsTextToken") &&
                    (string)Get(query, "SelectedText") == "旧词" && (int)Get(page, "locatorView") == 0 &&
                    (string)Get(locator, "Text") == "箱内" && Main.keyCount == 0,
                    "inventory hover permits query, selects the old draft and discards only the opening key");
                Frame("tdj");
                Require((string)Get(Get(Get(browser, "Knowledge"), "Workspace"), "Query") == "tdj",
                    "the first typed text replaces the selection before catalog readiness");
                Require((bool)Call(page, "RequestFinish"), "query editor can relinquish the text token");
                Frame(null); Frame("j", Keys.J);
                Require((string)Get(query, "SelectedText") == "tdj" && Main.keyCount == 0, "same-page refocus clears the triggering key too");
                Frame(null);
            }
            finally
            {
                clock.Start(); Call(popup, "Close"); Call(page, "CancelEdit"); Call(shell, "CloseAndSubmitPosition");
                Call(query, "SelectAll"); Call(query, "DeleteSelection"); Call(page, "Filter", 0);
                Call(locator, "SelectAll"); Call(locator, "DeleteSelection"); ime.SetValue(text, previousIme);
                Set(input, "ReadOnlyKeyboardSource", source); Set(shell, "LayersReady", layers); Set(state, "Ready", ready);
                Main.LocalPlayer.mouseInterface = hover; Main.playerInventory = inventory; Main.keyState = new KeyboardState();
                Bind(null);
            }
        }

        private static void CheckSharedBindings(HotkeyBindings bindings)
        {
            HotkeyChord send, toggle; string reason; long command;
            Require(HotkeyChord.TryParse("LeftControl+K", out send, out reason), "fixture send chord parses");
            Require(HotkeyChord.TryParse("LeftControl+L", out toggle, out reason), "fixture toggle chord parses");
            Require(bindings.TrySet("announcement.send", send, null, out command, out reason), "send uses shared binding transaction");
            Until(() => { bindings.Poll(); return !bindings.Busy; });
            Require(bindings.Get("announcement.send").Equals(send) && bindings.Validate("announcement.toggle", send) != null, "send/toggle share one conflict table");
            Require(bindings.TrySet("announcement.toggle", toggle, null, out command, out reason), "independent toggle binding saves");
            Until(() => { bindings.Poll(); return !bindings.Busy; });
            Require(bindings.Get("announcement.toggle").Equals(toggle) && bindings.Get("announcement.send").Equals(send), "setting the toggle preserves the existing send binding");
        }
        private static void CheckBindingPresentation(object shell)
        {
            object state = Get(shell, "State"), renderer = Get(shell, "renderer"); Call(state, "Navigate", 2); Call(renderer, "RefreshResources");
            Call(renderer, "Prepare", state, 960f, 640f, 1f); Call(renderer, "PrepareMapValue");
            var elements = ((System.Collections.IEnumerable)Get(Get(state, "Layout"), "Elements")).Cast<object>().ToArray();
            var send = elements.Single(e => (string)GetOptional(e, "HotkeyTarget") == "announcement.send");
            var toggle = elements.Single(e => (string)GetOptional(e, "HotkeyTarget") == "announcement.toggle");
            Require(Get(send, "Kind").ToString() == "Field" && Get(toggle, "Kind").ToString() == "Hotkey" && (float)Get(Get(send, "Rect"), "Right") < (float)Get(Get(toggle, "Rect"), "X"), "send is a visible field to the left of the independent switch hotkey icon");
            Require((string)Get(renderer, "fittedSendValue") == "LCtrl+K", "bound send chord is prepared for actual row drawing");
            Call(state, "Navigate", 0);
        }
        private static void CheckAnnouncementPersistence(Assembly assembly, string root)
        {
            var type = assembly.GetType("JueMingR.TerrariaHost.Announcements.HostAnnouncements");
            Func<string, object> create = path => Activator.CreateInstance(type, Flags, null, new object[] { path }, null);
            object owner = create(root);
            try
            {
                var document = (PreferenceDocument<AnnouncementSettings>)Get(owner, "preferences");
                Until(() => document.Snapshot.IsLoaded);
                Require(!(bool)Get(owner, "Enabled") && (bool)Call(owner, "SetEnabled", true), "fresh announcement preference starts off and accepts enable");
                Until(() => document.Snapshot.Status != PreferenceStatus.Pending);
                Require(document.Snapshot.Status == PreferenceStatus.Saved, "announcement enable must be committed to the actual isolated file");
                long revision = document.Snapshot.Revision;
                Require(!(bool)Call(owner, "SetEnabled", true) && document.Snapshot.Revision == revision, "repeated announcement selection does not enqueue another save");
            }
            finally { ((IDisposable)owner).Dispose(); }
            owner = create(root);
            try
            {
                Until(() => (bool)Get(owner, "CanConfigure"));
                Require((bool)Get(owner, "Enabled"), "recreated announcement owner restores enabled from disk");
            }
            finally { ((IDisposable)owner).Dispose(); }
            string protectedRoot = Path.Combine(root, "protected"), pathName = Path.Combine(protectedRoot, "JueMingRData", "config", "features", "announcements.json");
            Directory.CreateDirectory(Path.GetDirectoryName(pathName)); File.WriteAllText(pathName, "invalid-owner-test");
            owner = create(protectedRoot);
            try
            {
                Until(() => (bool)Get(owner, "CanConfigure"));
                Require((bool)Call(owner, "SetEnabled", true) && (bool)Get(owner, "Enabled"), "protected preference still permits session-only selection");
                Require(!string.IsNullOrEmpty((string)Get(owner, "SettingsMessage")), "protected announcement preference has a visible persistence warning");
            }
            finally { ((IDisposable)owner).Dispose(); }
            Require(File.ReadAllText(pathName) == "invalid-owner-test", "protected announcement file is retained unchanged");
        }
        private static void Until(Func<bool> predicate)
        { var clock = System.Diagnostics.Stopwatch.StartNew(); while (!predicate()) { if (clock.ElapsedMilliseconds > 10000) throw new TimeoutException("browser composition ready"); Thread.Sleep(5); } }
    }
}
