using System;
using System.Collections.Generic;
using System.Reflection;
using JueMingR.Features.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Blueprint
{
    internal sealed partial class HostBlueprint
    {
        // A hamaxe can serve two distinct operations. Finishing an axe
        // stroke never transfers its permission to a background wall.
        private enum RemovalKind { Pick, Axe, Hammer, Wall, Cutter }
        private static RemovalKind BodyKind(ushort type) => Main.tileAxe[type] ? RemovalKind.Axe :
            Main.tileHammer[type] ? RemovalKind.Hammer : RemovalKind.Pick;
        private static RemovalKind RemovalMode(DemolitionTarget target) => target.Layer == TaskTileBody ?
            BodyKind(target.Before.Type) : target.Layer == TaskWallBody ? RemovalKind.Wall : RemovalKind.Cutter;

        private struct RemovalPoint : IComparable<RemovalPoint>
        {
            internal int X, Y, Cell, Rank;
            internal long Group;
            internal int? JointBoost;
            internal RemovalKind Kind;
            internal ushort Layer;
            internal float Distance, Tie;
            public int CompareTo(RemovalPoint other)
            {
                int n=Rank.CompareTo(other.Rank);
                if (n==0) n=Distance.CompareTo(other.Distance);
                if (n==0) n=Tie.CompareTo(other.Tie);
                if (n==0) n=X.CompareTo(other.X);
                return n==0 ? Y.CompareTo(other.Y) : n;
            }
        }

        private struct RemovalGroup
        {
            internal int Kinds, Boost;
            internal BlueprintProjectionBounds Reach;
            internal bool Mixed => (Kinds&(Kinds-1))!=0;
        }

        // Scratch for one synchronous search, never a retained world image.
        // Inspect the real tools once, not 50 inventory slots per empty cell.
        private readonly List<int> removalSlots=new List<int>();
        private readonly List<RemovalPoint> removalPoints=new List<RemovalPoint>();
        private readonly Dictionary<long,RemovalGroup> removalGroups=new Dictionary<long,RemovalGroup>();
        private readonly int[] removalHands=new int[5];
        private readonly Point[] smartPoints=new Point[5];
        private readonly List<Point> removalGrapples=new List<Point>();
        private (int X,int Y,ushort Layer) refusedRemoval;
#if DEBUG
        internal long DemolitionFallbackSorts { get; private set; }
#endif

        private static int RemovalBoost(Player p,Item item) =>
            item.tileBoost+(item.type==ItemID.WireCutter ? p.blockRange : 0);

        private bool RemovalInventory(Player p,int held,out BlueprintProjectionBounds reach)
        {
            removalSlots.Clear();
            for (int k=0;k<removalHands.Length;k++) removalHands[k]=-1;
            int boost=int.MinValue;
            for (int i=0;i<50;i++)
            {
                var item=p.inventory[i];
                if (item==null || item.IsAir || item.consumable ||
                    item.pick<=0 && item.axe<=0 && item.hammer<=0 && item.type!=ItemID.WireCutter ||
                    (i==held ? !buildTools.BuildInventoryEligible(i,item) : !buildTools.Candidate(p,i))) continue;
                removalSlots.Add(i);
                boost=Math.Max(boost,RemovalBoost(p,item));
                if (item.pick>0) Offer(RemovalKind.Pick,i);
                if (item.axe>0) Offer(RemovalKind.Axe,i);
                if (item.hammer>0) { Offer(RemovalKind.Hammer,i); Offer(RemovalKind.Wall,i); }
                if (item.type==ItemID.WireCutter) Offer(RemovalKind.Cutter,i);
            }
            reach=removalSlots.Count==0 ? default : NativeNearRegion(p,boost);
            return removalSlots.Count!=0;

            void Offer(RemovalKind kind,int slot)
            {
                int old=removalHands[(int)kind];
                if (old<0 || slot==held || old!=held && p.inventory[slot].useTime<p.inventory[old].useTime)
                    removalHands[(int)kind]=slot;
            }
        }

        private bool PrepareRemoval(Player p,DemolitionTarget target,int held)
        {
            int best=-1, cost=int.MaxValue, hits=int.MaxValue;
            foreach (int i in removalSlots)
            {
                if (held>=0 && i!=held) continue;
                var item=p.inventory[i];
                if (!ToolReaches(p,item,target) || !DemolitionTool(target,p,item)) continue;
                int count=DemolitionHits(p,item,target), time=count*DemolitionInterval(p,item,target);
                if (time<cost || time==cost && count<hits) { best=i; cost=time; hits=count; }
            }
            if (best<0) return false;
            preparedRemoval=target; removalSlot=best;
            return true;
        }

        private void CollectRemovalPoint(int x,int y,int cell,ushort requested,long group=0)
        {
#if DEBUG
            DemolitionSearchReads++;
#endif
            if (!TerrainKnown(x,y)) return;
            var tile=Main.tile[x,y];
            ushort layers=(ushort)(DemolitionLayers(tile)&requested);
            if ((layers&TaskTileBody)!=0) Add(BodyKind(tile.type),TaskTileBody);
            if ((layers&TaskWallBody)!=0 && removalHands[(int)RemovalKind.Wall]>=0 &&
                (Main.wallHouse[tile.wall] || CanRemoveWall(x,y)))
                Add(RemovalKind.Wall,TaskWallBody);
            ushort cut=CutterLayer(layers);
            if (cut!=0) Add(RemovalKind.Cutter,cut);

            void Add(RemovalKind kind,ushort layer)
            {
                if (removalHands[(int)kind]<0) return;
                removalPoints.Add(new RemovalPoint { X=x,Y=y,Cell=cell,Group=group,Kind=kind,Layer=layer });
            }
        }

        private void FindRedRemoval(Player p,BlueprintProjectionBounds reach,int held=-1)
        {
            removalPoints.Clear();
            var box=new BlueprintRectangle(reach.Left,reach.Top,reach.Right,reach.Bottom);
            foreach (var span in redMap.Visible(box))
            {
                long group=redMap.At(span.Left,span.Y).Id;
                for (int x=span.Left;x<span.RightExclusive;x++) CollectRemovalPoint(x,span.Y,-1,ushort.MaxValue,group);
            }
            int start=0;
            SelectRemoval(p,held,ref start,removalPoints.Count);
        }

        // The longest reach is only a discovery envelope. Enforce the
        // shortest relevant reach *per connected region* on every handoff,
        // including a wall-only continuation of a still mixed region. A
        // separate region or a missing tool must not shrink a single job.
        private void SelectRemoval(Player p,int held,ref int start,int limit)
        {
            if (removalPoints.Count==0) return;
            removalGroups.Clear();
            foreach (var point in removalPoints)
            {
                int k=(int)point.Kind;
                removalGroups.TryGetValue(point.Group,out var group);
                if ((group.Kinds&(1<<k))!=0) continue;
                // An already matching blue body (including substitutes)
                // doesn't make an independent wall repair a mixed job.
                // The published match can narrow this hint only; the actual
                // action still needs a fresh TryBlueDemolition below.
                if (point.Cell>=0 && removalOwner.Match!=null &&
                    removalOwner.Match.Visible.TryGetValue(MatchKey(point.X-removalX,point.Y-removalY),out var match) &&
                    (match.TargetBits&point.Layer)!=0 && ((match.UnknownBits|match.ReplacementBits)&point.Layer)==0) continue;
                int boost=RemovalBoost(p,p.inventory[removalHands[k]]);
                group.Boost=group.Kinds==0 ? boost : Math.Min(group.Boost,boost);
                group.Kinds|=1<<k;
                if (group.Mixed) group.Reach=NativeNearRegion(p,group.Boost);
                removalGroups[point.Group]=group;
            }
            var mouse=Main.MouseWorld;
            var aim=mouse-p.Center;
            if (aim==Vector2.Zero) aim=new Vector2(p.direction,0);
            if (Math.Abs(aim.X)>3*Math.Abs(aim.Y)) aim.Y=0;
            if (Math.Abs(aim.Y)>3*Math.Abs(aim.X)) aim.X=0;
            aim.Normalize();
            int best=-1,count=0,suggestedKinds=0;
            for (int i=0;i<removalPoints.Count;i++)
            {
                var point=removalPoints[i];
                if (held>=0 && RemovalMode(activeRemoval)!=point.Kind) continue;
                if (point.Cell<0 && point.Kind==RemovalKind.Wall && Main.tile[point.X,point.Y].active() &&
                    PoundableBody(Main.tile[point.X,point.Y])) continue;
                if (removalGroups.TryGetValue(point.Group,out var group) && group.Mixed)
                {
                    if (!group.Reach.Contains(point.X,point.Y)) continue;
                    point.JointBoost=group.Boost;
                }
                int kind=(int)point.Kind;
                if ((suggestedKinds&(1<<kind))==0)
                {
                    smartPoints[kind]=SmartRemovalPoint(p,p.inventory[removalHands[kind]],point.Kind,mouse);
                    suggestedKinds|=1<<kind;
                }
                var offset=new Vector2(point.X*16+8,point.Y*16+8)-p.Center;
                var suggested=smartPoints[kind];
                point.Rank=kind*4;
                point.Distance=Vector2.DistanceSquared(mouse,p.Center+offset);
                if (suggested.X==point.X && suggested.Y==point.Y) point.Rank--;
                else if (point.Kind==RemovalKind.Pick)
                {
                    // A native ray can stop outside the plan. Within the
                    // permitted cells prefer its forward tunnel, then the
                    // nearest exposed work instead of a rotating rectangle.
                    var forward=Vector2.Dot(offset,aim);
                    var side=Math.Abs(offset.X*aim.Y-offset.Y*aim.X);
                    if (TileID.Sets.SmartCursorPickaxePriorityOverride[Main.tile[point.X,point.Y].type]<=0)
                    {
                        point.Rank+=forward>=0 && side<=Math.Max(p.width,p.height)/2f ? 1 : 2;
                        point.Tie=point.Distance;
                        point.Distance=offset.LengthSquared();
                    }
                }
                if (refusedRemoval.X==point.X && refusedRemoval.Y==point.Y &&
                    refusedRemoval.Layer==point.Layer) point.Rank+=64;
                if (best<0 || point.CompareTo(removalPoints[best])<0) best=count;
                removalPoints[count++]=point;
            }
            if (count<removalPoints.Count) removalPoints.RemoveRange(count,removalPoints.Count-count);
            if (best<0) return;
            // A normal hit needs one linear minimum and one exact check.
            // Only a rejected best point needs the remaining ranked walk.
            int end=Math.Min(count,start+limit);
            if (start==0)
            {
                if (TryRemovalPoint(p,removalPoints[best],held)) return;
                start++;
                if (count==1) return;
            }
#if DEBUG
            DemolitionFallbackSorts++;
#endif
            removalPoints.Sort();
            while (start<end)
                if (TryRemovalPoint(p,removalPoints[start++],held)) return;
        }

        private bool TryRemovalPoint(Player p,RemovalPoint point,int held)
        {
            ushort skip=(ushort)~point.Layer;
            DemolitionTarget target;
            // The local operator may still target their own floor. Preserve
            // that identity for the native recheck, never exempt a bystander.
            if (point.Cell<0)
            {
                if (!TryCrewDemolition(redMap.At(point.X,point.Y),point.X,point.Y,skip,out target,p)) return false;
            }
            else
            {
                var cell = removalPage.Cells[point.Cell];
                if (!TryBlueObstruction(removalOwner,cell,DemolitionObject(cell,removalPage.Objects),skip,out target,p)) return false;
            }
            target.PlayerJointBoost=point.JointBoost;
            return PrepareRemoval(p,target,held);
        }

        private delegate void CursorStep(SmartCursorHelper.SmartCursorUsageInfo info,ref int x,ref int y);
        private static CursorStep BindCursorStep(string name)
        {
            var method=typeof(SmartCursorHelper).GetMethod(name,BindingFlags.NonPublic|BindingFlags.Static);
            return method==null ? null : (CursorStep)Delegate.CreateDelegate(typeof(CursorStep),method,false);
        }
        private static readonly CursorStep smartHammer=BindCursorStep("Step_Hammers");
        private static readonly CursorStep smartForce=BindCursorStep("Step_ForceCursorToAnyMinableThing");

        // Only ask the original lookup steps for a suggestion. Their buffers
        // belong to Terraria, so run synchronously outside Lookup itself and
        // restore the hammer step's temporary release write before admission.
        // Cutter fallback is already the native nearest-to-mouse rule.
        private Point SmartRemovalPoint(Player p,Item item,RemovalKind kind,Vector2 mouse)
        {
            var none=new Point(-1,-1);
            if (kind==RemovalKind.Cutter || kind==RemovalKind.Hammer) return none;
            var area=NativeNearRegion(p,item.tileBoost);
            if (!WorldGen.InWorld(area.Left,area.Top,10) || !WorldGen.InWorld(area.Right,area.Bottom,10)) return none;
            for (int x=area.Left-1;x<=area.Right;x++)
                for (int y=area.Top-1;y<=area.Bottom;y++) if (!TerrainKnown(x,y)) return none;
            var info=new SmartCursorHelper.SmartCursorUsageInfo { player=p,item=item,mouse=mouse,Center=p.Center,position=p.position,
                reachableStartX=area.Left,reachableEndX=area.Right-1,reachableStartY=area.Top,reachableEndY=area.Bottom-1 };
            int tx=-1,ty=-1;
            if (kind==RemovalKind.Axe) SmartCursorHelper.Step_Axe(info,ref tx,ref ty);
            else if (kind==RemovalKind.Pick)
            {
                smartForce?.Invoke(info,ref tx,ref ty);
                SmartCursorHelper.Step_Pickaxe_MineShinies(info,ref tx,ref ty);
                removalGrapples.Clear();
                for (int i=0;i<p.grapCount;i++)
                {
                    var hook=Main.projectile[p.grappling[i]];
                    removalGrapples.Add(new Point((int)hook.Center.X/16,(int)hook.Center.Y/16));
                }
                SmartCursorHelper.Step_Pickaxe_MineSolids(p,p.position,p.Center,p.width,p.direction,info,removalGrapples,ref tx,ref ty);
            }
            else if (HammerEndpointKnown(p,mouse))
            {
                bool release=p.poundRelease;
                try { smartHammer?.Invoke(info,ref tx,ref ty); }
                finally { p.poundRelease=release; }
            }
            return new Point(tx,ty);
        }

        // Step_Hammers consumes one endpoint per body ray. A partially
        // loaded mouse neighbourhood can otherwise supply fewer endpoints.
        private static bool HammerEndpointKnown(Player p,Vector2 mouse)
        {
            var delta=mouse-p.Center;
            int x=(int)(Math.Abs(delta.Y)>3*Math.Abs(delta.X) ? p.Center.X : mouse.X)/16;
            int y=(int)(Math.Abs(delta.X)>3*Math.Abs(delta.Y) ? p.Center.Y : mouse.Y)/16;
            if (!WorldGen.InWorld(x,y,10)) return false;
            int rx=p.width/16+1,ry=p.height/16+1;
            for (int i=x-rx;i<=x+rx;i++)
                for (int j=y-ry;j<=y+ry;j++) if (!TerrainKnown(i,j)) return false;
            return true;
        }
    }
}
