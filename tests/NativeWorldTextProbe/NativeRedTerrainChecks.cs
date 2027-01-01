using System;
using System.Collections.Generic;
using System.Linq;
using JueMingR.Features.Blueprint;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeBlueprintBuildChecks
    {
        // Compare actual changed cells, including order, against the same character
        // holding Mouse1. The physical cursor points beyond the work face, so the
        // reference can only mine it via native smart targeting. Compare from
        // frame zero, including first use and animation restarts.
        private static void RedTerrainCadence(object context, object host, object tools, object input)
        {
            foreach (int item in new[] { ItemID.ShroomiteDiggingClaw, ItemID.SolarFlarePickaxe,
                ItemID.LunarHamaxeStardust, ItemID.LunarHamaxeSolar })
            {
                bool wall = item == ItemID.LunarHamaxeStardust || item == ItemID.LunarHamaxeSolar;
                void Arrange()
                {
                    for (int x = 42; x <= 44; x++)
                    for (int y = 40; y <= 42; y++)
                        if (wall) Main.tile[x, y].wall = WallID.DirtUnsafe;
                        else NativeToolsChecks.Tile(x, y, (x+y)%2 == 0 ? TileID.Dirt : TileID.Mud);
                }
                int normal = RedTerrainCompare(context, host, tools, input, item, wall, Arrange);
                if (item == ItemID.ShroomiteDiggingClaw)
                {
                    // Let Player.Update calculate the mining potion multiplier.
                    // The test never sets pickSpeed, itemTime or toolTime.
                    try
                    {
                        int boosted = RedTerrainCompare(context, host, tools, input, item, false, () =>
                        {
                            Arrange();
                            Main.LocalPlayer.AddBuff(BuffID.Mining, 3600);
                        });
                        Require(boosted < normal, "native mining potion must actually shorten the hit sequence");
                    }
                    finally { Main.LocalPlayer.ClearBuff(BuffID.Mining); }
                    // Both faces are in reach. Reverse the mouse direction
                    // during cooldown, after the previous hit's successor could
                    // have been selected. The next strike uses the new input.
                    RedTerrainCompare(context, host, tools, input, item, false, () =>
                    {
                        for (int x = 72; x <= 79; x++)
                        for (int y = 40; y <= 42; y++)
                            if (x < 75 || x > 76) NativeToolsChecks.Tile(x, y, TileID.Dirt);
                    }, turn: true);
                }
            }
        }

        private static int RedTerrainCompare(object context, object host, object tools, object input,
            int item, bool wall, Action arrange, bool turn = false)
        {
            bool mouse = Main.SmartCursorWanted_Mouse, pad = Main.SmartCursorWanted_GamePad;
            try
            {
                var reference = RedTerrainHits(context, host, tools, input, item, wall, arrange, false, false, turn);
                Require(reference.Count == (turn ? 18 : 9) && reference[0].Frame == 0, "native smart cursor consumes the first use");
                if (turn) Require(reference[0].Cell >= 9 && reference[1].Cell < 9,
                    "native smart cursor reverses at the next strike");
                foreach (bool empty in new[] { false, true })
                {
                    var actual = RedTerrainHits(context, host, tools, input, item, wall, arrange, true, empty, turn);
                    Require(actual.SequenceEqual(reference),
                        $"continuous red tool must follow every original smart cursor hit, item={item}, empty={empty}");
                }
                return reference[reference.Count-1].Frame;
            }
            finally
            {
                Main.SmartCursorWanted_Mouse = mouse;
                Main.SmartCursorWanted_GamePad = pad;
            }
        }

        private static List<(int Frame, int Cell)> RedTerrainHits(object context, object host, object tools, object input,
            int item, bool wall, Action arrange, bool automatic, bool empty, bool turn = false)
        {
            var p = Reset(context, host, tools, input);
            p.inventory[0].SetDefaults(ItemID.Gel);
            p.inventory[12].SetDefaults(item);
            Main.SmartCursorWanted_Mouse = true;
            Main.SmartCursorWanted_GamePad = false;
            var map = (RedRegionMap)Get(host, "redMap");
            Until(context, input, () => (bool)Get(host, "RedSceneReady"));
            Require(map.Regions.Count == 0, "fresh region for native comparison");
            if (turn)
            {
                p.position.X = 75 * 16;
                Main.screenPosition.X += 35 * 16;
            }
            arrange();
            var hits = new List<(int Frame, int Cell)>();
            var cleared = new bool[turn ? 18 : 9];
            int X(int i) => (turn ? (i < 9 ? 72 : 77) : 42) + i%3;
            int Y(int i) => 40 + (i%9)/3;
            for (int i = 0; i < cleared.Length; i++)
            {
                var t = Main.tile[X(i), Y(i)];
                Require(wall ? t.wall != 0 && !t.active() : t.active(), "complete work face before measuring");
            }
            try
            {
                if (automatic)
                {
                    NativeQuickItemChecks.Sample(input, Array.Empty<Keys>());
                    Call(host, "ToggleRed");
                    int left = X(0), right = X(cleared.Length-1);
                    Call(host, "AcceptRedPointer", true, false, left, 40, 200, 160);
                    Call(host, "AcceptRedPointer", false, true, right, 42, 200, 160);
                    Call(host, "CommitRed");
                    Require(map.Regions.Count == 1 && map.Regions[0].Area == 3*(right-left+1), "real red work face");
                    Call(host, "SetAutoDemolish", true);
                }
                else
                {
                    p.selectedItemState.Select(12);
                    Step(context, input);
                }
                for (int frame = 0; frame < 200 && hits.Count < cleared.Length; frame++)
                {
                    int aim = turn && (frame+2)%8 < 4 ? 90 : 56;
                    NativeToolExecutionChecks.Sample(context, input, new Vector2(aim*16+8, 41*16+8), !automatic);
                    NativeQuickItemChecks.BeginWorldStep();
                    p.Update(0);
                    Call(context, "UpdateRuntime");
                    constructionInputTail();
                    if (empty) NativeToolExecutionChecks.Outer(context, input, 1 + frame%2);
                    for (int i = 0; i < cleared.Length; i++)
                    {
                        var t = Main.tile[X(i), Y(i)];
                        if (cleared[i] || (wall ? t.wall != 0 : t.active())) continue;
                        Require(automatic || Main.SmartCursorShowing && Player.tileTargetX == X(i) &&
                            Player.tileTargetY == Y(i), "original smart target accounts for the changed cell");
                        cleared[i] = true;
                        hits.Add((frame, i));
                    }
                }
                Console.WriteLine($"RedTerrain item={item} auto={automatic} empty={empty} turn={turn} pickSpeed={p.pickSpeed} frame@cell=" +
                    string.Join(",", hits.Select(hit => hit.Frame + "@" + hit.Cell)));
                return hits;
            }
            finally
            {
                NativeQuickItemChecks.Sample(input, Array.Empty<Keys>());
                Call(host, "SetAutoDemolish", false);
                if (map.Regions.Count != 0) Call(host, "RetireRedRegion", map.Regions[0]);
                for (int i = 0; i < 40; i++) Step(context, input);
            }
        }
    }
}
