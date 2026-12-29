using System;
using JueMingR.Features.WeaponStats;
using JueMingR.TerrariaHost.WeaponStats;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.F5
{
    // Inline opacity slider drag controller for the Hoik slope overlay F5 row.
    // Owns a local draft during focused pointer drag and commits once on release,
    // retaining the physical tail on cancellation so closing F5 cannot leak clicks.
    internal sealed class HoikOpacityDrag
    {
        private readonly IWeaponStatsControls host;
        private readonly F5Interaction state;
        private bool tail;
        private int generation, skin, start;
        private object font;
        private Matrix matrix;
        private F5Rect capturedTrack;

        internal bool Captured { get; private set; }
        internal bool ConsumeLeft { get; private set; }
        internal bool ConsumeWheel { get; private set; }
        internal bool ClaimsMappedPointer { get { return Captured || tail; } }
        internal bool OwnsPointer { get { return ClaimsMappedPointer || ConsumeLeft; } }
        internal int Draft { get; private set; }
        internal int Value { get { return Captured ? Draft : host.HoikOverlayOpacityPercent; } }
        internal bool Available { get { return host != null && host.CanConfigure; } }
        internal F5Rect Track { get; private set; }

        internal HoikOpacityDrag(IWeaponStatsControls host, F5Interaction state)
        {
            this.host = host;
            this.state = state;
        }

        internal static F5Rect TrackIn(F5Rect field)
        {
            return new F5Rect(field.X + 74, field.Y + field.Height / 2 - 7, field.Width - 82, 14);
        }

        internal void Process(bool active, bool focused, bool left, bool newLeft, bool cancel, float x, float y, Matrix projection, object fontIdentity, int skinGeneration)
        {
            ConsumeLeft = tail;
            ConsumeWheel = Captured;
            F5Rect track = default(F5Rect);
            F5Rect view = state.Layout.Viewport.Offset(state.X, state.Y);
            if (state.Visible && state.Page == 6)
            {
                foreach (var element in state.Layout.Elements)
                {
                    if (element.Command == F5Command.HoikOverlayOpacity)
                    {
                        track = TrackIn(element.Rect.Offset(view.X, view.Y - state.Scroll));
                        break;
                    }
                }
            }
            Track = track;

            bool valid = active && focused && state.Visible && state.Page == 6 && Available && track.Width > 0 && !cancel;
            if (Captured && (!valid || generation != state.Layout.Generation || skin != skinGeneration || !ReferenceEquals(font, fontIdentity) || matrix != projection || !Same(track, capturedTrack)))
            {
                Cancel();
            }

            if (!valid)
            {
                if (Captured) Cancel();
            }
            else if (!Captured && !tail && newLeft && left && track.Contains(x, y) && view.Contains(x, y))
            {
                Captured = tail = true;
                ConsumeLeft = ConsumeWheel = true;
                start = host.HoikOverlayOpacityPercent;
                Draft = start;
                generation = state.Layout.Generation;
                skin = skinGeneration;
                font = fontIdentity;
                matrix = projection;
                capturedTrack = track;
            }

            if (Captured)
            {
                const int min = WeaponStatsPreferences.MinHoikOverlayOpacityPercent;
                const int max = WeaponStatsPreferences.MaxHoikOverlayOpacityPercent;
                float t = (x - track.X) / track.Width;
                int raw = min + (int)Math.Round(t * (max - min), MidpointRounding.AwayFromZero);
                Draft = Math.Max(min, Math.Min(max, raw));
                ConsumeLeft = ConsumeWheel = true;
                if (!left)
                {
                    Captured = false;
                    if (Draft != start)
                    {
                        host.SetHoikOverlayOpacityPercent(Draft);
                    }
                }
            }

            if (focused && !left) tail = false;
        }

        private static bool Same(F5Rect a, F5Rect b)
        {
            return a.X == b.X && a.Y == b.Y && a.Width == b.Width && a.Height == b.Height;
        }

        internal void Cancel()
        {
            if (Captured)
            {
                Captured = false;
                tail = true;
                ConsumeLeft = true;
            }
            ConsumeWheel = false;
        }
    }
}
