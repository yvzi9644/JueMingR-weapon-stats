using System;
using System.Collections.Generic;
using System.Linq;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.Companions;
using JueMingR.TerrariaHost.Hotkeys;
using JueMingR.TerrariaHost.Items;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;

namespace JueMingR.TerrariaHost.F5
{
    internal sealed partial class CompanionWindow
    {
        private sealed class SupplyCard
        {
            internal CompanionSupplyCatalog.Option Option;
            internal bool Allowed, ChosenPane, Complete;
            internal int Stock;
            internal string Name, Detail;
            internal F5Rect Rect;
        }

        private sealed class SupplyPane
        {
            internal readonly List<SupplyCard> Cards = new List<SupplyCard>();
            internal F5Rect View;
            internal int FirstRow, Maximum;
        }

        private readonly SupplyPane supplyAvailable = new SupplyPane(), supplyChosen = new SupplyPane();
        private readonly List<SupplyCard> supplyCells = new List<SupplyCard>();
        private readonly PreparedItemIcons supplyIcons = new PreparedItemIcons();
        private readonly Dictionary<int, int> supplyStock = new Dictionary<int, int>();
        private Control supplyAnchor;
        private CompanionSetting? supplySetting;
        private CompanionSupplyKind supplyKind;
        private IReadOnlyList<CompanionSupplyCatalog.Option> supplyOptions;
        private Guid supplyProfile;
        private long supplyEpoch, supplySession, supplyRevision;
        private bool supplyLayoutDirty, supplyLeftGesture, supplyRightGesture;
        private int[] supplySaved;
        private SupplyCard supplyPress;
        private bool supplyClosePress;
        private F5Rect supplyPressedRect, supplyPanel, supplyClose, supplyTitleRect, supplyExplanationRect, supplyFooter;
        private F5Rect supplyAnchorRect;
        private Matrix supplyMatrix;
        private Vector2 supplyScreen;
        private int supplySkin;
        private string supplyTitle, supplyExplanation, supplySummary;
        private uint nextSupplyStock;
        internal bool SupplyPopupVisible => supplySetting.HasValue;

        private void ToggleSupplyPopup(CompanionProfile profile, CompanionSetting setting, Control anchor)
        {
            bool same = supplySetting == setting;
            CloseSupplyPopup();
            if (same) return;
            supplySetting = setting;
            supplyKind = setting == CompanionSetting.Life ? CompanionSupplyKind.Life :
                setting == CompanionSetting.Mana ? CompanionSupplyKind.Mana :
                setting == CompanionSetting.Growth ? CompanionSupplyKind.Growth : CompanionSupplyKind.Buff;
            supplyAnchor = anchor;
            supplyProfile = profile.Id; supplyEpoch = profile.DataEpoch; supplySession = host.CreationSessionToken;
            supplyTitle = CompanionHotkeys.Name(setting) + " · 配置";
            supplyExplanation = supplyKind == CompanionSupplyKind.Buff ? "左栏从队友库存添加，右栏移除许可" :
                "绿线允许使用，红线禁止使用";
            supplyLayoutDirty = true;
            hint.Hide();
        }

        private void CloseSupplyPopup()
        {
            supplySetting = null; supplyAnchor = null; supplyOptions = null; supplySaved = null;
            supplyPress = null; supplyClosePress = false;
            supplyLeftGesture = supplyRightGesture = false;
            supplyAvailable.Cards.Clear(); supplyChosen.Cards.Clear(); supplyCells.Clear(); supplyIcons.Clear(); supplyStock.Clear();
            supplyAvailable.FirstRow = supplyChosen.FirstRow = 0;
        }

        private void PrepareSupplyPopup(bool resources, bool stockRechecked = false)
        {
            var profile = CurrentProfile();
            if (!Visible || !ready || page != GeneralPage || supplyAnchor == null || profile == null || profile.Id != supplyProfile ||
                profile.DataEpoch != supplyEpoch || supplySession != host.CreationSessionToken)
            { CloseSupplyPopup(); return; }

            var options = CompanionSupplyCatalog.Options(supplyKind);
            bool catalogChanged = !ReferenceEquals(options, supplyOptions);
            bool refresh = catalogChanged || supplySkin != skin;
            if (supplyRevision != profile.Revision || catalogChanged)
            {
                int[] saved = SupplyTypes(profile.Behavior, supplyKind);
                if (catalogChanged || !saved.SequenceEqual(supplySaved))
                {
                    supplyOptions = options; supplySaved = saved;
                    refresh = true;
                }
                supplyRevision = profile.Revision;
            }
            if (supplyMatrix != matrix || supplyScreen != screen || supplySkin != skin || !supplyAnchorRect.Equals(supplyAnchor.Rect))
            {
                supplyMatrix = matrix; supplyScreen = screen; supplySkin = skin; supplyAnchorRect = supplyAnchor.Rect;
                supplyPress = null; supplyClosePress = false;
                supplyLayoutDirty = true;
            }
            if (stockRechecked || refresh || unchecked((int)(Main.GameUpdateCount - nextSupplyStock)) >= 0)
            {
                nextSupplyStock = Main.GameUpdateCount + 20;
                if (!stockRechecked) RefreshSupplyStock();
                // Only buff stock/permission can move an item between panes.
                // Fixed grids keep their visible cells and icons on a toggle.
                bool rebuild = catalogChanged || supplyKind == CompanionSupplyKind.Buff;
                UpdateSupplyCards(rebuild);
                if (rebuild) supplyLayoutDirty = true;
            }
            if (supplyLayoutDirty) { LayoutSupplyPopup(); supplyLayoutDirty = false; }
            if (resources) supplyIcons.Prepare();
        }

        private void UpdateSupplyCards(bool rebuild)
        {
            if (rebuild) { supplyAvailable.Cards.Clear(); supplyChosen.Cards.Clear(); }
            var saved = new HashSet<int>(supplySaved);
            bool buff = supplyKind == CompanionSupplyKind.Buff;
            bool exclusions = supplyKind == CompanionSupplyKind.Life || supplyKind == CompanionSupplyKind.Mana;
            var growthBody = supplyKind == CompanionSupplyKind.Growth ? host.GetBody(supplyProfile) : null;
            int selectedCount = 0;
            // The definition catalog limits what can be displayed, not what
            // can stay saved. Each card edits just its own type; unavailable
            // or unknown permissions never get rewritten by a stock refresh.
            bool changed = rebuild;
            for (int i = 0; i < supplyOptions.Count; i++)
            {
                var option = supplyOptions[i];
                int type = option.Icon.type;
                bool allowed = saved.Contains(type) != exclusions;
                supplyStock.TryGetValue(type, out int count);
                if (buff && !allowed && count == 0) continue;
                if (allowed) selectedCount++;
                bool chosen = buff && allowed;
                bool complete = CompanionSupplyCatalog.GrowthComplete(growthBody, type);
                SupplyCard card;
                if (rebuild)
                {
                    card = new SupplyCard { Option = option, ChosenPane = chosen };
                    (chosen ? supplyChosen : supplyAvailable).Cards.Add(card);
                }
                else
                {
                    card = supplyAvailable.Cards[i];
                    if (card.Allowed == allowed && card.Stock == count && card.Complete == complete && card.Name == option.Name) continue;
                    // Do not let an in-place permission change invert the meaning
                    // of a press that started on the previous state.
                    if (card.Allowed != allowed && supplyPress == card) supplyPress = null;
                    changed |= card.Allowed != allowed;
                }
                card.Allowed = allowed; card.Stock = count; card.Complete = complete;
                card.Name = option.Name;
                card.Detail = card.Name + " · " + (allowed ? "已允许" : "未允许") + " · " +
                    (complete ? "已完成" : count == 0 ? "缺货" : "队友持有 " + count);
            }
            if (changed) supplySummary = "已选 " + selectedCount + (buff ? "" : " / " + supplyOptions.Count);
        }

        private void LayoutSupplyPopup()
        {
            bool split = supplyKind == CompanionSupplyKind.Buff;
            float width = Math.Min(split ? 466 : 368, screen.X / matrix.M11 - 24);
            float paneWidth = split ? (width - 24) / 2 : width - 16;
            int columns = ItemsLayout.Columns(paneWidth, ItemsLayout.CandidateWidth);
            float header = Math.Max(38, measure(supplyTitle, .7f).Height + 12);
            float section = split ? 28 : 0;
            float step = ItemsLayout.CandidateSize + ItemsLayout.Gap;
            float fixedHeight = header + section + 32;
            int maxRows = Math.Max(1, Math.Min(3, (int)((screen.Y / matrix.M22 - 24 - fixedHeight) / step)));
            int totalRows = (Math.Max(supplyAvailable.Cards.Count, supplyChosen.Cards.Count) + columns - 1) / columns;
            int rows = Math.Min(maxRows, Math.Max(1, totalRows));
            float gridHeight = rows * step - ItemsLayout.Gap;
            supplyPanel = F5PopupPlacement.Place(supplyAnchorRect, width, fixedHeight + gridHeight, screen.X / matrix.M11, screen.Y / matrix.M22);
            float x = supplyPanel.X + 8, y = supplyPanel.Y;
            supplyClose = new F5Rect(supplyPanel.Right - 40, y + (header - 32) / 2, 32, 32);
            supplyTitleRect = new F5Rect(x, y, measure(supplyTitle, .7f).Width + 4, header);
            supplyExplanationRect = new F5Rect(supplyTitleRect.Right + 8, y, supplyClose.X - supplyTitleRect.Right - 12, header);
            y += header + section;
            supplyCells.Clear(); supplyIcons.BeginVisibleSet();
            LayoutSupplyPane(supplyAvailable, new F5Rect(x, y, paneWidth, gridHeight), columns, rows);
            if (split) LayoutSupplyPane(supplyChosen, new F5Rect(x + paneWidth + 8, y, paneWidth, gridHeight), columns, rows);
            supplyIcons.EndVisibleSet();
            supplyFooter = new F5Rect(x, y + gridHeight + 3, width - 16, 25);
        }

        private void LayoutSupplyPane(SupplyPane pane, F5Rect view, int columns, int rows)
        {
            pane.View = view;
            pane.Maximum = Math.Max(0, (pane.Cards.Count + columns - 1) / columns - rows);
            pane.FirstRow = Math.Max(0, Math.Min(pane.FirstRow, pane.Maximum));
            int first = pane.FirstRow * columns;
            for (int i = first; i < Math.Min(pane.Cards.Count, first + rows * columns); i++)
            {
                var card = pane.Cards[i];
                card.Rect = new F5Rect(view.X + 4 + i % columns * (ItemsLayout.CandidateWidth + ItemsLayout.Gap),
                    view.Y + (i / columns - pane.FirstRow) * (ItemsLayout.CandidateSize + ItemsLayout.Gap),
                    ItemsLayout.CandidateWidth, ItemsLayout.CandidateSize);
                supplyIcons.AddVisible(card.Option.Icon.type);
                supplyCells.Add(card);
            }
        }

        private void RefreshSupplyStock()
        {
            if (supplyKind == CompanionSupplyKind.Buff)
            {
                // Both panes use the same verified live actor stock. The other
                // grids can show archived bodies; that is not Buff availability.
                supplyStock.Clear();
                host.ReadBuffConfigurationStock(supplyProfile, supplyStock);
            }
            else CompanionSupplyCatalog.CountStock(host.GetBody(supplyProfile), supplyKind, supplyStock);
        }

        private SupplyCard SupplyCardAt(Vector2 point)
        {
            foreach (var card in supplyCells) if (card.Rect.Contains(point.X, point.Y)) return card;
            return null;
        }

        private bool ProcessSupplyPopup(Vector2 point, bool left, bool right, int wheel, bool resources)
        {
            if (!SupplyPopupVisible) return false;
            if (input.Hotkeys.IsNew((int)Keys.Escape))
            {
                input.ConsumeCancellation((int)Keys.Escape);
                CloseSupplyPopup();
            }
            else
            {
                bool inside = supplyPanel.Contains(point.X, point.Y);
                if (dragging || !inside && !supplyLeftGesture && !supplyRightGesture) return false;
                OwnsPointer = true;
                if (left) leftTail = true;
                if (right) rightTail = true;
                if (inside && right && !previousRight) supplyRightGesture = true;
                var hit = SupplyCardAt(point);
                bool stockRechecked = false;
                if (left && !previousLeft)
                {
                    supplyLeftGesture = true; supplyPress = hit; supplyPressedRect = hit?.Rect ?? default(F5Rect);
                    supplyClosePress = supplyClose.Contains(point.X, point.Y);
                }
                if (wheel != 0)
                {
                    ConsumeWheel = true;
                    var pane = supplyKind == CompanionSupplyKind.Buff && point.X >= supplyChosen.View.X ? supplyChosen : supplyAvailable;
                    int row = Math.Max(0, Math.Min(pane.Maximum, pane.FirstRow - Math.Sign(wheel)));
                    if (row != pane.FirstRow) { pane.FirstRow = row; supplyLayoutDirty = true; }
                    supplyPress = null; supplyClosePress = false;
                }
                else if (!left && previousLeft && supplyLeftGesture)
                {
                    if (supplyClosePress && supplyClose.Contains(point.X, point.Y)) CloseSupplyPopup();
                    // Prepare may replace every card while the pointer is held.
                    // Accept only the same option, position and permission/direction.
                    else if (supplyPress != null && hit != null && ReferenceEquals(hit.Option, supplyPress.Option) &&
                        hit.Allowed == supplyPress.Allowed && hit.ChosenPane == supplyPress.ChosenPane && hit.Rect.Equals(supplyPressedRect))
                    {
                        bool exclusions = supplyKind == CompanionSupplyKind.Life || supplyKind == CompanionSupplyKind.Mana;
                        bool add = exclusions == hit.Allowed;
                        if (supplyKind == CompanionSupplyKind.Buff && add)
                        {
                            // A cached left card is not proof of current stock.
                            // Recheck additions on release; missing right cards
                            // must stay removable without any stock prerequisite.
                            RefreshSupplyStock();
                            stockRechecked = true;
                        }
                        if (!stockRechecked || supplyStock.ContainsKey(hit.Option.Icon.type))
                            EditBehavior(b => UpdateSupplyTypes(b, supplyKind, hit.Option.Types, add));
                    }
                }
                if (!left) { supplyLeftGesture = false; supplyPress = null; supplyClosePress = false; }
                if (!right) supplyRightGesture = false;
                if (SupplyPopupVisible && (stockRechecked || supplyLayoutDirty || contentInvalidated)) PrepareSupplyPopup(resources, stockRechecked);
            }
            armedKey = null; hint.Hide();
            ReleaseTails(left, right, true); previousLeft = left; previousRight = right;
            return true;
        }

        private void DrawSupplyPopup()
        {
            var hover = SupplyCardAt(pointer);
            renderer.Pass(matrix, supplyPanel, () =>
            {
                renderer.Panel(supplyPanel);
                renderer.Text(supplyTitle, supplyTitleRect, Color.White, .7f);
                renderer.Text(supplyExplanation, supplyExplanationRect, Color.White, .6f);
                renderer.CloseButton(supplyClose, supplyClose.Contains(pointer.X, pointer.Y), supplyClosePress);
                if (supplyKind == CompanionSupplyKind.Buff)
                {
                    DrawSupplyPane(supplyAvailable, "可选增益", "暂无可选增益");
                    DrawSupplyPane(supplyChosen, "已选增益", "名单为空");
                }
                else DrawSupplyScroll(supplyAvailable);
                foreach (var card in supplyCells)
                {
                    renderer.ItemButton(card.Rect, true, ReferenceEquals(card, hover));
                    renderer.PreparedItem(card.Option.Icon.type, supplyIcons.Get(card.Option.Icon.type), ItemsLayout.IconBounds(card.Rect, true));
                    // The buff mark reports stock for a saved permission. A
                    // missing item remains allowed until explicitly removed.
                    if (supplyKind != CompanionSupplyKind.Buff)
                        renderer.ItemUnderline(card.Rect, card.Allowed);
                    else if (card.ChosenPane && card.Stock == 0)
                        renderer.Cross(new F5Rect(card.Rect.Right - 23, card.Rect.Y - 3, 24, 24), true);
                    else if (card.ChosenPane) renderer.Selection(card.Rect);
                }
                renderer.Text(hover?.Detail ?? supplySummary, supplyFooter, Color.White, .65f);
            });
        }

        private void DrawSupplyPane(SupplyPane pane, string title, string empty)
        {
            var view = pane.View;
            var bounds = new F5Rect(view.X, view.Y - 27, view.Width, view.Height + 28);
            Fill(bounds, Color.Black * .18f); DrawFrame(bounds, Color.White * .23f);
            renderer.Text(title, new F5Rect(view.X + 6, bounds.Y, view.Width - 12, 26), Color.White, .65f);
            if (pane.Cards.Count == 0) renderer.Text(empty, new F5Rect(view.X + 6, view.Y, view.Width - 12, 32), Color.LightGray, .65f);
            DrawSupplyScroll(pane);
        }

        private void DrawSupplyScroll(SupplyPane pane)
        {
            var view = pane.View;
            ScrollIndicator(new F5Rect(view.X, view.Y + 2, view.Width - 7, view.Height - 4), pane.FirstRow, pane.Maximum);
        }
    }
}
