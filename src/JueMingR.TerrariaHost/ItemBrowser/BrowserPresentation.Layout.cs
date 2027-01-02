using System;
using System.Collections.Generic;
using System.Linq;
using JueMingR.Features.ItemBrowser;
using JueMingR.Platform.ItemCatalog;
using JueMingR.TerrariaHost.F5;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.ItemBrowser
{
    internal sealed partial class BrowserPresentation
    {
        private static readonly int[] Categories = { 0, 1, 2, 4, 16, 8, 32 };
        private static readonly string[] CategoryLabels = { "全部物品", "武器", "工具", "装备", "材料", "消耗品", "可放置" };
        private static readonly string[] KindLabels = { "全部来源", "配方", "掉落", "开包", "商店", "钓鱼", "世界", "微光" };
        private int choice;
        internal int ChoiceStart;
        internal F5Rect ChoicePanel;
        private F5Rect feedback;
        internal F5Rect Body;
        public bool Choosing => choice != 0;
        public void CloseChoice()
        {
            if (!Choosing) return;
            choice = 0; armed = Hovered = lastHint = null; HintLines.Clear(); dirty = true;
        }

        private BrowserPart Hit(Vector2 pointer)
        {
            // Hidden parent controls cannot acquire a press through the panel.
            // The original trigger is the sole exception outside the panel.
            for (int n = Parts.Count - 1; n >= 0; n--)
            {
                var part = Parts[n];
                if (Choosing && n < ChoiceStart && (part.Command != choice || ChoicePanel.Contains(pointer.X, pointer.Y))) continue;
                if ((part.Command != 0 || part == recipeTitle) && (part.Enabled || part.Command == 16) &&
                    part.Element.Rect.Contains(pointer.X, pointer.Y)) return part;
            }
            return null;
        }

        private void BuildChoice()
        {
            var trigger = Parts.FirstOrDefault(p => p.Command == choice);
            if (trigger == null) { CloseChoice(); return; }
            var s = host.Workspace;
            bool category = choice == 3;
            var labels = category ? CategoryLabels : KindLabels;
            // Two columns keep all eight rows reachable above or below the
            // button even in a compact view. Placement and clip are page-local.
            var anchor = trigger.Element.Rect.Offset(-View.X, -View.Y);
            float width = 224, height = row * 5 + 18;
            var placed = F5PopupPlacement.Place(anchor, width, height, View.Width, View.Height);
            if (placed.Y < anchor.Bottom && placed.Bottom > anchor.Y)
                placed = new F5Rect(anchor.X >= width + 4 ? anchor.X - width - 4 : Math.Min(View.Width - width, anchor.Right + 4),
                    placed.Y, width, height);
            ChoicePanel = placed.Offset(View.X, View.Y);
            float x = ChoicePanel.X + 6, y = ChoicePanel.Y + 5;
            Label(category ? "物品分类" : s.Uses ? "用途分类" : "来源分类", x, y, width - 52, row);
            Button(Dismiss, 0, "×", ChoicePanel.Right - 38, y, 32, row);
            int option = 0;
            for (int n = 0; n < labels.Length; n++)
            {
                if (!category && s.Uses && n - 1 == (int)RelationKind.Shop) continue;
                int value = category ? Categories[n] : n - 1;
                Button(category ? SelectCategory : SelectKind, value, !category && n == 0 && s.Uses ? "全部用途" : labels[n],
                    x + option % 2 * 108, y + row + 2 + option / 2 * (row + 2), 104, row, true,
                    value == (category ? s.Category : s.Kind));
                option++;
            }
        }

        internal static bool IsHeader(int command) => command == 1 || command == 26 || command == 7 || command == ClearQuery || command == BindAction;

        private void Binding(string id, string hint, float x, float y)
        {
            Parts.Add(new BrowserPart { Command = BindAction, Enabled = hotkeyClicked != null, FullText = hint,
                Element = new F5Element(F5ElementKind.Hotkey, new F5Rect(x, y, 32, row), "", default, 1, F5Command.None, id) });
        }

        private void Build()
        {
            Parts.Clear(); recipeTitle = null;
            EditRect = catalogArea = detailArea = locatorArea = feedback = Body = LocatorDivider = QueryBar = PickBar = default(F5Rect);
            var s = host.Workspace;
            float x = View.X, y = View.Y, w = View.Width;
            if (View.Height < row * 9 + 20)
            {
                CloseChoice(); Label("窗口过矮，请降低 UI 缩放或增大窗口。", x, y, w, row); return;
            }
            QueryBar = new F5Rect(x, y, w - 98, row);
            PickBar = new F5Rect(QueryBar.Right + 8, y, 90, row);
            float field = QueryBar.Width - 90 - (query.Text.Length == 0 ? 0 : 30);
            Button(1, 0, editing == 1 ? "" : query.Text.Length == 0 ? "名称 / 拼音 / 首字母 / 内部名 / ID" : query.Text, x, y, field, row);
            if (editing == 1) EditRect = new F5Rect(x, y, field, row);
            if (query.Text.Length != 0) Button(ClearQuery, 0, "×", x + field, y, 30, row);
            Button(26, 0, "查询", QueryBar.Right - 90, y, 58, row);
            Binding(HostItemBrowser.QueryActionId, "双击设置打开物品查询的快捷键", QueryBar.Right - 32, y);
            Button(7, 0, "点选", PickBar.X, y, 58, row, PickRequested != null);
            Binding(HostItemBrowser.PickActionId, "双击设置进入点选模式的快捷键", PickBar.Right - 32, y);
            y += row + 4;
            bool narrow = View.Height < Math.Max(400, row * 11 + 20);
            Button(3, 0, CategoryLabels[Array.IndexOf(Categories, s.Category)], x, y, 94, row);
            Button(4, 0, s.SortByName ? "名称排序" : "ID 排序", x + 98, y, 94, row);
            Button(5, 0, "返回", x + 196, y, 58, row, s.CanBack);
            Button(6, 0, "前进", x + 258, y, 58, row, s.CanForward);
            if (locatorView != 0) Button(ReturnBrowser, 0, "返回物品查询", x + w - 140, y, 140, row);
            else if (narrow && s.Selected > 0) Button(8, 0, s.Detail ? "返回目录" : "看详情", x + w - 108, y, 108, row);
            else feedback = new F5Rect(x + 324, y, w - 324, row);
            y += row + 4;
            float footer = View.Bottom - row * 2 - 4, height = footer - y - 5;
            LocatorDivider = new F5Rect(x, footer - 3, w, 1);
            if (locatorView != 0) LocatorPanel(locatorArea = new F5Rect(x, y, w, height));
            else
            {
                if (!narrow || !s.Detail) Catalog(catalogArea = new F5Rect(x, y, narrow ? w : 192, height));
                if (!narrow || s.Detail) Detail(detailArea = new F5Rect(x + (narrow ? 0 : 202), y, w - (narrow ? 0 : 202), height));
            }
            if (recipeTitle == null && noticeRecipe != null) RetireRecipeNotice();
            if (feedback.Width > 0)
                Label(mapFailure ?? (confirmed ? shownStatus : recipeNotice ?? shownStatus), feedback.X, feedback.Y, feedback.Width, row,
                    mapFailure != null ? Color.Orange : confirmed ? Color.LightGreen : Color.White);
            Button(2, 0, editing == 2 ? "" : locator.Text.Length == 0 ? "箱内定位 · 名称或 ID" : locator.Text, x, footer, w - 196, row);
            if (editing == 2) EditRect = new F5Rect(x, footer, w - 196, row);
            Button(17, 0, "开始定位", x + w - 192, footer, 94, row, LocateRequested != null && host.Native.CatalogCurrent);
            Button(18, 0, "清除定位", x + w - 94, footer, 94, row, ClearLocator != null);
            Button(25, 0, "定位详情 · " + shownLocatorStatus, x, footer + row + 4, w, row);
            ChoiceStart = Parts.Count;
            if (Choosing) BuildChoice();
        }
        private void LocatorPanel(F5Rect bounds)
        {
            int visible = Math.Max(1, (int)((bounds.Height - row) / row));
            if (locatorView == 2)
            {
                locatorOffset = Math.Min(locatorOffset, locatorLimit = Math.Max(0, locatorCandidates.Length - visible));
                for (int i = locatorOffset; i < locatorCandidates.Length && i < locatorOffset + visible; i++)
                { int type = locatorCandidates[i]; Add(27, 0, type, (host.Native.Catalog?.Find(type)?.Name ?? "") + "  #" + type + " · 定位此物品", bounds.X, bounds.Y + (i - locatorOffset) * row, bounds.Width, row, true, false); }
                if (locatorCandidates.Length == 0) Label("输入名称或 ID 后，可选择精确物品", bounds.X, bounds.Y, bounds.Width, row);
            }
            else
            {
                var lines = new List<Tuple<string, int, int>>(); foreach (string line in LocatorDetails?.Invoke() ?? new string[0]) AddWrapped(lines, line, bounds.Width);
                locatorOffset = Math.Min(locatorOffset, locatorLimit = Math.Max(0, lines.Count - visible));
                for (int i = locatorOffset; i < lines.Count && i < locatorOffset + visible; i++) Label(lines[i].Item1, bounds.X, bounds.Y + (i - locatorOffset) * row, bounds.Width, row);
                if (lines.Count == 0) Label("尚无定位结果", bounds.X, bounds.Y, bounds.Width, row);
            }
            Button(28, -visible, "上一页", bounds.X, bounds.Bottom - row, 96, row, locatorOffset > 0);
            Button(28, visible, "下一页", bounds.Right - 96, bounds.Bottom - row, 96, row, locatorOffset < locatorLimit);
            feedback = new F5Rect(bounds.X + 100, bounds.Bottom - row, bounds.Width - 200, row);
        }
        private void Catalog(F5Rect bounds)
        {
            int columns = Math.Max(1, (int)(bounds.Width / 46)), rows = Math.Max(1, (int)((bounds.Height - row) / 46));
            pageSize = columns * rows;
            TurnPage(0);
            int start = host.Workspace.CatalogOffset;
            for (int i = start; i < matches.Length && i < start + pageSize; i++)
            {
                int n = i - start;
                Icon(matches[i], bounds.X + n % columns * 46, bounds.Y + n / columns * 46, 42);
            }
            float y = bounds.Bottom - row;
            Button(12, 0, "←", bounds.X, y, 36, row, start > 0);
            Button(13, 0, "→", bounds.X + 156, y, 36, row, start + pageSize < matches.Length);
            int count = (matches.Length + pageSize - 1) / pageSize;
            Label((count == 0 ? 0 : start / pageSize + 1) + "/" + count, bounds.X + 38, y, 116, row, centered: true);
            if (bounds.Width > 200) feedback = new F5Rect(bounds.X + 200, y, bounds.Width - 200, row);
        }
        private void Detail(F5Rect bounds)
        {
            var s = host.Workspace; var item = host.Native.Catalog?.Find(s.Selected); float x = bounds.X, y = bounds.Y, w = bounds.Width;
            if (item == null)
            {
                if (matches.Length > 0) Label("点击物品查看获取与用途", x, y, w, row);
                return;
            }
            relations = host.Sources.Find(s.Selected, s.Uses, s.Kind, host.Native, host.Shops);
            s.RelationOffset = Math.Max(0, Math.Min(s.RelationOffset, relations.Count - 1));
            ItemRelation relation = relations.Count == 0 ? null : relations[s.RelationOffset];
            bool pin = CanPin(relation);
            // Compare only after resolving and clamping this frame's relation.
            // The same item and offset can mean a different language or filter.
            if (noticeRecipe != null && (!pin || noticeCatalog != host.Native.Catalog || noticeRecipe != relation || noticeKind != s.Kind))
                RetireRecipeNotice();
            if (relation != null && group >= 0 && group < relation.Ingredients.Count)
            {
                var alternatives = relation.Ingredients[group];
                Button(21, 0, "返回材料 · 任选一种 ×" + alternatives.Count, x, y, w, row); y += row + 2;
                int columns = Math.Max(1, (int)(w / 42));
                int count = Math.Max(1, (int)((bounds.Bottom - y - row) / 42)) * columns;
                groupLimit = Math.Max(0, alternatives.Types.Count - 1) / count;
                groupPage = Math.Min(groupPage, groupLimit);
                int first = groupPage * count;
                for (int i = first; i < alternatives.Types.Count && i < first + count; i++)
                    Icon(alternatives.Types[i], x + (i - first) % columns * 42, y + (i - first) / columns * 42, 38);
                Button(22, -1, "上一组", x, bounds.Bottom - row, 84, row, groupPage > 0);
                Button(22, 1, "下一组", bounds.Right - 84, bounds.Bottom - row, 84, row, groupPage < groupLimit);
                if (w > 400) feedback = new F5Rect(x + 88, bounds.Bottom - row, w - 176, row);
                return;
            }
            bool narrow = w > 400;
            Icon(item.Type, x, y, row - 2);
            Label("当前物品 · " + item.Name, x + row, y, w - row - 72, row, Color.Gold);
            recipeTitle = Parts[Parts.Count - 1];
            Label("#" + item.Type, bounds.Right - 72, y, 72, row);
            y += row;
            if (pin)
            {
                Button(PinCommand, s.Kind, "悬挂", bounds.Right - 60, y, 60, row, PinRecipe != null && !pinPending);
                Parts[Parts.Count - 1].Recipe = relation;
            }
            float actionX = narrow ? x + 250 : x;
            Button(24, 0, "箱内查找", actionX, y, 96, row, LocateSelectedRequested != null);
            if (mapAvailable) Button(MapCommand, s.Selected, "地图查找", actionX + 100, y, 96, row);
            if (!narrow) y += row + 3;
            Button(9, 0, "获取", x, y, 58, row, true, !s.Uses);
            Button(10, 0, "用途", x + 62, y, 58, row, true, s.Uses);
            Button(11, 0, s.Kind == -1 && s.Uses ? "全部用途" : KindLabels[s.Kind + 1], x + 124, y, (narrow ? 246 : w) - 124, row);
            y += row + 3;
            bool recipe = relation?.Kind == RelationKind.Recipe;
            bool shop = s.Kind == (int)RelationKind.Shop;
            if (shop) Button(16, 0, "刷新", x, y, 60, row, !host.Shops.Busy);
            float left = shop ? 64 : 0;
            Label((recipe ? (detailScroll == 0 ? "制作产物" : "配方") : shop ? "商店" : "条目") + "  " + (relations.Count == 0 ? 0 : s.RelationOffset + 1) + "/" + relations.Count,
                x + left, y, w - left - 80, row, Color.LightSkyBlue);
            Button(14, 0, "←", bounds.Right - 76, y, 36, row, s.RelationOffset > 0);
            Button(15, 0, "→", bounds.Right - 36, y, 36, row, s.RelationOffset + 1 < relations.Count);
            y += row + 1;
            float bottom = bounds.Bottom - row;
            Body = new F5Rect(x, y, w, bottom - y);
            var lines = new List<Tuple<string, int, int>>();
            if (shop) AddWrapped(lines, FamilyStatus(s.Kind), w);
            if (relation == null)
            {
                if (shop && host.Shops.Index != null && !host.Shops.AllFailed)
                    AddWrapped(lines, "本次读取的商品中未找到此物品", w);
                else if (!shop) AddWrapped(lines, "暂无已收录关系，不代表没有来源", w);
            }
            else
            {
                if (!recipe) AddWrapped(lines, relation.Title, w);
                string output = host.Native.Catalog?.Find(relation.Output)?.Name ?? "产物";
                string quantity = recipe ? " · 每次产出 " + relation.Minimum + " 个" :
                    " ×" + relation.Minimum + (relation.Maximum == relation.Minimum ? "" : "–" + relation.Maximum);
                AddRelationText(lines, output + quantity, w, relation.Output, -1);
                if (recipe) AddWrapped(lines, "所需材料", w);
                for (int i = 0; i < relation.Ingredients.Count; i++)
                {
                    var ingredient = relation.Ingredients[i];
                    string name = ingredient.Types.Count > 1 ? "任选 " + ingredient.Label + "（" + ingredient.Types.Count + " 种）" :
                        host.Native.Catalog?.Find(ingredient.Types[0])?.Name ?? "物品";
                    AddRelationText(lines, name + " ×" + ingredient.Count, w, ingredient.Types[0], ingredient.Types.Count > 1 ? i : -1);
                }
                if (relation.StationName.Length > 0) AddRelationText(lines, "制作站：" + relation.StationName, w, relation.Station, -1);
                AddWrapped(lines, relation.Conditions, w);
            }
            if (!shop && s.Kind >= 0) AddWrapped(lines, FamilyStatus(s.Kind), w);
            AddWrapped(lines, "内部名 " + item.InternalName + "；基础价值 " + item.BaseValue + " 铜币（非当前成交价）", w);
            foreach (string description in item.Description.Split('\n')) AddWrapped(lines, description, w);
            int visible = Math.Max(1, (int)(Body.Height / row));
            detailLimit = Math.Max(0, lines.Count - visible);
            detailScroll = Math.Min(detailScroll, detailLimit);
            for (int i = detailScroll; i < lines.Count && i < detailScroll + visible; i++)
            {
                var line = lines[i]; float ly = y + (i - detailScroll) * row;
                if (line.Item2 > 0)
                {
                    Icon(line.Item2, x, ly, row - 2);
                    Label(line.Item1, x + row, ly, w - row - (line.Item3 >= 0 ? 60 : 0), row);
                }
                else Label(line.Item1, x, ly, w, row);
                if (line.Item3 >= 0) Button(20, line.Item3, "替代", x + w - 56, ly, 56, row);
            }
            Button(23, -1, "↑", bounds.Right - 76, bottom, 36, row, detailScroll > 0);
            Button(23, 1, "↓", bounds.Right - 36, bottom, 36, row, detailScroll < detailLimit);
            if (narrow || recipeNotice != null || mapFailure != null || confirmed)
                feedback = new F5Rect(x, bottom, w - 80, row);
        }
    }
}
