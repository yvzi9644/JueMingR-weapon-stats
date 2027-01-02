using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using JueMingR.Features.ItemBrowser;
using JueMingR.Features.Text;
using JueMingR.Platform.ItemCatalog;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Input;
using JueMingR.TerrariaHost.Notes;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.ItemBrowser
{
    internal sealed class BrowserPart
    {
        internal F5Element Element; internal int Command, Argument, Type; internal bool Enabled, Selected; internal string FullText;
        internal ItemRelation Recipe;
        internal Color? Ink;
        internal bool Centered;
    }
    // Page-local commands/geometry; the shell only supplies lifecycle and input.
    internal sealed partial class BrowserPresentation : ITextEditSession, IBrowserPage, IDisposable
    {
        private readonly HostItemKnowledge host;
        private readonly F5Interaction shell;
        private readonly HostInputState input;
        private readonly BrowserRenderer renderer = new BrowserRenderer();
        internal readonly TextEditInput TextInput;
        internal readonly SingleLineEditView EditView = new SingleLineEditView();
        internal readonly List<BrowserPart> Parts = new List<BrowserPart>();
        private TextEditBuffer query = NewDraft(""), locator = NewDraft("");
        private int editing, generation, skin, armedGeneration, armedButton, pageSize = 1;
        private int group { get { return host.Workspace.Group; } set { host.Workspace.Group = value; } }
        private int groupPage { get { return host.Workspace.GroupPage; } set { host.Workspace.GroupPage = value; } }
        private int detailScroll { get { return host.Workspace.DetailScroll; } set { host.Workspace.DetailScroll = value; } }
        private long revision = -1;
        private long locatorRevision = -1;
        private int locatorView, locatorOffset;
        private string candidateQuery;
        private int[] locatorCandidates = new int[0];
        private bool ready, dirty = true, priorLeft, priorRight, leftTail, rightTail;
        private BrowserPart armed;
        private BrowserPart lastHint;
        internal readonly List<F5Element> HintLines = new List<F5Element>();
        internal F5Rect HintPanel;
        private Matrix matrix;
        private int[] matches = new int[0];
        private string matchedQuery;
        private int matchedCategory; private bool matchedSort;
        private BrowserCatalog matchedCatalog;
        private BrowserCatalog candidateCatalog;
        private IReadOnlyList<ItemRelation> relations = new ItemRelation[0];
        private string shownStatus, shownLocatorStatus;
        private BrowserPart recipeTitle;
        private ItemRelation noticeRecipe;
        private BrowserCatalog noticeCatalog;
        private int noticeKind;
        private string recipeNotice;
        private long recipeRequest;
        private bool pinPending;
        private const int PinCommand = 29;
        internal Action<string, string, Action<string>> PinRecipe { get; set; }
        private float row;
        internal F5Rect View, EditRect, LocatorDivider, QueryBar, PickBar;
        private Action<string, F5Rect> hotkeyClicked;
        internal Action<F5Rect> DrawKeyboard { get; private set; }
        internal BrowserPart Hovered;
        public bool OwnsPointer { get; private set; }
        public bool OwnsTextToken { get { return TextInput.OwnsTextToken; } }
        public bool ConsumeLeft { get; private set; }
        public bool ConsumeRight { get; private set; }
        public bool ConsumeWheel { get; private set; }
        internal Action PickRequested { get; set; }
        internal Action<string> LocateRequested { get; set; }
        internal Action<int> LocateSelectedRequested { get; set; }
        internal Func<int, bool> CanSearchMap, SearchMap;
        private bool mapAvailable, selectUnique, alignPick, confirmed;
        private string mapFailure;
        private F5Rect catalogArea, detailArea, locatorArea;
        private int locatorLimit, detailLimit, groupLimit;
        private const int MapCommand = 30, ClearQuery = 31, ReturnBrowser = 32, SelectCategory = 33, SelectKind = 34, Dismiss = 35;
        private const int BindAction = 36;
        internal Action ClearLocator { get; set; }
        internal Func<string> LocatorStatus { get; set; }
        internal Func<IReadOnlyList<string>> LocatorDetails { get; set; }
        internal Func<long> LocatorRevision { get; set; }
#if DEBUG
        internal long LayoutBuilds, Searches;
#endif
        public TextEditBuffer Editor { get { return editing == 1 ? query : editing == 2 ? locator : null; } }
        internal BrowserPresentation(HostItemKnowledge host, F5Interaction shell, HostInputState input, INotesIme ime = null)
        {
            this.host = host; this.shell = shell; this.input = input;
            TextInput = new TextEditInput(this, new NotesClipboard(() => Main.instance.Window.Handle), ime);
        }
        private static TextEditBuffer NewDraft(string text) { return new TextEditBuffer(text, true, 96, 512, "搜索文字最多 96 个字"); }
        public void AttachBindings(Action<string, F5Rect> click, Action<F5Rect> draw)
        {
            hotkeyClicked = click; DrawKeyboard = draw;
        }
        public bool HandlesHotkey(string id) => id == HostItemBrowser.QueryActionId || id == HostItemBrowser.PickActionId;

        public void FocusQuery()
        {
            if (!shell.Visible || shell.Page != 3 || !input.CanUseInput || TextInput.OtherTextOwner || Editor != null) return;
            // Dispatch follows this sample's text processing. A retained draft
            // must discard the opening key now, never the next typed character.
            TextInput.ForgetRetiredDraft();
            locatorView = 0; editing = 1; query.SelectAll(); dirty = true;
            armed = Hovered = lastHint = null; HintLines.Clear();
            TextInput.ActivateEditor(input);
        }
        public bool RequestFinish() => TextInput.Submit(CommitSearch);
        // Only the shared editor invokes this interface on accepted Enter.
        // Page departure and sibling controls use IBrowserPage.RequestFinish.
        bool ITextEditSession.RequestFinish()
        {
            bool top = editing == 1;
            if (!RequestFinish()) return false;
            if (top) confirmed = true;
            return true;
        }
        private bool CommitSearch()
        {
            ApplyDraft();
            editing = 0; TextInput.Release(false); dirty = true;
            return true;
        }
        private void ApplyDraft()
        {
            if (editing == 1 && host.Workspace.Query != query.Text) Filter(host.Workspace.Category);
        }
        private void Filter(int category)
        {
            RetireRecipeNotice();
            host.Workspace.Filter(query.Text, category);
            locatorView = 0; mapFailure = null; confirmed = alignPick = false;
            selectUnique = dirty = true;
        }
        public void CancelEdit() { editing = 0; TextInput.Release(false); dirty = true; }
        public void PreserveUncommittedInput(TextEditBuffer editor) { }
        public void BeforeInput(bool active) { TextInput.BeforeSample(active && shell.Visible && shell.Page == 3); }
        public bool Wheel(float x, float y, int delta)
        {
            ConsumeWheel = ready && (Choosing || View.Contains(x, y)) && delta != 0;
            if (!ConsumeWheel) return false;
            if (Choosing) return true; // All choices fit. Never scroll the parent.
            int step = -Math.Sign(delta);
            if (locatorArea.Contains(x, y)) locatorOffset = Math.Max(0, Math.Min(locatorLimit, locatorOffset + step * 3));
            else if (catalogArea.Contains(x, y)) TurnPage(step);
            else if (detailArea.Contains(x, y))
            {
                if (group >= 0) groupPage = Math.Max(0, Math.Min(groupLimit, groupPage + step));
                else detailScroll = Math.Max(0, Math.Min(detailLimit, detailScroll + step * 3));
            }
            else return true;
            dirty = true; return true;
        }
        private void TurnPage(int step)
        {
            var state = host.Workspace;
            int last = Math.Max(0, matches.Length - 1) / pageSize;
            state.CatalogOffset = Math.Max(0, Math.Min(last, state.CatalogOffset / pageSize + step)) * pageSize;
        }
        public void Process(bool active, Vector2 pointer, bool blocked, bool geometryCurrent)
        {
            bool left = PlayerInput.MouseInfo.LeftButton == ButtonState.Pressed, right = PlayerInput.MouseInfo.RightButton == ButtonState.Pressed;
            ConsumeLeft = leftTail; ConsumeRight = rightTail; OwnsPointer = false;
            long editRevision = Editor?.Revision ?? -1;
            bool wasEditing = Editor != null || TextInput.HasComposition;
            TextInput.AfterSample(active && shell.Visible && shell.Page == 3, null, input.KeyboardSample, input.SampleFocused);
            ApplyDraft();
            if (editRevision != (Editor?.Revision ?? -1)) dirty = true;
            if (!active || !shell.Visible || shell.Page != 3) { Suspend(); if (input.SampleFocused) { if (!left) leftTail = false; if (!right) rightTail = false; } priorLeft = left; priorRight = right; return; }
            bool resources = renderer.Refresh();
            bool current = resources && skin == renderer.Generation && ready && geometryCurrent && generation == shell.Layout.Generation && View.X == shell.X + shell.Layout.Viewport.X && View.Y == shell.Y + shell.Layout.Viewport.Y;
            if (!current && Choosing) CloseChoice();
            OwnsPointer = current && (Choosing || View.Contains(pointer.X, pointer.Y));
            Hovered = current && !dirty && !blocked ? Hit(pointer) : null;
            if (Choosing && !blocked && (left && !priorLeft || right && !priorRight) && !ChoicePanel.Contains(pointer.X, pointer.Y) && Hovered == null)
                CloseChoice();
            if (!ReferenceEquals(lastHint, Hovered)) { lastHint = Hovered; PrepareHint(pointer); }
            if (OwnsPointer) { if (left) leftTail = true; if (right) rightTail = true; }
            if (!current || blocked || armed?.Command == PinCommand && (!ReferenceEquals(armed, Hovered) || right)) armed = null;
            if ((left && !priorLeft || right && !priorRight) && Hovered != null && Hovered.Enabled && Hovered.Command != 0)
            { if (armed != null || left && right) { armed = null; } else { armed = Hovered; armedGeneration = generation; armedButton = left ? 1 : 2; } }
            if ((armedButton == 1 && !left && priorLeft || armedButton == 2 && !right && priorRight) && armed != null)
            {
                var action = armed; armed = null;
                if (ReferenceEquals(action, Hovered) && armedGeneration == generation && current && input.CanStartActions) Execute(action, armedButton == 2);
            }
            ConsumeLeft = leftTail; ConsumeRight = rightTail;
            if (!left) leftTail = false; if (!right) rightTail = false;
            priorLeft = left; priorRight = right;
            if (!blocked && !wasEditing && input.Hotkeys.IsNew(27) && Editor == null) { host.Workspace.Detail = false; dirty = true; }
        }
        private void Execute(BrowserPart part, bool right)
        {
            if (!part.Enabled || right && part.Command != 19) return;
            if (part.Command == BindAction)
            {
                if ((Editor == null || RequestFinish()) && shell.Visible && shell.Page == 3)
                    hotkeyClicked?.Invoke(part.Element.HotkeyTarget, part.Element.Rect);
                return;
            }
            if (part.Command == PinCommand)
            {
                if (right || pinPending || PinRecipe == null || !CurrentRecipe(part)) return;
                // Finishing IME can synchronously change the editor or page.
                // Keep both a refusal and a save scoped to this same recipe.
                bool finished = RequestFinish();
                if (!CurrentRecipe(part)) return;
                if (finished) CreateRecipePin(part.Recipe);
                else ShowRecipeNotice(part.Recipe, "请先完成输入，再悬挂配方。");
                return;
            }
            if (!RequestFinish()) return;
            if (part.Command == MapCommand)
            {
                // Composition completion may synchronously change the subject.
                // Only an accepted handoff lets the map close the browser.
                if (!shell.Visible || shell.Page != 3 || host.Workspace.Selected != part.Argument ||
                    !host.Native.CatalogCurrent || matchedCatalog != host.Native.Catalog) return;
                mapFailure = null;
                if (SearchMap?.Invoke(part.Argument) != true) mapFailure = "暂时无法打开地图查找。";
                return;
            }
            if (part.Command == 3 || part.Command == 11)
            {
                if (Choosing) CloseChoice();
                else choice = part.Command;
                return;
            }
            if (part.Command == Dismiss) { CloseChoice(); return; }
            if (part.Command == SelectCategory || part.Command == SelectKind)
            {
                CloseChoice();
                if (part.Command == SelectCategory && part.Argument == host.Workspace.Category ||
                    part.Command == SelectKind && part.Argument == host.Workspace.Kind) return;
            }
            confirmed = part.Command == 26;
            mapFailure = null;
            // The detail arrows only scroll, like Wheel. Other commands can
            // replace the status row even when the selected recipe survives.
            if (part.Command != 23 && part.Command != 26 && part.Command != 18) RetireRecipeNotice();
            var state = host.Workspace; dirty = true;
            switch (part.Command)
            {
                case 1: locatorView = 0; editing = 1; TextInput.ActivateEditor(input); break;
                case 2: editing = 2; locatorView = 2; locatorOffset = 0; TextInput.ActivateEditor(input); break;
                case SelectCategory: Filter(part.Argument); break;
                case ClearQuery: query = NewDraft(""); Filter(state.Category); break;
                case ReturnBrowser: locatorView = 0; break;
                case 4: state.SortByName = !state.SortByName; state.CatalogOffset = 0; break;
                case 5: state.Back(); RestoreQuery(); break;
                case 6: state.Forward(); RestoreQuery(); break;
                case 7: PickRequested?.Invoke(); break;
                case 8: state.Detail = !state.Detail; break;
                case 9: Navigate(state.Selected, false); break;
                case 10: Navigate(state.Selected, true); break;
                case SelectKind:
                    state.Kind = part.Argument; state.RelationOffset = detailScroll = groupPage = 0; group = -1;
                    EnterShop();
                    break;
                case 12: TurnPage(-1); break;
                case 13: TurnPage(1); break;
                case 14: groupPage = 0; state.RelationOffset = Math.Max(0, state.RelationOffset - 1); detailScroll = 0; group = -1; break;
                case 15: groupPage = 0; state.RelationOffset = Math.Min(Math.Max(0, relations.Count - 1), state.RelationOffset + 1); detailScroll = 0; group = -1; break;
                case 16: host.Shops.Request(); break;
                case 17: LocateRequested?.Invoke(locator.Text); break;
                case 18:
                    ClearLocator?.Invoke(); locator = NewDraft(""); locatorCandidates = new int[0];
                    candidateQuery = ""; candidateCatalog = host.Native.Catalog; locatorView = locatorOffset = 0;
                    // Retire page-local projections, keeping this click's input
                    // release tail and the shared text lease's normal finish gate.
                    Hovered = lastHint = null; HintLines.Clear();
                    break;
                case 19: Navigate(part.Type, right); break;
                case 20: group = part.Argument; groupPage = 0; break;
                case 21: group = -1; break;
                case 22: groupPage = Math.Max(0, groupPage + part.Argument); break;
                case 23: detailScroll = Math.Max(0, detailScroll + part.Argument); break;
                case 24: LocateSelectedRequested?.Invoke(state.Selected); break;
                case 25: locatorView = locatorView == 1 ? 0 : 1; locatorOffset = 0; break;
                case 26: break; // Confirmation uses the existing projection.
                case 27: LocateSelectedRequested?.Invoke(part.Type); break;
                case 28: locatorOffset = Math.Max(0, locatorOffset + part.Argument); break;
            }
        }
        private bool CurrentRecipe(BrowserPart part)
        {
            var s = host.Workspace;
            return shell.Visible && shell.Page == 3 && !s.Uses && group < 0 && locatorView == 0 &&
                host.Native.Ready && revision == host.Revision && matchedCatalog == host.Native.Catalog &&
                part.Argument == s.Kind && s.RelationOffset >= 0 && s.RelationOffset < relations.Count &&
                part.Recipe != null && part.Recipe == relations[s.RelationOffset] && part.Recipe.Output == s.Selected;
        }

        private static bool SingleLine(string text) => !String.IsNullOrWhiteSpace(text) &&
            text.IndexOf('\n') < 0 && text.IndexOf('\r') < 0;

        private bool CanPin(ItemRelation relation)
        {
            if (relation == null || relation.Kind != RelationKind.Recipe || relation.Output != host.Workspace.Selected ||
                host.Workspace.Uses || group >= 0 || !host.Native.Ready || relation.Ingredients.Count == 0 ||
                !SingleLine(host.Native.Catalog.Find(relation.Output)?.Name)) return false;
            foreach (var slot in relation.Ingredients)
                if (slot == null || !SingleLine(slot.Types.Count > 1 ? slot.Label : host.Native.Catalog.Find(slot.Types[0])?.Name))
                    return false;
            return true;
        }

        private void CreateRecipePin(ItemRelation recipe)
        {
            // Material slots are immutable catalog facts. Never sample the
            // visible row subset, roll a substitute, or invoke native crafting.
            var catalog = host.Native.Catalog;
            var body = new StringBuilder();
            foreach (var slot in recipe.Ingredients)
            {
                if (body.Length > 0) body.Append('\n');
                if (slot.Types.Count > 1) body.Append("任选〈").Append(slot.Label).Append("〉");
                else body.Append(catalog.Find(slot.Types[0]).Name);
                body.Append(" ×").Append(slot.Count);
            }
            ShowRecipeNotice(recipe, "正在保存配方笔记。");
            pinPending = true;
            long request = recipeRequest;
            PinRecipe(catalog.Find(recipe.Output).Name + "的配方", body.ToString(), error =>
            {
                if (request != recipeRequest) return;
                pinPending = false;
                DisplayRecipeNotice(error ?? "已悬挂配方笔记。");
            });
        }

        private void ShowRecipeNotice(ItemRelation recipe, string message)
        {
            recipeRequest++;
            noticeRecipe = recipe;
            noticeCatalog = host.Native.Catalog;
            noticeKind = host.Workspace.Kind;
            DisplayRecipeNotice(message);
        }

        private void DisplayRecipeNotice(string message)
        {
            // The status row is shared. A new pin notice or a still-current
            // receipt takes it back without retiring the request identity.
            confirmed = false;
            mapFailure = null;
            recipeNotice = message;
            dirty = true;
        }

        private void RetireRecipeNotice()
        {
            recipeRequest++; noticeRecipe = null; noticeCatalog = null; pinPending = false; recipeNotice = null;
        }

        internal void Navigate(int type, bool uses)
        {
            RetireRecipeNotice(); locatorView = 0; selectUnique = confirmed = alignPick = false; mapFailure = null;
            host.Workspace.Navigate(type, uses); dirty = true;
        }
        internal void Picked(int type)
        {
            host.Workspace.Pick(type); RestoreQuery(); alignPick = true;
        }
        private void RestoreQuery()
        {
            locatorView = 0; selectUnique = confirmed = alignPick = false; mapFailure = null;
            query = NewDraft(host.Workspace.Query); dirty = true; EnterShop();
        }
        private void EnterShop()
        {
            if (!host.Workspace.Uses && host.Workspace.Kind == (int)RelationKind.Shop &&
                !host.Shops.Busy && host.Shops.Index == null) host.Shops.Request();
        }
        public void RetireFailedPointer()
        {
            OwnsPointer = ConsumeLeft = ConsumeRight = leftTail = rightTail = ConsumeWheel = false;
        }
        public void Suspend() { CloseChoice(); RetireRecipeNotice(); ready = OwnsPointer = false; armed = Hovered = lastHint = null; HintLines.Clear(); TextInput.Release(false); editing = 0; dirty = true; }
        public void Prepare(bool active, Matrix transform)
        {
            bool requested = active && shell.Visible && shell.Page == 3;
            host.Step(requested); if (!requested) { if (ready || editing != 0) Suspend(); return; }
            if (!renderer.Refresh()) { Suspend(); return; }
            F5Rect view = shell.Layout.Viewport.Offset(shell.X, shell.Y); matrix = transform;
            var state = host.Workspace;
            RefreshResults();
            bool available = state.Selected > 0 && locatorView == 0 && group < 0 && host.Native.CatalogCurrent &&
                CanSearchMap?.Invoke(state.Selected) == true;
            if (mapAvailable != available) { mapAvailable = available; dirty = true; }
            string status = dirty || revision != host.Revision || !host.Native.CatalogCurrent ? SearchStatus() : shownStatus;
            string locatorStatus = LocatorStatus?.Invoke() ?? "最多匹配 24 种物品";
            long nextLocatorRevision = LocatorRevision?.Invoke() ?? 0;
            if (candidateQuery != locator.Text || candidateCatalog != host.Native.Catalog) { candidateQuery = locator.Text; candidateCatalog = host.Native.Catalog; locatorCandidates = string.IsNullOrWhiteSpace(locator.Text) ? new int[0] : host.Native.Catalog?.Search(locator.Text, 0, false) ?? new int[0]; dirty = true; }
            if (View.X != view.X || View.Y != view.Y || View.Width != view.Width || View.Height != view.Height || generation != shell.Layout.Generation ||
                skin != renderer.Generation || revision != host.Revision || shownStatus != status || shownLocatorStatus != locatorStatus || locatorRevision != nextLocatorRevision) dirty = true;
            locatorRevision = nextLocatorRevision;
            if (Choosing && (!F5PopupPlacement.SameAnchor(View, view) || generation != shell.Layout.Generation || skin != renderer.Generation)) CloseChoice();
            bool sameGeometry = generation == shell.Layout.Generation && skin == renderer.Generation && F5PopupPlacement.SameAnchor(View, view);
            View = view; generation = shell.Layout.Generation; skin = renderer.Generation; revision = host.Revision; shownStatus = status; shownLocatorStatus = locatorStatus;
            row = Math.Max(30, shell.Layout.TextSize("查找", .7f).Height + 8); ready = true;
            bool rebuilt = dirty;
            if (dirty)
            {
                // A background batch can publish between down and up. Only
                // stationary header controls survive a results-only rebuild.
                var held = sameGeometry && !Choosing ? armed : null;
                Build(); dirty = false; armed = Hovered = lastHint = null; HintLines.Clear();
                if (held != null && IsHeader(held.Command))
                    foreach (var part in Parts)
                        if (part.Command == held.Command && part.Enabled && part.Element.HotkeyTarget == held.Element.HotkeyTarget &&
                            F5PopupPlacement.SameAnchor(part.Element.Rect, held.Element.Rect))
                        { armed = part; break; }
                if (Editor != null && EditRect.Width <= 0) CancelEdit();
#if DEBUG
                LayoutBuilds++;
#endif
            }
            if (Editor != null && EditRect.Width > 0) EditView.Prepare(Editor, TextInput.Composition, EditRect.Width - 12, shell.Layout.DynamicTextSize);
            renderer.PrepareIcons(Parts, rebuilt);
        }
        private void RefreshResults()
        {
            var state = host.Workspace;
            if (matchedCatalog != host.Native.Catalog || matchedQuery != state.Query || matchedCategory != state.Category || matchedSort != state.SortByName)
            {
                matchedCatalog = host.Native.Catalog; matchedQuery = state.Query; matchedCategory = state.Category; matchedSort = state.SortByName;
                matches = matchedCatalog?.SearchTop(matchedQuery, matchedCategory, matchedSort) ?? new int[0]; dirty = true;
#if DEBUG
                Searches++;
#endif
            }
            // Complete the one pending filter intent only once. Sorting,
            // language/knowledge refresh and history restoration never navigate.
            if (selectUnique && host.Native.CatalogCurrent)
            {
                selectUnique = false;
                if (matches.Length == 1) state.SelectOnlyMatch(matches[0]);
                dirty = true;
            }
            if (alignPick && host.Native.CatalogCurrent)
            {
                state.CatalogOffset = Math.Max(0, Array.IndexOf(matches, state.Selected));
                alignPick = false; dirty = true;
            }
        }
        private string SearchStatus()
        {
            if (!host.Native.CatalogCurrent) return host.Native.Status;
            if (BrowserCatalog.ClassifyQuery(host.Workspace.Query) < 0) return "ID 格式不正确";
            return (confirmed ? "已确认搜索 · " : "") + (matches.Length == 0 ? "没有匹配物品" : "找到 " + matches.Length + " 件物品");
        }
        private string FamilyStatus(int kind)
        {
            if (kind == 0) return host.Native.Status;
            if (kind == 1) return host.Sources.DropStatus;
            if (kind == 3) return host.Shops.Status;
            if (kind == 6) return host.Sources.ShimmerStatus;
            if (kind == 2) return "精选开包线索；1.4.5.8；仅部分宝藏袋、匣与锁盒";
            if (kind == 4) return "精选渔夫里程碑奖励；普通鱼获与其它奖励尚未收录";
            if (kind == 5) return "精选采掘与提炼线索；不表示当前世界已发现";
            return "左键获取 / 右键用途；各类资料的准备与覆盖状态见分类";
        }
        private void PrepareHint(Vector2 pointer)
        {
            HintLines.Clear();
            if (Hovered == null) return;
            var lines = new List<Tuple<string, int, int>>();
            float width = Math.Min(410, View.Width);
            if (Hovered.Command == BindAction)
            {
                width = Math.Min(View.Width, shell.Layout.DynamicTextSize(Hovered.FullText, .7f).Width + 32);
                AddWrapped(lines, Hovered.FullText, width - 16);
            }
            else if (Hovered.Command == 16)
            {
                const string refresh = "刷新当前游戏条件下商店资料";
                width = Math.Min(View.Width, shell.Layout.DynamicTextSize(refresh, .7f).Width + 32);
                AddWrapped(lines, refresh, width - 16);
            }
            else
            {
                if (Hovered != recipeTitle && Hovered.Type <= 0) return;
                var item = host.Native.Catalog?.Find(Hovered == recipeTitle ? host.Workspace.Selected : Hovered.Type);
                if (item == null) return;
                AddWrapped(lines, item.Name + " #" + item.Type, width - 16);
                if (Hovered.Command == 19) AddWrapped(lines, "左键获取 / 右键用途", width - 16);
                foreach (string text in item.Description.Split('\n')) AddWrapped(lines, text, width - 16);
                AddWrapped(lines, item.InternalName + "；基础价值 " + item.BaseValue + " 铜币", width - 16);
            }
            int count = Math.Min(lines.Count, Math.Max(1, (int)((View.Height - 16) / row)));
            float height = count * row + 12, x = Math.Min(View.Right - width, Math.Max(View.X, pointer.X + 18)), y = Math.Min(View.Bottom - height, Math.Max(View.Y, pointer.Y + 24));
            HintPanel = new F5Rect(x, y, width, height);
            for (int i = 0; i < count; i++)
            { string text = i == count - 1 && count < lines.Count ? "更多说明可在详情中滚动查看" : lines[i].Item1; HintLines.Add(new F5Element(F5ElementKind.Text, new F5Rect(x + 8, y + 6 + i * row, width - 16, row), text, shell.Layout.DynamicTextSize(text, .7f), .7f, F5Command.None)); }
        }
        private void AddRelationText(List<Tuple<string, int, int>> lines, string text, float width, int type, int groupIndex)
        {
            // Names and quantities belong to one complete relation, not a label
            // ellipsis. Every continuation remains reachable by detail scrolling.
            int first = lines.Count;
            AddWrapped(lines, text, width - (type > 0 ? row : 0) - (groupIndex >= 0 ? 60 : 0));
            if (lines.Count > first) lines[first] = Tuple.Create(lines[first].Item1, type, groupIndex);
        }
        private void AddWrapped(List<Tuple<string, int, int>> lines, string text, float width)
        {
            if (string.IsNullOrEmpty(text)) return;
            int[] boundaries; try { boundaries = TextElements.Boundaries(text); } catch { return; }
            int start = 0;
            for (int i = 1; i < boundaries.Length; i++)
            {
                int end = boundaries[i];
                if (shell.Layout.DynamicTextSize(text.Substring(start, end - start), .7f).Width > width - 12 && boundaries[i - 1] > start)
                { lines.Add(Tuple.Create(text.Substring(start, boundaries[i - 1] - start), 0, -1)); start = boundaries[i - 1]; }
            }
            if (start < text.Length) lines.Add(Tuple.Create(text.Substring(start), 0, -1));
        }
        private void Label(string text, float x, float y, float w, float h, Color? ink = null, bool centered = false)
        {
            Add(0, 0, 0, text, x, y, w, h, true, false);
            var part = Parts[Parts.Count - 1]; part.Ink = ink; part.Centered = centered;
        }
        private void Button(int command, int argument, string text, float x, float y, float w, float h, bool enabled = true, bool selected = false)
        { Add(command, argument, 0, text, x, y, w, h, enabled, selected); }
        private void Icon(int type, float x, float y, float size) { Add(19, 0, type, "", x, y, size, size, true, host.Workspace.Selected == type); }
        private void Add(int command, int argument, int type, string text, float x, float y, float w, float h, bool enabled, bool selected)
        { string full = type > 0 ? host.Native.Catalog?.Find(type)?.Name ?? "" : text; text = Fit(text, w - 12);
            Parts.Add(new BrowserPart { Command = command, Argument = argument, Type = type, Enabled = enabled, Selected = selected, FullText = full,
            Element = new F5Element(command == 0 ? F5ElementKind.Text : F5ElementKind.Button, new F5Rect(x, y, w, h), text, shell.Layout.DynamicTextSize(text, .7f), .7f, F5Command.None) }); }
        private string Fit(string text, float width)
        {
            if (shell.Layout.DynamicTextSize(text, .7f).Width <= width) return text;
            int[] edges = TextElements.Boundaries(text); int lo = 0, hi = edges.Length - 1;
            while (lo < hi) { int mid = (lo + hi + 1) / 2; if (shell.Layout.DynamicTextSize(text.Substring(0, edges[mid]) + "…", .7f).Width <= width) lo = mid; else hi = mid - 1; }
            return text.Substring(0, edges[lo]) + "…";
        }
        internal string HoverText { get { if (Hovered == null) return ""; var item = host.Native.Catalog?.Find(Hovered.Type); return item == null ? Hovered.FullText : item.Name + "  #" + item.Type + " · 左键获取 / 右键用途"; } }
        public void Dispose() { Suspend(); renderer.Dispose(); }
        public void Draw() { if (ready && shell.Visible && shell.Page == 3) renderer.Draw(this, matrix); }
    }
}
