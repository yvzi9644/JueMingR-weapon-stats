using System;
using JueMingR.Features.Instruments;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Instruments
{
    // Both callers run in the native world mouse domain. The Game interface
    // layer has already applied SetZoom_MouseInWorld and integer truncation.
    internal readonly struct InstrumentFrame
    {
        internal readonly Player Owner;
        internal readonly Item Item;
        internal readonly int Slot, ItemType, Notes;
        internal readonly bool DrumReady;
        internal readonly float Radius;
        internal readonly Vector2 Origin, Mouse, PitchOrigin;
        internal readonly InstrumentPitch Pitch;

        private InstrumentFrame(Player player, Item item, Vector2 origin, Vector2 mouse, float radius)
        {
            Owner = player;
            Item = item;
            Slot = player.selectedItem;
            ItemType = item.type;
            Notes = Player.musicNotes;
            Radius = radius;
            DrumReady = ItemType != 4673 || OnDrumSet(player);
            PitchOrigin = origin;
            float dx = mouse.X - origin.X, dy = mouse.Y - origin.Y;
            Pitch = InstrumentPitch.Evaluate(ItemType, Notes, (float)Math.Sqrt(dx * dx + dy * dy) / radius);

            // WorldRangeView flips all world points for inverted gravity.
            // Only Shoot flips the mouse for pitch. Cancel that presentation
            // flip for the other seven, including an off-centre camera.
            if (player.gravDir == -1f && ItemType != 494)
            {
                origin.Y = Main.screenPosition.Y + Main.screenHeight - (origin.Y - Main.screenPosition.Y);
                mouse.Y = Main.screenPosition.Y + Main.screenHeight - Main.mouseY;
            }
            Origin = origin;
            Mouse = mouse;
        }

        internal static bool OnDrumSet(Player player)
        {
            int x = (int)player.Center.X / 16, y = (int)player.Center.Y / 16;
            return WorldGen.InWorld(x, y) && Main.tile[x, y]?.type == 486;
        }

        internal static bool TryRead(Player player, out InstrumentFrame frame)
        {
            frame = default(InstrumentFrame);
            if (player == null || !player.active || player.dead || player.ghost ||
                player.inventory == null || (uint)player.selectedItem >= player.inventory.Length) return false;
            var item = player.HeldItem;
            if (item == null || item.IsAir || InstrumentPitch.Count(item.type, Player.musicNotes) == 0) return false;

            if (Main.GameViewMatrix == null || Main.Camera == null) return false;
            float radius = Main.Camera.SmallerScaledAxis / 2f;
            if (!(radius > 0f) || float.IsInfinity(radius)) return false;
            bool magic = item.type == 494;
            Vector2 center = magic ? player.RotatedRelativePoint(player.MountedCenter)
                : player.position + new Vector2(player.width * .5f, player.height * .5f);
            Vector2 mouse = Main.screenPosition + new Vector2(Main.mouseX, Main.mouseY);
            if (magic && player.gravDir == -1f)
                mouse.Y = Main.screenPosition.Y + Main.screenHeight - Main.mouseY;
            if (!Finite(center) || !Finite(mouse)) return false;
            frame = new InstrumentFrame(player, item, center, mouse, radius);
            return true;
        }

        private static bool Finite(Vector2 point)
        {
            return Math.Abs(point.X) <= float.MaxValue && Math.Abs(point.Y) <= float.MaxValue;
        }
    }
}
