using System;
using System.Collections.Generic;
using JueMingR.TerrariaHost.WeaponStats;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;

namespace JueMingR.TerrariaHost.F5
{
    // Floating 2x5 color-swatch theme selector anchored to the top-right pill
    // of F5's title bar. Clicking any palette updates UiTheme + persists
    // UiThemeId immediately so players preview all 10 skins live in-game.
    internal sealed class ThemePickerPopup
    {
        private const float PopupWidth = 292f;
        private const float Pad = 10f;
        private const float HeaderH = 24f;
        private const float CardW = 132f;
        private const float CardH = 44f;
        private const float CardGap = 8f;

        private readonly F5Interaction state;
        private HostWeaponStats weaponStats;
        private bool leftTail;
        private bool rightTail;

        internal bool Visible { get; private set; }
        internal bool ConsumeLeft { get; private set; }
        internal bool ConsumeRight { get; private set; }
        internal bool ConsumeWheel { get; private set; }
        internal bool OwnsPointer { get { return Visible || leftTail || rightTail || ConsumeLeft || ConsumeRight; } }
        internal F5Rect Bounds { get; private set; }

        internal ThemePickerPopup(F5Interaction state)
        {
            this.state = state;
        }

        internal void AttachWeaponStats(HostWeaponStats owner)
        {
            weaponStats = owner;
        }

        internal void Close()
        {
            Visible = false;
            Bounds = default(F5Rect);
        }

        internal bool ContainsPointer(float x, float y)
        {
            return Visible && Bounds.Width > 0f && Bounds.Contains(x, y);
        }

        internal F5Rect TitlePillBounds()
        {
            if (!state.Visible) return default(F5Rect);
            return state.Layout.ThemePill.Offset(state.X, state.Y);
        }

        internal void Process(
            bool inputActive,
            bool focused,
            bool higherPointer,
            bool left,
            bool newLeft,
            bool right,
            bool newRight,
            bool cancel,
            float x,
            float y)
        {
            ConsumeLeft = leftTail;
            ConsumeRight = rightTail;
            ConsumeWheel = false;

            F5Rect pill = TitlePillBounds();
            if (!state.Visible || weaponStats == null || !weaponStats.CanConfigure || pill.Width <= 0f)
            {
                if (Visible) Close();
                if (focused)
                {
                    if (!left) leftTail = false;
                    if (!right) rightTail = false;
                }
                return;
            }

            if (Visible)
            {
                Bounds = ComputeBounds(pill);
                ConsumeWheel = true;

                if (!inputActive || !focused || cancel)
                {
                    Close();
                    if (cancel)
                    {
                        leftTail |= left;
                        rightTail |= right;
                        ConsumeLeft = leftTail;
                        ConsumeRight = rightTail;
                    }
                    return;
                }

                if (higherPointer)
                {
                    return;
                }

                bool insidePopup = Bounds.Contains(x, y);
                bool insidePill = pill.Contains(x, y);
                ConsumeLeft = leftTail || insidePopup || insidePill;
                ConsumeRight = rightTail || insidePopup || insidePill;

                if (left && newLeft)
                {
                    leftTail = true;
                    ConsumeLeft = true;
                    if (insidePopup)
                    {
                        F5Rect closeBtn = CloseButtonRect(Bounds);
                        if (closeBtn.Contains(x, y))
                        {
                            Close();
                        }
                        else
                        {
                            int hitIdx = HitCardIndex(Bounds, x, y);
                            if (hitIdx >= 0 && hitIdx < UiTheme.AllPalettes.Count)
                            {
                                weaponStats.SetUiThemeId(UiTheme.AllPalettes[hitIdx].Id);
                            }
                        }
                    }
                    else
                    {
                        Close();
                    }
                }
                else if (right && newRight)
                {
                    rightTail = true;
                    ConsumeRight = true;
                    if (!insidePopup)
                    {
                        Close();
                    }
                }
            }
            else if (inputActive && focused && !higherPointer && pill.Contains(x, y))
            {
                if (left && newLeft && !leftTail)
                {
                    leftTail = true;
                    ConsumeLeft = true;
                    Visible = true;
                    Bounds = ComputeBounds(pill);
                }
                else if (right && newRight && !rightTail)
                {
                    rightTail = true;
                    ConsumeRight = true;
                    string nextId = UiTheme.StepTheme(1);
                    weaponStats.SetUiThemeId(nextId);
                }
            }

            if (focused)
            {
                if (!left) leftTail = false;
                if (!right) rightTail = false;
            }
        }

        internal void Draw(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, float pointerX, float pointerY)
        {
            if (!Visible || batch == null || pixel == null || font == null) return;
            Bounds = ComputeBounds(TitlePillBounds());
            if (Bounds.Width <= 0f) return;

            UiTheme.DrawGlassPanel(batch, pixel, Bounds, UiTheme.WinBg, UiTheme.WinBorder, topAccent: true, chamfered: true);

            float x = Bounds.X;
            float y = Bounds.Y;
            Utils.DrawBorderStringFourWay(batch, font, "选择界面配色（共10套 · 实时预览）", x + Pad, y + 6f, UiTheme.TitleText, Color.Black, Vector2.Zero, 0.62f);

            F5Rect closeRect = CloseButtonRect(Bounds);
            bool closeHot = closeRect.Contains(pointerX, pointerY);
            UiTheme.DrawGlassPanel(batch, pixel, closeRect, closeHot ? UiTheme.BtnHoverBg : UiTheme.BtnIdleBg, closeHot ? UiTheme.BtnHoverBorder : UiTheme.BtnIdleBorder, topAccent: false, chamfered: true);
            Vector2 cSz = font.MeasureString("×") * 0.62f;
            Utils.DrawBorderStringFourWay(batch, font, "×", closeRect.X + (closeRect.Width - cSz.X) * 0.5f, closeRect.Y + (closeRect.Height - cSz.Y) * 0.5f + 1f, closeHot ? UiTheme.TitleText : UiTheme.TextMuted, Color.Black, Vector2.Zero, 0.62f);

            UiTheme.Fill(batch, pixel, x + Pad, y + HeaderH + 4f, Bounds.Width - Pad * 2f, 1f, UiTheme.Divider);

            IReadOnlyList<UiThemePalette> palettes = UiTheme.AllPalettes;
            for (int i = 0; i < palettes.Count; i++)
            {
                UiThemePalette p = palettes[i];
                F5Rect card = CardRect(Bounds, i);
                bool active = string.Equals(p.Id, UiTheme.CurrentId, StringComparison.OrdinalIgnoreCase);
                bool hovered = card.Contains(pointerX, pointerY);

                Color cardBg = active ? UiTheme.NavActiveBg : (hovered ? UiTheme.RowHoverBg : UiTheme.RowBg);
                Color cardBd = active ? p.SwatchAccent : (hovered ? UiTheme.BtnHoverBorder : UiTheme.RowBorder);
                UiTheme.DrawGlassPanel(batch, pixel, card, cardBg, cardBd, topAccent: false, chamfered: true);

                if (active)
                {
                    UiTheme.Fill(batch, pixel, card.X + 1f, card.Y + 4f, 3f, card.Height - 8f, p.SwatchAccent);
                }

                // 3-chip live palette swatch preview
                float sx = card.X + 9f;
                float sy = card.Y + 8f;
                UiTheme.Fill(batch, pixel, sx, sy, 10f, 10f, p.SwatchPrimary);
                UiTheme.DrawGlassPanel(batch, pixel, new F5Rect(sx, sy, 10f, 10f), p.SwatchPrimary, Color.White * 0.35f, false, false);
                UiTheme.DrawGlassPanel(batch, pixel, new F5Rect(sx + 12f, sy, 10f, 10f), p.SwatchSurface, Color.White * 0.35f, false, false);
                UiTheme.DrawGlassPanel(batch, pixel, new F5Rect(sx + 24f, sy, 10f, 10f), p.SwatchAccent, Color.White * 0.45f, false, false);

                Utils.DrawBorderStringFourWay(
                    batch,
                    font,
                    p.DisplayName,
                    sx + 38f,
                    sy - 1f,
                    active ? UiTheme.TitleText : UiTheme.TextNormal,
                    Color.Black,
                    Vector2.Zero,
                    0.57f);

                Utils.DrawBorderStringFourWay(
                    batch,
                    font,
                    p.Subtitle,
                    sx,
                    card.Y + 24f,
                    active ? p.SwatchAccent : UiTheme.TextMuted,
                    Color.Black,
                    Vector2.Zero,
                    0.50f);
            }
        }

        private static F5Rect ComputeBounds(F5Rect pill)
        {
            if (pill.Width <= 0f) return default(F5Rect);
            int rows = (UiTheme.AllPalettes.Count + 1) / 2;
            float h = Pad + HeaderH + 6f + rows * CardH + Math.Max(0, rows - 1) * CardGap + Pad;
            float x = pill.Right - PopupWidth;
            float y = pill.Bottom + 4f;
            if (x < 8f) x = 8f;
            return new F5Rect(x, y, PopupWidth, h);
        }

        private static F5Rect CloseButtonRect(F5Rect bounds)
        {
            return new F5Rect(bounds.Right - Pad - 20f, bounds.Y + 5f, 20f, 18f);
        }

        private static F5Rect CardRect(F5Rect bounds, int index)
        {
            int col = index % 2;
            int row = index / 2;
            float cx = bounds.X + Pad + col * (CardW + CardGap);
            float cy = bounds.Y + Pad + HeaderH + 6f + row * (CardH + CardGap);
            return new F5Rect(cx, cy, CardW, CardH);
        }

        private static int HitCardIndex(F5Rect bounds, float x, float y)
        {
            int count = UiTheme.AllPalettes.Count;
            for (int i = 0; i < count; i++)
            {
                if (CardRect(bounds, i).Contains(x, y)) return i;
            }
            return -1;
        }
    }
}
