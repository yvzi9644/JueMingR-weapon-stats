using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using JueMingR.Features.Combat;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeExplosionRangeChecks
    {
        private static ObservationOptions On => new ObservationOptions().Toggle(ObservationOptions.ExplosionRangeField);

        internal static void Run(object context)
        {
            Geometry();
            Scene(context, (host, layer) =>
            {
                long Slots() => (long)Get(layer, "ProjectileVisits");
                long Cells() => (long)Get(layer, "TileVisits");
                IList Shots() => (IList)Get(layer, "shots");
                IList Charges() => (IList)Get(layer, "charges");
                var rect = new Rectangle(10, 10, 60, 40);
                void Scan() => Call(layer, "FindCharges", rect);
                void Prepare() => Call(layer, "Prepare");
                void Next() { NativeQuickItemChecks.BeginWorldStep(); Prepare(); }

                var bomb = Shot(5, 28, 1);
                var tile = new Tile { type = TileID.Explosives };
                Main.tile[23, 31] = tile;
                var contours = layer.GetType().Assembly.GetType("JueMingR.TerrariaHost.Combat.ExplosionRangeContours", true);
                const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
                DemolitionCircles(contours.GetMethod("DemolitionOrigin", flags));
                var corners = (Vector2[])contours.GetField("Diagonal", flags).GetValue(null);
                float twiceArea = 0;
                for (int i = 1; i < corners.Length; i++)
                {
                    var a = corners[i - 1]; var b = corners[i];
                    Require((a.X == b.X) != (a.Y == b.Y), "stair edges follow tile boundaries");
                    twiceArea += a.X * b.Y - b.X * a.Y;
                }
                Require(corners[0] == corners[corners.Length - 1] && Math.Abs(twiceArea) == 2 * (9 + 14 * 5) * 256,
                    "15 diagonal 3x3 footprints add exactly five new cells per step, without internal seams");
                var half = new Tile { type = TileID.Stone }; half.active(true); half.halfBrick(true);
                Main.tile[40, 35] = half;
                var origin = new object[] { new Vector2(642, 567) };
                Require((bool)contours.GetMethod("EnvironmentOrigin", flags).Invoke(null, origin) &&
                    (Vector2)origin[0] == new Vector2(648, 552), "fluid origin snaps upward over an active half-brick");
                long slots = Slots(), cells = Cells();
                foreach (var off in new[] { new ObservationOptions(), On.Toggle(10).Toggle(11) })
                {
                    NativeCombatObservationChecks.Save(host, off);
                    for (int i = 0; i < 30; i++) { Next(); Call(layer, "Draw"); }
                    Require(Slots() == slots && Cells() == cells && Shots().Count == 0 && Charges().Count == 0,
                        "both OFF states avoid scanning and discard earlier samples");
                }
                NativeCombatObservationChecks.Save(host, On);
                Require(!(bool)Get(host, "Enabled"), "blast alone has no NPC observation demand");
                Shot(6, 1088, 0); // same aiStyle, no explosion
                Shot(7, 37, 0).ai[0] = 1000;
                for (int i = 0; i < 100; i++) Shot(100 + i, 783, 255);
                Main.hideUI = true; Next(); Main.hideUI = false;
                Require(Slots() == slots, "hidden UI stops the scan");
                Next(); Scan();
                for (int i = 0; i < 30; i++) { Prepare(); Scan(); }
                Require(Slots() - slots == Main.maxProjectiles && Cells() - cells == rect.Width * rect.Height &&
                    Shots().Count == 101 && Charges().Count == 0 && Main.tile[24, 31] == null,
                    "one bounded pass with remote zero-damage bomb, fragments and no tile creation");
                object sample = Shots()[0];
                Require((bool)Call(sample, "Current"), "original projectile sample is live");
                bomb.key = new ProjectileKey(1, 5, 2);
                Require(!(bool)Call(sample, "Current"), "same instance/key generation reuse drops the old contour");
                tile.active(true); Next(); Scan();
                Require(Charges().Count == 1, "stationary placement is visible on the next update");
                tile.active(false); Next(); Scan();
                Require(Charges().Count == 0, "stationary removal does not require scrolling");
                tile.active(true);
                Main.netMode = 1; Main.sectionManager = new WorldSections(1, 1); Next(); Scan();
                Require(Charges().Count == 0, "a populated tile in an unreceived section is unknown");
                Main.sectionManager.SetAllSectionsLoaded(); Next(); Scan();
                Require(Charges().Count == 1, "received client section becomes visible");
                cells = Cells(); rect.X = 30; Scan();
                Require(Charges().Count == 0 && Cells() - cells == 2400, "moving final camera invalidates visible-cell cache");
                Main.netMode = 0;
                Call(layer, "DisplayFailed"); Next();
                Require(Shots().Count == 0 && Charges().Count == 0, "display failure retires both buffers");
                Call(layer, "Recover"); Next();
                Require(Shots().Count == 101, "retry restores discovery");
                Console.WriteLine("EXPLOSION scans slots=" + Slots() + " tiles=" + Cells() + " live=" + Shots().Count);
            });
        }

        private static void Geometry()
        {
            // Expected sizes are from the 1.4.6.2 damage and tile call sites,
            // independently of the renderer, flight dimensions and particle FX.
            void Check(int id, int width, int height, float radius, int offset, ExplosionEffect effect)
            {
                var r = ExplosionRange.Resolve(id, 14, 14, true, false, false);
                Require(r.Width == width && r.Height == height && r.RadiusTiles == radius &&
                    r.OriginOffset == offset && r.Effect == effect, "wrong explosion geometry for " + id);
            }
            Check(28, 128, 128, 4, -11, ExplosionEffect.Demolition);
            Check(29, 250, 250, 7, -5, ExplosionEffect.Demolition);
            Check(1086, 280, 280, 9, 0, ExplosionEffect.Demolition);
            Check(30, 128, 128, 0, 0, ExplosionEffect.None);
            Check(1077, 0, 0, 4.2f, 0, ExplosionEffect.Environment);
            Check(810, 48, 48, 3.5f, 0, ExplosionEffect.Environment);
            Check(808, 250, 250, 0, 0, ExplosionEffect.None);
            Check(809, 14, 14, 7, -5, ExplosionEffect.Demolition);
            Check(773, 48, 96, 0, 0, ExplosionEffect.Scarab);
            Check(718, 240, 240, 5, 0, ExplosionEffect.Demolition);
            Check(783, 48, 48, 3, -11, ExplosionEffect.Demolition);
            Check(681, 80, 80, 0, 0, ExplosionEffect.None);
            Check(1088, 0, 0, 0, 0, ExplosionEffect.None);
            Require(ExplosionRange.Resolve(102, 14, 14, true, true, false).RadiusTiles == 4 &&
                ExplosionRange.Resolve(102, 14, 14, true, true, true).RadiusTiles == 0, "Prime special-world gate");
            int x, y;
            ExplosionRange.ScarabDirection(100, -50, out x, out y);
            Require(x == -1 && y == 1, "2:1 belongs to the diagonal");
            ExplosionRange.ScarabDirection(101, -50, out x, out y);
            Require(x == -1 && y == 0, "strictly over 2:1 is axial");
        }

        private static void DemolitionCircles(MethodInfo origin)
        {
            var drawCenter = (Func<Vector2, int, Vector2>)origin.CreateDelegate(typeof(Func<Vector2, int, Vector2>));
            // 1.4.6.2 Kill_ExplodeTiles uses the last resized top left, except
            // for explicit Center branches (zero here). Test the original tile
            // index inequality against world-space centers, including equality.
            void Check(int type, int radius, int finalSize)
            {
                var range = ExplosionRange.Resolve(type, 14, 14, true, true, false);
                Require(range.Effect == ExplosionEffect.Demolition, "missing demolition circle for " + type);
                int tangent = 0;
                void At(Vector2 projectile)
                {
                    var compare = (projectile - new Vector2(finalSize / 2)) / 16f;
                    var drawn = drawCenter(projectile, range.OriginOffset);
                    for (int i = 99 - radius; i <= 101 + radius; i++)
                    for (int j = 99 - radius; j <= 101 + radius; j++)
                    {
                        float dx = i - compare.X, dy = j - compare.Y;
                        double distance = Math.Sqrt(dx * dx + dy * dy);
                        if (distance == radius) tangent++;
                        bool inside = Vector2.Distance(new Point(i, j).ToWorldCoordinates(), drawn) < range.RadiusTiles * 16;
                        if (inside != (distance < radius))
                            throw new InvalidOperationException($"Tile {i},{j} disagrees with type {type} at {projectile}");
                    }
                }
                for (int x = 0; x < 16; x++)
                for (int y = 0; y < 16; y++) At(new Vector2(1600 + x, 1600 + y));
                At(new Vector2(1600.25f, 1615.75f));
                At(new Vector2(1608.5f, 1604.25f));
                Require(tangent >= 4, "exactly tangent tile centers must be excluded for " + type);
            }
            Check(28, 4, 22);
            Check(29, 7, 10);
            Check(102, 4, 22);
            Check(108, 10, 10);
            Check(136, 3, 22);
            Check(142, 5, 10);
            Check(783, 3, 22);
            Check(809, 7, 10);
            Check(718, 5, 0);
            Check(1086, 9, 0);
        }

        private static Projectile Shot(int slot, int type, int owner)
        {
            var p = Main.projectile[slot];
            p.SetDefaults(type);
            p.whoAmI = slot; p.key = new ProjectileKey(owner, slot, 1);
            p.active = true; p.damage = 0; p.owner = owner;
            p.Center = new Vector2(648, 568);
            return p;
        }

        private static void Scene(object context, Action<object, object> run)
        {
            object host = Get(context, "CombatObservation"), layer = Get(host, "Explosions"), status = Get(host, "LayerStatus");
            var prior = (ObservationOptions)Get(host, "Options");
            var tiles = Main.tile; var projectiles = Main.projectile; var sections = Main.sectionManager;
            var matrix = Main.GameViewMatrix; var camera = Main.screenPosition; var remote = Main.player[1];
            int w = Main.screenWidth, h = Main.screenHeight, mode = Main.netMode;
            float gravity = Main.LocalPlayer.gravDir;
            bool hidden = Main.hideUI, map = Main.mapFullscreen;
            try
            {
                Set(host, "LayerStatus", Enum.Parse(status.GetType(), "Ready"));
                Main.hideUI = Main.mapFullscreen = false; Main.netMode = 0;
                Main.screenWidth = 960; Main.screenHeight = 640;
                Main.screenPosition = new Vector2(168, 248);
                Main.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
                Main.GameViewMatrix.SetViewportOverride(new Viewport(0, 0, 960, 640));
                Main.GameViewMatrix.Zoom = Vector2.One; Main.LocalPlayer.gravDir = 1;
                Main.tile = new Tile[Main.maxTilesX, Main.maxTilesY];
                Main.projectile = projectiles.Select((p, i) => new Projectile { whoAmI = i }).ToArray();
                Main.player[1] = new Player { active = true, whoAmI = 1 };
                run(host, layer);
            }
            finally
            {
                Main.tile = tiles; Main.projectile = projectiles; Main.sectionManager = sections; Main.netMode = mode;
                Main.GameViewMatrix = matrix; Main.screenPosition = camera; Main.player[1] = remote;
                Main.screenWidth = w; Main.screenHeight = h; Main.LocalPlayer.gravDir = gravity;
                Main.hideUI = hidden; Main.mapFullscreen = map;
                Set(host, "LayerStatus", status);
                Call(layer, "Recover");
                NativeCombatObservationChecks.Save(host, prior);
            }
        }

        internal static void Visual(object context, ProbeGraphics graphics, string output)
        {
            Scene(context, (host, layer) =>
            {
                NativeCombatObservationChecks.Save(host, On);
                void Next() { NativeQuickItemChecks.BeginWorldStep(); Call(layer, "Prepare"); }
                void Draw() => Call(layer, "Draw");
                Color[] Frame() => graphics.Pixels(Draw, Main.GameViewMatrix.ZoomMatrix);
                bool Red(Color c) => c.R > 150 && c.G < 120;
                bool Yellow(Color c) => c.R > 150 && c.G > 140 && c.B < 130;
                var tile = new Tile { type = TileID.Explosives }; tile.active(true);
                Main.tile[40, 35] = tile;
                Next(); var pixels = Frame();
                Require(pixels.Any(Red) && pixels.Any(Yellow) && pixels[320 * 960 + 480].A == 0,
                    "loaded 141 has two hollow contours before a projectile exists");
                CircleBounds(pixels, 483, 323, 160);
                long cells = (long)Get(layer, "TileVisits");
                Frame();
                Require((long)Get(layer, "TileVisits") == cells, "repeated draw does not rescan the viewport");
                tile.active(false);
                Require(!Frame().Any(p => p.A > 0), "placed charge rechecked before drawing");
                var shot = Shot(10, 773, 1);
                var remote = Main.player[1];
                remote.Center = shot.Center - new Vector2(100, 0);
                Next(); pixels = Frame();
                Require(pixels.Any(Red) && YellowBounds(pixels).Width >= 366 && YellowBounds(pixels).Height <= 51,
                    "straight scarab tunnel is 23 by 3 tiles");
                remote.Center = shot.Center + new Vector2(100, 50);
                pixels = Frame();
                var bounds = YellowBounds(pixels);
                Require(bounds.Width >= 270 && bounds.Height >= 270 && bounds.Right <= 506 && bounds.Bottom <= 346,
                    "remote owner crossing turns the diagonal towards the opposite side");
                graphics.Image(Path.Combine(output, "explosion-scarab.png"), Draw, Main.GameViewMatrix.ZoomMatrix);
                remote.active = false; pixels = Frame();
                Require(pixels.Any(Red) && !pixels.Any(Yellow), "unknown owner drops only the directional layer");
                shot.key = new ProjectileKey(1, 10, 2);
                Require(!Frame().Any(p => p.A > 0), "no stale frame on same-slot replacement");
                Shot(10, 28, 0);
                Next(); pixels = Frame();
                CircleBounds(pixels, 477, 317, 64);
                shot = Shot(10, 29, 0);
                shot.Center += new Vector2(0, 80);
                Main.GameViewMatrix.Zoom = new Vector2(1.25f); Main.LocalPlayer.gravDir = -1;
                Next(); pixels = Frame();
                Require(pixels.Take(110 * 960).Any(Red) && !pixels.Skip(400 * 960).Any(Red) && pixels.Any(Yellow),
                    "inverted gravity and final camera move the world-scaled outline above center");
                CircleBounds(pixels, 483.75f, 216.25f, 140);
                graphics.Image(Path.Combine(output, "explosion-inverted.png"), Draw, Main.GameViewMatrix.ZoomMatrix);
                Console.WriteLine("EXPLOSION visible line submissions=" + Get(layer, "LineSubmissions"));

                // Allow for the 1.5px stroke, dash gaps and pixel rasterization.
                void CircleBounds(Color[] image, float x, float y, float radius)
                {
                    var b = YellowBounds(image);
                    Require(Math.Abs(b.Left - (x - radius)) <= 2 && Math.Abs(b.Right - (x + radius)) <= 2 &&
                        Math.Abs(b.Top - (y - radius)) <= 2 && Math.Abs(b.Bottom - (y + radius)) <= 2,
                        $"projected demolition bounds {b} for center {x},{y} radius {radius}");
                }

                Rectangle YellowBounds(Color[] image)
                {
                    int left = 960, right = -1, top = 640, bottom = -1;
                    for (int i = 0; i < image.Length; i++)
                    {
                        if (!Yellow(image[i])) continue;
                        left = Math.Min(left, i % 960); right = Math.Max(right, i % 960);
                        top = Math.Min(top, i / 960); bottom = Math.Max(bottom, i / 960);
                    }
                    return new Rectangle(left, top, right - left + 1, bottom - top + 1);
                }
            });
        }
    }
}
