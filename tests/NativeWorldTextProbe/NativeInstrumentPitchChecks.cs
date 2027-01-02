using System;
using System.Reflection;
using HarmonyLib;
using JueMingR.Features.Instruments;
using Microsoft.Xna.Framework;
using Terraria;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    // The isolated processing context already owns a real player session and
    // native hooks. Sound stays muted. These assertions identify calls, never
    // acoustic output, OS input delivery or network acceptance.
    internal static class NativeInstrumentPitchChecks
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        internal static void Run(object context)
        {
            NativeInstrumentGuideChecks.Run(context);
            Boundaries();
            var guide = Get(context, "Guide");
            var strikes = Get(guide, "Strikes");
            Require(GetOptional(strikes, "Failure") == null, "native instrument outlet patch installed");
            var read = guide.GetType().Assembly.GetType("JueMingR.TerrariaHost.Instruments.InstrumentFrame", true).GetMethod("TryRead", All);
            var p = Main.LocalPlayer;
            var previous = p.HeldItem;
            var screen = Main.screenPosition;
            var zoom = Main.GameViewMatrix.Zoom;
            var position = p.position;
            var gravity = p.gravDir;
            var rotation = p.fullRotation;
            var offset = p.gfxOffY;
            int x = Main.mouseX, y = Main.mouseY, animation = p.itemAnimation, maximum = p.itemAnimationMax, time = p.itemTime;
            bool left = Main.mouseLeft, right = Main.mouseRight, leftEdge = Main.mouseLeftRelease, rightEdge = Main.mouseRightRelease, ui = p.mouseInterface;
            try
            {
                Main.GameViewMatrix.Zoom = Vector2.One;
                p.Center = new Vector2(648, 648);
                Main.screenPosition = p.Center - new Vector2(480, 320);
                Main.mouseX = 672;
                Main.mouseY = 320;
                Main.mouseLeft = Main.mouseLeftRelease = true;
                Main.mouseRight = Main.mouseRightRelease = false;
                p.gravDir = 1;
                p.mouseInterface = false;
                p.inventory[p.selectedItem] = new Item();
                Hold(p, 508);
                var frame = Read(read, p);
                Call(p, "ItemCheck_PlayInstruments", p.HeldItem);
                Require(!Struck(strikes, frame), "disabled preview never stores a real native harp use");
                NativeQuickItemChecks.Until(() => { Call(guide, "Poll"); return (bool)Get(guide, "ControlsEnabled"); });
                Require((bool)Call(guide, "SetEnabled", true) && (bool)Get(guide, "GuideEnabled"), "enable instrument guide");
                foreach (int type in new[] { 507, 508, 1305, 4057, 4372, 4715 })
                {
                    Call(strikes, "Clear");
                    Hold(p, type);
                    frame = Read(read, p);
                    p.itemTime = 1;
                    p.mouseInterface = true;
                    Call(p, "ItemCheck_PlayInstruments", p.HeldItem);
                    Require(!Struck(strikes, frame), "cooldown / mouse interface cannot confirm " + type);
                    p.itemTime = 0;
                    p.mouseInterface = false;
                    Main.mouseLeftRelease = type != 4715; // Sparkle can use the animation-start branch.
                    Call(p, "ItemCheck_PlayInstruments", p.HeldItem);
                    var pitch = (InstrumentPitch)Get(frame, "Pitch");
                    Require(Struck(strikes, frame) && Math.Abs(p.musicDist - pitch.Ratio) < .00001f &&
                        (type > 1305 ? pitch.Index == 3 : pitch.Value == Main.musicPitch),
                        "native consumer and resolved pitch/range agree " + type);
                }
                p.inventory[p.selectedItem] = p.HeldItem.Clone();
                Require(!Struck(strikes, Read(read, p)), "replacing a held item cannot inherit its strike");
                Hold(p, 4673);
                Main.mouseLeft = false;
                Main.mouseRight = Main.mouseRightRelease = true;
                var tile = Main.tile[40, 40];
                ushort oldType = tile.type;
                try
                {
                    tile.type = 0;
                    Call(p, "ItemCheck_PlayInstruments", p.HeldItem);
                    frame = Read(read, p);
                    Require(!(bool)Get(frame, "DrumReady") && !Struck(strikes, frame), "drumsticks without a centre drum set");
                    tile.type = 486;
                    Call(p, "ItemCheck_PlayInstruments", p.HeldItem);
                    frame = Read(read, p);
                    Require((bool)Get(frame, "DrumReady") && Struck(strikes, frame), "right edge on exact native drum tile");
                }
                finally { tile.type = oldType; }
                Main.mouseRight = false;
                Hold(p, 508);
                Main.GameViewMatrix.Zoom = new Vector2(2f);
                Require(((InstrumentPitch)Get(Read(read, p), "Pitch")).Index == 12, "fixed 192 world pixels saturate at double zoom");
                Main.mouseX = 576;
                Require(((InstrumentPitch)Get(Read(read, p), "Pitch")).Index == 7, "fixed 192 screen pixels stay in the same register");
                Main.GameViewMatrix.Zoom = Vector2.One;
                p.gravDir = -1;
                Main.screenPosition.Y += 80;
                Main.mouseY = 240;
                Main.mouseX = 480;
                Require(((InstrumentPitch)Get(Read(read, p), "Pitch")).Index == 0, "ordinary harp uses unflipped Y off centre");
                Hold(p, 494);
                p.fullRotation = .3f;
                p.gfxOffY = 3;
                Magic(guide, strikes, read, p);
                Require(GetOptional(strikes, "Failure") == null, "instrument observation survives native actions");
            }
            finally
            {
                p.inventory[p.selectedItem] = previous;
                p.position = position; p.gravDir = gravity; p.fullRotation = rotation; p.gfxOffY = offset;
                p.itemTime = time; p.itemAnimation = animation; p.itemAnimationMax = maximum; p.mouseInterface = ui;
                Main.mouseX = x; Main.mouseY = y; Main.screenPosition = screen; Main.GameViewMatrix.Zoom = zoom;
                Main.mouseLeft = left; Main.mouseRight = right; Main.mouseLeftRelease = leftEdge; Main.mouseRightRelease = rightEdge;
                Call(guide, "SetEnabled", false);
            }
            Console.WriteLine("PASS instrument pitch: eight native consumers, radial ties, zoom, gravity, attack cursor, note AI, UI/cooldown and replacement.");
        }

        private static void Magic(object guide, object strikes, MethodInfo read, Player p)
        {
            Call(strikes, "Clear");
            var cursor = guide.GetType().Assembly.GetType("JueMingR.TerrariaHost.Combat.CombatCursorScope", true);
            var lease = cursor.GetMethod("Begin", All).Invoke(null, new object[] { p.Center + new Vector2(87, 24), true });
            int slot = Projectile.GetNextSlot();
            object frame;
            try
            {
                frame = Read(read, p);
                Require((Vector2)Get(frame, "Origin") == p.RotatedRelativePoint(p.MountedCenter),
                    "magic harp projects from rotated mounted centre");
                Call(p, "ItemCheck_Shoot", p.whoAmI, p.HeldItem, 42, true);
            }
            finally { Call(lease, "End"); }
            var note = Main.projectile[slot];
            try
            {
                Require(note.active && note.type >= 76 && note.type <= 78 &&
                    Math.Abs(note.ai[0] - ((InstrumentPitch)Get(frame, "Pitch")).Value) < .00001f &&
                    !Struck(strikes, frame), "shoot alone produces a matched note, no early confirmation");
                var current = Read(read, p);
                Require((Vector2)Get(current, "Mouse") != (Vector2)Get(frame, "Mouse"), "restored physical mouse differs from borrowed point");
                note.AI();
                object[] values = { current, null };
                Require(note.soundDelay == -1 && (bool)Call(strikes, "TryRead", values) &&
                    (Vector2)Get(values[1], "Mouse") == (Vector2)Get(frame, "Mouse"), "matching first note AI confirms original assisted point");
                Call(strikes, "Clear");
                note.AI();
                Require(!Struck(strikes, current), "later note AI cannot renew a previous strike");
            }
            finally { note.active = false; }
        }

        private static void Hold(Player p, int type)
        {
            p.HeldItem.SetDefaults(type);
            p.itemAnimation = 11; p.itemAnimationMax = 12; p.itemTime = 0;
        }

        private static object Read(MethodInfo read, Player p)
        {
            object[] args = { p, null };
            Require((bool)read.Invoke(null, args), "supported native held item " + p.HeldItem.type);
            return args[1];
        }

        private static bool Struck(object strikes, object frame)
        {
            return (bool)Call(strikes, "TryRead", frame, null);
        }

        private static int sound;
        private static bool Capture(int __0) { sound = __0; return false; }

        private static void Boundaries()
        {
            foreach (int type in new[] { 507, 508, 1305 })
            {
                Require(InstrumentPitch.Count(type, 6) == 13 && InstrumentPitch.Evaluate(type, 6, 0).Index == 0 &&
                    InstrumentPitch.Evaluate(type, 6, 2).Index == 12, "pitched endpoints");
                Require(InstrumentPitch.Evaluate(type, 6, .125f).Index == 2 &&
                    InstrumentPitch.Evaluate(type, 6, .125f - .00001f).Index == 1 &&
                    InstrumentPitch.Evaluate(type, 6, .125f + .00001f).Index == 2 &&
                    InstrumentPitch.Evaluate(type, 6, .875f).Index == 10, "native half ties round to even");
            }
            // x86 can retain excess precision in the product. Check the
            // actual native consumer at the rounded edge and on both sides.
            var patch = new Harmony("JueMingR.Tests.InstrumentEdges");
            var outlet = AccessTools.Method(typeof(Terraria.Audio.SoundEngine), "PlaySound",
                new[] { typeof(int), typeof(Vector2), typeof(int), typeof(float) });
            patch.Patch(outlet, prefix: new HarmonyMethod(typeof(NativeInstrumentPitchChecks), nameof(Capture)));
            try
            {
                foreach (int type in new[] { 4057, 4372, 4715, 4673 })
                {
                    int[] sounds = type == 4673 ? new[] { 60, 55, 56, 54, 61, 62, 57, 53, 58, 59 } : new[] { 50, 52, 51, 47, 48, 49 };
                    for (int i = 1; i < sounds.Length; i++)
                    {
                        float edge = InstrumentPitch.Boundary(type, 6, i);
                        Require(Math.Abs(edge - (double)i / sounds.Length) < 1e-7, "native radial division");
                        foreach (float point in new[] { edge - .00001f, edge, edge + .00001f })
                        {
                            sound = 0;
                            if (type == 4673) Main.LocalPlayer.PlayDrums(point);
                            else Main.LocalPlayer.PlayGuitarChord(point);
                            int index = InstrumentPitch.Evaluate(type, 6, point).Index;
                            Require(sounds[index] == sound, "native edge " + type + "/" + i + " at " + point.ToString("R") +
                                " expected sound " + sound + " got " + sounds[index]);
                        }
                    }
                }
            }
            finally { patch.Unpatch(outlet, HarmonyPatchType.All, patch.Id); }
            Require(InstrumentPitch.Evaluate(494, 6, 0).Value == -1 && InstrumentPitch.Evaluate(494, 6, 4f / 7f).Value == 1 &&
                InstrumentPitch.Evaluate(494, 6, .25f).Value == -.125f && InstrumentPitch.Evaluate(494, 6, 1).Value == 1 &&
                InstrumentPitch.Count(1, 6) == 0, "continuous unsnapped pitch, saturation and unrelated tool exclusion");
        }
    }
}
