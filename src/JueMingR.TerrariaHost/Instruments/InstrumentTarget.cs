using System;
using JueMingR.Features.Instruments;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Instruments
{
    // Only choose cursor positions reachable through the original integer
    // mouse conversion. A song stores pitch, never imported screen pixels.
    internal static class InstrumentTarget
    {
        private static readonly Vector2[] rays = CreateRays();

        private static Vector2[] CreateRays()
        {
            var result = new Vector2[24];
            for (int i = 0; i < result.Length; i++)
            {
                double a = i * Math.PI * 2 / result.Length;
                result[i] = new Vector2((float)Math.Cos(a), (float)Math.Sin(a));
            }
            return result;
        }

        internal static bool TryFind(InstrumentFrame frame, InstrumentEvent action, out Vector2 point, out InstrumentPitch pitch)
        {
            point = default(Vector2);
            pitch = default(InstrumentPitch);
            var player = frame.Owner;
            int type = frame.ItemType;
            bool magic = type == 494;
            int count = InstrumentPitch.Count(type, frame.Notes);
            if (magic ? !(action.Pitch >= -1f && action.Pitch <= 1f) : (uint)action.Index >= count) return false;
            float desired = magic ? (action.Pitch + 1f) / 3.5f
                : count == 6 || count == 10 ? (action.Index + .5f) / count
                : action.Index / (2f * frame.Notes);
            float zoom = Main.GameViewMatrix.RenderZoom.X;
            if (!(zoom > 0f) || float.IsInfinity(zoom)) return false;
            Vector2 camera = Main.screenPosition;
            Vector2 half = new Vector2(Main.screenWidth, Main.screenHeight) * .5f;
            Vector2 center = camera + half;
            var origin = frame.PitchOrigin;
            var mouseCenter = origin - camera;
            if (magic && player.gravDir == -1f) mouseCenter.Y = Main.screenHeight - mouseCenter.Y;
            float error = float.MaxValue;
            // Prefer the band centre. A partly visible band can also be
            // reached near either edge. The native calculation is authoritative.
            int passes = magic ? 1 : 3;
            for (int pass = 0; pass < passes; pass++)
            {
                float ratio = pass == 0 ? desired :
                    desired * .2f + .8f * InstrumentPitch.Boundary(type, frame.Notes, action.Index + pass - 1);
                for (int i = 0; i < rays.Length; i++)
                {
                    Vector2 target = mouseCenter + rays[i] * (frame.Radius * ratio);
                    Vector2 raw = half + (target - half) * zoom;
                    int screenX = (int)Math.Round(raw.X), screenY = (int)Math.Round(raw.Y);
                    if ((uint)screenX >= Main.screenWidth || (uint)screenY >= Main.screenHeight) continue;
                    var converted = center - camera + ((camera + new Vector2(screenX, screenY)) - center) * (1f / zoom);
                    int x = (int)converted.X, y = (int)converted.Y;
                    Vector2 candidate = camera + new Vector2(x, y);
                    // CombatCursorScope truncates after subtracting camera.
                    // Include that last conversion in the proof of this point.
                    x = (int)(candidate.X - camera.X);
                    y = (int)(candidate.Y - camera.Y);
                    float worldY = player.gravDir == -1f ? camera.Y + Main.screenHeight - y : camera.Y + y;
                    float dx = camera.X + x - origin.X;
                    float dy = (magic ? worldY : camera.Y + y) - origin.Y;
                    float r = (float)Math.Sqrt(dx * dx + dy * dy) / frame.Radius;
                    var actual = InstrumentPitch.Evaluate(type, frame.Notes, r);
                    if (!magic && actual.Index != action.Index) continue;
                    if (type == 1305)
                    {
                        int tileX = Math.Max(5, Math.Min(Main.maxTilesX - 5, (int)((camera.X + x) / 16f)));
                        int tileY = Math.Max(5, Math.Min(Main.maxTilesY - 5, (int)(worldY / 16f)));
                        if (!InstrumentAxeSafety.CanTarget(player, frame.Item, tileX, tileY)) continue;
                    }
                    float difference = magic ? Math.Abs(actual.Value - action.Pitch) : Math.Abs(actual.Ratio - desired);
                    if (difference >= error) continue;
                    error = difference;
                    point = candidate;
                    pitch = actual;
                    if (difference < .00001f) return true;
                }
                if (error < float.MaxValue) break;
            }
            return magic ? error <= 3.5f * (1.5f + 1f / zoom) / frame.Radius : error < float.MaxValue;
        }
    }
}
