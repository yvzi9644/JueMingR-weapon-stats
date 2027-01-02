using System;
using System.Globalization;
using JueMingR.TerrariaHost.Instruments;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.F5
{
    internal sealed partial class F5Shell
    {
        private enum BarPart { None, Surface, Pause, Resume, Seek, Loop, Stop }
        private InstrumentBar instrumentBar;
        private BarPart barPress, barClaim;
        private long barSample, barFocus;
        private string barSong;
        private HostInstrumentPlayer barOwner;
        private bool InstrumentBarCaptured => barPress != BarPart.None;

        private bool BarAvailable(HostInstrumentPlayer player) =>
            player?.Visible == true && !failed && LayersReady && !State.Visible && !EditingZones &&
            CompanionUi?.Visible != true && BlueprintMaterialsUi?.Visible != true &&
            HostInstrumentLibrary.NativePlaybackBlock == null &&
            !NativeJourneyInputBusy && !adjustmentPending && information?.Adjustment.Active != true &&
            !inputState.ExternalModalBusy && !inputState.HotkeyPointerOwned && TargetGestureBusy?.Invoke() != true;

        // Before binding merge claim only an actual new Mouse1 over the bar.
        // Hover never leases mouseInterface (native guitars require it free).
        // Input keeps the physical tail through release even if the bar closes.
        private bool ClaimInstrumentBar(Vector2 point)
        {
            var player = instrumentLibrary?.Player;
            // The inventory's IgnoreMouseInterface includes the native
            // instrument animation itself. A playing note must not lock
            // pause/seek; the bar never mutates that animation or its lease.
            if (!BarAvailable(player) || OtherPointerOwnerExceptNotes || notes.CapturesPointer || Main.blockInput ||
                Main.CurrentInputTextTakerOverride != null || PlayerInput.WritingText) return false;
            var bar = instrumentBar ?? (instrumentBar = new InstrumentBar());
            if (!bar.Place() || !bar.Surface(player).Contains(point.X, point.Y)) return false;
            barClaim = bar.Part(point, player);
            barOwner = player;
            barSong = player.SongId;
            barFocus = inputState.FocusGeneration;
            barSample = inputState.MouseSample;
            return true;
        }

        private void CancelInstrumentBar()
        {
            if (InstrumentBarCaptured && barOwner?.Visible == true && barOwner.SongId == barSong)
            {
                if (barPress == BarPart.Seek) barOwner.EndSeek(false);
                else barOwner.HoldBar(false);
            }
            barOwner = null;
            barSong = null;
            barPress = barClaim = BarPart.None;
        }

        private void ProcessInstrumentBar(bool active, Vector2 point)
        {
            if (barOwner == null) return;
            var player = instrumentLibrary?.Player;
            var bar = instrumentBar;
            if (!active || !inputState.CanStartActions || Main.blockInput ||
                PlayerInput.WritingText || Main.CurrentInputTextTakerOverride != null ||
                !ReferenceEquals(player, barOwner) || !BarAvailable(player) || player.SongId != barSong ||
                inputState.FocusGeneration != barFocus || !bar.Current)
            { CancelInstrumentBar(); return; }

            if (!InstrumentBarCaptured)
            {
                if (barSample != inputState.MouseSample || !inputState.Hotkeys.IsNew(256) ||
                    !inputState.RawMouseLeft || barClaim != bar.Part(point, player))
                { CancelInstrumentBar(); return; }
                inputState.ClaimUiMousePress(256);
                barPress = barClaim;
                if (barPress == BarPart.Seek) player.BeginSeek();
                else player.HoldBar(true);
            }
            // Progress is always in source time. A held drag updates only
            // the preview, including after a version switch. A real release
            // outside the track clamps to its ends, unlike button releases.
            if (barPress == BarPart.Seek) player.Seek((point.X - bar.Track.X) / (double)bar.Track.Width);
            if (inputState.RawMouseLeft) return;
            var part = barPress;
            barOwner = null;
            barSong = null;
            barPress = barClaim = BarPart.None;
            if (part == BarPart.Seek) { player.EndSeek(true); return; }
            player.HoldBar(false);
            if (part != bar.Part(point, player)) return;
            if (part == BarPart.Pause) player.Pause();
            else if (part == BarPart.Resume && player.CanPlay) player.Resume();
            else if (part == BarPart.Loop) player.ToggleLoop();
            else if (part == BarPart.Stop) player.Stop();
        }

        private void DrawInstrumentBar()
        {
            var player = instrumentLibrary?.Player;
            if (!BarAvailable(player)) return;
            var bar = instrumentBar ?? (instrumentBar = new InstrumentBar());
            if (!bar.Current && InstrumentBarCaptured) CancelInstrumentBar();
            if (!bar.Place()) return;
            var mouse = PlayerInput.MouseInfo;
            var point = new Vector2(mouse.X * PlayerInput.RawMouseScale.X, mouse.Y * PlayerInput.RawMouseScale.Y);
            bar.Draw(player, Vector2.Transform(point, Matrix.Invert(Main.UIScaleMatrix)), barPress);
        }

        private sealed class InstrumentBar
        {
            internal F5Rect Panel, Toggle, Track, Loop, Stop;
            private Vector2 screen;
            private Matrix matrix;
            private readonly UiTextMetrics metrics = new UiTextMetrics();
            private DynamicSpriteFont font;
            private F5Element name, instrument, time, toggle, loop, stop, reason;
            private bool looping;
            private string title, instrumentName, explanation, toggleText;
            private long elapsed = -1, duration = -1;
            internal bool Current => Panel.Width > 0 && screen == PlayerInput.OriginalScreenSize && matrix == Main.UIScaleMatrix;
#if DEBUG
            internal int Measurements { get; private set; }
#endif

            internal bool Place()
            {
                if (Current) return true;
                Panel = default;
                screen = PlayerInput.OriginalScreenSize;
                matrix = Main.UIScaleMatrix;
                if (!(matrix.M11 > 0 && matrix.M22 > 0)) return false;
                Vector2 bottom = Vector2.Transform(screen, Matrix.Invert(matrix));
                if (!(bottom.X >= 320 && bottom.Y >= 150)) return false;
                Panel = new F5Rect(14, bottom.Y - 91, Math.Min(534, bottom.X - 28), 77);
                // Keep the seek handles separate from both buttons, even
                // at the minimum supported width and high UI scales.
                bool compact = Panel.Width < 368;
                float buttonWidth = compact ? 48 : 62, loopWidth = compact ? 72 : 108;
                Toggle = new F5Rect(Panel.X + 10, Panel.Y + 33, buttonWidth, 34);
                Stop = new F5Rect(Panel.Right - 10 - buttonWidth, Toggle.Y, buttonWidth, Toggle.Height);
                Loop = new F5Rect(Stop.X - 6 - loopWidth, Toggle.Y, loopWidth, Toggle.Height);
                Track = new F5Rect(Toggle.Right + 14, Toggle.Y, Loop.X - Toggle.Right - 28, Toggle.Height);
                font = null;
                return true;
            }

            internal BarPart Part(Vector2 p, HostInstrumentPlayer player)
            {
                if (Toggle.Contains(p.X, p.Y))
                    return player.Playing ? BarPart.Pause : player.CanPlay ? BarPart.Resume : BarPart.Surface;
                if (Stop.Contains(p.X, p.Y)) return BarPart.Stop;
                if (Loop.Contains(p.X, p.Y)) return BarPart.Loop;
                if (p.Y >= Track.Y && p.Y < Track.Bottom && p.X >= Track.X - 7 && p.X < Track.Right + 7) return BarPart.Seek;
                return Surface(player).Contains(p.X, p.Y) ? BarPart.Surface : BarPart.None;
            }

            private static string PauseReason(HostInstrumentPlayer player) =>
                player.Dragging || player.Playing || player.Reason == "已暂停" ? null : player.Reason;

            // The extra visible pause row is part of the same pointer surface.
            // Decide from current state even before the first draw of that row.
            internal F5Rect Surface(HostInstrumentPlayer player) => string.IsNullOrEmpty(PauseReason(player)) ?
                Panel : new F5Rect(Panel.X, Panel.Y - 25, Panel.Width, Panel.Height + 25);

            private F5Size Size(string text, float scale)
            {
#if DEBUG
                Measurements++;
#endif
                var size = metrics.Measure(font, text);
                return new F5Size(size.Width * scale, size.Height * scale, size.OffsetX * scale, size.OffsetY * scale);
            }

            private F5Element Label(string text, F5Rect bounds, bool button = false, bool right = false)
            {
                const float scale = .72f;
                var size = Size(text, scale);
                if (size.Width > bounds.Width - 4)
                {
                    int low = 0, high = text.Length;
                    string Cut(int n) => text.Substring(0, n > 0 && char.IsHighSurrogate(text[n-1]) ? n-1 : n) + "…";
                    while (low < high)
                    {
                        int middle = (low + high + 1) / 2;
                        if (Size(Cut(middle), scale).Width <= bounds.Width - 4) low = middle;
                        else high = middle - 1;
                    }
                    text = Cut(low);
                    size = Size(text, scale);
                }
                if (!button) bounds = new F5Rect(right ? bounds.Right - size.Width : bounds.X,
                    bounds.Y + (bounds.Height - size.Height) / 2, size.Width, size.Height);
                return new F5Element(button ? F5ElementKind.Button : F5ElementKind.Text, bounds, text, size, scale, F5Command.None);
            }

            private static string Clock(long seconds) => string.Format(CultureInfo.InvariantCulture,
                "{0:00}:{1:00}", seconds / 60, seconds % 60);

            // Do not remeasure the title or buttons when only the clock or
            // preview moves. Native fonts and names can change with a pack.
            internal void Prepare(HostInstrumentPlayer player, DynamicSpriteFont current)
            {
                if (!ReferenceEquals(font, current))
                {
                    font = current;
                    name = instrument = time = toggle = loop = stop = reason = null;
                }
                string next = player.InstrumentType > 0 ? Lang.GetItemNameValue(player.InstrumentType) : "";
                long now = player.ElapsedUs / 1000000, total = (player.DurationUs + 999999) / 1000000;
                float clockWidth = total >= 6000 ? 134 : 113;
                float captionWidth = Panel.Width - 34 - clockWidth;
                float instrumentWidth = next.Length == 0 ? 0 : Math.Min(112, captionWidth * .43f);
                if (time == null || now != elapsed || total != duration)
                {
                    if (total != duration) name = instrument = null;
                    elapsed = now; duration = total;
                    time = Label(Clock(now) + " / " + Clock(total), new F5Rect(Panel.Right - clockWidth - 12, Panel.Y + 6, clockWidth, 25), right: true);
                }
                if (name == null || player.Name != title || next != instrumentName)
                {
                    title = player.Name; instrumentName = next;
                    name = Label(title, new F5Rect(Panel.X + 13, Panel.Y + 6, captionWidth - instrumentWidth, 25));
                    instrument = next.Length == 0 ? null : Label(next,
                        new F5Rect(Panel.X + 15 + captionWidth - instrumentWidth, Panel.Y + 6, instrumentWidth, 25));
                }
                string label = player.Playing ? "暂停" : player.Progress > 0 ? "继续" : "播放";
                if (toggle == null || toggleText != label) { toggleText = label; toggle = Label(label, Toggle, true); }
                if (loop == null || looping != player.Looping)
                {
                    looping = player.Looping;
                    string caption = Loop.Width < 100 ? "循环 " : "单曲循环 ";
                    loop = Label(caption + (looping ? "开" : "关"), Loop, true);
                }
                if (stop == null) stop = Label("结束", Stop, true);
                string message = PauseReason(player);
                if (message != explanation || message != null && reason == null)
                {
                    explanation = message;
                    reason = string.IsNullOrEmpty(message) ? null : Label(message,
                        new F5Rect(Panel.X + 13, Panel.Y - 19, Panel.Width - 26, 25));
                }
            }

            internal void Draw(HostInstrumentPlayer player, Vector2 point, BarPart press)
            {
                var batch = Main.spriteBatch;
                var pixel = TextureAssets.MagicPixel?.Value;
                var skin = TextureAssets.InventoryBack?.Value;
                var current = FontAssets.MouseText?.Value;
                if (batch == null || current == null || pixel == null || pixel.IsDisposed) return;
                Prepare(player, current);
                F5ControlRenderer.Panel(batch, pixel, skin, Surface(player));
                F5ControlRenderer.Text(batch, font, name, Color.White, true);
                if (instrument != null) F5ControlRenderer.Text(batch, font, instrument, Color.White, true);
                F5ControlRenderer.Text(batch, font, time, Color.White, true);
                if (reason != null) F5ControlRenderer.Text(batch, font, reason, Color.Khaki, true);
                bool hovered = Toggle.Contains(point.X, point.Y);
                F5ControlRenderer.Button(batch, pixel, skin, font, toggle, hovered, player.Playing || player.CanPlay, null,
                    subduedWhenDisabled: true, pressed: hovered && (press == BarPart.Pause || press == BarPart.Resume), scaledOutline: true);
                bool overLoop = Loop.Contains(point.X, point.Y);
                F5ControlRenderer.Button(batch, pixel, skin, font, loop, overLoop, true, looping ? Color.Khaki : (Color?)null,
                    pressed: press == BarPart.Loop && overLoop, scaledOutline: true);
                F5ControlRenderer.Button(batch, pixel, skin, font, stop, Stop.Contains(point.X, point.Y), true, null,
                    pressed: press == BarPart.Stop && Stop.Contains(point.X, point.Y), scaledOutline: true);
                float center = Track.Y + Track.Height / 2;
                float filled = Track.Width * (float)player.Progress;
                void Fill(float x, float width, float height, Color color) =>
                    batch.Draw(pixel, new Vector2(x, center - height / 2), new Rectangle(0, 0, 1, 1), color,
                        0, Vector2.Zero, new Vector2(width, height), SpriteEffects.None, 0);
                Fill(Track.X, Track.Width, 6, Color.Black * .52f);
                if (filled > 0) Fill(Track.X, filled, 6, Color.White * .78f);
                Fill(Track.X + filled - 4, 8, 18, Color.Black);
                Fill(Track.X + filled - 3, 6, 16, player.Dragging ? Color.Khaki : Color.White);
            }
        }
    }
}
