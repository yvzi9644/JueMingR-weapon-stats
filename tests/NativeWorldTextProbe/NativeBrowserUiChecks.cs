using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using JueMingR.Features.ItemBrowser;
using JueMingR.Platform.ItemCatalog;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    // Production page layout, real ReLogic glyph measurements, no device/draw.
    // This is separate from the visual probe and is not an in-game acceptance.
    internal static class NativeBrowserUiChecks
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        internal static void Run(Assembly assembly, object catalog)
        {
            object host = Activator.CreateInstance(assembly.GetType("JueMingR.TerrariaHost.ItemBrowser.HostItemKnowledge"), Flags, null, new object[] { null }, null);
            ((IDisposable)Get(host, "Native")).Dispose(); Set(host, "Native", catalog);
            object shell = Activator.CreateInstance(assembly.GetType("JueMingR.TerrariaHost.F5.F5Interaction"), true);
            object input = Activator.CreateInstance(assembly.GetType("JueMingR.TerrariaHost.Input.HostInputState"), true);
            object renderer = Activator.CreateInstance(assembly.GetType("JueMingR.TerrariaHost.F5.F5Renderer"), true);
            object page = Activator.CreateInstance(assembly.GetType("JueMingR.TerrariaHost.ItemBrowser.BrowserPresentation"), Flags, null, new[] { host, shell, input, null }, null);
            try
            {
                FiniteCostChecks.SetCpuFont(10); Call(renderer, "RefreshResources"); Set(shell, "Ready", true); Call(shell, "Navigate", 3); Call(shell, "RestoreVisible");
                var workspace = Get(host, "Workspace"); Call(workspace, "Navigate", 172, false);
                int[] matches = (int[])Call(Get(catalog, "Catalog"), "Search", "", 0, false); Set(page, "matches", matches);
                Set(page, "shownStatus", "6100 件"); Set(page, "shownLocatorStatus", "只读定位");
                foreach (int height in new[] { 210, 297, 320, 350, 390, 400, 480, 580 })
                {
                    var layout = Get(shell, "Layout"); Call(renderer, "Prepare", shell, 960f, (float)(height + 183), 1f);
                    object rect = Activator.CreateInstance(assembly.GetType("JueMingR.TerrariaHost.F5.F5Rect"), Flags, null, new object[] { 0f, 0f, 522f, (float)height }, null);
                    Set(page, "View", rect); Set(page, "row", 30f); Call(page, "Build");
                    var parts = ((IEnumerable)Get(page, "Parts")).Cast<object>().ToArray();
                    foreach (object part in parts)
                    {
                        var e = Get(part, "Element"); var r = Get(e, "Rect");
                        float x = (float)Get(r, "X"), y = (float)Get(r, "Y"), w = (float)Get(r, "Width"), h = (float)Get(r, "Height");
                        Require(w > 0 && h > 0 && x >= 0 && y >= 0 && x + w <= 522.01f && y + h <= height + .01f, "browser control stays within readable viewport h=" + height);
                        Require((float)Get(Get(e, "TextSize"), "Width") <= w, "full text cannot spill into adjacent browser controls");
                    }
                    var buttons = parts.Where(p => (int)Get(p, "Command") != 0).ToArray();
                    for (int i = 0; i < buttons.Length; i++) for (int j = i + 1; j < buttons.Length; j++)
                        Require(!Overlap(Get(Get(buttons[i], "Element"), "Rect"), Get(Get(buttons[j], "Element"), "Rect")), "browser controls cannot overlap at height=" + height + " commands=" + Get(buttons[i], "Command") + "," + Get(buttons[j], "Command"));
                }
                CheckCompleteRelations(assembly, catalog, host, page);
                CheckRecipePin(catalog, host, page);
                CheckDynamicTextLifetime(host, shell, page);
                CheckExplicitClear(assembly, host, page);
                CheckBrowseActions(host, page);
                CheckConfirmationInput(page);
                var draft = Get(page, "query"); Call(draft, "SelectAll"); Call(draft, "Insert", "最后一个字"); Set(page, "editing", 1);
                Require((bool)Call(page, "RequestFinish") && (string)Get(workspace, "Query") == "最后一个字", "finish commits latest query before releasing editor");
                Set(page, "leftTail", true); Set(page, "rightTail", true);
                Set(input, "mapped", true); Set(input, "nativePermission", true); Set(input, "IsFocused", true);
                PlayerInput.MouseInfo = new MouseState();
                Call(page, "Process", false, Vector2.Zero, false, false);
                Require((bool)Get(page, "ConsumeLeft") && (bool)Get(page, "ConsumeRight"), "closed page owns final physical release");
                Call(page, "Process", false, Vector2.Zero, false, false);
                Require(!(bool)Get(page, "ConsumeLeft") && !(bool)Get(page, "ConsumeRight"), "closed page retires both mouse tails without reopening");
                Console.WriteLine("PASS: production browser bounded layout, measured text, latest edit commit and closed-page release retirement.");
            }
            finally { ((IDisposable)page).Dispose(); }
        }
        internal static ItemRelation LongRelation(object catalog)
        {
            var directory = (BrowserCatalog)Get(catalog, "Catalog");
            return ((IEnumerable<ItemRelation>)Get(catalog, "RecipeValues")).Where(r => r.Ingredients.Count > 0).OrderByDescending(r => r.Ingredients.Max(i => (i.Types.Count > 1 ? i.Label : directory.Find(i.Types[0])?.Name ?? "").Length)).First();
        }
        // The OS candidate list can remain visible after Toggle(false). Only
        // the OS service is substituted; Submit and the editor lease are real.
        private sealed class RecipeIme : RealProxy
        {
            internal bool Candidates = true;
            internal RecipeIme(Type type) : base(type) { }
            public override IMessage Invoke(IMessage message)
            {
                var call = (IMethodCallMessage)message;
                object value = call.MethodName == "get_Composition" ? (object)"" :
                    call.MethodName == "get_Candidates" ? (object)Candidates : null;
                return new ReturnMessage(value, null, 0, call.LogicalCallContext, call);
            }
        }

        private static void CheckRecipePin(object catalog, object host, object page)
        {
            var directory = (BrowserCatalog)Get(catalog, "Catalog");
            var state = (BrowserWorkspace)Get(host, "Workspace");
            int requests = 0, other = 0;
            string title = null, body = null;
            Action<string> complete = null;
            Set(page, "matchedCatalog", directory); Set(page, "revision", Get(host, "Revision"));
            Set(page, "PinRecipe", (Action<string, string, Action<string>>)((t, b, reply) =>
            { requests++; title = t; body = b; complete = reply; }));
            Set(page, "PickRequested", (Action)(() => other++));
            Set(page, "LocateSelectedRequested", (Action<int>)(_ => other++));
            object Pin()
            {
                Call(page, "Build");
                return ((IEnumerable)Get(page, "Parts")).Cast<object>().SingleOrDefault(p => (int)Get(p, "Command") == 29);
            }
            state.Navigate(4956, false); state.DetailScroll = 3;
            object button = Pin();
            Require(button != null && (bool)Get(button, "Enabled"), "ordinary Zenith recipe available in all sources");
            int scroll = state.DetailScroll;
            Call(page, "Execute", button, true);
            state.Kind = 0; Call(page, "Execute", button, false);
            Require(requests == 0, "right button and a stale source filter cannot commit");
            button = Pin();
            var text = Get(page, "TextInput");
            var previousIme = Get(text, "ime");
            var ime = new RecipeIme(previousIme.GetType().GetInterfaces().Single(t => t.Name == "INotesIme"));
            Set(text, "ime", ime.GetTransparentProxy());
            try
            {
                Set(page, "editing", 1);
                var editor = Get(page, "Editor");
                Call(editor, "SelectAll");
                Call(editor, "Insert", "天顶");
                state.Query = "天顶"; // Current real-time filter already applied before the click.
                Call(page, "BeforeInput", true);
                Call(page, "Execute", button, false);
                button = Pin();
                Require(requests == 0 && ReferenceEquals(Get(page, "Editor"), editor) && (string)Get(editor, "Text") == "天顶" &&
                    (bool)Get(text, "HasComposition") && ((IEnumerable)Get(page, "Parts")).Cast<object>().Any(p =>
                        (string)GetOptional(Get(p, "Element"), "Text") == "请先完成输入，再悬挂配方。"), "pending IME keeps search draft and shows a refusal on the page");
                state.Kind = -1; Pin();
                Require(GetOptional(page, "recipeNotice") == null, "a different filter retires the refusal");
                state.Kind = 0; button = Pin(); Call(page, "Execute", button, false);
                ime.Candidates = false;
                Call(page, "Execute", button, false); Call(page, "Execute", button, false);
                Require((string)Get(page, "recipeNotice") == "正在保存配方笔记。" && state.Query == "天顶", "a valid retry replaces the refusal and commits the search");
            }
            finally { Call(page, "CancelEdit"); Set(text, "ime", previousIme); }
            int[] ingredientIds = { 757, 3063, 3065, 2880, 1826, 3018, 65, 1123, 989, 3507 };
            Require(requests == 1 && other == 0 && title == directory.Find(4956).Name + "的配方" &&
                body.Split('\n').SequenceEqual(ingredientIds.Select(id => directory.Find(id).Name + " ×1")) &&
                state.DetailScroll == scroll && state.Selected == 4956 && state.Kind == 0, "one static ten-slot Zenith pin, no pick or locate, same page");
            state.Kind = -1; Pin(); complete(null);
            Require(GetOptional(page, "recipeNotice") == null, "late recipe completion cannot follow filter change with the same item and offset");
            // #243: test the final projected label, not just recipeNotice.
            object Command(int id) => ((IEnumerable)Get(page, "Parts")).Cast<object>().Single(p => (int)Get(p, "Command") == id);
            bool Visible(string message) => ((IEnumerable)Get(page, "Parts")).Cast<object>()
                .Any(p => (string)GetOptional(Get(p, "Element"), "Text") == message);
            var query = Get(page, "query");
            Call(query, "SelectAll"); Call(query, "Insert", "#4956");
            Call(page, "Filter", 0); Call(page, "RefreshResults");
            Set(page, "mapAvailable", true);
            Set(page, "SearchMap", (Func<int, bool>)(_ => false));
            foreach (bool refusedMap in new[] { false, true })
            {
                Pin();
                Call(page, "Execute", Command(refusedMap ? 30 : 26), false);
                Set(page, "shownStatus", Call(page, "SearchStatus"));
                button = Pin();
                Require(Visible(refusedMap ? "暂时无法打开地图查找。" : "已确认搜索 · 找到 1 件物品"), "previous action owns the visible status");
                Call(page, "Execute", button, false);
                Pin();
                Require(Visible("正在保存配方笔记。"), "new pending pin replaces the previous status");
                Call(page, "Execute", Command(26), false);
                Set(page, "shownStatus", Call(page, "SearchStatus")); Pin();
                Require(Visible("已确认搜索 · 找到 1 件物品"), "confirmation may temporarily use the pending pin's status row");
                string failure = refusedMap ? null : "保存失败（模拟回执）";
                complete(failure); Pin();
                Require(Visible(failure ?? "已悬挂配方笔记。"), "current pin receipt reclaims the visible status after confirmation");
            }
            Set(page, "mapAvailable", false); Set(page, "SearchMap", null);
            state.Kind = 0;
            Set(page, "ready", true);
            foreach (var error in new[] { "保存失败（模拟回执）", null })
            {
                state.DetailScroll = 3;
                int before = requests;
                Call(page, "Execute", Pin(), false);
                foreach (int step in new[] { -1, 1, 0 })
                {
                    button = Pin();
                    int start = state.DetailScroll;
                    if (step == 0) Require((bool)Call(page, "Wheel", 400f, 330f, 120), "wheel accepted");
                    else
                    {
                        var arrow = ((IEnumerable)Get(page, "Parts")).Cast<object>().Single(p =>
                            (int)Get(p, "Command") == 23 && (int)Get(p, "Argument") == step);
                        Require((bool)Get(arrow, "Enabled"), "enabled reading arrow");
                        Call(page, "Execute", arrow, false);
                    }
                    button = Pin();
                    Call(page, "Execute", button, false);
                    Require(state.DetailScroll != start && !(bool)Get(button, "Enabled") && (bool)Get(page, "pinPending") &&
                        (string)Get(page, "recipeNotice") == "正在保存配方笔记。" && requests == before + 1,
                        "reading does not rearm the same pending pin");
                }
                complete(error);
                button = Pin();
                Require((bool)Get(button, "Enabled") && !(bool)Get(page, "pinPending") &&
                    (string)Get(page, "recipeNotice") == (error ?? "已悬挂配方笔记。"), "same recipe receives outcome after scrolling");
            }
            Set(page, "ready", false);
            var category = ((IEnumerable)Get(page, "Parts")).Cast<object>().Single(p => (int)Get(p, "Command") == 3);
            int previousCategory = state.Category;
            Call(page, "Execute", category, false); Pin();
            var choice = ((IEnumerable)Get(page, "Parts")).Cast<object>().First(p => (int)Get(p, "Command") == 33 && (int)Get(p, "Argument") == 16);
            Call(page, "Execute", choice, false); Pin();
            Require(GetOptional(page, "recipeNotice") == null, "a category change restores the catalog status");
            state.Filter("天顶", previousCategory); state.Navigate(4956, false);
            state.Kind = -1; state.DetailScroll = scroll; Pin();
            button = Pin(); Call(page, "Execute", button, false);
            Set(catalog, "dirty", true);
            try { Require(Pin() == null, "language invalidation retires the stale recipe"); complete(null); }
            finally { Set(catalog, "dirty", false); }
            Require(GetOptional(page, "recipeNotice") == null, "language change retires the command feedback");
            state.Navigate(4956, true);
            Require(Pin() == null, "uses never offers an acquisition recipe");
            var recipe = ((IEnumerable<ItemRelation>)Get(catalog, "RecipeValues")).First(r => r.Ingredients.Any(i => i.Types.Count > 1 && i.Count > 1));
            state.Navigate(recipe.Output, false); state.Kind = 0;
            var choices = ((IEnumerable<ItemRelation>)Call(Get(host, "Sources"), "Find", recipe.Output, false, 0, catalog, Get(host, "Shops"))).ToArray();
            state.RelationOffset = Array.IndexOf(choices, recipe);
            button = Pin(); Call(page, "Execute", button, false);
            var group = recipe.Ingredients.First(i => i.Types.Count > 1 && i.Count > 1);
            Require(body.Split('\n').Contains("任选〈" + group.Label + "〉 ×" + group.Count), "one substitute group occupies one line with its count");
            state.Group = recipe.Ingredients.ToList().IndexOf(group);
            Require(Pin() == null, "expanded alternatives never offer a recipe pin");
            complete(null);
            state.Group = -1;
            Set(page, "PinRecipe", null); Set(page, "PickRequested", null); Set(page, "LocateSelectedRequested", null);
        }

        private static void CheckExplicitClear(Assembly assembly, object host, object page)
        {
            var state = (BrowserWorkspace)Get(host, "Workspace");
            state.Query = "wood"; state.Category = 16; state.SortByName = true; state.Navigate(9, true);
            state.CatalogOffset = 23; state.DetailScroll = 4;
            Call(Get(page, "query"), "SelectAll"); Call(Get(page, "query"), "Insert", "wood");
            Call(Get(page, "locator"), "Insert", "#9"); Set(page, "locatorView", 2); Set(page, "locatorCandidates", new[] { 9 });
            int cleared = 0; Set(page, "ClearLocator", (Action)(() => cleared++));
            var part = Activator.CreateInstance(assembly.GetType("JueMingR.TerrariaHost.ItemBrowser.BrowserPart"), true); Set(part, "Command", 18); Set(part, "Enabled", true);
            Call(page, "Execute", part, false);
            Require(cleared == 1 && (string)Get(Get(page, "locator"), "Text") == "" && (string)Get(Get(page, "query"), "Text") == "wood" &&
                ((int[])Get(page, "locatorCandidates")).Length == 0 && (int)Get(page, "locatorView") == 0 && state.Query == "wood" &&
                state.Category == 16 && state.SortByName && state.CatalogOffset == 23 && state.Selected == 9 && state.Uses &&
                state.DetailScroll == 4, "#243 clear affects only the locator, never the item or reading position");
            int historyCount = ((IList)Get(state, "history")).Count;
            Call(page, "Execute", part, false); Require(((IList)Get(state, "history")).Count == historyCount, "repeated clear does not grow history");
        }
        private static void CheckConfirmationInput(object page)
        {
            var text = Get(page, "TextInput");
            var previousIme = Get(text, "ime");
            var ime = new RecipeIme(previousIme.GetType().GetInterfaces().Single(t => t.Name == "INotesIme"));
            Set(text, "ime", ime.GetTransparentProxy());
            void Sample(bool enter)
            {
                Call(page, "BeforeInput", true);
                if (enter) { Main.keyCount = 1; Main.keyInt[0] = 13; Main.keyString[0] = "\r"; }
                Call(text, "AfterSample", true, null, enter ? new KeyboardState(Keys.Enter) : new KeyboardState(), true);
            }
            try
            {
                Set(page, "confirmed", false); Set(page, "editing", 1);
                Sample(true); ime.Candidates = false; Sample(true);
                Require(!(bool)Get(page, "confirmed") && (int)Get(page, "editing") == 1, "IME acceptance and held Enter never confirm the search");
                Sample(false); Sample(true);
                Require((bool)Get(page, "confirmed") && (int)Get(page, "editing") == 0, "a fresh single-line Enter confirms the search");
                Set(page, "confirmed", false); Set(page, "editing", 2);
                Sample(false); Sample(true);
                Require(!(bool)Get(page, "confirmed") && (int)Get(page, "editing") == 0, "locator Enter never confirms the top search");
            }
            finally { Call(page, "CancelEdit"); Set(text, "ime", previousIme); }
        }
        private static void CheckBrowseActions(object host, object page)
        {
            var state = (BrowserWorkspace)Get(host, "Workspace");
            var directory = (BrowserCatalog)Get(Get(host, "Native"), "Catalog");
            var shops = Get(host, "Shops");
            object[] Parts() => ((IEnumerable)Get(page, "Parts")).Cast<object>().ToArray();
            object Button(int command, int? arg = null) => Parts().Single(p => (int)Get(p, "Command") == command &&
                (!arg.HasValue || (int)Get(p, "Argument") == arg.Value));
            void Refresh() { Call(page, "RefreshResults"); Set(page, "shownStatus", Call(page, "SearchStatus")); Call(page, "Build"); }
            void Click(int command, int? arg = null) { Call(page, "Execute", Button(command, arg), false); Refresh(); }
            void Type(string value)
            {
                var editor = Get(page, "query"); Call(editor, "SelectAll"); Call(editor, "Insert", value);
                Set(page, "editing", 1); Call(page, "ApplyDraft"); Refresh();
            }
            state.Category = 0; state.SortByName = true;
            Type("#35");
            Require(state.Selected == 35 && !state.Uses && state.Detail, "one result opens acquisition");
            Click(10);
            long searches = (long)Get(page, "Searches");
            Click(26);
            Require((long)Get(page, "Searches") == searches && state.Selected == 35 && state.Uses &&
                ((string)Get(page, "shownStatus")).Contains("已确认搜索"), "confirm neither searches again nor pulls a unique match back from uses");
            int picked = directory.Search("", 0, true).Last();
            Call(page, "Picked", picked); Refresh();
            Require(state.Selected == picked && state.Query == "" && state.SortByName && state.CatalogOffset > 0 &&
                state.CatalogOffset % (int)Get(page, "pageSize") == 0 && !(bool)Get(Button(13), "Enabled") &&
                Parts().Any(p => (int)Get(p, "Type") == picked && (float)Get(Get(Get(p,"Element"),"Rect"),"X") < 200),
                "name-sorted external pick selects the real last page");
            Click(5);
            Require(state.Selected == 35 && state.Query == "#35" && state.Uses &&
                (string)Get(Get(page, "query"), "Text") == "#35", "single Back restores exact query draft and direction");
            Click(11);
            Require(!Parts().Any(p => (int)Get(p, "Command") == 34 && (int)Get(p, "Argument") == 3), "uses omits shop");
            Click(35); Click(9); Click(11);
            Require((long)Get(shops, "ShopReads") == 0 && !(bool)Get(shops, "Busy"), "opening a choice reads no shops");
            Click(34, 3);
            Require((bool)Get(shops, "Busy") && !(bool)Get(Button(16), "Enabled"), "shop filter starts one capture without a matching sale");
            Set(page, "Hovered", Button(16)); Call(page, "PrepareHint", Vector2.Zero);
            var lines = ((IEnumerable)Get(page, "HintLines")).Cast<object>().ToArray();
            Require(lines.Length == 1 && (string)Get(lines[0], "Text") == "刷新当前游戏条件下商店资料", "refresh hover reaches the exact rendered label");
            for (int n = 0; n < 25; n++) Call(shops, "Step", true);
            Refresh(); Click(11); Click(34, 0); Click(11); Click(34, 3);
            Require((long)Get(shops, "ShopReads") == 25 && !(bool)Get(shops, "Busy"), "re-entering shop reuses one completed capture");
            Click(16);
            for (int n = 0; n < 120; n++) Call(shops, "Step", true);
            Require((long)Get(shops, "ShopReads") == 50 && !(bool)Get(shops, "Busy"), "one manual refresh contributes exactly 25 pages");
            // A declaration for a different product or locator term must never
            // replace the selected subject when the browser hands it to the map.
            Type("#22"); Click(10);
            int requested = 0;
            Call(Get(page, "locator"), "Insert", "#35");
            Set(page, "mapAvailable", true);
            Set(page, "SearchMap", (Func<int, bool>)(id => { requested = id; return false; }));
            Refresh();
            int history = ((IList)Get(state, "history")).Count;
            Click(30, 22);
            Require(requested == 22 && state.Selected == 22 && state.Uses && state.Query == "#22" &&
                (string)Get(Get(page, "locator"), "Text") == "#35" && ((IList)Get(state, "history")).Count == history &&
                GetOptional(page, "mapFailure") != null, "refused map handoff is by subject ID and preserves both drafts and history");
            var stale = Button(30);
            Call(page, "Navigate", 35, false);
            requested = 0; Call(page, "Execute", stale, false);
            Require(requested == 0, "stale subject cannot launch map search");
            Set(page, "mapAvailable", false); Set(page, "SearchMap", null);
            Call(Get(page, "locator"), "SelectAll"); Call(Get(page, "locator"), "DeleteSelection");
            Click(31);
            Call(Get(page, "locator"), "Insert", "#22");
            Type("#oops"); Click(26);
            Require(state.Selected == 0 && (string)Get(page, "shownStatus") == "ID 格式不正确", "bad ID removes old detail");
            Type("no-match-1234567"); Click(26);
            Require(((string)Get(page, "shownStatus")).Contains("没有匹配"), "confirmation distinguishes zero matches");
            Click(31);
            Require(state.Query == "" && state.SortByName && (string)Get(Get(page, "locator"), "Text") == "#22", "clearing search keeps independent locator and sort");
        }
        private static void CheckDynamicTextLifetime(object host, object shell, object page)
        {
            var state = (BrowserWorkspace)Get(host, "Workspace");
            var fixedText = (IDictionary)Get(Get(shell, "Layout"), "textSizes");
            int before = fixedText.Count;
            // One unchanged viewport/session: growing item descriptions and all
            // their wrapping prefixes must not enter the fixed F5 label cache.
            for (int type = 1; type <= 160; type++)
            {
                state.Navigate(type, false); state.Kind = 0; state.Group = -1; state.DetailScroll = 0;
                Call(page, "Build");
            }
            Call(page, "Suspend"); Call(shell, "Close"); Call(shell, "RestoreVisible");
            Set(page, "shownLocatorStatus", "已清除定位结果"); Call(page, "Build");
            Require(fixedText.Count == before, "browser dynamic names/prefixes and clear status cannot grow the fixed F5 text cache across reopen");
            Console.WriteLine("PASS: 160 real item details and reopen/clear retain the fixed F5 text-cache size.");
        }
        private static void CheckCompleteRelations(Assembly assembly, object catalog, object host, object page)
        {
            var directory = (BrowserCatalog)Get(catalog, "Catalog");
            var recipes = ((IEnumerable<ItemRelation>)Get(catalog, "RecipeValues")).ToArray();
            var samples = new[] { LongRelation(catalog), recipes.OrderByDescending(r => r.StationName.Length).First(), recipes.First(r => r.Ingredients.Any(i => i.Types.Count > 1)) };
            foreach (int height in new[] { 297, 580 }) foreach (var recipe in samples)
            {
                var state = (BrowserWorkspace)Get(host, "Workspace"); state.Navigate(recipe.Output, false); state.Kind = 0;
                var choices = ((IEnumerable<ItemRelation>)Call(Get(host, "Sources"), "Find", recipe.Output, false, 0, catalog, Get(host, "Shops"))).ToArray();
                state.RelationOffset = Array.FindIndex(choices, r => r.Id == recipe.Id);
                Set(page, "View", Activator.CreateInstance(assembly.GetType("JueMingR.TerrariaHost.F5.F5Rect"), Flags, null, new object[] { 0f, 0f, 522f, (float)height }, null));
                var recovered = new System.Text.StringBuilder();
                for (int scroll = 0; scroll < 300; scroll++)
                {
                    state.DetailScroll = scroll; Call(page, "Build");
                    var parts = ((IEnumerable)Get(page, "Parts")).Cast<object>().ToArray();
                    var area = Get(page, "Body");
                    var body = parts.Where(p => (int)Get(p, "Command") == 0 &&
                        (float)Get(Get(Get(p, "Element"), "Rect"), "X") >= (float)Get(area, "X") &&
                        (float)Get(Get(Get(p, "Element"), "Rect"), "Y") >= (float)Get(area, "Y") &&
                        (float)Get(Get(Get(p, "Element"), "Rect"), "Y") < (float)Get(area, "Bottom")).ToArray();
                    Require(body.Length > 0, "relation has scrollable body rows");
                    Require(body.All(p => !((string)Get(Get(p, "Element"), "Text")).EndsWith("…")), "relation text must wrap instead of losing a name or quantity");
                    bool more = parts.Any(p => (int)Get(p, "Command") == 23 && (int)Get(p, "Argument") == 1 && (bool)Get(p, "Enabled"));
                    foreach (var part in more ? body.Take(1) : body) recovered.Append((string)Get(Get(part, "Element"), "Text"));
                    if (!more) break;
                }
                string text = recovered.ToString();
                Require(text.Contains(directory.Find(recipe.Output).Name + " · 每次产出 " + recipe.Minimum + " 个"), "full output name and quantity recover through detail scrolling");
                foreach (var ingredient in recipe.Ingredients)
                {
                    string name = ingredient.Types.Count > 1 ? "任选 " + ingredient.Label + "（" + ingredient.Types.Count + " 种）" : directory.Find(ingredient.Types[0]).Name;
                    Require(text.Contains(name + " ×" + ingredient.Count), "full material/group name and required quantity recover through detail scrolling");
                }
                Require(recipe.StationName.Length == 0 || text.Contains("制作站：" + recipe.StationName), "full station requirement recovers through detail scrolling");
            }
        }
        private static bool Overlap(object a, object b)
        { return (float)Get(a, "X") < (float)Get(b, "Right") && (float)Get(b, "X") < (float)Get(a, "Right") && (float)Get(a, "Y") < (float)Get(b, "Bottom") && (float)Get(b, "Y") < (float)Get(a, "Bottom"); }
    }
}
