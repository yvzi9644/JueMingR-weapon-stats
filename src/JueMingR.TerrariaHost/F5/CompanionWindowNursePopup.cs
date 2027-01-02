using System;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace JueMingR.TerrariaHost.F5
{
    internal sealed partial class CompanionWindow
    {
        private void ToggleNursePaymentPopup(CompanionProfile profile, Control anchor)
        {
            bool close = nursePaymentPopup.Visible;
            nursePaymentPopup.Close();
            if (close) return;
            nursePaymentAnchor = anchor;
            nursePaymentPopup.Open(profile, anchor);
        }

        private sealed class NursePaymentPopup
        {
            private const string ToggleLabel = "允许玩家付款";
            private const string ToggleHint = "AI 钱币不足时，玩家补足护士治疗差价。";
            private enum Hit { None, Close, Toggle }

            private readonly CompanionWindow window;
            private Guid owner, profile;
            private long epoch, session, activation;
            private F5Rect panel, close, toggle, anchorRect;
            private F5Element toggleElement;
            private Matrix matrix;
            private Vector2 screen;
            private int skin;
            private Hit pressed;
            private bool? pressedPermission;
            private bool capturedLeft;
            internal bool Visible { get; private set; }
            internal bool Captured => Visible && capturedLeft;

            internal NursePaymentPopup(CompanionWindow window) { this.window = window; }

            internal void Open(CompanionProfile target, Control anchor)
            {
                owner = target.OwnerId;
                profile = target.Id;
                epoch = target.DataEpoch;
                session = window.host.CreationSessionToken;
                activation = window.host.ActivationGeneration(target.Id);
                anchorRect = anchor.Rect;
                Visible = true;
            }

            private bool Matches(CompanionProfile current) => Visible && current != null && current.Id == profile &&
                current.OwnerId == owner && current.DataEpoch == epoch && window.host.CreationSessionToken == session &&
                window.host.ActivationGeneration(profile) == activation;

            internal void Close()
            {
                if (Visible) window.hint.Hide();
                Visible = false;
                pressed = Hit.None;
                pressedPermission = null;
                capturedLeft = false;
                panel = default(F5Rect);
                profile = owner = Guid.Empty;
            }

            internal void Prepare()
            {
                if (!Visible) return;
                if (!window.Visible || !window.ready || window.page != GeneralPage ||
                    window.nursePaymentAnchor == null || !Matches(window.CurrentProfile()))
                {
                    Close();
                    return;
                }
                if (panel.Width > 0 && F5PopupPlacement.SameAnchor(anchorRect, window.nursePaymentAnchor.Rect) &&
                    matrix == window.matrix && screen == window.screen && skin == window.skin) return;
                pressed = Hit.None;
                pressedPermission = null;
                window.hint.Hide();
                anchorRect = window.nursePaymentAnchor.Rect;
                matrix = window.matrix;
                screen = window.screen;
                skin = window.skin;
                var size = window.measure(ToggleLabel, .7f);
                float row = Math.Max(32, (float)Math.Ceiling(size.Height) + 10);
                float width = (float)Math.Ceiling(size.Width) + 32;
                panel = F5PopupPlacement.Place(anchorRect, width + row + 22, row + 16,
                    screen.X / matrix.M11, screen.Y / matrix.M22);
                toggle = new F5Rect(panel.X + 8, panel.Y + 8, width, row);
                close = new F5Rect(toggle.Right + 6, toggle.Y, row, row);
                toggleElement = new F5Element(F5ElementKind.Button, toggle, ToggleLabel, size, .7f, F5Command.None);
            }

            private Hit Target(Vector2 point)
            {
                if (close.Contains(point.X, point.Y)) return Hit.Close;
                if (toggle.Contains(point.X, point.Y)) return Hit.Toggle;
                return Hit.None;
            }

            internal bool Process(Vector2 point, bool left, bool right, int wheel)
            {
                if (!Visible) return false;
                Prepare();
                if (!Visible) return false;
                bool inside = panel.Contains(point.X, point.Y);
                bool newLeft = left && !window.previousLeft;
                bool escape = window.input.Hotkeys.IsNew((int)Keys.Escape);
                if (!inside && !capturedLeft && !escape) return false;
                window.OwnsPointer = true;
                window.ConsumeWheel = wheel != 0;
                if (inside && (newLeft || right && !window.previousRight)) window.ClaimAutoTeleportClick(left, right);
                if (escape)
                {
                    window.input.ConsumeCancellation((int)Keys.Escape);
                    Close();
                }
                else if (newLeft)
                {
                    capturedLeft = true;
                    pressed = Target(point);
                    pressedPermission = pressed == Hit.Toggle ? window.host.NursePlayerCoins(profile) : null;
                }
                else if (capturedLeft && !left)
                {
                    Hit hit = pressed;
                    pressed = Hit.None;
                    capturedLeft = false;
                    if (hit == Target(point)) Execute(hit);
                    pressedPermission = null;
                }
                window.armedKey = null;
                window.ReleaseTails(left, right, true);
                window.previousLeft = left;
                window.previousRight = right;
                if (Visible && !left && !right && Target(point) == Hit.Toggle)
                    window.hint.Prepare(ToggleHint, toggle,
                        new F5Rect(8, 8, screen.X / matrix.M11 - 16, screen.Y / matrix.M22 - 16), window.renderer, window.measure);
                else window.hint.Hide();
                return true;
            }

            private void Execute(Hit hit)
            {
                if (hit == Hit.Close) { Close(); return; }
                // A release can only invert the state that the same gesture
                // saw on the same activation. An unavailable actor has no toggle.
                if (hit != Hit.Toggle || !Matches(window.CurrentProfile()) || !pressedPermission.HasValue ||
                    window.host.NursePlayerCoins(profile) != pressedPermission) return;
                bool enabled = !pressedPermission.Value;
                window.Command(() => window.host.SetNursePlayerCoins(owner, profile, session, activation, epoch, enabled));
            }

            internal void Draw()
            {
                if (!Visible || panel.Width <= 0) return;
                bool? current = window.host.NursePlayerCoins(profile);
                var renderer = window.renderer;
                renderer.Pass(matrix, panel, () =>
                {
                    renderer.Panel(panel);
                    renderer.CloseButton(close, close.Contains(window.pointer.X, window.pointer.Y), pressed == Hit.Close);
                    renderer.Button(toggleElement, selected: current.HasValue, enabled: current.HasValue, off: current == false,
                        hovered: toggle.Contains(window.pointer.X, window.pointer.Y), pressed: pressed == Hit.Toggle);
                });
            }
        }
    }
}
