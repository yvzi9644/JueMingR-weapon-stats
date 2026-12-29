using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ObjectData;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private static void Construction(object host, object profiles, Player human)
        {
            var field = NavigationType(host.GetType().Assembly, "CompanionZones").GetField("current", ReflectionMembers);
            NativeQuickItemChecks.Until(() => { Call(host, "Update", 0UL); return (bool)Get(field.GetValue(null), "Ready"); });
            var saved = field.GetValue(null);
            try
            {
                if (!(bool)typeof(TileObjectData).GetField("readOnlyData", ReflectionMembers).GetValue(null)) TileObjectData.Initialize();
                bool all = Footing(host, profiles, human, ItemID.WoodPlatform, 8, 1);
                all &= Footing(host, profiles, human, ItemID.StoneBlock, 8, -1);
                all &= Footing(host, profiles, human, ItemID.DirtBlock, 9, 1);
                all &= Footing(host, profiles, human, ItemID.DirtBlock, 9, 1, "rope-zone");
                all &= Footing(host, profiles, human, ItemID.StoneBlock, 10, -1, "rope-height");
                all &= Footing(host, profiles, human, ItemID.Rope, 8, -1);
                all &= Footing(host, profiles, human, ItemID.WoodPlatform, 10, -1, "irregular");
                all &= Footing(host, profiles, human, ItemID.Rope, 7, -1, "hop");
                foreach (string kind in new[] { "off", "Build", "Move", "wire", "house", "favorite", "unknown", "Interact" })
                    all &= Footing(host, profiles, human, kind == "Interact" ? ItemID.Rope : ItemID.WoodPlatform, 8, 1, kind);
                Require(all, "a genuine companion spends one item, uses the placed step and reaches the owner");
            }
            finally { field.SetValue(null, saved); }
        }

        private static bool Footing(object host, object profiles, Player human, int item, int rise, int side, string kind = "")
        {
            const int floor = 96, slot = 18;
            int top = floor - rise, x = 80 - side;
            bool alternate = kind == "rope-zone" || kind == "rope-height";
            bool construct = kind == "" || kind == "irregular" || alternate;
            string zone = kind == "Build" || kind == "Move" || kind == "Interact" ? kind : "None";
            int target = item == ItemID.Rope ? floor - 8 : floor - rise / 2;
            if (kind == "rope-zone") PublishZone(host, x, floor - 8, x, floor - 8, "Interact", false);
            else PublishZone(host, x, target, x, target, zone, kind == "off");
            using (var run = new Scenario(host, profiles, human, $"st{item}-{rise}-{kind}", RoomX(80 - 6 * side), floor, () =>
            {
                Fill(15, 145, floor, TileID.Stone);
                for (int y = top; y < floor; y++) Fill(side > 0 ? 80 : 15, side > 0 ? 145 : 80, y, TileID.Stone);
                if (kind == "irregular")
                {
                    Fill(79, 80, top, TileID.Grass);
                    Fill(76, 77, top - 1, TileID.Dirt);
                    Main.tile[79, top + 3].active(false);
                    Main.tile[78, top + 4].active(false);
                }
                if (kind == "house") Main.tile[x - 3, floor - 1].wall = WallID.Wood;
                if (kind == "wire") Main.tile[x + 2, floor - 1].wire3(true);
                if (kind == "unknown") Main.tile[x + 5, floor + 1] = null;
            }))
            {
                var body = run.Body;
                var state = Get(run.Actor, "Mobility");
                var nav = Navigator(run.Actor);
                body.inventory[slot] = new Item(item) { stack = 4, favorited = kind == "favorite" };
                if (alternate) body.inventory[slot - 1] = new Item(ItemID.Rope) { stack = 6 };
                if (item == ItemID.Rope && kind == "") body.inventory[slot - 1] = new Item(ItemID.DirtBlock) { stack = 6 };
                int type = body.inventory[slot].createTile, selected = body.selectedItem;
                human.Bottom = new Vector2(RoomX(80 + 16 * side), top * 16);
                bool confirmed = false, used = false;
                int settled = 0, peak = 0, spent = -1, tick = 0;
                for (; tick < 675 && settled < 12; tick++)
                {
                    run.StepOwner(Vector2.Zero);
                    int reads = Convert.ToInt32(GetOptional(nav, "ConstructionCells"));
                    peak = Math.Max(peak, reads);
                    if (Get(state, "Action").ToString() == "PlaceStep" && Get(state, "Result").ToString() == "Completed") confirmed = true;
                    if (spent < 0 && body.inventory[slot].stack != 4) spent = tick;
                    for (int y = floor - 8; y < floor; y++)
                        if (Main.tile[x,y].active() && Main.tile[x,y].type == type &&
                            (item == ItemID.Rope ? body.pulley : OnFloor(body, y))) used = true;
                    settled = OnFloor(body, top) && Math.Abs(body.Center.X - human.Center.X) <= 48 ? settled + 1 : 0;
                    if ((int)Get(nav, "routeJobId") >= 0) System.Threading.Thread.Sleep(1);
                }
                Console.WriteLine($"STEP {kind} item={item} rise={rise} side={side} spent={spent} stack={body.inventory[slot].stack} " +
                    $"used={used} confirmed={confirmed} peak={peak} settled={settled} feet={body.Bottom} query={Get(nav, "QueryStatus")} " +
                    $"action={Get(state,"Action")} result={Get(state,"Result")} selection={body.selectedItem}/{selected}");
                // Five entry columns plus at most 11 x 18 cells per check:
                // proposal, bind, ItemCheck and the actual placement gate.
                if (peak > 5 + 4 * 11 * 18 || body.selectedItem != selected) return false;
                if (!construct) return !confirmed && spent < 0 && !Main.tile[x, target].active() &&
                    (kind != "off" && kind != "favorite" || peak == 0) && (kind != "hop" || settled == 12);
                if (confirmed && kind == "" && item == ItemID.StoneBlock) CheckStepPacketIdentity(host, run.Actor, state);
                if (alternate && (body.inventory[slot - 1].stack != 6 || Main.tile[x, floor - 8].active() ||
                    !Main.tile[x, target].active() || Main.tile[x, target].type != type)) return false;
                if (item == ItemID.Rope && kind == "" && body.inventory[slot - 1].stack != 6) return false;
                return peak > 0 && body.inventory[slot].stack == 3 && confirmed && used && settled == 12;
            }
        }

        // Exercise the local send/echo correlation separately from the real
        // single-player placement above. No socket or server is involved.
        private static void CheckStepPacketIdentity(object host, object actor, object state)
        {
            var result = Get(state, "Result");
            var started = Get(state, "Started");
            var cell = ((Vector2)Get(state, "Target")).ToTileCoordinates();
            var packet = new byte[] { 11, 0, MessageID.TileManipulation, 1, 0, 0, 0, 0, (byte)TileID.Stone, 0, 0 };
            BitConverter.GetBytes((short)cell.X).CopyTo(packet, 4);
            BitConverter.GetBytes((short)cell.Y).CopyTo(packet, 6);
            var send = host.GetType().GetMethod("ObserveStepSend", ReflectionMembers);
            void Echo() => Call(host, "ObserveStepEcho", packet, 2, packet.Length - 2);
            try
            {
                Set(state, "Result", Enum.Parse(result.GetType(), "Started"));
                Set(state, "Started", Main.GameUpdateCount);
                Echo();
                Require(!(bool)Get(state, "ConstructionEcho"), "a world update before the companion send cannot confirm it");
                send.Invoke(null, new[] { actor, packet });
                Require((bool)Get(state, "ConstructionSent"), "exact placement maps to the pending action");
                packet[4]++;
                Echo();
                packet[4]--;
                packet[8] = (byte)TileID.Dirt;
                Echo();
                packet[8] = (byte)TileID.Stone;
                packet[3] = 0;
                Echo();
                Require(!(bool)Get(state, "ConstructionEcho"), "other coordinates, materials or edits do not confirm placement");
                packet[3] = 1;
                Echo();
                Require((bool)Get(state, "ConstructionEcho"), "the matching post-send world edit confirms only the network leg");
            }
            finally
            {
                Set(state, "Result", result);
                Set(state, "Started", started);
                Set(state, "ConstructionSent", false);
                Set(state, "ConstructionEcho", false);
            }
        }
    }
}
