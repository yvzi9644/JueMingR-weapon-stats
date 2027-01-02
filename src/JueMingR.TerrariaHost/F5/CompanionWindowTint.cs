using JueMingR.TerrariaHost.Companions;
using JueMingR.TerrariaHost.EntityLabels;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameContent;

namespace JueMingR.TerrariaHost.F5
{
    internal sealed partial class CompanionWindow
    {
        // Independent management survives closing F5. Share the style editor,
        // never the main shell's visibility, anchor or text lease.
        private readonly StylePopup tintPopup;
        private readonly StylePopupRenderer tintRenderer = new StylePopupRenderer();
        private Control tintAnchor;
        private ZoneKind tintKind;
        private CompanionZoneMap tintSource;
        private object tintLease;
        private long tintCommand;

        private void ToggleTint(Control entry, CompanionZoneMap map)
        {
            if (tintPopup.Visible && entry.TintKind == tintKind) { CloseTint(); return; }
            if (ZonesChanged || !ReferenceEquals(map, CompanionZones.Current) || !CompanionZones.CanEdit || rename.AwaitingReceipt) return;
            CloseConfigurationPopups();
            hint.Hide();
            tintAnchor = entry;
            tintSource = map;
            tintKind = entry.TintKind;
            var lease = tintLease = new object();
            string title = tintKind == ZoneKind.Build ? "拆建禁区" : tintKind == ZoneKind.Interact ? "交互禁区" : "通行禁区";
            tintPopup.OpenTint(title, page, map.Tint(tintKind), CompanionZones.DefaultTint(tintKind),
                color => SubmitTint(lease, color), () => CanSubmitTint(lease));
            if (!tintPopup.Visible) CloseTint();
        }

        private bool CanSubmitTint(object lease) => ReferenceEquals(lease, tintLease) && tintCommand == 0 &&
            ReferenceEquals(tintSource, CompanionZones.Current) && CompanionZones.CanEdit;

        private bool SubmitTint(object lease, Color color)
        {
            if (!CanSubmitTint(lease) || !CompanionZones.SetTint(tintKind, color)) return false;
            tintCommand = CompanionZones.AcceptedCommand;
            return true;
        }

        private void CloseTint()
        {
            // The world worker owns any accepted write, including after close.
            tintLease = null;
            tintSource = null;
            tintAnchor = null;
            tintCommand = 0;
            tintKind = ZoneKind.None;
            tintPopup.Close();
        }

        private void PrepareTint()
        {
            if (!Visible || !ready || page != ActionPage || PasswordPromptVisible || tintAnchor == null ||
                rename.AwaitingReceipt || !CompanionZones.Saving && !CompanionZones.CanEdit)
            { CloseTint(); return; }

            // Tint-only receipts keep the route revision. Only our exact command
            // may replace the opening snapshot. Retryable failure republishes
            // nothing, so restore even the *same* snapshot's last saved color.
            if (tintCommand != 0 && CompanionZones.AcceptedCommand == tintCommand)
            {
                if (!CompanionZones.Saving)
                {
                    if (CompanionZones.CompletedCommand != tintCommand) { CloseTint(); return; }
                    tintCommand = 0;
                    tintSource = CompanionZones.Current;
                    tintPopup.SyncTint(tintSource.Tint(tintKind));
                }
            }
            else if (tintCommand != 0 || CompanionZones.Saving || !ReferenceEquals(tintSource, CompanionZones.Current))
            { CloseTint(); return; }

            // ItemsRenderer.Generation tracks the borrowed font, skin and pixel
            // together. Reuse the translated or rebuilt entry's actual rectangle.
            tintPopup.Prepare(screen.X / matrix.M11, screen.Y / matrix.M22, matrix.M11, renderer, measure, skin, tintAnchor.Rect);
            if (!tintPopup.Visible)
            {
                if (tintPopup.Failure != null) ShowNotice(tintPopup.Failure);
                CloseTint();
            }
        }

        private bool ProcessTint(Vector2 point, bool left, bool right, int wheel)
        {
            bool inside = tintPopup.ContainsPointer(point.X, point.Y);
            bool escape = input.Hotkeys.IsNew((int)Keys.Escape);
            if (!inside && input.Hotkeys.IsNew(256)) tintPopup.YieldTextToEntry();
            if (!escape && (dragging || !inside && !tintPopup.HasCapture)) return false;

            // Process consumes the original mouse edge. Remember its physical
            // source first, including the gesture that closes the child.
            OwnsPointer = inside || tintPopup.HasCapture;
            ConsumeWheel = OwnsPointer && wheel != 0;
            if (OwnsPointer && left && !previousLeft) { leftTail = true; autoTeleportLeftTail = input.Hotkeys.IsNew(256); }
            if (OwnsPointer && right && !previousRight) { rightTail = true; autoTeleportRightTail = input.Hotkeys.IsNew(257); }
            tintPopup.Process(true, page, point.X, point.Y, true, wheel);
            if (tintPopup.Visible) PrepareTint(); else CloseTint();
            armedKey = null; armedExecute = null; armedActionVersion = 0;
            hint.Hide();
            ReleaseTails(left, right, true);
            previousLeft = left; previousRight = right;
            return true;
        }

        private void DrawTintPopup()
        {
            renderer.Pass(matrix, tintPopup.Layout.Panel, () =>
                tintRenderer.Draw(tintPopup, Main.spriteBatch, FontAssets.MouseText.Value,
                    TextureAssets.InventoryBack.Value, TextureAssets.MagicPixel.Value));
        }
    }
}
