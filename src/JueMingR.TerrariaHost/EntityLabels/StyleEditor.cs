using System;
using System.Globalization;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.EntityLabels
{
    // One popup draft. Only Commit invokes the target's settings command; RGB
    // remains exact until an actual edit, independently of displayed HSL rounding.
    internal sealed class StyleEditor
    {
        private readonly Func<int, bool> submit;
        private readonly Func<Color, bool> submitTint;
        private int committed, committedOpacity = 255, caret, selection;
        private bool hslPreviewCurrent;
        internal StyleEditor(int rgb, Func<int, bool> submit) { this.submit = submit; Load(rgb); }
        internal StyleEditor(Color tint, Func<Color, bool> submitTint)
        {
            this.submitTint = submitTint;
            committedOpacity = tint.A;
            Load(RgbOf(tint));
        }
        internal bool HasOpacity { get { return submitTint != null; } }
        internal int Opacity { get; private set; }
        internal int Rgb { get; private set; }
        internal int Committed { get { return committed; } }
        internal double Hue { get; private set; }
        internal double Saturation { get; private set; }
        internal double Lightness { get; private set; }
        internal string Hex { get; private set; }
        internal string Error { get; private set; }
        internal int Revision { get; private set; }
        internal int Caret { get { return caret; } }
        internal int SelectionStart { get { return Math.Min(caret, selection); } }
        internal int SelectionLength { get { return Math.Abs(caret - selection); } }
        internal void Load(int rgb)
        { hslPreviewCurrent = false; committed = rgb; Opacity = committedOpacity; SetRgb(rgb); Hex = Format(rgb); caret = selection = Hex.Length; Error = null; Revision++; }
        // The host publishes the authoritative snapshot after a save. Matching
        // receipts must leave the text selection and transient gray hue intact.
        internal void SyncTint(Color published, bool editing)
        {
            int rgb = RgbOf(published);
            if (committed == rgb && committedOpacity == published.A) return;
            committedOpacity = published.A;
            Load(rgb);
            if (editing) SelectAll();
        }
        internal void ResetTint(Color defaults)
        {
            Opacity = defaults.A;
            ResetRgb(RgbOf(defaults));
        }
        internal void ResetRgb(int defaults)
        {
            hslPreviewCurrent = false;
            SetRgb(defaults);
            Hex = Format(Rgb); caret = selection = Hex.Length; Error = null; Revision++;
            Commit();
        }
        internal void PreviewOpacity(double fraction)
        {
            int value = Channel(Math.Max(0, Math.Min(1, fraction)));
            if (Opacity == value) return;
            Opacity = value; Error = null; Revision++;
        }
        private static int RgbOf(Color color) { return (color.R << 16) | (color.G << 8) | color.B; }
        internal void CancelDraft() { Load(committed); }
        internal void BeginHex() { Hex = Format(Rgb); SelectAll(); Error = null; Revision++; }
        internal void SelectAll() { hslPreviewCurrent = false; selection = 0; caret = Hex.Length; Revision++; }
        internal void Move(int delta, bool extend)
        { hslPreviewCurrent = false; caret = Math.Max(0, Math.Min(Hex.Length, caret + delta)); if (!extend) selection = caret; Revision++; }
        internal void Delete(bool backwards)
        {
            int start = SelectionStart, length = SelectionLength;
            if (length == 0)
            {
                if (backwards && caret > 0) { start = caret - 1; length = 1; }
                else if (!backwards && caret < Hex.Length) { start = caret; length = 1; }
            }
            if (length == 0) return;
            hslPreviewCurrent = false; Hex = Hex.Remove(start, length); caret = selection = start; Error = null; Revision++;
        }
        internal void Insert(string text)
        {
            if (String.IsNullOrEmpty(text)) return;
            int start = SelectionStart;
            string candidate = Hex.Remove(start, SelectionLength).Insert(start, text);
            if (candidate.Length > 6 || !AllHex(candidate)) { SetError("请输入 6 位色码（0–9、A–F）。"); return; }
            hslPreviewCurrent = false; Hex = candidate.ToUpperInvariant(); caret = selection = start + text.Length; Error = null; Revision++;
            if (Hex.Length == 6) CommitHex();
        }
        internal void CommitHex()
        {
            int rgb;
            if (Hex.Length != 6 || !Int32.TryParse(Hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgb))
            { SetError("请补满 6 位色码。"); return; }
            hslPreviewCurrent = false; SetRgb(rgb); Commit();
        }
        internal void PreviewHsl(int axis, double value)
        {
            if (Double.IsNaN(value) || Double.IsInfinity(value) || axis < 0 || axis > 2) throw new ArgumentOutOfRangeException();
            value = Math.Max(0, Math.Min(axis == 0 ? 360 : 100, value));
            // The first HSL action still normalizes an exact RGB/HEX draft, even
            // at the same axis value. Only a subsequent fully normalized sample
            // can be skipped; gray hue changes remain meaningful transient state.
            if (hslPreviewCurrent && value == (axis == 0 ? Hue : axis == 1 ? Saturation : Lightness)) return;
            if (axis == 0) Hue = value; else if (axis == 1) Saturation = value; else Lightness = value;
            Rgb = HslToRgb(Hue, Saturation, Lightness); Hex = Format(Rgb); caret = selection = Hex.Length; Error = null; Revision++;
            hslPreviewCurrent = true;
        }
        internal bool Commit()
        {
            if (Rgb == committed && Opacity == committedOpacity) { Error = null; return true; }
            // Keep straight RGBA through submission. A rejected tint must not
            // leak its other channels into the next independent slider edit.
            bool accepted = HasOpacity
                ? submitTint(new Color(Rgb >> 16, (Rgb >> 8) & 255, Rgb & 255, Opacity))
                : submit(Rgb);
            if (!accepted)
            {
                if (HasOpacity) { CancelDraft(); SelectAll(); }
                SetError("暂时无法应用这个颜色。"); return false;
            }
            committed = Rgb; committedOpacity = Opacity; Error = null; Revision++; return true;
        }
        internal void SetError(string value) { if (Error != value) { hslPreviewCurrent = false; Error = value; Revision++; } }
        private void SetRgb(int rgb)
        {
            if (rgb < 0 || rgb > 0xFFFFFF) throw new ArgumentOutOfRangeException(nameof(rgb));
            Rgb = rgb;
            double r = (rgb >> 16) / 255d, g = ((rgb >> 8) & 255) / 255d, b = (rgb & 255) / 255d;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), delta = max - min;
            Lightness = (max + min) * 50;
            Saturation = delta == 0 ? 0 : delta / (1 - Math.Abs(2 * Lightness / 100 - 1)) * 100;
            // Gray has no defined hue. Preserve this editor's last useful hue;
            // it is transient and never serialized as an extra user preference.
            if (delta > 0)
            {
                double sector = max == r ? (g - b) / delta : max == g ? (b - r) / delta + 2 : (r - g) / delta + 4;
                Hue = (sector * 60 + 360) % 360;
            }
        }
        internal static int HslToRgb(double hue, double saturation, double lightness)
        {
            double h = hue % 360 / 60, s = saturation / 100, l = lightness / 100;
            double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h % 2 - 1)), m = l - c / 2;
            double r, g, b;
            if (h < 1) { r = c; g = x; b = 0; } else if (h < 2) { r = x; g = c; b = 0; }
            else if (h < 3) { r = 0; g = c; b = x; } else if (h < 4) { r = 0; g = x; b = c; }
            else if (h < 5) { r = x; g = 0; b = c; } else { r = c; g = 0; b = x; }
            return (Channel(r + m) << 16) | (Channel(g + m) << 8) | Channel(b + m);
        }
        private static int Channel(double value) { return Math.Max(0, Math.Min(255, (int)Math.Round(value * 255, MidpointRounding.AwayFromZero))); }
        private static bool AllHex(string text)
        { foreach (char c in text) if (!(c >= '0' && c <= '9') && !(c >= 'A' && c <= 'F') && !(c >= 'a' && c <= 'f')) return false; return true; }
        private static string Format(int rgb) { return rgb.ToString("X6", CultureInfo.InvariantCulture); }
    }
}
