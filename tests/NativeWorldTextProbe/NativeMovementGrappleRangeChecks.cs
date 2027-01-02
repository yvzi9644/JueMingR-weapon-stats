using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    // CPU coverage of the real selector, projected geometry and preference
    // owner. The native Game batch and final pixels require a graphics pass.
    internal static class NativeMovementGrappleRangeChecks
    {
        internal static void Run(object context)
        {
            var movement = Get(context, "Movement");
            var layer = Get(movement, "rangeLayer");
            var old = Get(movement, "GrappleRange");
            var enabled = Call(old, "WithEnabled", true);
            var disabled = Call(old, "WithEnabled", false);
            var hooks = Main.projHook;
            try
            {
                Main.projHook = (bool[])hooks.Clone();
                foreach (int shot in new[] { 13, 73, 74, 230, 396, 403, 486, 487, 646, 647, 648, 649, 652, 935 })
                {
                    var projectile = new Projectile();
                    projectile.SetDefaults(shot);
                    Main.projHook[shot] = projectile.aiStyle == 7;
                }
                var p = new Player { active = true, position = new Vector2(1200, 900) };
                p.selectedItemState.Select(1); p.selectedItemState.Update();
                var mouse = p.MountedCenter + new Vector2(100, 0);
                // An invalid first slot would fault in the native selector.
                // These paths must not inspect it or even allocate samples.
                p.miscEquips[4] = null;
                var prior = GetOptional(layer, "unit");
                Require(Build(layer, p, disabled, mouse) == null, "off skips selection");
                p.dead = true;
                Require(Build(layer, p, enabled, mouse) == null, "dead skips selection");
                p.dead = false; p.ghost = true;
                Require(Build(layer, p, enabled, mouse) == null && ReferenceEquals(prior, GetOptional(layer, "unit")), "ghost skips selection and sampling");
                p.ghost = false;
                p.miscEquips[4] = Hook(ItemID.GrapplingHook);
                p.inventory[0] = Hook(ItemID.DualHook); p.inventory[1] = Hook(ItemID.StaticHook);
                Require(Radius() == 310.5f, "equipped beats inventory");
                LastSamples(layer, p, enabled, mouse);
                p.miscEquips[4] = new Item();
                Require(Radius() == 449.5f, "first slot beats held static hook");
                p.inventory[0].shoot = 74;
                Require(Radius() == 449.5f, "dual hook alternate head keeps the same range");
                p.inventory[0] = Hook(ItemID.StaticHook); p.inventory[1] = Hook(ItemID.DualHook);
                Require(Radius() == 608, "reorder refreshes without waiting");
                p.inventory[0] = new Item(); p.inventory[1] = new Item(); p.inventory[58] = Hook(ItemID.DualHook);
                Require(Build(layer, p, enabled, mouse) == null, "slot 58 does not keep old ring alive");
                p.inventory[57] = Hook(ItemID.LunarHook);
                Require(Radius() == 558 && p.selectedItem == 1 && !p.controlHook, "slot 57 included, no slot or hook input changes");
                for (int head = 647; head <= 649; head++)
                {
                    p.inventory[57].shoot = head;
                    Require(Radius() == 558, "lunar hook alternate head " + head);
                }
                p.inventory[57] = Hook(ItemID.LunarHook);
                float Radius() => (float)Get(Build(layer, p, enabled, mouse), "Radius");

                // A distinct native MountedCenter without calling Mount.SetMount
                // or borrowing a real player's buff, network or frame state.
                Set(p.mount, "_data", new Mount.MountData { heightBoost = 20, totalFrames = 1, playerYOffsets = new[] { 4 } });
                Set(p.mount, "_active", true);
                Require(p.MountedCenter != p.Center, "mounted test has distinct centers");
                Geometry(layer, p, enabled);
                Projection(layer.GetType().Assembly);
                Thresholds(layer.GetType().Assembly);
                var doc = Get(movement, "preferences");
                // Earlier commands can still complete their background save.
                // Only a new accepted edit advances the revision.
                var revision = (long)Get(Get(doc, "Snapshot"), "Revision");
                Call(movement, "PreviewGrappleRange", Call(enabled, "WithOpacity", 73));
                Require(revision == (long)Get(Get(doc, "Snapshot"), "Revision") && (int)Get(Get(movement, "rangePreview"), "Opacity") == 73,
                    "slider affects presentation without queuing a save");
                Call(movement, "PreviewGrappleRange", (object)null);
                Require(GetOptional(movement, "rangePreview") == null && ReferenceEquals(old, Get(movement, "GrappleRange")), "cancel retires only the draft");
                Console.WriteLine("PASS grapple range: native selection, last latch samples, narrow emphasis, mounted center, bounded dashed arc, inverse gravity, clipping, draft cancellation");
            }
            finally
            {
                Main.projHook = hooks;
                Call(movement, "PreviewGrappleRange", (object)null);
            }
        }

        private static Item Hook(int type)
        {
            var item = new Item();
            item.SetDefaults(type);
            return item;
        }

        private static void LastSamples(object layer, Player p, object style, Vector2 mouse)
        {
            // Independent dry axial samples from Item.SetDefaults and AI_007.
            // The slime head checks 299 and 312, but cannot latch at 325.
            float Radius() => (float)Get(Build(layer, p, style, mouse), "Radius");
            p.miscEquips[4] = Hook(ItemID.AmethystHook);
            Require(Radius() == 310, "exactly 300 remains outbound for one more 10px step");
            p.miscEquips[4] = Hook(ItemID.QueenSlimeHook);
            Require(Radius() == 504, "four 4px substeps each test attachment");
            p.miscEquips[4] = Hook(ItemID.TendonHook);
            Require(Radius() == 495, "15px step with 480 threshold");
            p.miscEquips[4] = Hook(ItemID.ThornHook);
            Require(Radius() == 496, "same threshold but 16px step");
            var slime = Hook(ItemID.SlimeHook);
            p.miscEquips[4] = slime;
            Require(Radius() == 312, "slime hook last latch sample");
            NarrowEmphasis(layer, p, style, mouse);
            slime.shootSpeed = 11.5f;
            Require(Radius() == 310.5f, "same head uses live fractional speed even with unchanged dash count");
            foreach (float speed in new[] { 0f, -1f, float.NaN, float.PositiveInfinity, float.MaxValue, float.Epsilon })
            {
                slime.shootSpeed = speed;
                Require(Build(layer, p, style, mouse) == null, "invalid speed must not reuse an old ring or select inventory");
            }
            slime.shootSpeed = 13;
            Require(Radius() == 312, "valid speed restores the preview immediately");
            slime.shoot = 403;
            Require(Build(layer, p, style, mouse) == null, "no fallback radius for track hook");
        }

        private static void NarrowEmphasis(object layer, Player p, object style, Vector2 mouse)
        {
            var narrow = Call(style, "WithAngle", 20);
            var off = Call(narrow, "WithEmphasize", false);
            var ring = Build(layer, p, narrow, mouse);
            float Width(object shape, int index)
            {
                object[] dash = { index, null, null, null };
                Require((bool)Call(shape, "Dash", dash), "expected a visible facing dash");
                return (float)dash[3];
            }
            // At radius 312 and zoom 1, period 3 is centered at +7.18°.
            int count = (int)Get(ring, "End");
            Require(count == 163 && Width(ring, 3) == 3.5f && Width(ring, count - 3) == 3.5f,
                "the center 15 degrees of a 20 degree arc stay bold across the seam");
            float edge = Width(ring, 4);
            Require(edge > 1 && edge < 3.5f && Width(ring, 5) == 1, "emphasis tapers back to the ordinary stroke");
            Require(Width(Build(layer, p, off, mouse), 0) == 1 &&
                Width(Build(layer, p, Call(off, "WithArcOnly", true), mouse), 0) == 3.5f,
                "only arc mode forces emphasis when the full circle has it off");
        }

        private static object Build(object layer, Player p, object style, Vector2 mouse, float zoom = 1)
        {
            object[] args = { p, style, mouse, zoom, null };
            return (bool)Call(layer, "TryRing", args) ? args[4] : null;
        }

        private static void Geometry(object layer, Player player, object style)
        {
            var center = player.MountedCenter;
            var mouse = center + new Vector2(100, 0);
            var full = Build(layer, player, style, mouse);
            Require((Vector2)Get(full, "Center") == center && (int)Get(full, "End") == 292, "558px radius closes in 292 twelve-pixel periods");
            var samples = Get(layer, "unit");
            for (int i = 0; i < 120; i++)
            {
                var ring = Build(layer, player, style, center + new Vector2(-100, i - 60));
                Require((int)Get(ring, "End") == 292 && ReferenceEquals(samples, Get(layer, "unit")), "stable radius reuses samples");
            }
            var arc = Call(style, "WithArcOnly", true);
            Require(Build(layer, player, arc, center) == null, "no arc without direction");
            var thin = Build(layer, player, style, center);
            object[] dash = { 0, null, null, null };
            Require((bool)Call(thin, "Dash", dash) && (float)dash[3] == 1, "centered cursor leaves a thin ring");
            Require((bool)Call(full, "Dash", dash) && (float)dash[3] == 3.5f, "facing dash thickens once");
            var first = (Vector2)dash[1];
            foreach (var dir in new[] { Vector2.UnitX, -Vector2.UnitX })
            {
                var partial = Build(layer, player, arc, center + dir * 100);
                int visible = 0;
                for (int i = (int)Get(partial, "First"); i < (int)Get(partial, "End"); i++)
                {
                    dash[0] = i;
                    if (!(bool)Call(partial, "Dash", dash)) continue;
                    visible++;
                    for (int j = 1; j <= 2; j++)
                    {
                        Vector2 relative = (Vector2)dash[j] - center;
                        Require(Math.Abs(relative.Length() - 558) < .01f && Vector2.Dot(relative, dir) >= 558 * Math.Cos(12.5 * Math.PI / 180) - .01,
                            "all endpoints stay on the radius and within half the selected angle");
                    }
                    if (i == 0) Require((Vector2)dash[1] == first, "arc keeps the full ring dash phase");
                }
                Require(visible == 21, "25 degree total arc survives both angle seams");
            }
            Require((int)Get(Build(layer, player, style, mouse, 10), "End") == 1024, "expanded world zoom has bounded work");
        }

        private static void Thresholds(Assembly assembly)
        {
            // AI_007_GrapplingHooks outgoing distance comparisons, 1.4.6.2.
            var range = assembly.GetType("JueMingR.TerrariaHost.Movement.SmartFallGrapple", true)
                .GetMethod("Range", BindingFlags.Static | BindingFlags.NonPublic);
            void Check(int pixels, params int[] shots)
            {
                foreach (int shot in shots)
                    Require((float)range.Invoke(null, new object[] { shot }) == pixels, "native hook threshold " + shot);
            }
            Check(300, 13, 396, 865, 230); Check(330, 231); Check(360, 232); Check(390, 233);
            Check(375, 165); Check(400, 32, 331, 372); Check(420, 234, 753); Check(425, 256);
            Check(440, 73, 74); Check(450, 235); Check(480, 486, 487, 488, 489);
            Check(500, 315, 446, 935); Check(550, 322, 332, 646, 647, 648, 649); Check(600, 652); Check(0, 403);
        }

        private static void Projection(Assembly assembly)
        {
            var type = assembly.GetType("JueMingR.TerrariaHost.Rendering.WorldRangeView", true);
            var matrix = Matrix.CreateScale(1.5f); matrix.M41 = -480; matrix.M42 = -270;
            var camera = new Vector2(123, 456);
            var view = Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object[] { matrix, camera, 1920, 1080, true }, null);
            var world = camera + new Vector2(1000, 500);
            var point = (Vector2)Call(view, "Project", world);
            Require(point == new Vector2(1020, 600) && (Vector2)Call(view, "Unproject", point) == world,
                "single gravity flip and translated native zoom round-trip");
            object[] segment = { new Vector2(960, -60), new Vector2(960, 1140), 0f };
            Require((bool)Call(view, "Clip", segment) && Math.Abs(((Vector2)segment[0]).Y) < .01f &&
                Math.Abs(((Vector2)segment[1]).Y - 1080) < .01f, "crossing survives two offscreen endpoints");
            Require(!(bool)Call(view, "Clip", new Vector2(930, -60), new Vector2(990, -60), 1f), "static hook top above viewport is culled");
        }
    }
}
