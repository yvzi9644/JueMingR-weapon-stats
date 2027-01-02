using System;
using System.Collections.Generic;
using JueMingR.Features.Combat;
using JueMingR.TerrariaHost.Rendering;
using JueMingR.TerrariaHost.World;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Combat
{
    // A display-only consumer. No collision hook, target selection, combat
    // prediction or local ownership is required to observe a remote bomb.
    internal sealed class ExplosionRangeWorldLayer
    {
        private struct Sample
        {
            internal Projectile Projectile;
            internal int Slot, Key, Type, Owner;
            internal ExplosionRange Range;

            internal bool Current()
            {
                var p = Projectile;
                return Slot < Main.projectile.Length && ReferenceEquals(p, Main.projectile[Slot]) &&
                    p.active && (int)p.key == Key && p.type == Type && p.owner == Owner && Live(p);
            }
        }

        private readonly HostCombatObservation host;
        private readonly List<Sample> shots = new List<Sample>();
        private readonly List<Point> charges = new List<Point>();
        private long session = -1;
        private uint tick;
        private Rectangle scanned;
        private Tile[,] tiles;
        internal bool Failed { get; private set; }
#if DEBUG
        internal long ProjectileVisits, TileVisits, LineSubmissions;
#endif
        internal ExplosionRangeWorldLayer(HostCombatObservation host) { this.host = host; }

        internal void DisplayFailed() { Clear(); Failed = true; }
        internal void Recover() { Clear(); Failed = false; }

        private void Clear()
        {
            if (session < 0) return;
            session = -1;
            shots.Clear();
            charges.Clear();
            tiles = null;
        }

        private bool Requested()
        {
            var options = host.Options;
            return options.ExplosionRange && (options.ExplosionDamage || options.ExplosionTerrain) &&
                !Failed && host.Settings.CanRun && host.CanDraw && WorldPresentation.CanDraw && Main.GameViewMatrix != null;
        }

        // A zero flight damage is normal (bombs set it at detonation). Only
        // the bunny's own kill branch explicitly requires positive damage.
        private static bool Live(Projectile p)
        {
            return p.timeLeft > 0 && !(p.aiStyle == 16 && p.ai[0] == 1000f) &&
                (p.type != 281 || p.ai[0] != -3f && p.damage > 0);
        }

        internal void Prepare()
        {
            if (!Requested()) { Clear(); return; }
            if (session == host.Session && tick == Main.GameUpdateCount) return;
            session = host.Session;
            tick = Main.GameUpdateCount;
            shots.Clear();
            charges.Clear();
            tiles = null;
            int end = Math.Min(Main.maxProjectiles, Main.projectile.Length);
            for (int slot = 0; slot < end; slot++)
            {
#if DEBUG
                ProjectileVisits++;
#endif
                var p = Main.projectile[slot];
                if (p == null || !p.active) continue;
                var range = ExplosionRange.Resolve(p.type, p.width, p.height, p.hostile, Main.getGoodWorld, Main.tenthAnniversaryWorld);
                if ((range.Width == 0 && range.Effect == ExplosionEffect.None) || !Live(p)) continue;
                shots.Add(new Sample { Projectile = p, Slot = slot, Key = (int)p.key, Type = p.type, Owner = p.owner, Range = range });
            }
        }

        // Only the final camera defines the visible tile rectangle. Cache hits
        // for repeated draws of this update, never across a stationary update:
        // placement and network changes need no camera motion to be observed.
        private void FindCharges(Rectangle area)
        {
            if (tiles != null && ReferenceEquals(tiles, Main.tile) && scanned == area) return;
            tiles = Main.tile;
            scanned = area;
            charges.Clear();
            if (tiles == null || area.Width <= 0 || area.Height <= 0) return;
            for (int left = area.Left, right; left < area.Right; left = right)
            {
                right = Math.Min(area.Right, (left / Main.sectionWidth + 1) * Main.sectionWidth);
                for (int top = area.Top, bottom; top < area.Bottom; top = bottom)
                {
                    bottom = Math.Min(area.Bottom, (top / Main.sectionHeight + 1) * Main.sectionHeight);
                    if (!WorldTileKnowledge.CellKnown(left, top)) continue;
#if DEBUG
                    TileVisits += (long)(right - left) * (bottom - top);
#endif
                    for (int x = left; x < right; x++)
                    for (int y = top; y < bottom; y++)
                        if (Charge(tiles[x, y])) charges.Add(new Point(x, y));
                }
            }
        }

        private static bool Charge(Tile tile) => tile != null && tile.type == TileID.Explosives && tile.active();

        internal void Draw()
        {
            WorldRangeView view;
            if (!Requested() || session != host.Session || tick != Main.GameUpdateCount ||
                !WorldRangeView.TryCreate(out view)) { Clear(); return; }

            var contours = new ExplosionRangeContours(view, host.Options);
            FindCharges(contours.VisibleTiles);
            for (int i = 0; i < shots.Count; i++)
            {
                var shot = shots[i];
                if (!shot.Current()) continue;
                var center = shot.Projectile.Center;
                // 108 is the instantaneous explosion of 141. A late tile
                // removal packet must not produce two identical outlines.
                if (shot.Type == 108)
                {
                    var cell = center.ToTileCoordinates();
                    if (scanned.Contains(cell) && WorldTileKnowledge.CellKnown(cell.X, cell.Y) &&
                        Charge(Main.tile[cell.X, cell.Y]) && center == cell.ToWorldCoordinates()) continue;
                }
                contours.Paint(center, shot.Range, shot.Owner);
            }
            for (int i = 0; i < charges.Count; i++)
            {
                var cell = charges[i];
                if (WorldTileKnowledge.CellKnown(cell.X, cell.Y) && Charge(Main.tile[cell.X, cell.Y]))
                    contours.Paint(cell.ToWorldCoordinates(), ExplosionRange.Resolve(108, 260, 260, true, false, false), -1);
            }
#if DEBUG
            LineSubmissions += contours.Submissions;
#endif
        }
    }
}
