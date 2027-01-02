using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;

namespace JueMingR.TerrariaHost.F5
{
    internal sealed class F5Renderer : IDisposable
    {
        internal Action<string,Exception> AboutFailure
        {
            set { aboutPainter.ReportFailure = value; sponsorImages.ReportFailure = value; }
        }
        private DynamicSpriteFont font;
        private Texture2D background, row, button, pixel;
        private readonly Func<string, F5Size> measure;
        private readonly UiTextMetrics textMetrics = new UiTextMetrics();
        private RasterizerState clipped;
        private Texture2D roundCap;
        private readonly About.SponsorImages sponsorImages = new About.SponsorImages();
        private readonly About.AboutPainter aboutPainter = new About.AboutPainter();
        private readonly F5IconAtlas icons = new F5IconAtlas();
        private readonly EntityLabels.StylePopupRenderer styleRenderer = new EntityLabels.StylePopupRenderer();
        internal readonly F5HintLayout HintLayout = new F5HintLayout();
        private readonly Func<string, float, F5Size> hintMeasure;
        internal void DrawStylePopup(EntityLabels.StylePopup popup)
        { styleRenderer.Draw(popup, Main.spriteBatch, font, background, pixel); }
        internal GrappleRangePopup GrappleRangePopup { get; set; }
        internal ExplosionRangePopup ExplosionRangePopup { get; set; }
        internal void DrawGrappleRangePopup()
        {
            if (GrappleRangePopup?.Visible == true)
                GrappleRangePopup.Draw(Main.spriteBatch, pixel, background, button, font, this);
        }
        internal int SkinGeneration { get; private set; }
        internal object FontIdentity { get { return font; } }
        internal EntityLabelControls EntityControls { get; set; }
        internal WorldTargetControls WorldControls { get; set; }
        internal WorldObjectControls ObjectControls { get; set; }
        internal Information.InformationControls InformationControls { get; set; }
        internal GuidanceControls GuidanceControls { get; set; }
        internal JourneyControls JourneyControls { get; set; }
        internal ViewControls ViewControls { get; set; }
        internal ViewZoomControl ViewZoom { get; set; }
        private string zoomText;
        private float zoomDisplay = float.NaN;
        private object zoomFont;
        private F5Size zoomSize;
#if DEBUG
        internal int ZoomMeasurements { get; private set; }
#endif
        internal MovementControls MovementControls { get; set; }
        internal SmartFallConfigurationPopup SmartFallPopup { get; set; }
        private readonly Items.ItemsRenderer smartFallSurface = new Items.ItemsRenderer();
        private readonly Action paintSmartFall;
        internal Func<string, float, F5Size> SmartFallMeasure => hintMeasure;
        internal BlueprintControls BlueprintControls { get; set; }
        internal BlueprintReplacementPopup BlueprintReplacementPopup { get; set; }
        internal CombatControls CombatControls {get;set;}
        internal WeaponStats.WeaponStatsControls WeaponStatsControls { get; set; }
        internal ThemePickerPopup ThemePicker { get; set; }
        internal CombatExperimentControls CombatExperimentControls {get;set;}
        internal CombatObservationControls CombatObservationControls {get;set;}
        internal CombatRadiusDrag CombatRadius {get;set;}
        private readonly string[] radiusLabels=new string[51];
        private readonly F5Size[] radiusSizes=new F5Size[51];
        internal CombatIntervalDrag CombatInterval {get;set;}
        private readonly string[] intervalLabels=new string[31];
        private readonly F5Size[] intervalSizes=new F5Size[31];
        internal HoikOpacityDrag HoikOpacity { get; set; }
        private readonly string[] hoikOpacityLabels = new string[101];
        private readonly F5Size[] hoikOpacitySizes = new F5Size[101];
        private object intervalFont;
        private object hoikOpacityFont;
        private readonly F5Size[] whipSlotsSizes=new F5Size[F5.CombatControls.WhipSlotsLabels.Length];
        internal DeathControls DeathControls { get; set; }
        internal MapControls MapControls { get; set; }
        internal AnnouncementControls AnnouncementControls { get; set; }
        internal FootprintControls FootprintControls { get; set; }
        internal Recovery.RecoveryPresentation RecoveryUi {get;set;}
        internal Processing.ReforgePanel ReforgeUi {get;set;}
        internal Tools.MiningPanel MiningUi {get;set;}
        internal MiscAutomationPanel MiscUi {get;set;}
        internal Tools.CaptureWindow CaptureUi {get;set;}
        internal Fishing.FishingPresentation FishingUi {get;set;}
        internal void DrawFootprintPopup(FootprintPopup popup)
        {
            if (!popup.Visible) return; var batch = Main.spriteBatch;
            Panel(batch, popup.Panel, background, Color.White, true);
            Panel(batch, popup.RecordingPanel.Offset(popup.Panel.X, popup.Panel.Y), row, new Color(175, 185, 215), true);
            Panel(batch, popup.ClearPanel.Offset(popup.Panel.X, popup.Panel.Y), row, new Color(190, 145, 150), true);
            for (int i = 0; i < popup.Text.Count; i++) { var line = popup.Text[i]; Text(batch, line.Text, new Vector2(popup.Panel.X + line.Rect.X, popup.Panel.Y + line.Rect.Y), line.TextScale, popup.TextColors[i], line.TextSize); }
            for (int i = 0; i < popup.Buttons.Count; i++)
            {
                int command = popup.Commands[i];
                // Only recording projects a selected state. Clear/retry are
                // actions; their danger section keeps its color, not a toggle underline.
                Color? selected = command == 1 ? (Color?)(popup.RecordingSelected ? Color.LightGreen : Color.IndianRed) : null;
                F5ControlRenderer.Button(batch, pixel, button, font, popup.Buttons[i], popup.Hovered == command, popup.Enabled[i], selected, popup.Panel.X, popup.Panel.Y, true, popup.Pressed == command);
            }
            popup.Presented();
        }
        private readonly Map.MarkerIcons markerIcons = new Map.MarkerIcons();
        private string mapValue;
        private object mapValueFont;
        private F5Size mapValueSize;
        private string sendValue, fittedSendValue;
        private object sendValueFont;
        private F5Size sendValueSize;
        private float sendFieldWidth=120;
        internal void PrepareMapValue()
        {
            string binding = AnnouncementControls?.SendBindingText ?? "暂不可用";
            if (binding != sendValue || !ReferenceEquals(sendValueFont, font))
            {
                sendValue = binding; sendValueFont = font; fittedSendValue = binding;
                sendValueSize = PopupMeasure(binding, .70f);
                // The required default gets the available full row when a font is
                // unusually wide; ordinary custom chords retain a bounded column.
                float maximum=binding=="LShift+LAlt+鼠标左键"?506:254;
                sendFieldWidth = Math.Max(120, Math.Min(maximum, sendValueSize.Width + 16));
                if (sendValueSize.Width > sendFieldWidth - 12)
                {
                    var boundaries = Features.Text.TextElements.Boundaries(binding);
                    int end = boundaries.Length - 1;
                    do { fittedSendValue = binding.Substring(0, boundaries[--end]) + "…"; sendValueSize = PopupMeasure(fittedSendValue, .70f); } while (end > 0 && sendValueSize.Width > sendFieldWidth - 12);
                }
            }
            string value = MapControls?.Value ?? "暂不可用";
            if (value == mapValue && ReferenceEquals(mapValueFont, font)) return;
            mapValue = value; mapValueFont = font; mapValueSize = PopupMeasure(value, .70f);
        }
        internal void DrawMapPopup(MapManagementPopup popup)
        {
            if (!popup.Visible) return; var batch = Main.spriteBatch;
            Panel(batch, popup.Panel, background, Color.White, true);
            foreach (var section in popup.Sections) F5ControlRenderer.Panel(batch, pixel, row, section.Offset(popup.Panel.X, popup.Panel.Y));
            for (int i = 0; i < popup.Text.Count; i++)
            { var line = popup.Text[i]; Text(batch, line.Text, new Vector2(popup.Panel.X + popup.TextX(i), popup.Panel.Y + line.Rect.Y), line.TextScale, Color.White, line.TextSize); }
            foreach (var icon in popup.Icons) { F5Rect bounds; var rect = icon.Item2.Offset(popup.Panel.X, popup.Panel.Y); markerIcons.Draw(batch, icon.Item1, new Vector2(rect.X + rect.Width / 2, rect.Y + rect.Height / 2), 24, 1, out bounds); }
            for (int i = 0; i < popup.Buttons.Count; i++) F5ControlRenderer.Button(batch, pixel, button, font, popup.Buttons[i], popup.Hovered == i, popup.Enabled[i], popup.StateColor(popup.Commands[i]), popup.Panel.X, popup.Panel.Y, true, popup.Pressed == i && popup.Hovered == i);
            if (popup.Hint.Visible)
            {
                var hint = popup.Hint.Panel; Panel(batch, hint, background, Color.White, true);
                foreach (var line in popup.Hint.Lines) Text(batch, line.Text, new Vector2(hint.X + 8 + line.Rect.X, hint.Y + 8 + line.Rect.Y), line.TextScale, Color.White, line.TextSize);
            }
            if (popup.Editor != null && popup.EditRect.Width > 0)
            {
                var r = popup.EditRect; var editor = popup.Editor; var view = popup.EditView;
                float caret = view.Caret;
                if (editor.HasSelection)
                {
                    float left = view.SelectionLeft, right = view.SelectionRight;
                    batch.Draw(pixel, new Vector2(r.X + 4 + left, r.Y + 3), new Rectangle(0, 0, 1, 1), Color.CornflowerBlue * .45f, 0, Vector2.Zero, new Vector2(Math.Max(1, right - left), r.Height - 6), SpriteEffects.None, 0);
                }
                Text(batch, view.Text, new Vector2(r.X + 4, r.Y + 3), .70f, Color.White, view.Size);
                if ((Environment.TickCount & 1023) < 512) batch.Draw(pixel, new Vector2(r.X + 4 + caret, r.Y + 3), new Rectangle(0, 0, 1, 1), Color.White, 0, Vector2.Zero, new Vector2(1, r.Height - 6), SpriteEffects.None, 0);
                Main.instance.SetIMEPanelAnchor(new Vector2(r.X + 4 + caret, r.Bottom + 32), 0);
            }
        }
        internal void DrawDeathPopup(DeathHistoryPopup popup)
        {
            if (!popup.Visible) return;
            var batch = Main.spriteBatch;
            Panel(batch, popup.Panel, background, Color.White, true);
            foreach (var line in popup.Text) Text(batch, line.Text, new Vector2(popup.Panel.X + line.Rect.X, popup.Panel.Y + line.Rect.Y), line.TextScale, Color.White, line.TextSize);
            for (int i = 0; i < popup.Buttons.Count; i++)
            {
                int command = popup.Commands[i];
                if (command >= 10 && command < 16)
                {
                    // The reason cell itself is the read-only entry, without
                    // another large per-row button or a repeated action label.
                    var cell = popup.Buttons[i]; Text(batch, cell.Text, new Vector2(popup.Panel.X + cell.Rect.X + 4, popup.Panel.Y + cell.Rect.Y), cell.TextScale, popup.Hovered == command ? Color.LightGoldenrodYellow : Color.White, cell.TextSize);
                    continue;
                }
                F5ControlRenderer.Button(batch, pixel, button, font, popup.Buttons[i], popup.Hovered == command, popup.Enabled[i], popup.IsSelected(command) ? (Color?)Color.LightGreen : null,
                    popup.Panel.X, popup.Panel.Y, true, popup.Pressed == command && popup.Hovered == command);
            }
        }
        internal F5Size PopupMeasure(string text, float scale)
        { F5Size size = textMetrics.Measure(font, text); return new F5Size(size.Width * scale, size.Height * scale, size.OffsetX * scale, size.OffsetY * scale); }
        internal void DrawPopup(Hotkeys.HotkeyPopup popup)
        {
            if (!popup.Visible) return;
            var layout = popup.Layout; SpriteBatch batch = Main.spriteBatch;
            Panel(batch, layout.Panel, background, Color.White, true);
            for (int i = 0; i < layout.Text.Count; i++)
            {
                var line = layout.Text[i]; var role = layout.Roles[i];
                Color color = role == Hotkeys.HotkeyTextRole.Success ? Color.LightGreen : role == Hotkeys.HotkeyTextRole.Warning ? Color.LightGoldenrodYellow :
                    role == Hotkeys.HotkeyTextRole.Error ? Color.LightCoral : role == Hotkeys.HotkeyTextRole.Muted ? Color.LightGray : Color.White;
                Text(batch, line.Text, new Vector2(layout.Panel.X + line.Rect.X, layout.Panel.Y + line.Rect.Y), line.TextScale, color, line.TextSize);
            }
            foreach (var cap in layout.Keycaps)
            {
                var rect = cap.Rect.Offset(layout.Panel.X, layout.Panel.Y);
                // Flat labels reuse R's surface; no button bevel, hover or action.
                Panel(batch, rect, row, new Color(210, 210, 210), true);
                var label = F5Layout.ButtonLabel(cap).Offset(layout.Panel.X, layout.Panel.Y);
                Text(batch, cap.Text, new Vector2(label.X, label.Y), cap.TextScale, Color.White, cap.TextSize);
            }
            // Only complete measured lines enter this bounded viewport. Scrolling
            // selects cached lines without touching the caller's SpriteBatch or scissor.
            for (int rowIndex = 0; rowIndex < layout.DetailVisibleLines; rowIndex++)
            {
                var line = layout.DetailText[popup.DetailOffset + rowIndex];
                Text(batch, line.Text, new Vector2(layout.Panel.X + layout.DetailViewport.X,
                    layout.Panel.Y + layout.DetailViewport.Y + rowIndex * layout.DetailLineHeight), line.TextScale, Color.LightGoldenrodYellow, line.TextSize);
            }
            PopupRule(batch, layout.Panel.X + 12, layout.Panel.Y + layout.HeaderBottom, layout.Panel.Width - 24);
            PopupRule(batch, layout.Panel.X + 12, layout.Panel.Y + layout.FooterTop, layout.Panel.Width - 24);
            for (int i = 0; i < layout.Buttons.Count; i++)
            {
                var command = layout.Commands[i];
                bool enabled = layout.IsEnabled(i, popup.DetailOffset);
                F5ControlRenderer.Button(batch, pixel, button, font, layout.Buttons[i], popup.Hovered == command, enabled,
                    command == Hotkeys.HotkeyPopupCommand.Record && enabled ? (Color?)Color.LightGray : null,
                    layout.Panel.X, layout.Panel.Y, true, popup.Pressed == command && popup.Hovered == command);
            }
            if (popup.HelpVisible)
            {
                Panel(batch, layout.HelpPanel, background, Color.White, true);
                foreach (var line in layout.HelpText)
                    Text(batch, line.Text, new Vector2(layout.HelpPanel.X + line.Rect.X, layout.HelpPanel.Y + line.Rect.Y), line.TextScale, Color.White, line.TextSize);
            }
        }
        internal void DrawSmartFallPopup()
        {
            var popup = SmartFallPopup;
            if (popup?.Visible != true || popup.Title == null || !smartFallSurface.Refresh() ||
                !ReferenceEquals(font, FontAssets.MouseText?.Value)) return;
            smartFallSurface.Pass(popup.Transform, popup.Panel, paintSmartFall);
        }

        private void PaintSmartFallPopup()
        {
            var popup = SmartFallPopup;
            var batch = Main.spriteBatch;
            var view = popup.View;
            smartFallSurface.Panel(popup.Panel);
            smartFallSurface.Label(popup.Title);
            int hover = popup.Hovered;
            bool closeHovered = hover == SmartFallConfigurationPopup.CloseTarget;
            smartFallSurface.CloseButton(popup.CloseRect, closeHovered, closeHovered && popup.Pressed == hover);
            if (popup.Maximum > 0)
            {
                int rows = (popup.EndCell - popup.FirstCell + popup.Columns - 1) / popup.Columns;
                float thumb = Math.Max(12, view.Height * rows / (rows + popup.Maximum));
                Decoration(batch, new F5Rect(view.Right + 3, view.Y, 2, view.Height), Color.Black * .35f);
                Decoration(batch, new F5Rect(view.Right + 2, view.Y + (view.Height - thumb) * popup.Scroll / popup.Maximum,
                    4, thumb), Color.White * .75f);
            }
            bool enabled = popup.Enabled;
            for (int index = popup.FirstCell; index < popup.EndCell; index++)
            {
                // Keep permission separate from editability. The cell and its
                // underline use the same scrolled origin as the hit target.
                F5ControlRenderer.Button(batch, pixel, button, font, popup.Cell(index), hover == index, enabled,
                    popup.IsAllowed(index) ? Color.LightGreen : Color.IndianRed,
                    view.X, popup.CellOffsetY, subduedWhenDisabled: true, pressed: popup.Pressed == index && hover == index,
                    transform: popup.Transform);
            }
        }
        private void PopupRule(SpriteBatch batch, float x, float y, float width)
        { batch.Draw(pixel, new Vector2(x, y), new Rectangle(0, 0, 1, 1), Color.White * .25f, 0, Vector2.Zero, new Vector2(width, 1), SpriteEffects.None, 0); }

        internal F5Renderer() { measure = Measure; hintMeasure = MeasureHint; paintSmartFall = PaintSmartFallPopup; }
        private F5Size MeasureHint(string text, float scale)
        { var size = PopupMeasure(text, scale); return new F5Size(size.Width + 4, size.Height + 4, size.OffsetX - 2, size.OffsetY - 2); }

        internal bool RefreshResources()
        {
            font = FontAssets.MouseText == null ? null : FontAssets.MouseText.Value;
            Texture2D nextButton = TextureAssets.InventoryBack == null ? null : TextureAssets.InventoryBack.Value;
            // InventoryBack already carries the current skin's color. SettingsPanel
            // is a horizontal strip; InventoryBack13 requires a vanilla blue tint.
            Texture2D nextBackground = nextButton, nextRow = nextButton;
            Texture2D nextPixel = TextureAssets.MagicPixel == null ? null : TextureAssets.MagicPixel.Value;
            if (!ReferenceEquals(background, nextBackground) || !ReferenceEquals(row, nextRow) ||
                !ReferenceEquals(button, nextButton) || !ReferenceEquals(pixel, nextPixel)) SkinGeneration++;
            background = nextBackground; row = nextRow; button = nextButton; pixel = nextPixel;
            return font != null && pixel != null && !pixel.IsDisposed;
        }

        internal void Prepare(F5Interaction state, float width, float height, float scale)
        {
            if (BlueprintControls != null) { state.Layout.SetBlueprintMode(BlueprintControls.Active); state.Layout.SetBlueprintOperation(BlueprintControls.OperationMode); state.Layout.SetBlueprintPreviewRevision(BlueprintControls.PreviewRevision); }
            if(CombatObservationControls!=null && state.Layout.SetObservationOptions(CombatObservationControls.Options))
                state.CancelObservationTogglePress();
            if (state.Page == 2)
            {
                PrepareMapValue();
                state.Layout.SetAnnouncementWidth(sendFieldWidth);
                state.Layout.LandmarkReading = MapControls?.Reading == true;
            }
            state.Layout.Ensure(width, height, scale, state.Page, font, measure);
            if (state.Page == 2 && ViewZoom != null) PrepareZoomValue(state.Layout);
            if(state.Page==8 && !ReferenceEquals(intervalFont,font))
            {
                for(int i=0;i<=30;i++){intervalLabels[i]="间隔 "+i;intervalSizes[i]=state.Layout.TextSize(intervalLabels[i],.65f);}
                for(int i=0;i<=50;i++){radiusLabels[i]="鼠标半径："+i+"格";radiusSizes[i]=state.Layout.TextSize(radiusLabels[i],.70f);}
                for(int i=0;i<whipSlotsSizes.Length;i++)
                    whipSlotsSizes[i]=state.Layout.TextSize(F5.CombatControls.WhipSlotsLabels[i],F5.CombatControls.WhipSlotsTextScale);
                intervalFont=font;
            }
            if (state.Page == 6 && !ReferenceEquals(hoikOpacityFont, font))
            {
                for (int i = 0; i <= 100; i++)
                {
                    hoikOpacityLabels[i] = "透明 " + i + "%";
                    hoikOpacitySizes[i] = state.Layout.TextSize(hoikOpacityLabels[i], .65f);
                }
                hoikOpacityFont = font;
            }
            // Dynamic pages clamp after committing their real content height.
            // Ensure's temporary empty height must not reset their offset.
            if (state.Page != 0 && state.Page != 1 && state.Page != 4 && (state.Page != 6 || !(BlueprintControls?.LibraryVisible ?? false)) && !(FishingUi!=null && state.Page==7) && !(RecoveryUi!=null && state.Page==10)) state.ClampScroll();
        }

        private F5Size Measure(string text)
        { return textMetrics.Measure(font, text); }

        private void PrepareZoomValue(F5Layout layout)
        {
            float display = (float)Math.Round(ViewZoom.Value * 1000f) / 10f;
            if (display == zoomDisplay && ReferenceEquals(zoomFont, font)) return;
            // A single replaceable dynamic label; continuously dragged numbers
            // must not enter Layout's lifetime fixed-string dictionary.
            zoomText = display.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "%";
            zoomSize = layout.DynamicTextSize(zoomText, .70f);
            zoomDisplay = display; zoomFont = font;
#if DEBUG
            ZoomMeasurements++;
#endif
        }

        private void DrawZoomControl(SpriteBatch batch, F5Element element, F5Rect rect, F5Interaction state, Matrix matrix)
        {
            if (ViewZoom == null) return;
            if (element.Command == F5Command.ViewZoomValue)
            { Text(batch, zoomText, new Vector2(rect.Right - zoomSize.Width, rect.Y + (rect.Height - zoomSize.Height) / 2), .70f, Color.White, zoomSize); return; }
            if (element.Command != F5Command.ViewZoomTrack)
            {
                bool hover = !state.PointerBlocked && rect.Contains(state.PointerX, state.PointerY);
                var label = F5Layout.ButtonLabel(element, matrix.M22).Offset(rect.X - element.Rect.X, rect.Y - element.Rect.Y);
                Text(batch, element.Text, new Vector2(label.X, label.Y), element.TextScale,
                    !ViewZoom.Available ? Color.Gray : hover ? Color.LightGoldenrodYellow : Color.White, element.TextSize);
                return;
            }
            float low = ViewZoomControl.BlueStart(ViewZoom.Minimum), high = ViewZoomControl.BlueEnd(ViewZoom.Minimum);
            float center = rect.Y + rect.Height / 2;
            DrawZoomSegment(batch, rect.X, rect.X + rect.Width * low, center, matrix, Color.IndianRed);
            DrawZoomSegment(batch, rect.X + rect.Width * low, rect.X + rect.Width * high, center, matrix, Color.LightSkyBlue);
            DrawZoomSegment(batch, rect.X + rect.Width * high, rect.Right, center, matrix, Color.IndianRed);
            float tickWidth = 1 / matrix.M11;
            if (low > 0) Decoration(batch, new F5Rect(rect.X + rect.Width * low - tickWidth / 2, center - 4, tickWidth, 8), Color.White);
            Decoration(batch, new F5Rect(rect.X + rect.Width * high - tickWidth / 2, center - 4, tickWidth, 8), Color.White);
            float thumb = rect.X + rect.Width * ViewZoomControl.ToPosition(ViewZoom.Value, ViewZoom.Minimum, ViewZoom.Maximum);
            Color frame = new Color(20, 20, 52), face = ViewZoom.Available ? new Color(130, 151, 218) : Color.Gray;
            // A stepped pixel frame and blue inset share the shell's palette;
            // this small handle is not another flat white progress indicator.
            Decoration(batch, new F5Rect(thumb - 3, center - 8, 6, 16), frame);
            Decoration(batch, new F5Rect(thumb - 4, center - 7, 8, 14), frame);
            Decoration(batch, new F5Rect(thumb - 3, center - 6, 6, 12), face);
            Decoration(batch, new F5Rect(thumb - 2, center - 7, 4, 1), new Color(191, 211, 247));
        }
        private void DrawZoomSegment(SpriteBatch batch, float left, float right, float center, Matrix matrix, Color color)
        {
            if (right <= left) return;
            float x = (float)Math.Round(left * matrix.M11 + matrix.M41), end = (float)Math.Round(right * matrix.M11 + matrix.M41);
            float y = (float)Math.Round(center * matrix.M22 + matrix.M42 - 1);
            Decoration(batch, new F5Rect((x - matrix.M41) / matrix.M11, (y - matrix.M42) / matrix.M22,
                (end - x) / matrix.M11, 2 / matrix.M22), color);
        }

        internal void Draw(F5Interaction state, Matrix matrix, bool biomeEnabled, bool biomeFailed)
        {
            SpriteBatch batch = Main.spriteBatch;
            if (batch == null) throw new InvalidOperationException("F5 SpriteBatch is unavailable.");
            GraphicsDevice device = batch.GraphicsDevice;
            icons.Ensure(device);
            EnsureRoundCap(device);
            F5Layout layout = state.Layout;
            Matrix layerMatrix = Main.UIScaleMatrix;
            // GameInterfaceLayer has begun this batch. Restore both its batch
            // contract and the actual graphics state even if a content draw fails.
            Rectangle oldScissor = device.ScissorRectangle;
            RasterizerState oldRasterizer = device.RasterizerState;
            BlendState oldBlend = device.BlendState;
            DepthStencilState oldDepth = device.DepthStencilState;
            SamplerState oldSampler = device.SamplerStates[0];
            if (clipped == null) clipped = new RasterizerState { CullMode = CullMode.None, ScissorTestEnable = true };
            bool contentBatch = false;
            batch.End();
            try
            {
                batch.Begin(SpriteSortMode.Deferred, null, null, null, null, null, matrix);
                contentBatch = true;
                DrawChrome(batch, state, matrix);
                batch.End();
                contentBatch = false;
                F5Rect view = layout.Viewport.Offset(state.X, state.Y);
                device.ScissorRectangle = F5ControlRenderer.ContentClip(view, matrix, oldScissor);
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                    DepthStencilState.None, clipped, null, matrix);
                contentBatch = true;
                if (state.Page == 5) aboutPainter.Prepare(row);
                for (int i = 0; i < layout.Elements.Count; i++)
                {
                    F5Element element = layout.Elements[i];
                    F5Rect rect = element.Rect.Offset(view.X, view.Y - state.Scroll);
                    if (rect.Bottom <= view.Y || rect.Y >= view.Bottom) continue;
                    if (element.Kind == F5ElementKind.Panel)
                    {
                        bool rowHovered = !state.PointerBlocked && rect.Contains(state.PointerX, state.PointerY) && view.Contains(state.PointerX, state.PointerY);
                        UiTheme.DrawGlassPanel(batch, pixel, rect, rowHovered ? UiTheme.RowHoverBg : UiTheme.RowBg, rowHovered ? UiTheme.BtnHoverBorder * 0.72f : UiTheme.RowBorder, topAccent: false, chamfered: true);
                        F5ControlRenderer.TrackRowPanel(batch, rect);
                    }
                    else if (ViewZoomControl.Owns(element.Command)) DrawZoomControl(batch, element, rect, state, matrix);
                    else if (element.Kind == F5ElementKind.Field)
                    {
                        Panel(batch, rect, row, new Color(180, 180, 180));
                        if (element.Command == F5Command.CombatInterval && CombatInterval != null)
                        {
                            int value = CombatInterval.Value;
                            var track = CombatIntervalDrag.TrackIn(rect);
                            var size = intervalSizes[value];
                            Text(batch, intervalLabels[value], new Vector2(rect.X + 4, rect.Y + (rect.Height - size.Height) / 2), .65f, CombatInterval.Available ? UiTheme.TopAccent : UiTheme.TextMuted, size);
                            UiTheme.DrawSlider(batch, pixel, track, value / 30f, CombatInterval.Available);
                        }
                        if (element.Command == F5Command.ObservationRadius && CombatRadius != null)
                        {
                            int value = CombatRadius.Value;
                            var track = CombatRadiusDrag.TrackIn(rect, element.TextSize.Width);
                            var size = radiusSizes[value];
                            Text(batch, radiusLabels[value], new Vector2(rect.X + 4, rect.Y + (rect.Height - size.Height) / 2), .70f, CombatRadius.Available ? UiTheme.TopAccent : UiTheme.TextMuted, size);
                            UiTheme.DrawSlider(batch, pixel, track, value / 50f, CombatRadius.Available);
                        }
                        if(element.Command==F5Command.CombatWhipTagSlots)
                        {
                            int index=CombatControls?.WhipSlotsTextIndex??0;
                            var size=whipSlotsSizes[index];
                            Text(batch,F5.CombatControls.WhipSlotsLabels[index],new Vector2(rect.X+4,rect.Y+(rect.Height-size.Height)/2),
                                F5.CombatControls.WhipSlotsTextScale,index==0?Color.Gray:Color.White,size);
                        }
                        if (element.Command == F5Command.HoikOverlayOpacity && HoikOpacity != null)
                        {
                            int value = Math.Max(10, Math.Min(100, HoikOpacity.Value));
                            var track = HoikOpacityDrag.TrackIn(rect);
                            var size = hoikOpacitySizes[value];
                            float frac = (value - 10f) / 90f;
                            Text(batch, hoikOpacityLabels[value], new Vector2(rect.X + 4, rect.Y + (rect.Height - size.Height) / 2), .65f, HoikOpacity.Available ? UiTheme.TopAccent : UiTheme.TextMuted, size);
                            UiTheme.DrawSlider(batch, pixel, track, frac, HoikOpacity.Available);
                        }
                        if (element.HotkeyTarget == F5.AnnouncementControls.SendActionId)
                            Text(batch, fittedSendValue ?? "", new Vector2(rect.X + (rect.Width - sendValueSize.Width) / 2, rect.Y + (rect.Height - sendValueSize.Height) / 2), element.TextScale, Color.White, sendValueSize);
                    }
                    else if (element.Command == F5Command.ExplorationValue)
                    { Text(batch, mapValue ?? "", new Vector2(rect.Right - mapValueSize.Width, rect.Y + (rect.Height - mapValueSize.Height) / 2), element.TextScale, Color.White, mapValueSize); }
                    else if (element.Command == F5Command.AboutRevealHidden && element.Kind == F5ElementKind.AboutHeading)
                        DrawAboutTitle(batch, element, rect, state.Layout.About.TitleLift(!state.PointerBlocked && rect.Contains(state.PointerX,state.PointerY) && view.Contains(state.PointerX,state.PointerY)));
                    else if (element.Kind == F5ElementKind.Text || element.Kind == F5ElementKind.AboutHeading || element.Kind == F5ElementKind.AboutMuted)
                        Text(batch, element.Text, new Vector2(rect.X, rect.Y), element.TextScale, TextColor(element), element.TextSize);
                    else if (element.Kind == F5ElementKind.AboutCard) aboutPainter.Card(batch, pixel, rect, element.Text, element.TextScale > 0 ? element.TextScale : 1);
                    else if (element.Kind == F5ElementKind.Divider) Decoration(batch, rect, UiTheme.Divider);
                    else if (element.Kind == F5ElementKind.Image)
                    {
                        aboutPainter.QrFrame(batch, pixel, rect, element.TextScale, element.Text == "wechat.png");
                        sponsorImages.Draw(batch, pixel, rect, element.Text, element.TextScale);
                        state.Layout.About.SetImageFailure(sponsorImages.Failed);
                    }
                    else if (element.Kind == F5ElementKind.Hotkey)
                    {
                        bool hkHover = !state.PointerBlocked && rect.Contains(state.PointerX, state.PointerY) && view.Contains(state.PointerX, state.PointerY);
                        Keyboard(batch, rect, hkHover);
                    }
                    else
                    {
                        bool entity = EntityLabelControls.Target(element.Command).HasValue;
                        bool world = WorldTargetControls.Target(element.Command).HasValue;
                        bool objects = WorldObjectControls.Target(element.Command).HasValue;
                        bool information = Information.InformationControls.Target(element.Command).HasValue || element.Command == F5Command.AdjustInformation;
                        bool legacyBiome = element.Command == F5Command.EnableBiome || element.Command == F5Command.DisableBiome;
                        bool guidance = F5.GuidanceControls.Owns(element.Command);
                        bool journey = F5.JourneyControls.Owns(element.Command);
                        bool combat = F5.CombatControls.Owns(element.Command);
                        bool weaponStats = WeaponStats.WeaponStatsControls.Owns(element.Command);
                        bool experiment = F5.CombatExperimentControls.Owns(element.Command);
                        bool observation=F5.CombatObservationControls.Owns(element.Command);
                        bool blueprint = F5.BlueprintControls.Owns(element.Command);
                        bool enabled = weaponStats ? WeaponStatsControls != null && WeaponStatsControls.Available(element.Command) : experiment ? CombatExperimentControls != null && CombatExperimentControls.Available(element.Command) : blueprint ? BlueprintControls != null && BlueprintControls.Available(element.Command) : F5.MovementControls.Owns(element.Command) ? MovementControls != null && MovementControls.Available(element.Command) : F5.ViewControls.Owns(element.Command) ? ViewControls != null && ViewControls.Available(element.Command) : journey ? JourneyControls != null && JourneyControls.Available(element.Command) : entity ? EntityControls != null && EntityControls.Available(element.Command) : world ? WorldControls != null && WorldControls.Available(element.Command) : objects ? ObjectControls != null && ObjectControls.Available(element.Command) :
                            observation ? CombatObservationControls!=null && CombatObservationControls.Available(element.Command) : combat ? CombatControls!=null && CombatControls.Available(element.Command) : information ? legacyBiome ? !biomeFailed : InformationControls != null && InformationControls.Available(element.Command) : guidance ? GuidanceControls != null && GuidanceControls.Available(element.Command) : F5.FootprintControls.Owns(element.Command) ? FootprintControls != null && FootprintControls.Available(element.Command) : F5.MapControls.Owns(element.Command) ? MapControls != null && MapControls.Available(element.Command) : F5.AnnouncementControls.Owns(element.Command) ? AnnouncementControls != null && AnnouncementControls.Available(element.Command) : DeathControls != null && DeathControls.Available(element.Command);
                        bool hovered = !state.PointerBlocked && rect.Contains(state.PointerX, state.PointerY) && view.Contains(state.PointerX, state.PointerY);
                        if (About.AboutPage.Owns(element.Command)) { enabled = true; element = state.Layout.About.Display(element); }
                        if (element.Command == F5Command.AboutCopyGroup)
                        {
                            aboutPainter.FeedbackButton(batch, pixel, rect, hovered);
                            Text(batch, element.Text, new Vector2(rect.X + (rect.Width - element.TextSize.Width) / 2, rect.Y + (rect.Height - element.TextSize.Height) / 2), element.TextScale, new Color(255, 226, 150), element.TextSize);
                            continue;
                        }
                        Color? selectedColor = ResolveElementSelection(element, biomeEnabled, biomeFailed);
                        F5ControlRenderer.Button(batch, pixel, button, font, element, hovered, enabled,
                            selectedColor,
                            view.X, view.Y - state.Scroll, subduedWhenDisabled: blueprint || element.Command == F5Command.LandmarkReading, transform: matrix);
                    }
                }
                batch.End();
                contentBatch = false;
                device.ScissorRectangle = oldScissor;
                batch.Begin(SpriteSortMode.Deferred, null, null, null, null, null, matrix);
                contentBatch = true;
            }
            finally
            {
                try { if (contentBatch) batch.End(); }
                finally
                {
                    device.ScissorRectangle = oldScissor;
                    device.RasterizerState = oldRasterizer;
                    device.BlendState = oldBlend;
                    device.DepthStencilState = oldDepth;
                    device.SamplerStates[0] = oldSampler;
                    batch.Begin(SpriteSortMode.Deferred, null, null, null, null, null, layerMatrix);
                }
            }
        }

        internal string ResolveHint(F5Interaction state, Items.ItemsPresentation items, bool blocked, bool biomeFailed, out F5Rect target, F5Rect? contentClip = null)
        {
            target = default(F5Rect);
            if (BlueprintReplacementPopup?.Visible == true)
                return state.Visible && BlueprintReplacementPopup.CanHint && !blocked ? BlueprintReplacementPopup.Hint(state.PointerX, state.PointerY, out target) : null;
            var pointer = new Vector2(state.PointerX, state.PointerY);
            if (GrappleRangePopup?.Contains(pointer) == true || ExplosionRangePopup?.Contains(pointer) == true) return null;
            if (SmartFallPopup?.Contains(pointer) == true)
                return state.Visible && !blocked ? SmartFallPopup.Hint(pointer, out target) : null;
            if(CaptureUi!=null && CaptureUi.Visible && CaptureUi.Contains(state.PointerX,state.PointerY))
                return state.Visible && CaptureUi.CanHint && !blocked?CaptureUi.Hint(state.PointerX,state.PointerY,out target):null;
            if(FishingUi!=null && state.Page==7 && FishingUi.Visible && FishingUi.Contains(state.PointerX,state.PointerY))
                return state.Visible && FishingUi.CanHint && !blocked?FishingUi.Hint(state.PointerX,state.PointerY,out target):null;
            if (ThemePicker != null && ThemePicker.Visible) return null;
            F5Rect themePill = layoutPillRect(state);
            if (themePill.Width > 0 && themePill.Contains(state.PointerX, state.PointerY))
            {
                target = themePill;
                return "点击展开 10 套界面配色方案（右键可快速切换下一套）。";
            }
            if (!state.CanShowHint || blocked) return null;
            if(FishingUi!=null && state.Page==7)return FishingUi.Hint(state.PointerX,state.PointerY,out target,contentClip);
            if(ReforgeUi!=null && state.Page==1)
            {string hint=ReforgeUi.Hint(state.PointerX,state.PointerY,out target,contentClip);if(hint!=null)return hint;}
            if(MiningUi!=null && state.Page==1){string hint=MiningUi.Hint(state.PointerX,state.PointerY,out target,contentClip);if(hint!=null)return hint;}
            if(MiscUi!=null && state.Page==1){string hint=MiscUi.Hint(state.PointerX,state.PointerY,out target,contentClip);if(hint!=null)return hint;}
            if(RecoveryUi!=null && (state.Page==10 || state.Page==1))
            {string recoveryHint=RecoveryUi.Hint(state.PointerX,state.PointerY,out target,contentClip);if(recoveryHint!=null)return recoveryHint;}
            if (state.Page == 0 && items != null)
            {
                string itemsHint = items.Hint(state.PointerX, state.PointerY, out target, contentClip);
                if (itemsHint != null) return itemsHint;
            }
            var view = state.Layout.Viewport.Offset(state.X, state.Y);
            var visible = contentClip.HasValue ? F5HintLayout.Intersect(view, contentClip.Value) : view;
            if (!visible.Contains(state.PointerX, state.PointerY)) return null;
            var name = F5HintLayout.HitName(state.Layout.Elements, visible, view.X, view.Y - state.Scroll,
                state.PointerX, state.PointerY, out target);
            if (name != null) return name.Description.Text;
            if(state.Page==8 && CombatControls!=null)
                foreach(var element in state.Layout.Elements)if(element.Command==F5Command.CombatInterval || element.Command==F5Command.CombatWhipTagSlots)
                {
                    var field=F5HintLayout.Intersect(element.Rect.Offset(view.X,view.Y-state.Scroll),visible);
                    if(field.Contains(state.PointerX,state.PointerY)){target=field;return CombatControls.Hint(element.Command);}
                }
            if(state.Page==8 && CombatObservationControls!=null)
                foreach(var element in state.Layout.Elements)if(element.Command==F5Command.ObservationRadius)
                {var field=F5HintLayout.Intersect(element.Rect.Offset(view.X,view.Y-state.Scroll),visible);if(field.Contains(state.PointerX,state.PointerY)){target=field;return CombatObservationControls.Hint(element.Command);}}
            if (state.Page == 6 && WeaponStatsControls != null)
                foreach (var element in state.Layout.Elements) if (element.Command == F5Command.HoikOverlayOpacity)
                { var field = F5HintLayout.Intersect(element.Rect.Offset(view.X, view.Y - state.Scroll), visible); if (field.Contains(state.PointerX, state.PointerY)) { target = field; return WeaponStatsControls.Hint(element.Command); } }
            F5Element hover = state.HitButton(state.PointerX - state.X, state.PointerY - state.Y);
            if (hover == null) return null;
            if (About.AboutPage.Owns(hover.Command))
            { target = F5HintLayout.Intersect(hover.Rect.Offset(view.X, view.Y - state.Scroll), visible); return state.Layout.About.Hint(hover.Command); }
            target = F5HintLayout.Intersect(hover.Rect.Offset(view.X, view.Y - state.Scroll), visible);
            if (hover.HotkeyTarget == F5.AnnouncementControls.SendActionId) return AnnouncementControls?.SendHint;
            if (hover.HotkeyTarget == F5.CombatObservationControls.AimLockAction) return "双击设置锁定或解除瞄准目标的快捷键";
            if (hover.HotkeyTarget == F5.BlueprintControls.SaveAction) return "双击设置保存采集的快捷键";
            if (hover.HotkeyTarget == F5.BlueprintControls.LibraryAction) return "双击设置打开蓝图库的快捷键";
            if (hover.HotkeyTarget == F5.BlueprintControls.CreateRedAction) return "双击设置创建或退出红图编辑的快捷键";
            if (hover.HotkeyTarget == F5.BlueprintControls.ConfirmRedAction) return "双击设置确认创建红图的快捷键";
            if (hover.HotkeyTarget == F5.BlueprintControls.RedListAction) return "双击设置打开已创建红图的快捷键";
            if (hover.HotkeyTarget == F5.BlueprintControls.PlacedListAction) return "双击设置已放置列表的快捷键";
            if (hover.HotkeyTarget == F5.BlueprintControls.MoveAction) return "双击设置移动蓝图的快捷键";
            if (hover.HotkeyTarget == F5.BlueprintControls.RemoveAction) return "双击设置移除蓝图的快捷键";
            if (hover.HotkeyTarget == F5.BlueprintControls.MirrorAction) return "双击设置水平镜像的快捷键";
            if (hover.HotkeyTarget == F5.BlueprintControls.TrimAction) return "双击设置局部修剪的快捷键";
            if (hover.HotkeyTarget == F5.BlueprintControls.ConfirmTrimAction) return "双击设置确定修剪的快捷键";
            if (hover.Kind == F5ElementKind.Hotkey && hover.HotkeyTarget != null)
            {
                if (hover.HotkeyTarget == F5.BlueprintControls.SaveAction) return "双击设置保存采集的快捷键";
                return hover.HotkeyTarget == Hotkeys.HotkeyActionIds.AdjustInformation ? "双击设置调整信息窗位置的快捷键" : F5HotkeyHints.Toggle;
            }
            return ButtonHint(hover, biomeFailed);
        }
        // Row metadata belongs only to the measured name text. Command buttons,
        // state underlines and hotkey icons keep their independent render paths.
        internal static Color TextColor(F5Element element)
        {
            if (element.Kind == F5ElementKind.AboutHeading) return About.AboutPainter.Gold;
            if (element.Kind == F5ElementKind.AboutMuted) return About.AboutPainter.Muted;
            return element.Kind == F5ElementKind.Text && element.Description != null && element.Description.NameStyle == F5NameStyle.Hidden ? Color.Gold : Color.White;
        }
        internal string ButtonHint(F5Element hover, bool biomeFailed)
        {
            // Names carry ordinary descriptions. The same controls also serve
            // icon toolbars, so suppress only enabled F5 text buttons here;
            // unavailable actions still explain their real current gate.
            if (hover.Kind == F5ElementKind.Button && BlueprintControls != null && BlueprintControls.Available(hover.Command) &&
                (hover.Command == F5Command.BlueprintCapture || hover.Command == F5Command.BlueprintSave ||
                 hover.Command == F5Command.BlueprintMove || hover.Command == F5Command.BlueprintRemove ||
                 hover.Command == F5Command.BlueprintMirror || hover.Command == F5Command.BlueprintTrim || hover.Command == F5Command.BlueprintConfirmTrim)) return null;
            string blueprintHint = BlueprintControls?.Hint(hover.Command); if (blueprintHint != null) return blueprintHint;
            if (hover.Command == F5Command.BlueprintCapture) return BlueprintControls != null && BlueprintControls.Active ? F5.BlueprintControls.ExitHint : F5.BlueprintControls.StartHint;
            if (hover.Command == F5Command.BlueprintSave) return BlueprintControls?.Hint(hover.Command) ?? F5.BlueprintControls.SaveHint;
            if (biomeFailed && (hover.Command == F5Command.EnableBiome || hover.Command == F5Command.DisableBiome)) return "群系显示暂不可用";
            return WeaponStatsControls?.Hint(hover.Command) ?? CombatExperimentControls?.Hint(hover.Command) ?? MovementControls?.Hint(hover.Command) ?? ViewControls?.Hint(hover.Command) ?? JourneyControls?.Hint(hover.Command) ?? CombatObservationControls?.Hint(hover.Command) ?? CombatControls?.Hint(hover.Command) ?? EntityControls?.Hint(hover.Command) ?? WorldControls?.Hint(hover.Command) ?? ObjectControls?.Hint(hover.Command) ?? InformationControls?.Hint(hover.Command) ?? GuidanceControls?.Hint(hover.Command) ?? DeathControls?.Hint(hover.Command) ?? MapControls?.Hint(hover.Command) ?? FootprintControls?.Hint(hover.Command) ?? AnnouncementControls?.Hint(hover.Command);
        }
        // The shell owns one current hint for every ordinary page. Adapters
        // supply only content and final name regions; preparation is shared with
        // the CPU consumer checks and never rebuilds a page or reads business.
        internal void PrepareHints(F5Interaction state, Items.ItemsPresentation items, bool blocked, bool biomeFailed,
            F5Rect bounds, F5Rect contentClip, object fontIdentity, Func<string, float, F5Size> measureText)
        {
            F5Rect target;
            string hint = ResolveHint(state, items, blocked, biomeFailed, out target, contentClip);
            if (hint == null) { HintLayout.Hide(); return; }
            HintLayout.Prepare(hint, target, bounds, fontIdentity, measureText);
        }
        internal void DrawHints(F5Interaction state, Matrix matrix, Items.ItemsPresentation items, bool blocked, bool biomeFailed)
        {
            // No graphics or text preparation for a hidden window or higher owner.
            if (!state.Visible || blocked) { HintLayout.Hide(); return; }
            // Blank content and ordinary buttons need no graphics state at all.
            // A real target is checked again against the final pixel clip below.
            F5Rect preliminaryTarget;
            if (ResolveHint(state, items, blocked, biomeFailed, out preliminaryTarget) == null)
            { HintLayout.Hide(); return; }
            var batch = Main.spriteBatch; var device = batch.GraphicsDevice;
            var screen = Terraria.GameInput.PlayerInput.OriginalScreenSize;
            var bounds = new F5Rect(8, 8, screen.X / matrix.M11 - 16, screen.Y / matrix.M11 - 16);
            Rectangle oldScissor = device.ScissorRectangle;
            bounds = F5HintLayout.Intersect(bounds, F5ControlRenderer.LogicalClip(oldScissor, matrix));
            var contentClip = F5ControlRenderer.LogicalClip(F5ControlRenderer.ContentClip(
                state.Layout.Viewport.Offset(state.X, state.Y), matrix, oldScissor), matrix);
            PrepareHints(state, items, blocked, biomeFailed, bounds, contentClip, font, hintMeasure);
            if (!HintLayout.Visible) return;
            RasterizerState oldRasterizer = device.RasterizerState; BlendState oldBlend = device.BlendState;
            DepthStencilState oldDepth = device.DepthStencilState; SamplerState oldSampler = device.SamplerStates[0];
            if (clipped == null) clipped = new RasterizerState { CullMode = CullMode.None, ScissorTestEnable = true };
            bool began = false; batch.End();
            try
            {
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                    DepthStencilState.None, clipped, null, matrix);
                began = true;
                var panel = HintLayout.Panel;
                UiTheme.DrawGlassPanel(batch, pixel, panel, UiTheme.TooltipBg, UiTheme.TooltipBorder, topAccent: false, chamfered: true);
                foreach (var line in HintLayout.Lines)
                    Text(batch, line.Text, new Vector2(panel.X + 8, panel.Y + 8 + line.Rect.Y), line.TextScale, UiTheme.TitleText, line.TextSize);
            }
            finally
            {
                try { if (began) batch.End(); }
                finally
                {
                    device.ScissorRectangle = oldScissor; device.RasterizerState = oldRasterizer; device.BlendState = oldBlend;
                    device.DepthStencilState = oldDepth; device.SamplerStates[0] = oldSampler;
                    batch.Begin(SpriteSortMode.Deferred, null, null, null, null, null, Main.UIScaleMatrix);
                }
            }
        }

        private Color? ResolveElementSelection(F5Element element, bool biomeEnabled, bool biomeFailed)
        {
            F5Command cmd = element.Command;
            if (cmd == F5Command.None) return null;
            if (WeaponStats.WeaponStatsControls.Owns(cmd)) return WeaponStatsControls?.Selected(cmd);
            if (F5.CombatExperimentControls.Owns(cmd)) return CombatExperimentControls?.Selected(cmd);
            if (F5.BlueprintControls.Owns(cmd)) return BlueprintControls?.Selected(cmd);
            if (F5.MovementControls.Owns(cmd)) return MovementControls?.Selected(cmd);
            if (F5.ViewControls.Owns(cmd)) return ViewControls?.Selected(cmd);
            if (F5.JourneyControls.Owns(cmd)) return JourneyControls?.Selected(cmd);
            if (EntityLabelControls.Target(cmd).HasValue) return EntityControls?.Selected(cmd);
            if (WorldTargetControls.Target(cmd).HasValue) return WorldControls?.Selected(cmd);
            if (WorldObjectControls.Target(cmd).HasValue) return ObjectControls?.Selected(cmd);
            if (F5.CombatObservationControls.Owns(cmd)) return CombatObservationControls?.Selected(cmd);
            if (F5.CombatControls.Owns(cmd)) return CombatControls?.Selected(cmd);
            bool legacyBiome = cmd == F5Command.EnableBiome || cmd == F5Command.DisableBiome;
            if ((Information.InformationControls.Target(cmd).HasValue || cmd == F5Command.AdjustInformation) && !legacyBiome) return InformationControls?.Selected(cmd);
            if (F5.GuidanceControls.Owns(cmd)) return GuidanceControls?.Selected(cmd);
            if (F5.FootprintControls.Owns(cmd)) return FootprintControls?.Selected(cmd);
            if (F5.MapControls.Owns(cmd)) return MapControls?.Selected(cmd);
            if (F5.AnnouncementControls.Owns(cmd)) return AnnouncementControls?.Selected(cmd);
            if (F5.DeathControls.Owns(cmd)) return DeathControls?.Selected(cmd);
            return F5Layout.IsSelected(element, biomeEnabled, biomeFailed) ? (Color?)(biomeEnabled ? Color.LightGreen : Color.IndianRed) : null;
        }

        private F5Rect layoutPillRect(F5Interaction state)
        {
            if (ThemePicker == null || !state.Visible) return default(F5Rect);
            return ThemePicker.TitlePillBounds();
        }

        internal void DrawThemePicker(ThemePickerPopup popup, F5Interaction state)
        {
            if (popup == null || !popup.Visible || !RefreshResources()) return;
            popup.Draw(Main.spriteBatch, pixel, font, state.PointerX, state.PointerY);
        }

        // The library replaces the ordinary page body and owns scrolling.
        // Reuse the interface layer's open batch and the same frame geometry,
        // including first-open atlas preparation from a direct hotkey.
        internal void DrawInstrumentFrame(F5Interaction state)
        {
            var batch = Main.spriteBatch;
            icons.Ensure(batch.GraphicsDevice);
            DrawChrome(batch, state, Main.UIScaleMatrix, false);
        }

        private void DrawChrome(SpriteBatch batch, F5Interaction state, Matrix matrix, bool drawScrollbar = true)
        {
            F5Layout layout = state.Layout;
            Panel(batch, layout.Window.Offset(state.X, state.Y), background, new Color(235, 235, 235), true);
            // Theme accent jewel next to window title
            float titleCenterY = state.Y + layout.Title.Y + layout.Title.Height * 0.5f;
            UiTheme.Fill(batch, pixel, state.X + 12f, titleCenterY - 3f, 6f, 6f, UiTheme.TopAccent);
            Text(batch, F5Layout.DisplayTitle, new Vector2(state.X + 23f,
                state.Y + layout.Title.Y + (layout.Title.Height - layout.TitleSize.Height) / 2),
                0.75f, UiTheme.TitleText, layout.TitleSize);

            // Title-bar Theme Selector Pill
            if (ThemePicker != null && ThemePicker.Visible || WeaponStatsControls != null)
            {
                F5Rect pill = layout.ThemePill.Offset(state.X, state.Y);
                bool pillHot = !state.PointerBlocked && pill.Contains(state.PointerX, state.PointerY);
                bool pillOpen = ThemePicker != null && ThemePicker.Visible;
                UiTheme.DrawGlassPanel(
                    batch,
                    pixel,
                    pill,
                    pillOpen ? UiTheme.NavActiveBg : (pillHot ? UiTheme.BtnHoverBg : UiTheme.RowBg),
                    pillOpen || pillHot ? UiTheme.NavActiveBorder : UiTheme.RowBorder,
                    topAccent: false,
                    chamfered: true);
                UiThemePalette pal = UiTheme.Current;
                UiTheme.DrawGlassPanel(batch, pixel, new F5Rect(pill.X + 6f, pill.Y + 6f, 9f, 9f), pal.SwatchPrimary, Color.White * 0.40f, false, false);
                UiTheme.DrawGlassPanel(batch, pixel, new F5Rect(pill.X + 17f, pill.Y + 6f, 9f, 9f), pal.SwatchAccent, Color.White * 0.50f, false, false);
                string pillLabel = "配色:" + pal.ShortName + (pillOpen ? " ▲" : " ▾");
                Utils.DrawBorderStringFourWay(batch, font, pillLabel, pill.X + 30f, pill.Y + 3f,
                    pillOpen || pillHot ? UiTheme.TitleText : UiTheme.TextNormal, Color.Black, Vector2.Zero, 0.54f);
            }

            Decoration(batch, layout.TitleDivider.Offset(state.X, state.Y), UiTheme.Divider);
            for (int i = 0; i < F5Layout.Pages.Length; i++)
            {
                F5Rect nav = layout.Navigation(i).Offset(state.X, state.Y);
                bool selected = state.Page == i;
                bool hovered = !state.PointerBlocked && nav.Contains(state.PointerX, state.PointerY);
                UiTheme.DrawGlassPanel(
                    batch,
                    pixel,
                    nav,
                    selected ? UiTheme.NavActiveBg : (hovered ? UiTheme.NavHoverBg : UiTheme.NavIdleBg),
                    selected ? UiTheme.NavActiveBorder : (hovered ? UiTheme.BtnHoverBorder : UiTheme.PaneBorder),
                    topAccent: false,
                    chamfered: true);
                F5Size size = layout.NavigationSize(i);
                Color foreground = selected ? UiTheme.TitleText : (hovered ? Color.White : UiTheme.TextNormal);
                icons.Draw(batch, i, layout.NavigationIcon(i).Offset(state.X, state.Y), selected ? UiTheme.TopAccent : foreground);
                F5Rect label = layout.NavigationLabel(i).Offset(state.X, state.Y);
                Text(batch, F5Layout.Pages[i], new Vector2(label.X, label.Y), 0.75f, foreground, size);
                if (selected) Decoration(batch, layout.NavigationUnderline(i, matrix, state.X, state.Y), UiTheme.TopAccent);
            }
            Panel(batch, layout.ContentPanel.Offset(state.X, state.Y), row, new Color(205, 205, 205));
            if (!drawScrollbar) return;
            RoundBar(batch, layout.ScrollTrackVisual.Offset(state.X, state.Y), UiTheme.FieldBg);
            bool hover = layout.ScrollTrack.Offset(state.X, state.Y).Contains(state.PointerX, state.PointerY);
            RoundBar(batch, layout.ScrollThumbVisual(state.Scroll).Offset(state.X, state.Y),
                layout.MaxScroll <= 0 ? UiTheme.TextMuted * 0.25f : (hover || state.DraggingScroll ? UiTheme.TopAccent : UiTheme.TopAccent * 0.62f));
        }

        internal void Keyboard(SpriteBatch batch, F5Rect slot, bool hovered = false)
        {
            // One shell-owned atlas serves real entries and inert placeholders across all 12 pages.
            if (pixel != null && !pixel.IsDisposed)
            {
                UiTheme.DrawKeycap(batch, pixel, slot, hovered);
            }
            icons.Ensure(batch.GraphicsDevice);
            icons.Draw(batch, F5IconAtlas.KeyboardIndex, new F5Rect(slot.X + (slot.Width - 14) / 2,
                slot.Y + (slot.Height - 14) / 2, 14, 14), hovered ? UiTheme.TitleText : UiTheme.TextNormal);
        }

        private void Decoration(SpriteBatch batch, F5Rect rect, Color color)
        { batch.Draw(pixel, new Vector2(rect.X, rect.Y), new Rectangle(0, 0, 1, 1), color,
            0, Vector2.Zero, new Vector2(rect.Width, rect.Height), SpriteEffects.None, 0); }

        private void EnsureRoundCap(GraphicsDevice device)
        {
            if (roundCap != null && !roundCap.IsDisposed && ReferenceEquals(roundCap.GraphicsDevice, device)) return;
            if (roundCap != null) roundCap.Dispose();
            var data = new Color[64];
            for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++)
            {
                float distance = (float)Math.Sqrt((x - 3.5f) * (x - 3.5f) + (y - 3.5f) * (y - 3.5f));
                data[y * 8 + x] = Color.White * Math.Max(0, Math.Min(1, 4 - distance));
            }
            var candidate = new Texture2D(device, 8, 8);
            try { candidate.SetData(data); roundCap = candidate; }
            catch { candidate.Dispose(); roundCap = null; throw; }
        }

        private void RoundBar(SpriteBatch batch, F5Rect rect, Color color)
        {
            float radius = rect.Width / 2;
            batch.Draw(roundCap, new Vector2(rect.X, rect.Y), new Rectangle(0, 0, 8, 4), color,
                0, Vector2.Zero, rect.Width / 8, SpriteEffects.None, 0);
            batch.Draw(pixel, new Vector2(rect.X, rect.Y + radius), new Rectangle(0, 0, 1, 1), color,
                0, Vector2.Zero, new Vector2(rect.Width, Math.Max(0, rect.Height - 2 * radius)), SpriteEffects.None, 0);
            batch.Draw(roundCap, new Vector2(rect.X, rect.Bottom - radius), new Rectangle(0, 4, 8, 4), color,
                0, Vector2.Zero, rect.Width / 8, SpriteEffects.None, 0);
        }

        private void Panel(SpriteBatch batch, F5Rect rect, Texture2D texture, Color tint,
            bool roundedOuter = false, bool fractionalSurface = false)
        { UiSurface.Panel(batch, pixel, rect, texture, tint, roundedOuter, fractionalSurface); }

        private void DrawAboutTitle(SpriteBatch batch,F5Element element,F5Rect rect,float progress)
        {
            float factor=1+.05f*progress,scale=element.TextScale*factor;
            var measured=element.TextSize;
            // Font ink and its bearing scale; Terraria's +/-2 outline does not.
            // Reproject the existing metrics around the same visual center,
            // without measuring, replacing the hit element or moving its body.
            var size=new F5Size((measured.Width-4)*factor+4,(measured.Height-4)*factor+4,
                (measured.OffsetX+2)*factor-2,(measured.OffsetY+2)*factor-2);
            var position=new Vector2(rect.X+(rect.Width-size.Width)/2,rect.Y+(rect.Height-size.Height)/2);
            if(progress>0)
                batch.DrawString(font,element.Text,position-new Vector2(size.OffsetX,size.OffsetY)+new Vector2(1.5f,2.5f)*progress,
                    Color.Black*(.22f*progress),0,Vector2.Zero,scale,SpriteEffects.None,0);
            Text(batch,element.Text,position,scale,TextColor(element),size);
        }
        private void Text(SpriteBatch batch, string text, Vector2 position, float scale, Color color, F5Size size)
        { Utils.DrawBorderStringFourWay(batch, font, text, position.X - size.OffsetX, position.Y - size.OffsetY,
            color, Color.Black, Vector2.Zero, scale); }

        public void Dispose()
        {
            HintLayout.Clear();
            // Dispose only our GPU objects; font and skin textures belong to Terraria assets.
            if (clipped != null) { clipped.Dispose(); clipped = null; }
            if (roundCap != null) { roundCap.Dispose(); roundCap = null; }
            smartFallSurface.Dispose();
            ExplosionRangePopup?.Dispose();
            icons.Dispose();
            sponsorImages.Dispose();
        }
    }
}
