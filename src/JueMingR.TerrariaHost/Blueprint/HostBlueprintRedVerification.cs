using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using JueMingR.Features.Blueprint;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Blueprint
{
    internal sealed partial class HostBlueprint
    {
        private sealed class RedWatch
        {
            internal long Watch, Stamp = -1, Empty, LastEmpty;
            internal int Span, X;
            internal ulong Retry;
            internal bool Unknown;
        }

        // One revision per connected component. Terrain changes never alter the
        // authorized region. A stable, nonempty component has no polling scan.
        private readonly Dictionary<RedRegion,RedWatch> redWatches = new Dictionary<RedRegion,RedWatch>();
        private readonly ConditionalWeakTable<RedRegion,object> completedRed = new ConditionalWeakTable<RedRegion,object>();
        private IReadOnlyList<RedRegion> watchedRed;
        private int redWatchCursor;
#if DEBUG
        internal long RedVerificationReads { get; private set; }
        internal long DemolitionSearchReads { get; private set; }
#endif
        internal bool RedCompleted(RedRegion region) => region != null && completedRed.TryGetValue(region,out _);
        internal long RedEmptyCells(RedRegion region) => RedCompleted(region) ? region.Area :
            region != null && redWatches.TryGetValue(region,out var watch) ? watch.LastEmpty : 0;

        private void ClearRedWatches()
        {
            foreach (var value in redWatches.Values) projectionChanges.Unwatch(value.Watch);
            redWatches.Clear(); watchedRed = null; redWatchCursor = 0;
        }

        private void BindRedWatches()
        {
            if (ReferenceEquals(watchedRed,RedRegions)) return;
            if (watchedRed != null) foreach (var region in watchedRed)
            {
                if (redMap.Current(region) || !redWatches.TryGetValue(region,out var retired)) continue;
                projectionChanges.Unwatch(retired.Watch);
                redWatches.Remove(region);
            }
            watchedRed = RedRegions;
            foreach (var region in watchedRed)
            {
                if (redWatches.ContainsKey(region)) continue;
                var watch = new RedWatch { Watch = ++projectionMatchWatch };
                var box = region.Bounds;
                projectionChanges.Watch(watch.Watch,new BlueprintProjectionBounds(box.Left,box.Top,box.RightExclusive-box.Left,box.BottomExclusive-box.Top),
                    (bounds,layers) => (layers & 0xfb)!=0 && IntersectsRegion(region,bounds),0xfb);
                redWatches.Add(region,watch);
            }
        }

        private static bool IntersectsRegion(RedRegion region, BlueprintProjectionBounds bounds)
        {
            if (bounds.Width == 1 && bounds.Height == 1) return region.Contains(bounds.Left,bounds.Top);
            var spans = region.Spans;
            for (int i=region.FirstSpanAtOrAfter(bounds.Top);i<spans.Count && spans[i].Y<bounds.Bottom;i++)
                if (spans[i].Left < bounds.Right && spans[i].RightExclusive > bounds.Left) return true;
            return false;
        }

        // Only a prospective retirement checks native airborne blocks. Falling
        // sand may still refill an earlier empty span; liquid alone never does.
        private static bool IncomingBlock(RedRegion region)
        {
            if (Main.projectile == null) return false;
            for (int i=0;i<Main.maxProjectiles && i<Main.projectile.Length;i++)
            {
                var shot=Main.projectile[i];
                if (shot == null || !shot.active || shot.aiStyle != 10 || shot.velocity.Y < 0 ||
                    shot.type < 0 || shot.type >= ProjectileID.Sets.FallingBlockDoesNotFallThroughPlatforms.Length ||
                    !ProjectileID.Sets.FallingBlockDoesNotFallThroughPlatforms[shot.type]) continue;
                int x=(int)(shot.Center.X/16), y=(int)(shot.Center.Y/16);
                var box=region.Bounds;
                if (x<box.Left || x>=box.RightExclusive || y>=box.BottomExclusive) continue;
                for (int j=region.FirstSpanAtOrAfter(y);j<region.Spans.Count;j++)
                    if (region.Spans[j].Left<=x && region.Spans[j].RightExclusive>x) return true;
            }
            return false;
        }

        private void VerifyRedRegions(ulong tick)
        {
            if (!RedSceneReady || RedRegions.Count == 0)
            {
                if (redWatches.Count != 0) ClearRedWatches();
                return;
            }
            BindRedWatches();
            int remaining = 192;
            for (int visits=0;visits<Math.Min(8,watchedRed.Count) && remaining>0;visits++)
            {
                if (redWatchCursor >= watchedRed.Count) redWatchCursor = 0;
                var region = watchedRed[redWatchCursor++];
                var scan = redWatches[region];
                if (!projectionChanges.TryGetStamp(scan.Watch,out long stamp)) continue;
                if (scan.Stamp != stamp || scan.Retry != 0 && tick >= scan.Retry)
                {
                    scan.Stamp=stamp; scan.Span=scan.X=0; scan.Empty=0; scan.Unknown=false; scan.Retry=0;
                }
                if (scan.Span == region.Spans.Count) continue;
                while (remaining>0 && scan.Span<region.Spans.Count)
                {
                    var part=region.Spans[scan.Span]; int x=Math.Max(scan.X,part.Left),y=part.Y;
                    remaining--;
#if DEBUG
                    RedVerificationReads++;
#endif
                    if (!TerrainKnown(x,y)) scan.Unknown=true;
                    else if (PendingTaskBuildLayers(x,y)==0 && DemolitionLayers(Main.tile[x,y])==0) scan.Empty++;
                    scan.X=x+1;
                    if (scan.X==part.RightExclusive) { scan.Span++; scan.X=0; }
                }
                if (scan.Span != region.Spans.Count || !projectionChanges.IsCurrent(scan.Watch,stamp)) continue;
                scan.LastEmpty=scan.Empty;
                if (scan.Unknown) { scan.Retry=tick+120; continue; }
                if (scan.Empty!=region.Area) continue;
                if (IncomingBlock(region)) { scan.Retry=tick+12; continue; }
                // This publication is on the game thread, outside the observer
                // callback. Never run the scene writer from a terrain hook.
                if (projectionChanges.IsCurrent(scan.Watch,stamp) && RetireRedRegion(region))
                {
                    completedRed.Add(region,new object());
                    BindRedWatches();
                    return;
                }
            }
        }
    }
}
