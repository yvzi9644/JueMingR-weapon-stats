using System;
using System.Collections.Generic;
using System.Globalization;
using JueMingR.Features.WeaponStats;
using JueMingR.Platform.Settings;
using JueMingR.TerrariaHost.F5;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Compact Terraria-native Buff-icon strip docked cleanly beside the vanilla bottom Boss Health Bar.
    // Standard debuffs use vanilla 32x32 Buff art; whip tags and placeholder-icon debuffs (such as
    // Betsy's Curse, Daybreak, Penetrated, Celled, Oiled) composite their native Terraria pixel-art
    // weapon/effect sprite inside a procedurally generated 32x32 stepped-corner Terraria Buff frame.
    // Supports MiddleClick / Alt+LeftClick drag and Alt+RightClick reset to Boss-bar dock.
    internal sealed class BossDebuffHud
    {
        private const float IconSize = 32f;
        private const float SlotWidth = 40f;
        private const float SlotHeight = 47f; // 32 icon + 2 gap + 13 seconds text
        private const float SlotGapX = 4f;
        private const float SlotGapY = 4f;
        private const float PadX = 7f;
        private const float PadY = 5f;
        private const int MaxCols = 6;
        private const int MaxIcons = 12;
        private const float ScreenMargin = 6f;

        private static readonly Color PanelBg = new Color(18, 24, 52, 212);
        private static readonly Color PanelBorder = new Color(86, 108, 172, 208);
        private static readonly Color TooltipBg = new Color(14, 20, 42, 236);
        private static readonly Color DefenseBarColor = new Color(255, 208, 76);
        private static readonly Color DotBarColor = new Color(110, 224, 138);
        private static readonly Color WhipTagBarColor = new Color(122, 204, 255);
        private static readonly Color LowColor = new Color(255, 166, 76);
        private static readonly Color MissingColor = new Color(255, 86, 86);
        private static readonly Color ImmuneTextColor = new Color(165, 175, 195);
        private static readonly Color MutedColor = new Color(188, 202, 226);

        // Maps enemy-only debuffs that lack unique vanilla Buff icons to their iconic native Terraria weapon sprite
        // so players recognize them at a glance without tiny unreadable text.
        private static readonly Dictionary<int, int> BuffToWeaponSpriteItemId = new Dictionary<int, int>
        {
            // Non-whip placeholder-icon debuffs (framed in Terraria crimson debuff border)
            { BossDebuffCatalog.BuffBetsysCurse, 3870 }, // ApprenticeStaffT3 (Betsy's Wrath)
            { BossDebuffCatalog.BuffDaybreak, 3543 },    // DayBreak
            { BossDebuffCatalog.BuffPenetrated, 3378 },  // BoneJavelin
            { BossDebuffCatalog.BuffCelled, 3474 },      // StardustCellStaff

            // All 17 vanilla 1.4.4-1.4.6.2 whip tags (framed in Terraria ice-blue buff border)
            { BossDebuffCatalog.BuffLeatherWhipTag, 4672 },
            { BossDebuffCatalog.BuffThornWhipTag, 4913 },
            { BossDebuffCatalog.BuffBoneWhipTag, 5074 },
            { BossDebuffCatalog.BuffFlameWhipTag, 4912 },
            { BossDebuffCatalog.BuffCoolWhipTag, 4911 },
            { BossDebuffCatalog.BuffSwordWhipTag, 4678 },
            { BossDebuffCatalog.BuffMaceWhipTag, 4679 },
            { BossDebuffCatalog.BuffScytheWhipTag, 4680 },
            { BossDebuffCatalog.BuffRainbowWhipTag, 4914 },
            { BossDebuffCatalog.BuffCobWhipTag, 5473 },
            { BossDebuffCatalog.BuffCorruptWhipTag, 5474 },
            { BossDebuffCatalog.BuffCrimsonWhipTag, 5475 },
            { BossDebuffCatalog.BuffMeteorWhipTag, 5476 },
            { BossDebuffCatalog.BuffMeteorWhipProc, 5476 },
            { BossDebuffCatalog.BuffFlowerWhipTag, 5477 },
            { BossDebuffCatalog.BuffFlowerWhipProc, 5477 },
            { BossDebuffCatalog.BuffEelWhipTag, 5478 },
            { BossDebuffCatalog.BuffConstellationWhipTag, 5479 },
            { BossDebuffCatalog.BuffMoonLordWhipTag, 5480 },
            { BossDebuffCatalog.BuffMoonLordWhipProc, 5480 }
        };

        private readonly HostWeaponStats host;
        private readonly Dictionary<int, Texture2D> buffIconCache = new Dictionary<int, Texture2D>();
        private readonly Dictionary<int, Texture2D> itemIconCache = new Dictionary<int, Texture2D>();

        // Procedurally generated native-style 32x32 stepped-corner pixel-art Buff frames
        private Texture2D blueBuffFrameTex;
        private Texture2D redDebuffFrameTex;
        private Texture2D oiledIconTex;

        private bool dragging;
        private bool leftTail;
        private bool prevRightDown;
        private Vector2 dragOffset;
        private F5Rect lastBounds;
        private bool visible;
        private float lastMouseUiX;
        private float lastMouseUiY;

        internal bool Visible { get { return visible; } }
        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }

        internal BossDebuffHud(HostWeaponStats host)
        {
            this.host = host;
        }

        internal void Clear()
        {
            dragging = false;
            leftTail = false;
            prevRightDown = false;
            OwnsPointer = false;
            ConsumeLeft = false;
            visible = false;
            lastBounds = default(F5Rect);
        }

        internal void UpdateInteraction(bool canInteract)
        {
            if (!canInteract || !visible || lastBounds.Width <= 0f)
            {
                if (dragging)
                {
                    dragging = false;
                    host.SaveDebuffPosition(new WindowPosition((int)Math.Round(lastBounds.X), (int)Math.Round(lastBounds.Y)));
                }
                leftTail = false;
                prevRightDown = false;
                OwnsPointer = false;
                ConsumeLeft = false;
                return;
            }

            Matrix matrix = Main.UIScaleMatrix;
            if (matrix.M11 <= 0f || matrix.M22 <= 0f) return;
            MouseState mouse = PlayerInput.MouseInfo;
            Vector2 screen = ScreenSize();
            float uiW = screen.X / matrix.M11;
            float uiH = screen.Y / matrix.M22;
            float mx = mouse.X / matrix.M11;
            float my = mouse.Y / matrix.M22;
            lastMouseUiX = mx;
            lastMouseUiY = my;

            KeyboardState rawKeys = Keyboard.GetState();
            bool altDown = Main.keyState.IsKeyDown(Keys.LeftAlt) || Main.keyState.IsKeyDown(Keys.RightAlt) ||
                           rawKeys.IsKeyDown(Keys.LeftAlt) || rawKeys.IsKeyDown(Keys.RightAlt);
            bool middleDown = mouse.MiddleButton == ButtonState.Pressed;
            bool leftDown = mouse.LeftButton == ButtonState.Pressed;
            bool rightDown = mouse.RightButton == ButtonState.Pressed;
            bool rightPressed = rightDown && !prevRightDown;
            prevRightDown = rightDown;
            bool previewMode = host != null && host.BossDebuffConfigPanel != null && host.BossDebuffConfigPanel.Visible;
            bool dragButtonDown = middleDown || (leftDown && (altDown || previewMode));
            bool inside = lastBounds.Contains(mx, my);

            // Alt+RightClick resets custom drag position back to the vanilla Boss-bar right dock
            if (inside && rightPressed && altDown)
            {
                dragging = false;
                host.ResetDebuffPosition();
            }

            if (!dragging)
            {
                if (inside && dragButtonDown)
                {
                    dragging = true;
                    dragOffset = new Vector2(mx - lastBounds.X, my - lastBounds.Y);
                }
            }
            else
            {
                if (!dragButtonDown)
                {
                    dragging = false;
                    host.SaveDebuffPosition(new WindowPosition((int)Math.Round(lastBounds.X), (int)Math.Round(lastBounds.Y)));
                }
                else
                {
                    float nx = Clamp(mx - dragOffset.X, ScreenMargin, Math.Max(ScreenMargin, uiW - lastBounds.Width - ScreenMargin));
                    float ny = Clamp(my - dragOffset.Y, ScreenMargin, Math.Max(ScreenMargin, uiH - lastBounds.Height - ScreenMargin));
                    host.SetDraftDebuffPosition(new WindowPosition((int)Math.Round(nx), (int)Math.Round(ny)));
                }
            }

            if (!leftDown)
            {
                leftTail = false;
            }
            else if (dragging || (inside && (previewMode || altDown)))
            {
                leftTail = true;
            }

            ConsumeLeft = leftTail || (dragging && leftDown) || (inside && leftDown && (previewMode || altDown));
            OwnsPointer = dragging || leftTail || (inside && (previewMode || dragButtonDown));
        }

        internal void Draw(SpriteBatch batch)
        {
            if (batch == null || host == null)
            {
                visible = false;
                return;
            }

            bool previewMode = host.BossDebuffConfigPanel.Visible;
            if (!host.BossDebuffEnabled && !previewMode)
            {
                visible = false;
                return;
            }

            if (Main.gameMenu || Main.dedServ || Main.hideUI || Main.mapFullscreen ||
                Main.ingameOptionsWindow || Main.inFancyUI || Main.onlyDrawFancyUI)
            {
                visible = false;
                return;
            }

            BossDebuffViewModel vm = host.CurrentDebuffViewModel;
            bool hasLiveTarget = vm != null && vm.HasTarget && (vm.Entries.Count > 0 || vm.IsBoss);
            if (!hasLiveTarget && !previewMode)
            {
                visible = false;
                return;
            }

            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            if (font == null || pixel == null)
            {
                visible = false;
                return;
            }

            if (!hasLiveTarget)
            {
                vm = BuildPreviewModel(host.Preferences.Value, vm);
            }

            int iconCount = Math.Min(vm.Entries.Count, MaxIcons);
            if (iconCount == 0 && !previewMode)
            {
                visible = false;
                return;
            }

            Matrix matrix = Main.UIScaleMatrix;
            if (matrix.M11 <= 0f || matrix.M22 <= 0f)
            {
                visible = false;
                return;
            }

            EnsureProceduralFrames(batch.GraphicsDevice);

            int displayCount = Math.Max(1, iconCount);
            int cols = Math.Min(displayCount, MaxCols);
            int rows = (displayCount + MaxCols - 1) / MaxCols;
            float panelW = PadX * 2f + cols * SlotWidth + Math.Max(0, cols - 1) * SlotGapX;
            float panelH = PadY * 2f + rows * SlotHeight + Math.Max(0, rows - 1) * SlotGapY;

            Vector2 screen = ScreenSize();
            float uiW = screen.X / matrix.M11;
            float uiH = screen.Y / matrix.M22;
            WindowPosition saved = host.ActiveDebuffPosition;
            Rectangle bossBar = BossTacticalHud.GetVanillaBossBarTrackRect();
            float defaultX = bossBar.Right + 14f;
            float defaultY = bossBar.Bottom + 6f - panelH;
            float x = saved != null ? saved.X : defaultX;
            float y = saved != null ? saved.Y : defaultY;
            x = Clamp(x, ScreenMargin, Math.Max(ScreenMargin, uiW - panelW - ScreenMargin));
            y = Clamp(y, ScreenMargin, Math.Max(ScreenMargin, uiH - panelH - ScreenMargin));

            lastBounds = new F5Rect(x, y, panelW, panelH);
            visible = true;

            // Sleek translucent dark-indigo backdrop matching the Boss-bar aggro/phase tags
            DrawTranslucentFrame(batch, pixel, (int)x, (int)y, (int)panelW, (int)panelH, PanelBg, PanelBorder);

            // Optional floating trigger status pill above strip while offhand auto-swap is active
            if (!string.IsNullOrEmpty(vm.TriggerStatusText))
            {
                Vector2 stSz = font.MeasureString(vm.TriggerStatusText) * 0.60f;
                int pw = (int)Math.Ceiling(stSz.X) + 12;
                int ph = 18;
                int px = (int)x;
                int py = (int)(y - ph - 3f);
                DrawTranslucentFrame(batch, pixel, px, py, pw, ph, TooltipBg, Color.LightSkyBlue * 0.85f);
                DrawText(batch, font, vm.TriggerStatusText, px + 6f, py + 2f, Color.LightSkyBlue, 0.60f);
            }

            if (iconCount == 0)
            {
                DrawText(batch, font, "无减益", x + PadX, y + PadY + 12f, ImmuneTextColor, 0.62f);
                return;
            }

            BossDebuffEntry hoveredEntry = null;
            float hoveredSlotCenterX = 0f;

            for (int i = 0; i < iconCount; i++)
            {
                int col = i % MaxCols;
                int row = i / MaxCols;
                float sx = x + PadX + col * (SlotWidth + SlotGapX);
                float sy = y + PadY + row * (SlotHeight + SlotGapY);
                BossDebuffEntry entry = vm.Entries[i];

                DrawDebuffIconSlot(batch, pixel, font, entry, sx, sy);

                if (lastMouseUiX >= sx && lastMouseUiX <= sx + SlotWidth &&
                    lastMouseUiY >= sy && lastMouseUiY <= sy + SlotHeight)
                {
                    hoveredEntry = entry;
                    hoveredSlotCenterX = sx + SlotWidth * 0.5f;
                }
            }

            if (hoveredEntry != null)
            {
                DrawHoverTooltip(batch, pixel, font, vm, hoveredEntry, hoveredSlotCenterX, y - 4f, uiW, hasLiveTarget);
            }
        }

        private void DrawDebuffIconSlot(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            BossDebuffEntry entry,
            float slotX,
            float slotY)
        {
            float iconX = slotX + (SlotWidth - IconSize) * 0.5f;
            float iconY = slotY;

            // 1. Render icon (native Buff icon OR weapon sprite composited inside native-style pixel frame)
            float iconAlpha = entry.IsImmune ? 0.40f : (entry.IsMissingWarning ? 0.64f : 1.0f);
            DrawCompositeDebuffIcon(batch, entry, iconX, iconY, IconSize, iconAlpha);

            // 2. Slim 2px bottom duration progress bar inside the icon (for active debuffs)
            if (!entry.IsMissingWarning && !entry.IsImmune && entry.RemainingTicks > 0)
            {
                int barTrackW = (int)IconSize - 4;
                int barFillW = Math.Max(1, (int)Math.Round(barTrackW * entry.FillRatio));
                int barX = (int)iconX + 2;
                int barY = (int)(iconY + IconSize - 4f);
                batch.Draw(pixel, new Rectangle(barX, barY, barTrackW, 2), new Rectangle(0, 0, 1, 1), Color.Black * 0.72f);
                batch.Draw(pixel, new Rectangle(barX, barY, barFillW, 2), new Rectangle(0, 0, 1, 1), ResolveDurationBarColor(entry));
            }

            // 3. Flashing red stepped-corner border on missing or low debuffs needing refresh
            if (entry.IsMissingWarning || entry.IsLowWarning)
            {
                float wave = 0.5f + 0.5f * (float)Math.Sin(Main.GlobalTimeWrappedHourly * (entry.IsMissingWarning ? 11.0 : 8.5));
                if (entry.IsMissingWarning)
                {
                    batch.Draw(
                        pixel,
                        new Rectangle((int)iconX + 2, (int)iconY + 2, (int)IconSize - 4, (int)IconSize - 4),
                        new Rectangle(0, 0, 1, 1),
                        MissingColor * (0.14f + 0.16f * wave));
                }
                Color flashCol = (entry.IsMissingWarning ? MissingColor : LowColor) * (0.45f + 0.55f * wave);
                DrawSteppedPixelBorder(batch, pixel, (int)iconX, (int)iconY, (int)IconSize, flashCol);
            }

            // 4. Compact seconds / status centered directly beneath the 32x32 icon
            string subText;
            Color subColor;
            if (entry.IsImmune)
            {
                subText = "免疫";
                subColor = ImmuneTextColor;
            }
            else if (entry.IsMissingWarning)
            {
                subText = "缺失";
                subColor = MissingColor;
            }
            else
            {
                float sec = entry.RemainingSeconds;
                string rawSec = sec >= 10f
                    ? ((int)Math.Round(sec)).ToString(CultureInfo.InvariantCulture) + "s"
                    : sec.ToString("0.0", CultureInfo.InvariantCulture) + "s";
                subText = entry.IsEstimated ? ("~" + rawSec) : rawSec;
                subColor = entry.IsLowWarning ? LowColor : Color.White;
            }

            const float subScale = 0.58f;
            Vector2 sz = font.MeasureString(subText) * subScale;
            float tx = slotX + (SlotWidth - sz.X) * 0.5f;
            float ty = iconY + IconSize + 1f;
            DrawText(batch, font, subText, tx, ty, subColor, subScale);
        }

        private void DrawCompositeDebuffIcon(
            SpriteBatch batch,
            BossDebuffEntry entry,
            float x,
            float y,
            float size,
            float alpha)
        {
            int buffId = entry.BuffId;
            bool isWhip = entry.Category == BossDebuffCategory.WhipTag || buffId < 0;

            // Case A: Custom procedural pixel-art oil drop for Oiled (204)
            if (buffId == BossDebuffCatalog.BuffOiled && oiledIconTex != null && !oiledIconTex.IsDisposed)
            {
                batch.Draw(oiledIconTex, new Rectangle((int)x, (int)y, (int)size, (int)size), Color.White * alpha);
                return;
            }

            // Case B: Weapon-sprite composited inside a native Terraria stepped-corner Buff frame
            // (covers ALL 17+ whip tags, Betsy's Curse, Daybreak, Penetrated, Celled, and future whips!)
            int spriteItemId = 0;
            if (buffId < 0)
            {
                spriteItemId = -buffId;
            }
            else
            {
                BuffToWeaponSpriteItemId.TryGetValue(buffId, out spriteItemId);
            }

            if (spriteItemId > 0)
            {
                Texture2D frameTex = isWhip ? blueBuffFrameTex : redDebuffFrameTex;
                if (frameTex != null && !frameTex.IsDisposed)
                {
                    batch.Draw(frameTex, new Rectangle((int)x, (int)y, (int)size, (int)size), Color.White * alpha);
                }

                Texture2D itemTex = ResolveItemTexture(spriteItemId);
                if (itemTex != null && !itemTex.IsDisposed && itemTex.Width > 0 && itemTex.Height > 0)
                {
                    float inner = size - 8f; // 24x24 safe interior inside the 32x32 pixel frame
                    float scale = Math.Min(inner / itemTex.Width, inner / itemTex.Height);
                    if (scale > 1.0f) scale = 1.0f; // avoid upscaling small sprites into blur
                    float dw = itemTex.Width * scale;
                    float dh = itemTex.Height * scale;
                    Vector2 pos = new Vector2(
                        (float)Math.Round(x + (size - dw) * 0.5f),
                        (float)Math.Round(y + (size - dh) * 0.5f));

                    // Crisp 1px dark silhouette shadow for high contrast against bright Buff frame
                    batch.Draw(itemTex, pos + new Vector2(1f, 1f), null, Color.Black * (0.62f * alpha), 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
                    batch.Draw(itemTex, pos, null, Color.White * alpha, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
                    return;
                }
            }

            // Case C: Native Terraria 32x32 Buff texture (Ichor, Cursed Inferno, Venom, Hellfire, Frostbite, Shadowflame, etc.)
            if (buffId > 0 && TextureAssets.Buff != null && buffId < TextureAssets.Buff.Length)
            {
                Texture2D tex;
                if (!buffIconCache.TryGetValue(buffId, out tex) || tex == null || tex.IsDisposed)
                {
                    tex = TextureAssets.Buff[buffId]?.Value;
                    buffIconCache[buffId] = tex;
                }
                if (tex != null && !tex.IsDisposed && tex.Width > 0 && tex.Height > 0)
                {
                    batch.Draw(tex, new Rectangle((int)x, (int)y, (int)size, (int)size), Color.White * alpha);
                }
            }
        }

        private Texture2D ResolveItemTexture(int itemType)
        {
            if (itemType <= 0 || TextureAssets.Item == null || itemType >= TextureAssets.Item.Length) return null;
            Texture2D tex;
            if (!itemIconCache.TryGetValue(itemType, out tex) || tex == null || tex.IsDisposed)
            {
                try
                {
                    Main.instance.LoadItem(itemType);
                    tex = TextureAssets.Item[itemType]?.Value;
                }
                catch
                {
                    tex = null;
                }
                itemIconCache[itemType] = tex;
            }
            return tex;
        }

        private void EnsureProceduralFrames(GraphicsDevice device)
        {
            if (device == null) return;
            if (blueBuffFrameTex == null || blueBuffFrameTex.IsDisposed)
            {
                blueBuffFrameTex = CreateNativeBuffFrameTexture(
                    device,
                    new Color(14, 20, 34),      // outline
                    new Color(22, 132, 214),    // outer bevel
                    new Color(102, 198, 248),   // inner bevel
                    new Color(222, 246, 255),   // corner glint
                    new Color(196, 236, 255),   // center top
                    new Color(156, 218, 250));  // center bottom
            }
            if (redDebuffFrameTex == null || redDebuffFrameTex.IsDisposed)
            {
                redDebuffFrameTex = CreateNativeBuffFrameTexture(
                    device,
                    new Color(28, 10, 16),      // outline
                    new Color(188, 34, 52),     // outer bevel
                    new Color(238, 102, 116),   // inner bevel
                    new Color(255, 224, 228),   // corner glint
                    new Color(252, 194, 202),   // center top
                    new Color(232, 142, 156));  // center bottom
            }
            if (oiledIconTex == null || oiledIconTex.IsDisposed)
            {
                oiledIconTex = CreateOiledDebuffTexture(device);
            }
        }

        // Generates a 32x32 Texture2D (from a 16x16 logical pixel grid scaled 2x) matching
        // Terraria's iconic stepped-corner Buff icon frame geometry.
        private static Texture2D CreateNativeBuffFrameTexture(
            GraphicsDevice device,
            Color outline,
            Color outerBevel,
            Color innerBevel,
            Color cornerGlint,
            Color centerTop,
            Color centerBottom)
        {
            var data = new Color[32 * 32];
            for (int py = 0; py < 16; py++)
            {
                for (int px = 0; px < 16; px++)
                {
                    Color c = EvalBuffFramePixel(px, py, outline, outerBevel, innerBevel, cornerGlint, centerTop, centerBottom);
                    WritePixel2x(data, px, py, c);
                }
            }
            var tex = new Texture2D(device, 32, 32);
            tex.SetData(data);
            return tex;
        }

        private static Color EvalBuffFramePixel(
            int x,
            int y,
            Color outline,
            Color outerBevel,
            Color innerBevel,
            Color cornerGlint,
            Color centerTop,
            Color centerBottom)
        {
            bool corner0 = (x == 0 || x == 15) && (y == 0 || y == 15);
            if (corner0) return Color.Transparent;

            if (x == 0 || x == 15 || y == 0 || y == 15) return outline;

            bool corner1 = (x == 1 || x == 14) && (y == 1 || y == 14);
            if (corner1) return cornerGlint;

            if (x == 1 || x == 14 || y == 1 || y == 14)
            {
                int distEdge = Math.Min(Math.Min(x, 15 - x), Math.Min(y, 15 - y));
                bool nearMid = (x >= 5 && x <= 10) || (y >= 5 && y <= 10);
                return nearMid && distEdge == 1 ? innerBevel : outerBevel;
            }

            if ((x == 2 || x == 13) && (y == 2 || y == 13)) return outerBevel;
            if (x == 2 || x == 13 || y == 2 || y == 13) return innerBevel;

            float t = (y - 3) / 9f;
            return Color.Lerp(centerTop, centerBottom, Clamp(t, 0f, 1f));
        }

        // Procedural 16x16->32x32 pixel-art glossy dark oil droplet inside the crimson debuff frame for Oiled (204).
        private static Texture2D CreateOiledDebuffTexture(GraphicsDevice device)
        {
            var data = new Color[32 * 32];
            Color outline = new Color(28, 10, 16);
            Color outerBevel = new Color(188, 34, 52);
            Color innerBevel = new Color(238, 102, 116);
            Color cornerGlint = new Color(255, 224, 228);
            Color centerTop = new Color(252, 194, 202);
            Color centerBottom = new Color(232, 142, 156);

            // 16x16 oil droplet mask ('.' = frame bg, 'O' = dark outline, 'B' = oil body, 'P' = purple sheen, 'W' = highlight)
            string[] mask =
            {
                "................",
                "................",
                "................",
                ".......OO.......",
                "......OOBO......",
                "......OBBO......",
                ".....OBWBBO.....",
                ".....OBWBBPO....",
                "....OBWWBBBPO...",
                "....OBWBBBBPO...",
                "....OBBBBBPPO...",
                ".....OBBBPPO....",
                "......OOOOO.....",
                "................",
                "................",
                "................"
            };

            for (int py = 0; py < 16; py++)
            {
                string row = mask[py];
                for (int px = 0; px < 16; px++)
                {
                    Color c = EvalBuffFramePixel(px, py, outline, outerBevel, innerBevel, cornerGlint, centerTop, centerBottom);
                    char ch = row[px];
                    if (ch == 'O') c = new Color(16, 12, 26);
                    else if (ch == 'B') c = new Color(42, 30, 62);
                    else if (ch == 'P') c = new Color(76, 52, 114);
                    else if (ch == 'W') c = new Color(186, 174, 224);
                    WritePixel2x(data, px, py, c);
                }
            }

            var tex = new Texture2D(device, 32, 32);
            tex.SetData(data);
            return tex;
        }

        private static void WritePixel2x(Color[] data, int px, int py, Color c)
        {
            int x0 = px * 2;
            int y0 = py * 2;
            data[y0 * 32 + x0] = c;
            data[y0 * 32 + x0 + 1] = c;
            data[(y0 + 1) * 32 + x0] = c;
            data[(y0 + 1) * 32 + x0 + 1] = c;
        }

        private static void DrawHoverTooltip(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            BossDebuffViewModel vm,
            BossDebuffEntry entry,
            float anchorCenterX,
            float anchorBottomY,
            float uiW,
            bool hasLiveTarget)
        {
            string name = string.IsNullOrEmpty(entry.EffectTag)
                ? entry.ShortName
                : (entry.ShortName + " (" + entry.EffectTag + ")");
            string status = entry.IsImmune
                ? "免疫"
                : (entry.IsMissingWarning
                    ? "缺失 · 需补挂!"
                    : ((entry.IsEstimated ? "~" : string.Empty) + entry.RemainingSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "s"));
            string line1 = name + " · " + status;

            string slotText = vm.OffhandSlot >= 0
                ? "副手[" + (vm.OffhandSlot == 9 ? "0" : (vm.OffhandSlot + 1).ToString(CultureInfo.InvariantCulture)) + "]: " + TrimName(vm.OffhandWeaponName, 9)
                : "副手: 未检测到武器";
            string modeText = vm.AutoRefreshEnabled
                ? ("自动:" + vm.ThresholdSeconds.ToString(CultureInfo.InvariantCulture) + "s")
                : "手动快捷键";
            string line2 = slotText + " · " + modeText + (vm.IsMultiplayerEstimated && hasLiveTarget ? " · 多人估算" : string.Empty);

            const float s1Scale = 0.64f;
            const float s2Scale = 0.56f;
            Vector2 sz1 = font.MeasureString(line1) * s1Scale;
            Vector2 sz2 = font.MeasureString(line2) * s2Scale;
            int boxW = (int)Math.Ceiling(Math.Max(sz1.X, sz2.X)) + 16;
            int boxH = 38;
            float bx = Clamp(anchorCenterX - boxW * 0.5f, ScreenMargin, Math.Max(ScreenMargin, uiW - boxW - ScreenMargin));
            float by = Math.Max(ScreenMargin, anchorBottomY - boxH);

            Color accent = entry.IsMissingWarning ? MissingColor : (entry.IsLowWarning ? LowColor : PanelBorder);
            DrawTranslucentFrame(batch, pixel, (int)bx, (int)by, boxW, boxH, TooltipBg, accent);
            DrawText(batch, font, line1, bx + 8f, by + 4f, entry.IsMissingWarning ? MissingColor : Color.White, s1Scale);
            DrawText(batch, font, line2, bx + 8f, by + 20f, MutedColor, s2Scale);
        }

        private static void DrawSteppedPixelBorder(SpriteBatch batch, Texture2D pixel, int x, int y, int size, Color color)
        {
            // Matches Terraria's 2px transparent-corner Buff icon outline cleanly
            batch.Draw(pixel, new Rectangle(x + 2, y, size - 4, 2), new Rectangle(0, 0, 1, 1), color);
            batch.Draw(pixel, new Rectangle(x + 2, y + size - 2, size - 4, 2), new Rectangle(0, 0, 1, 1), color);
            batch.Draw(pixel, new Rectangle(x, y + 2, 2, size - 4), new Rectangle(0, 0, 1, 1), color);
            batch.Draw(pixel, new Rectangle(x + size - 2, y + 2, 2, size - 4), new Rectangle(0, 0, 1, 1), color);
        }

        private static void DrawTranslucentFrame(SpriteBatch batch, Texture2D pixel, int x, int y, int w, int h, Color bg, Color border)
        {
            batch.Draw(pixel, new Rectangle(x, y, w, h), new Rectangle(0, 0, 1, 1), bg);
            batch.Draw(pixel, new Rectangle(x, y, w, 1), new Rectangle(0, 0, 1, 1), border);
            batch.Draw(pixel, new Rectangle(x, y + h - 1, w, 1), new Rectangle(0, 0, 1, 1), border);
            batch.Draw(pixel, new Rectangle(x, y, 1, h), new Rectangle(0, 0, 1, 1), border);
            batch.Draw(pixel, new Rectangle(x + w - 1, y, 1, h), new Rectangle(0, 0, 1, 1), border);
        }

        private static Color ResolveDurationBarColor(BossDebuffEntry entry)
        {
            if (entry.IsLowWarning) return LowColor;
            if (entry.Category == BossDebuffCategory.DefenseShred) return DefenseBarColor;
            if (entry.Category == BossDebuffCategory.WhipTag) return WhipTagBarColor;
            return DotBarColor;
        }

        private static BossDebuffViewModel BuildPreviewModel(WeaponStatsPreferences prefs, BossDebuffViewModel live)
        {
            var preview = new BossDebuffViewModel
            {
                HasTarget = true,
                TargetName = "Boss 减益监控",
                IsBoss = true,
                OffhandSlot = live != null ? live.OffhandSlot : -1,
                OffhandWeaponName = live != null ? live.OffhandWeaponName : string.Empty,
                AutoRefreshEnabled = prefs != null && prefs.OffhandAutoRefresh,
                ThresholdSeconds = prefs != null ? prefs.OffhandThresholdSeconds : 2
            };
            preview.Entries.Add(new BossDebuffEntry
            {
                BuffId = BossDebuffCatalog.BuffIchor,
                ShortName = "灵液",
                EffectTag = "-15防",
                Category = BossDebuffCategory.DefenseShred,
                RemainingTicks = 450,
                MaxObservedTicks = 600,
                IsPrimaryTarget = true
            });
            preview.Entries.Add(new BossDebuffEntry
            {
                BuffId = BossDebuffCatalog.BuffBetsysCurse,
                ShortName = "贝特西",
                EffectTag = "-40防",
                Category = BossDebuffCategory.DefenseShred,
                RemainingTicks = 0,
                MaxObservedTicks = 600,
                IsMissingWarning = true,
                IsLowWarning = true
            });
            preview.Entries.Add(new BossDebuffEntry
            {
                BuffId = BossDebuffCatalog.BuffScytheWhipTag,
                ShortName = "暗黑收割标记",
                EffectTag = "鞭标",
                Category = BossDebuffCategory.WhipTag,
                RemainingTicks = 210,
                MaxObservedTicks = 240
            });
            return preview;
        }

        private static string TrimName(string text, int maxLen)
        {
            if (string.IsNullOrEmpty(text)) return "未配置";
            return text.Length > maxLen ? text.Substring(0, maxLen) + ".." : text;
        }

        private static void DrawText(SpriteBatch batch, DynamicSpriteFont font, string text, float x, float y, Color color, float scale)
        {
            if (string.IsNullOrEmpty(text)) return;
            Utils.DrawBorderStringFourWay(batch, font, text, x, y, color, Color.Black, Vector2.Zero, scale);
        }

        private static float Clamp(float value, float min, float max)
        {
            return value < min ? min : (value > max ? max : value);
        }

        private static Vector2 ScreenSize()
        {
            Vector2 screen = PlayerInput.OriginalScreenSize;
            return screen.X <= 0f || screen.Y <= 0f ? new Vector2(Main.screenWidth, Main.screenHeight) : screen;
        }
    }
}
