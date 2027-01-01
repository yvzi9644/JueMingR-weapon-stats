using System;
using System.Collections.Generic;
using JueMingR.Features.Blueprint;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Blueprint
{
    internal sealed partial class HostBlueprint
    {
        // Nearby dispatch range confers no edit permission. Use the exact
        // selected spans, or two four-column strips clipped to the same view.
        internal bool ScaffoldSiteAllowed(CompanionSite site, int x,int y,bool returning,Func<bool> removing=null)
        {
            if (site.Source!=this || !TaskSessionCurrent || !RedSceneReady || !TerrainKnown(x,y) || BlueProtects(x,y) ||
                ScaffoldPending(x,y,removing)) return false;
            bool current=site.Current;
            if (!current && (!returning || !site.Completed || !site.SessionCurrent)) return false;
            if (site.Red!=null)
                return site.Red.Contains(x,y) && redMap.At(x,y)==(current ? site.Red : null);
            return site.Blue.View==site.View && site.Blue.OriginX==site.X && site.Blue.OriginY==site.Y &&
                y>=site.Y && y<site.Y+site.View.Height && redMap.At(x,y)==null &&
                (x>=site.X-4 && x<site.X || x>=site.X+site.View.Width && x<site.X+site.View.Width+4);
        }

        // The guest native proof opens after its final selection check
        // and before the pick leaf. Exclude that exact call only, never
        // anyone else's in-flight hand or an outstanding predicted edit.
        internal bool ScaffoldPending(int x,int y,Func<bool> removing)
        {
            if (ReadTaskBuildDebt(x,y,out _)) return true;
            foreach (var proof in activeTaskBuildCalls)
                if (proof.Bounds.Contains(x,y) && (removing==null ||
                    !ReferenceEquals(proof.Removal?.TemporaryOwned,removing))) return true;
            return false;
        }

        // Count each candidate's worst remaining demand in the current
        // projection, including optional substitutions and consumed wand
        // ingredients. The watch spans the read and all subsequent debits.
        internal sealed class ScaffoldReserve : IDisposable
        {
            private readonly HostBlueprint owner;
            private readonly long id, policy, stamp;
            private readonly BlueprintPlacementCatalog catalog;
            internal ScaffoldReserve(HostBlueprint source,CompanionSite site)
            {
                owner=source;
                catalog=source.MaterialCatalog;
                policy=source.substitutionRevision;
                id=++source.projectionMatchWatch;
                source.projectionChanges.Watch(id,new BlueprintProjectionBounds(site.X,site.Y,site.View.Width,site.View.Height),
                    null,0,1,null,(area,layers)=>(layers & 1)!=0,null);
                if (!source.projectionChanges.TryGetBuildStamp(id,0,out stamp)) stamp=-1;
            }

            internal bool Current => catalog!=null && owner.MaterialCatalog==catalog && policy==owner.substitutionRevision &&
                stamp>=0 && owner.projectionChanges.IsBuildCurrent(id,0,stamp);

            internal bool Count(CompanionSite site, CaptureCell cell,IReadOnlyList<CaptureObject> objects,
                int[] types,long[] totals)
            {
                if ((cell.Layers & CaptureLayer.Tile)==0) return true;
                int x=site.X+cell.X,y=site.Y+cell.Y;
                if (!TerrainKnown(x,y) || owner.PendingTaskBuildLayers(x,y)!=0) return false;
                if (Main.tile[x,y].active() && owner.TaskSameBody(site.Blue,cell,objects,TaskTileBody)) return true;
                var shape=DemolitionObject(cell,objects);
                if (shape.HasValue && (shape.Value.X!=cell.X || shape.Value.Y!=cell.Y)) return true;
                var product=catalog.Tile(cell,shape);
                if (product==null) return false;
                bool seed=CompanionMaterial.SeedRecipe(owner,cell,out var recipe);
                for (int i=0;i<types.Length;i++)
                {
                    int type=types[i];
                    if (seed && type==recipe.BaseItem &&
                        (!Main.tile[x,y].nactive() || Main.tile[x,y].type!=recipe.BaseTile)) totals[i]++;
                    if (type==ItemID.StoneBlock && cell.TileType<Main.tileMoss.Length && Main.tileMoss[cell.TileType] &&
                        !CompanionMaterial.MossBase(cell,Main.tile[x,y])) totals[i]++;
                    if (owner.SubstitutionSupplyFor(product.ConsumeItemType,type)) totals[i]+=Math.Max(1,product.Units);
                }
                return true;
            }

            public void Dispose() => owner.projectionChanges.Unwatch(id);
        }
    }
}

