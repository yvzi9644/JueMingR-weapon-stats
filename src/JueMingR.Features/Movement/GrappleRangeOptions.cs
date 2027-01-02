using System;

namespace JueMingR.Features.Movement
{
    public sealed class GrappleRangeOptions : IEquatable<GrappleRangeOptions>
    {
        public const int MinOpacity = 10, MaxOpacity = 100, MinAngle = 20, MaxAngle = 90, DefaultRgb = 0xC5F4FC;
        public bool Enabled { get; }
        public bool ArcOnly { get; }
        // Only the full ring owns this preference. Arc mode temporarily forces
        // emphasis without changing it. Angle is the whole arc, in degrees.
        public bool Emphasize { get; }
        public bool EmphasisActive => ArcOnly || Emphasize;
        public int Opacity { get; }
        public int Angle { get; }
        public int Rgb { get; }

        public GrappleRangeOptions(bool enabled = false, bool arcOnly = false, bool emphasize = true,
            int opacity = 55, int angle = 25, int rgb = DefaultRgb)
        {
            if (opacity < MinOpacity || opacity > MaxOpacity) throw new ArgumentOutOfRangeException(nameof(opacity));
            if (angle < MinAngle || angle > MaxAngle) throw new ArgumentOutOfRangeException(nameof(angle));
            if (rgb < 0 || rgb > 0xffffff) throw new ArgumentOutOfRangeException(nameof(rgb));
            Enabled = enabled; ArcOnly = arcOnly; Emphasize = emphasize;
            Opacity = opacity; Angle = angle; Rgb = rgb;
        }

        public GrappleRangeOptions WithEnabled(bool value) => value == Enabled ? this : new GrappleRangeOptions(value, ArcOnly, Emphasize, Opacity, Angle, Rgb);
        public GrappleRangeOptions WithArcOnly(bool value) => new GrappleRangeOptions(Enabled, value, Emphasize, Opacity, Angle, Rgb);
        public GrappleRangeOptions WithEmphasize(bool value) => new GrappleRangeOptions(Enabled, ArcOnly, value, Opacity, Angle, Rgb);
        public GrappleRangeOptions WithOpacity(int value) => new GrappleRangeOptions(Enabled, ArcOnly, Emphasize, value, Angle, Rgb);
        public GrappleRangeOptions WithAngle(int value) => new GrappleRangeOptions(Enabled, ArcOnly, Emphasize, Opacity, value, Rgb);
        public GrappleRangeOptions WithRgb(int value) => new GrappleRangeOptions(Enabled, ArcOnly, Emphasize, Opacity, Angle, value);

        public bool Equals(GrappleRangeOptions other) => other != null && Enabled == other.Enabled && ArcOnly == other.ArcOnly &&
            Emphasize == other.Emphasize && Opacity == other.Opacity && Angle == other.Angle && Rgb == other.Rgb;
        public override bool Equals(object other) => Equals(other as GrappleRangeOptions);
        public override int GetHashCode() => Rgb ^ (Angle << 16) ^ (Opacity << 8) ^ (ArcOnly ? 4 : 0) ^ (Emphasize ? 2 : 0) ^ (Enabled ? 1 : 0);
    }
}
