using System;
using System.Reflection;
using JueMingR.Features.Instruments;
using Microsoft.Xna.Framework;
using Terraria;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeInstrumentAxeChecks
    {
        internal static void Run(object context, InstrumentSong fixture)
        {
            var performer = Get(Get(context, "InstrumentLibrary"), "Player");
            var p = NativeToolExecutionChecks.Reset(context, Get(context, "Tools"), Get(context, "Input"), 1305, 0, 0);
            p.releaseUseItem = true;
            p.delayUseItem = p.mouseInterface = false;
            Main.blockMouse = Main.playerInventory = false;
            Step(context);
            bool cut = Main.tileCut[3];
            try
            {
                Main.tileCut[3] = true;
                CheckGeometry(context, p);

                // The CPU fixture supplies a 24px item frame. This plant is
                // in the early melee arc, independently of the cursor tile.
                NativeToolsChecks.Tile(40, 39, 3);
                Require((bool)Call(performer, "Start", "fixture", "测试", fixture), "start axe safety fixture");
                Main.mouseLeftRelease = true;
                for (int i = 0; i < 4 && (bool)Get(performer, "Playing"); i++) Step(context);
                Require(!(bool)Get(performer, "Playing") && (double)Get(performer, "Progress") == 0 &&
                    p.itemAnimation == 0 && Main.tile[40, 39].active() &&
                    (string)Get(performer, "Reason") == "吉他斧可能破坏周围物块", "axe refuses a hazardous arc before starting");

                Main.tile[40, 39].ClearEverything();
                Call(performer, "Resume");
                Main.mouseLeftRelease = true;
                for (int i = 0; i < 4 && p.itemAnimation == 0; i++) Step(context);
                Require(p.itemAnimation > 1 && (double)Get(performer, "Progress") > 0 &&
                    Main.mouseX == NativeCombatCadenceChecks.ManualMouseX && Main.mouseY == NativeCombatCadenceChecks.ManualMouseY &&
                    !Main.mouseLeft, "safe native axe use returns cursor " + GetOptional(performer, "Reason"));
                NativeToolsChecks.Tile(40, 39, 3);
                Step(context);
                Require(!(bool)Get(performer, "Playing") && Main.tile[40, 39].active() &&
                    (string)Get(performer, "Reason") == "吉他斧可能破坏周围物块", "a new plant during the actual swing prevents the cut");
                Call(performer, "Stop");
                Step(context);
                Require(Main.tile[40, 39].active() && Call(performer, "Axe", p, p.HeldItem) != null,
                    "stopping the song preserves the remaining owned axe sweep");
                Main.tile[40, 39].ClearEverything();
                for (int i = 0; i < 40 && (p.itemAnimation > 0 || p.itemTime > 0); i++) Step(context);
                Step(context);
                Main.mouseLeftRelease = true;
                NativeCombatCadenceChecks.Step(context, true, false, 0);
                Require(p.itemAnimation > 0 && Call(performer, "Axe", p, p.HeldItem) == null,
                    "the next manual axe swing belongs exclusively to the player");
                Step(context);
            }
            finally
            {
                Call(performer, "Stop");
                Main.tileCut[3] = cut;
                Main.tile[40, 39].ClearEverything();
                Main.tile[40, 40].ClearEverything();
                Main.tile[41, 40].ClearEverything();
                Main.tile[70, 40].ClearEverything();
            }
        }

        private static void CheckGeometry(object context, Player p)
        {
            Type safety = context.GetType().Assembly.GetType("JueMingR.TerrariaHost.Instruments.InstrumentAxeSafety", true);
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var target = safety.GetMethod("CanTarget", flags);
            var cut = safety.GetMethod("CanCut", flags);
            var swing = safety.GetMethod("CanSwing", flags);
            var item = p.HeldItem;
            bool Safe(int x, int y) => (bool)target.Invoke(null, new object[] { p, item, x, y });
            Require(Safe(40, 40) && !Safe(-1, 40), "axe checks explicit coordinates and world edges");
            Main.tile[41, 40].wall = 1;
            Require(!Safe(40, 40), "an empty foreground can redirect the hammer to an adjacent wall");
            Main.tile[41, 40].ClearEverything();
            Main.tile[70, 40].wall = 1;
            Require(Safe(70, 40), "out-of-reach wall cannot be hammered");
            NativeToolsChecks.Tile(40, 40, 5);
            Require(!Safe(40, 40), "in-reach tree");
            NativeToolsChecks.Tile(40, 40, 1);
            Require(!Safe(40, 40), "in-reach block can change shape");
            NativeToolsChecks.Tile(40, 40, 3);
            var box = new Rectangle(39 * 16, 39 * 16, 16, 16);
            var ignore = new bool[Main.tileCut.Length];
            var args = new object[] { p, item, box, ignore, false };
            Require(!(bool)cut.Invoke(null, args), "native cut includes the exact bottom right boundary");
            Main.tile[40, 40].active(false);
            int mode = Main.netMode;
            try
            {
                Main.netMode = 1;
                Require(Main.tile[40, 40].type == 3 && !(bool)cut.Invoke(null, args),
                    "client cannot request a cut on stale grass in an inactive tile");
            }
            finally { Main.netMode = mode; Main.tile[40, 40].active(true); }
            ignore[3] = true;
            Require((bool)cut.Invoke(null, args), "respect native tile cut exceptions");
            Main.tile[40, 40].ClearEverything();
            int facing = p.direction;
            var hand = p.itemLocation;
            Require((bool)swing.Invoke(null, new object[] { p, item }) && p.itemAnimation == 0 &&
                p.direction == facing && p.itemLocation == hand, "preflight preserves the live pose");
        }

        private static void Step(object context) { NativeCombatCadenceChecks.Step(context, false, false, 0); }
    }
}
