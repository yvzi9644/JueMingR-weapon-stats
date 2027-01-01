using System;
using System.Collections.Generic;
using JueMingR.Features.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        // One active work page, not a second world-match cache. A slot is
        // either available for inspection, awaiting a nearby change, or off
        // this pass. Only PlanConstructionCell can authorize actual work.
        private sealed class BuildFrontier
        {
            private readonly int left, top, width, height, columns;
            private readonly int[] slots;
            private readonly bool[] suspended;
            private readonly byte[] pending, passable;
            private readonly ConstructionGap[] waiting;
            private readonly bool[] solid;
            private readonly Queue<int> finishing;
            private int open;
            private readonly bool backfill;
            private readonly byte[] baseTop;
            // A single page slot can yield to a reachable course. Claim
            // retires it. Waking the lower approach ends the old refusal.
            private int crossing=-1;
            private int occupied = -1, edge = -1, heading, tip = -1;
            private int blockedFace = -1, refused = -1;
            private Rectangle bay;
            internal int Retreat { get; private set; }
            internal bool Below(Point p) => bay.Contains(p);
            internal bool OnLowerFace(int y) => y==bay.Bottom;
            internal int Level(Point p,int reach) => p.Y<bay.Top+reach-1 ? bay.Top-1 : bay.Bottom;

            // Keep the 64x64 core / 100x100 halo read budgets. A short
            // panorama can share one hand frontier across storage seams.
            internal static int PageWidth(BlueprintWork state)
            {
                int rows = Math.Min(64,state.View.Height);
                return Math.Min(96,Math.Min(4096/rows,10000/(rows+36)-36));
            }

            internal BuildFrontier(BlueprintWork state)
            {
                left = state.PageX;
                top = state.PageY;
                width = Math.Min(PageWidth(state),state.View.Width-left);
                height = Math.Min(64,state.View.Height-top);
                columns = (width+7)/8;
                slots = new int[width*height];
                pending = new byte[columns*((height+7)/8)];
                passable = new byte[pending.Length];
                waiting = new ConstructionGap[slots.Length];
                solid = new bool[slots.Length];

                for (int i=0;i<state.Cells.Length;i++)
                {
                    var cell = state.Cells[i];
                    int x = cell.X-left, y = cell.Y-top;
                    // Collision.StickyTiles can catch a worker even though
                    // the contact is neither solid nor a platform. Keep this
                    // part of the aisle available through ordinary page work.
                    // Rejections and newly unlocked neighbours still use the
                    // same waiting slots. No work is credited before a use.
                    if ((cell.Layers & CaptureLayer.Tile)!=0 && ClingsInPassage(cell.TileType))
                    {
                        if (finishing==null) finishing=new Queue<int>();
                        slots[y*width+x]=-(i+1);
                        finishing.Enqueue(i);
                        continue;
                    }
                    slots[y*width+x] = i+1;
                    pending[Bin(x,y)]++;
                    solid[y*width+x] = (cell.Layers & CaptureLayer.Tile)!=0 &&
                        cell.TileType<Main.tileSolid.Length && Main.tileSolid[cell.TileType] && !Main.tileSolidTop[cell.TileType];
                    if (!solid[y*width+x]) { passable[Bin(x,y)]++; open++; }
                }
                // A full page, including a single strip over the bank,
                // has no aisle. On a mixed page only the buried parts
                // need this constraint, not the entire surrounding shell.
                backfill = finishing==null && open==0 && state.Cells.Length==slots.Length;
                // Mixed pages can contain a solid face next to an open
                // workplace. Record where each column of the projected fill
                // rises from the bottom of this page (at most 64 rows).
                // Only a ranking hint. It does not certify physical support.
                if (open>0)
                {
                    baseTop=new byte[width];
                    for (int x=0;x<width;x++)
                    {
                        int row=height;
                        while (row>0 && solid[(row-1)*width+x]) row--;
                        baseTop[x]=(byte)row;
                    }
                }
                if (open==0 && !backfill)
                {
                    suspended=SuspendedFill();
                    backfill=suspended!=null;
                }
            }

            // A horizontal run can grow from any support below it. Other
            // runs must hang from a higher one. Finish the load-bearing
            // courses before descending under an overhang, or the worker
            // may leave its only reachable stair while the roof is open.
            // Only a projected order: real attachment is still checked by
            // PlacementGap. Thin frames retain their normal edge traversal.
            private bool[] SuspendedFill()
            {
                var hanging=new bool[slots.Length];
                bool mass=false;
                for (int y=height-2;y>=0;y--)
                {
                    for (int x=0;x<width;)
                    {
                        int start=x;
                        bool baseBelow=false;
                        while (x<width && solid[y*width+x])
                        {
                            int below=(y+1)*width+x;
                            baseBelow |= solid[below] && !hanging[below];
                            mass |= Buried(x,y);
                            x++;
                        }
                        if (!baseBelow && x>start)
                        {
                            for (int i=start;i<x;i++) hanging[y*width+i]=true;
                        }
                        x++;
                    }
                }
                return mass ? hanging : null;
            }

            private int Bin(int x,int y) => y/8*columns+x/8;

            private bool Buried(int x,int y) => x>0 && y>0 && x+1<width && y+1<height &&
                solid[y*width+x] && solid[y*width+x-1] && solid[y*width+x+1] &&
                solid[(y-1)*width+x] && solid[(y+1)*width+x];

            internal bool InFill(BlueprintWork state,Point p)
            {
                if (backfill) return width>1 && height>1;
                int x=p.X-state.X-left, y=p.Y-state.Y-top;
                return Buried(x,y) || Buried(x-1,y) || Buried(x+1,y) || Buried(x,y-1) || Buried(x,y+1);
            }

            // The page owns the remaining work. A station estimate must
            // neither wake a rejected slot nor advance the page.
            internal bool PendingLike(BlueprintWork state,WorldUse work,int x,int y)
            {
                int i=x-state.X-left, j=y-state.Y-top;
                if ((uint)i>=width || (uint)j>=height) return false;
                int offset=j*width+i;
                int slot=slots[offset];
                // A run may unlock its next tile, not an occupied cell
                // or an unrelated native refusal. This is a forecast only.
                if (waiting[offset]==ConstructionGap.Support) slot=Math.Abs(slot);
                if (slot<=0) return false;
                ref readonly var cell=ref state.Cells[slot-1];
                var tile=Main.tile[x,y];
                if (work.Operation=="place_wall")
                    return (cell.Layers&CaptureLayer.Wall)!=0 && cell.WallType==work.Selected.createWall && tile.wall==0;
                return (cell.Layers&CaptureLayer.Tile)!=0 && cell.TileType==work.Selected.createTile &&
                    (cell.ObjectId==0 || Main.tileSolidTop[cell.TileType]) && !tile.active();
            }

            internal void Defer(CaptureCell cell,ConstructionGap gap)
            {
                int offset = (cell.Y-top)*width+cell.X-left;
                if (gap == ConstructionGap.Support || gap == ConstructionGap.Shape || gap == ConstructionGap.Occupied ||
                    gap == ConstructionGap.Route || gap == ConstructionGap.Stance)
                    waiting[offset] = gap;
                if (gap == ConstructionGap.Occupied) occupied = offset;
                if (gap == ConstructionGap.Route && suspended!=null && solid[offset])
                {
                    // A different stance may still reach this course.
                    // Redirect only after two distinct trips failed there.
                    if (refused>=0 && refused!=offset && offset/width==refused/width)
                        blockedFace=offset;
                    refused=offset;
                }
            }

            private void Wake(int offset)
            {
                if (waiting[offset]==ConstructionGap.None || slots[offset] >= 0) return;
                if (crossing>=0 && crossing+width==offset) crossing=-1;
                waiting[offset] = ConstructionGap.None;
                if (!solid[offset]) { passable[Bin(offset%width,offset/width)]++; open++; }
                slots[offset] = -slots[offset];
                pending[Bin(offset%width,offset/width)]++;
            }

            // New material can unlock previously unsupported neighbours in
            // either direction. Keep the current cell selected for its other
            // layers and native hammer cycle. Unrelated failures stay asleep.
            internal void Changed(BlueprintWork state)
            {
                var work = state.Work;
                var area = work.Placement ?? new Rectangle(work.Point.X,work.Point.Y,1,1);
                int x0 = state.X+left, y0 = state.Y+top;
                if (suspended!=null && work.Operation=="place_tile" && !work.Placement.HasValue)
                {
                    // A terminal tile with just one neighbour has no other
                    // approach along this course. Finish it from the current
                    // jump before extending a roof across the launch lane.
                    int x=work.Point.X-x0, y=work.Point.Y-y0-1;
                    int i=y*width+x;
                    if ((uint)x<width && (uint)y<height && solid[i] && (y==0 || !solid[i-width]) &&
                        (x==0 || !solid[i-1]) && (x==width-1 || !solid[i+1])) tip=i;
                }
                if (!backfill && work.Operation=="place_tile" && !work.Placement.HasValue)
                {
                    int x=work.Point.X-x0, y=work.Point.Y-y0;
                    if (InFill(state,work.Point) || Below(work.Point)) edge=-1;
                    else if ((uint)x<width && (uint)y<height)
                    {
                        int next=y*width+x;
                        if (edge<0 || Math.Abs(edge%width-x)+Math.Abs(edge/width-y)!=1) heading=0;
                        else if (edge/width==y) heading=Math.Sign(next-edge);
                        edge=next;
                    }
                }
                for (int y=Math.Max(0,area.Top-y0-1);y<Math.Min(height,area.Bottom-y0+1);y++)
                    for (int x=Math.Max(0,area.Left-x0-1);x<Math.Min(width,area.Right-x0+1);x++)
                    {
                        int offset=y*width+x;
                        int index=Math.Abs(slots[offset])-1;
                        if (index==state.Index) continue;
                        // A newly supported object can span several
                        // cells. Offer it from this side of the support
                        // before another pass reshapes or seals the lane.
                        if (index>=0 && (slots[offset]>0 || waiting[offset]!=ConstructionGap.None) &&
                            state.Cells[index].ObjectId!=0 && solid[offset] &&
                            work.Operation=="place_tile" && work.Point.X==x0+x &&
                            // A hanging door beneath its lintel can close
                            // the only way back under an unfinished roof.
                            // Keep a newly supported object on the floor
                            // urgent, not one hanging from this new roof.
                            work.Point.Y>y0+y)
                            tip=offset;
                        Wake(offset);
                    }
                if (occupied >= 0)
                {
                    Wake(occupied);
                    occupied = -1;
                }
            }

            // Rank immutable source coordinates only. Each bin contains at
            // most 8x8 offsets. Distant bins cannot outrank a local hand.
            // A solid fill has no internal work aisle: finish the deep face
            // in reachable courses before sealing the way back to the bank.
            internal int Take(BlueprintWork state,Player body,int rx,int ry)
            {
                int x0 = state.X+left, y0 = state.Y+top;
                int cx = (int)(body.Center.X/16)-x0, cy = (int)(body.Center.Y/16)-y0;
                int xmin = body.Hitbox.Left/16-x0-rx, xmax = (body.Hitbox.Right-1)/16-x0+rx;
                int ymin = body.Hitbox.Top/16-y0-ry, ymax = (body.Hitbox.Bottom-1)/16-y0+ry;
                // Once an upper surface closes, the next hole is reachable
                // only below the feet. Body height adds upward reach, never
                // downward reach. Boarding a mount must not move the seam.
                int course = Math.Max(1,ry);
                int side = state.Order.Side, best = -1, bestCost = int.MaxValue;
                // Preserve the jump beside an unfinished face. Check only
                // the hand's horizontal span. Using the feet at the apex to
                // estimate standing reach would reverse the order mid-jump.
                int floorRow=(int)Math.Round(body.Bottom.Y/16)-y0;
                bool UpperFace()
                {
                    if (baseTop==null || open!=0 || body.gravDir!=1 || floorRow<=0 ||
                        floorRow>height || (uint)cx>=width || baseTop[cx]!=height) return false;
                    int standingTop=height-(body.height+15)/16-ry;
                    for (int x=Math.Max(xmin,0);x<=Math.Min(xmax,width-1);x++)
                    {
                        int y=baseTop[x];
                        if (y>=standingTop) continue;
                        int head=y*width+x;
                        if (slots[head]>0 || waiting[head]==ConstructionGap.Support) return true;
                    }
                    return false;
                }
                bool finishFace=UpperFace();
                bool ClosesJump(int x,int y)
                {
                    if (y>=floorRow || x<xmin || x>xmax || !solid[y*width+x]) return false;
                    if (finishFace && y<baseTop[x] && (Buried(x,y) || Buried(x,y-1) || Buried(x,y+1))) return true;
                    // Standing on this fill puts the row at y+course
                    // just beyond downward reach. Prefer another approach
                    // while that row is still at our feet. Only inspect
                    // the three adjacent slots, never wake or reject one.
                    int row=y+course;
                    if (open!=0 || body.gravDir!=1 || row>=height || row>ymax ||
                        row<floorRow || !Buried(x,y)) return false;
                    for (int col=Math.Max(0,x-1);col<=Math.Min(width-1,x+1);col++)
                    {
                        int below=row*width+col;
                        // A block under our own body already requires
                        // leaving this stance. Keep that route available
                        // instead of preferring an even higher seal.
                        if (solid[below] && waiting[below]==ConstructionGap.Stance)
                            return !body.Hitbox.Intersects(new Rectangle((x+x0)*16,(y+y0)*16,16,16));
                    }
                    return false;
                }
                if (tip>=0)
                {
                    int i=tip;
                    tip=-1;
                    if (slots[i]>0 && i%width>=xmin && i%width<=xmax) return Claim(i);
                }

                // A filled bay beneath a continuous floor has two working
                // faces. Finish the downward reach from the existing bank
                // first, then work back along the lower floor by column.
                int NextColumn()
                {
                    for (int i=0;i<bay.Width;i++)
                    {
                        int x=(Retreat<0 ? bay.Right-1-i : bay.Left+i)-x0;
                        for (int y=bay.Top-y0;y<Math.Min(bay.Bottom-y0,bay.Top-y0+course-1);y++)
                            if (slots[y*width+x]>0) return y*width+x;
                    }
                    for (int i=0;i<bay.Width;i++)
                    {
                        int x=(Retreat<0 ? bay.Right-1-i : bay.Left+i)-x0;
                        for (int y=bay.Bottom-y0-1;y>=bay.Top-y0;y--)
                            if (slots[y*width+x]>0) return y*width+x;
                    }
                    return -1;
                }
                if (bay.Width>0 && open==0)
                {
                    int next=NextColumn();
                    if (next>=0) return Claim(next);
                    bay=default;
                }
                int Cost(int x,int y,bool estimate=false)
                {
                    int deep = side < 0 ? width-1-x : x;
                    if (!estimate && suspended!=null && suspended[y*width+x])
                    {
                        // Descend from the inside towards the closest open
                        // end. The original bank can now be on the other side
                        // of a new wall and no longer offers a takeoff.
                        int edgeDistance=Math.Max(x,width-1-x);
                        return slots.Length*height + (y/course*width+edgeDistance)*height+y;
                    }
                    if (backfill) return ((height-1-y)/course*width+deep)*height+height-1-y;
                    int dx = Math.Max(0,Math.Max(xmin-x,x-xmax));
                    int dy = Math.Max(0,Math.Max(ymin-y,y-ymax));
                    int band = open>0 ? 0 : (height-1-y)/course;
                    return (band*256+dx+dy)*1024 + Math.Abs(cx-x)+Math.Abs(cy-y);
                }
                // Start at the nearest lower bound. A bin may have only
                // one remaining corner, so verify every other bin able
                // to beat the best actual slot, including continuity bonuses.
                const int platform=8, sameMaterial=16;
                int LowerBound(int k)
                {
                    int x=k%columns*8, y=k/columns*8;
                    int endX=Math.Min(width-1,x+7), endY=Math.Min(height-1,y+7);
                    if (backfill) return Cost(side<0 ? endX : x,endY,true);
                    // Solid structures advance one reachable course at a time.
                    // In a bin spanning courses only the lowest can win.
                    if (open==0) y=Math.Max(y,height-((height-1-endY)/course+1)*course);
                    int nearestX=Math.Min(endX,Math.Max(cx,x));
                    int nearestY=Math.Min(endY,Math.Max(cy,y));
                    return Cost(nearestX,nearestY)-platform-sameMaterial;
                }
                // A stationary worker may still be held by just one foot.
                // Test this once per Take and only for a competing trip.
                int remote=-1, remoteCost=int.MaxValue;
                bool? lip=null;
                bool AtLip()
                {
                    if (!lip.HasValue) lip=body.velocity==Vector2.Zero &&
                        CompanionRouteGrid.Classify(x0+cx,y0+floorRow)==CompanionRouteGrid.Air &&
                        CompanionNativeContact.ObservedSupport(body);
                    return lip.Value;
                }
                void Consider(int bin)
                {
                    int bx=bin%columns*8, by=bin/columns*8;
                    for (int y=Math.Min(height,by+8)-1;y>=by;y--)
                        for (int x=bx;x<Math.Min(width,bx+8);x++)
                        {
                            int slot=y*width+x;
                            if (slots[slot]<=0 || open>0 && solid[slot]) continue;
                            int cost=Cost(x,y);
                            if (!backfill)
                            {
                                ref readonly var cell=ref state.Cells[slots[slot]-1];
                                if (solid[slot])
                                {
                                    int deep = side < 0 ? width-1-x : x;
                                    // Leave near-side seals until after the other
                                    // work in reach. A roof and floor may be
                                    // several separate trips in the same column.
                                    // Put the projecting mass after one page
                                    // of courses. A positive penalty preserves
                                    // the bin lower bound. Even an overhang
                                    // remains selectable if the face stalls.
                                    if (ClosesJump(x,y)) cost+=((height+course-1)/course)*256*1024;
                                    cost += 128+deep+height-1-y;
                                    if ((x-cx)*side >= 0) cost += 512;
                                }
                                if (cell.TileType<Main.tileSolidTop.Length && Main.tileSolidTop[cell.TileType]) cost-=platform;
                                if (state.MaterialType>0 && body.HeldItem.type==state.MaterialType &&
                                    (body.HeldItem.createTile==cell.TileType && (cell.Layers & CaptureLayer.Tile)!=0 ||
                                     body.HeldItem.createWall==cell.WallType && cell.WallType!=0)) cost-=sameMaterial;
                            }
                            // The projected solid underneath was out of
                            // reach by route. Before leaving this lip for
                            // the same column, price one more course at
                            // hand equally. A positive cost preserves the
                            // bin bound. Neither slot is skipped or woken.
                            if (cost<bestCost && !backfill && open==0 && solid[slot] && body.gravDir==1 &&
                                y>=floorRow && y+1<height && (x<xmin || x>xmax) && solid[slot+width] &&
                                waiting[slot+width]==ConstructionGap.Route)
                            {
                                if (crossing==slot) cost+=256*1024;
                                else if (crossing<0 && cost<remoteCost && AtLip())
                                {
                                    remoteCost=cost;
                                    remote=slot;
                                    cost+=256*1024;
                                }
                            }
                            if (cost<bestCost) { bestCost=cost;best=slot; }
                        }
                }
                // An accepted placement creates a new face. Follow it
                // around corners before comparing unrelated elevations.
                // Keep the horizontal direction across a rise. Neither a
                // planned use nor a hammer swing creates another support.
                if (edge>=0 && open==0)
                {
                    int x=edge%width, y=edge/width;
                    int dir=heading!=0 ? heading : cx>x ? -1 : 1;
                    bool Available(int i,int j) => (uint)i<width && (uint)j<height &&
                        slots[j*width+i]>0 && !ClosesJump(i,j);
                    if (Available(x+dir,y)) return Claim(edge+dir);
                    if (Available(x-dir,y)) return Claim(edge-dir);
                    if (Available(x,y-1)) return Claim(edge-width);
                    if (Available(x,y+1)) return Claim(edge+width);
                    // When the course ends, a formerly distant tile on
                    // the same face can be in reach after moving along it.
                    // Offer it once before leaving for another elevation.
                    int last=edge;
                    edge=-1;
                    if (solid[last] && y>=ymin && y<=ymax)
                        for (int col=Math.Max(0,xmin);col<=Math.Min(width-1,xmax);col++)
                        {
                            int offset=y*width+col;
                            if (waiting[offset]!=ConstructionGap.Stance || !solid[offset] ||
                                slots[offset]>=0 || ClosesJump(col,y) || Buried(col,y)) continue;
                            ref readonly var cell=ref state.Cells[-slots[offset]-1];
                            if (cell.ObjectId!=0 || cell.TileType!=state.Cells[Math.Abs(slots[last])-1].TileType) continue;
                            Wake(offset);
                            return Claim(offset);
                        }
                }
                var candidates = open>0 ? passable : pending;
                int first=-1, lower=int.MaxValue;
                for (int k=0;k<pending.Length;k++)
                {
                    if (candidates[k]==0) continue;
                    int cost=LowerBound(k);
                    if (cost<lower) { lower=cost;first=k; }
                }
                if (first<0) return finishing?.Count>0 ? finishing.Dequeue() : -1;
                Consider(first);
                for (int k=0;k<pending.Length;k++)
                    if (k!=first && candidates[k]>0 && LowerBound(k)<bestCost) Consider(k);
                // A deep fill can put the next course on the far side of
                // the face we just raised. After a real failed trip, try
                // the nearest productive course before sending the whole
                // row across the same divide. Preserve far-to-near order
                // within reach. Nothing is skipped or marked as built.
                if (blockedFace>=0 && bay.Width==0 && open==0 && floorRow>0 &&
                    best/width==blockedFace/width && (best%width-cx)*side<0 &&
                    (best%width<xmin || best%width>xmax) && !suspended[best])
                {
                    int row=best/width;
                    if (side!=0 && row>=ymin && row<=ymax)
                    {
                        int start=side<0 ? Math.Min(xmax,width-1) : Math.Max(0,xmin);
                        int end=side<0 ? Math.Max(0,cx+1) : Math.Min(width-1,cx-1);
                        for (int x=start; (end-x)*side>=0; x+=side)
                        {
                            int slot=row*width+x;
                            if (slots[slot]<=0 || suspended[slot] || !solid[slot] ||
                                CompanionRouteGrid.Classify(x0+x,y0+row+1)!=CompanionRouteGrid.Solid) continue;
                            return Claim(slot);
                        }
                    }
                }
                // A continuous, already built deck is stronger evidence than
                // the projected support order on an irregular page. Preserve
                // its two work faces and the route around the outside.
                if ((!backfill || suspended!=null) && open==0 && solid[best])
                {
                    int floor=(int)Math.Round(body.Bottom.Y/16)-y0;
                    int bottom=best/width, x=best%width;
                    if (floor>=0 && floor+course<bottom && bottom-floor<=course*3 && solid[floor*width+x])
                    {
                        while (bottom+1<height && bottom-floor<course*3 && solid[(bottom+1)*width+x]) bottom++;
                        bool Column(int i)
                        {
                            if ((uint)i>=width || !solid[floor*width+i]) return false;
                            for (int y=floor+1;y<=bottom;y++) if (!solid[y*width+i]) return false;
                            return CompanionRouteGrid.Classify(x0+i,y0+floor)==CompanionRouteGrid.Solid;
                        }
                        int a=x,b=x;
                        while (x-a<rx*2 && Column(a-1)) a--;
                        while (b-x<rx*2 && Column(b+1)) b++;
                        if (a<b && Column(x))
                        {
                            bay=new Rectangle(a+x0,floor+1+y0,b-a+1,bottom-floor);
                            Retreat=a<width-1-b ? -1 : 1;
                            return Claim(NextColumn());
                        }
                    }
                }
                // A large closing object can be the last way back to a
                // finishing job. Offer a deeper sticky cell first while
                // the opening still exists. Do not walk through a nearer
                // web to reach a farther one. The normal stance and hand
                // checks decide whether the chosen cell is usable.
                if (finishing?.Count>0 && solid[best] && state.Cells[slots[best]-1].ObjectId!=0)
                {
                    int count=Math.Min(16,finishing.Count), chosen=-1;
                    int door=best%width;
                    for (int i=0;i<count;i++)
                    {
                        int item=finishing.Dequeue();
                        int x=state.Cells[item].X-left;
                        if (Math.Abs(x-door)>Math.Abs(cx-door)+1 &&
                            (chosen<0 || Math.Abs(x-door)>Math.Abs(state.Cells[chosen].X-left-door)))
                        {
                            if (chosen>=0) finishing.Enqueue(chosen);
                            chosen=item;
                        }
                        else finishing.Enqueue(item);
                    }
                    if (chosen>=0) return chosen;
                }
                // Only a winning local claim can carry the adjustment
                // across a change of footing. A scan alone owns no slot.
                if (remote>=0 && remoteCost<bestCost && best%width>=xmin && best%width<=xmax &&
                    best/width>=ymin && best/width<=ymax) crossing=remote;
                return Claim(best);
            }

            private int Claim(int slot)
            {
                if (crossing==slot) crossing=-1;
                int bin=Bin(slot%width,slot/width);
                if (!solid[slot]) { passable[bin]--; open--; }
                pending[bin]--;
                slots[slot]=-slots[slot];
                return -slots[slot]-1;
            }
        }
    }
}
