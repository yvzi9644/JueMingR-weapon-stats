using System;
using System.Collections.Generic;
using JueMingR.Features.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Blueprint
{
    internal sealed partial class HostBlueprint
    {
        // A projection view contains its mask and mirror policy. A red component
        // is immutable until edited. Neither identity changes on a pick hit.
        internal readonly struct CompanionSite
        {
            internal readonly HostBlueprint Source;
            internal readonly BlueprintProjectionPlacement Blue;
            internal readonly BlueprintProjectionView View;
            internal readonly RedRegion Red;
            internal readonly int X, Y;
            private readonly long session;
            private readonly string scope;
            private readonly float distance;
            internal CompanionSite(HostBlueprint source, BlueprintProjectionPlacement blue, RedRegion red, float distance)
            {
                Source = source; Blue = blue; Red = red; View = blue?.View;
                X = blue?.OriginX ?? red.Bounds.Left; Y = blue?.OriginY ?? red.Bounds.Top;
                session = source.generation; scope = source.projectionBoundScope;
                this.distance = distance;
            }

            internal bool Same(CompanionSite other) =>
                Source == other.Source && session == other.session && scope == other.scope &&
                Blue == other.Blue && Red == other.Red && X == other.X && Y == other.Y && View == other.View;

            internal bool SessionCurrent => Source != null && Source.TaskSessionCurrent && session == Source.generation &&
                scope == Source.projectionBoundScope;
            internal bool Current => SessionCurrent && (Red != null ? Source.IsRedCurrent(Red) :
                    Blue.OriginX == X && Blue.OriginY == Y && Blue.View == View && Source.projectionScene.Contains(Blue));

            internal CaptureCell Actionable(CaptureCell cell, IReadOnlyList<CaptureObject> objects, ushort exclude,
                out bool unknown)
            {
                var selection = Source.SelectProjectionTarget(Blue,cell,DemolitionObject(cell,objects));
                unknown = selection.UnknownBits != 0;
                ushort layers = (ushort)(selection.RequiredBits & ~selection.UnknownBits & ~exclude);
                return new BlueprintConstructionSelection(layers,0,selection.CapabilityRevision).Apply(cell);
            }

            // A protected support cannot become a demolition target until
            // the worker has actually moved. Ask the same replacement policy
            // whether moving would expose work, never bypass the protection.
            internal bool ConflictingSupport(CaptureCell cell,IReadOnlyList<CaptureObject> objects) =>
                Source.RemoveConflictsEnabled && Source.DemolitionSource.TryRead(X+cell.X,Y+cell.Y,out var sample) &&
                (Source.ReplacementLayers(Blue,cell,DemolitionObject(cell,objects),sample,TaskTileBody) & TaskTileBody) != 0;

            internal bool Completed => Blue != null ? Blue.CompletedByWorldMatch : Source.RedCompleted(Red);
            internal bool CatalogReady => Source.MaterialCatalog != null;
            internal string Caption => Blue != null ? "蓝图 · " + Blue.Name :
                "红图 · " + (Red.Bounds.RightExclusive - X) + " × " + (Red.Bounds.BottomExclusive - Y);

            internal bool Near(Rectangle body, int range = 48)
            {
                if (Blue != null) return Distance(body, X, Y, X + View.Width, Y + View.Height) <= range * range;
                // Point queries over just the actor's neighbourhood exclude
                // holes and diagonal corner misses even on a world-size region.
                for (int y = (body.Top - range - 1) >> 4; y <= (body.Bottom + range) >> 4; y++)
                    for (int x = (body.Left - range - 1) >> 4; x <= (body.Right + range) >> 4; x++)
                        if (Distance(body, x, y, x + 1, y + 1) <= range * range && Red.Contains(x, y)) return true;
                return false;
            }

            internal (long Done, long Total) Progress()
            {
                if (Red != null) return (Source.RedEmptyCells(Red), Red.Area);
                var match = Blue.Match;
                if (match == null || match.TargetView != View || match.OriginX != X || match.OriginY != Y ||
                    !Source.ProjectionQualificationCurrent(Blue)) return (-1, 0);
                return (match.Matches, Blue.Qualification.EffectiveRequiredLayerCount);
            }

            internal static int Compare(CompanionSite a, CompanionSite b)
            {
                int d = a.distance.CompareTo(b.distance);
                if (d != 0) return d;
                if (a.Red != null) return b.Red == null ? 1 : a.Red.Id.CompareTo(b.Red.Id);
                return b.Red != null ? -1 : a.Blue.Identity.ProjectionGeneration.CompareTo(b.Blue.Identity.ProjectionGeneration);
            }
        }

        // Use the same finite placement catalogue as the player's builder.
        // A createTile value alone does not identify a platform or chair.
        internal sealed class CompanionMaterial
        {
            private readonly HostBlueprint owner;
            private readonly Player player;
            private readonly CaptureCell requested;
            private readonly CaptureObject? shape;
            private readonly BlueprintPlacementCatalog catalog;
            private readonly BlueprintPlacementDescriptor nominal;
            private BlueprintPlacementDescriptor selected, output;
            private Item selectedItem;
            internal int? Cycle { get; private set; }
            internal CaptureCell Cell { get; private set; }
            internal CaptureObject? Object { get; private set; }

            internal CompanionMaterial(HostBlueprint owner, Player player, CaptureCell requested, CaptureObject? shape = null, bool wall = false)
            {
                this.owner = owner;
                this.player = player;
                this.requested = requested;
                this.shape = shape;
                catalog = owner.MaterialCatalog;
                nominal = wall ? catalog?.Wall(requested.WallType) : catalog?.Tile(requested,shape);
            }

            internal bool Select(Item item, bool alternative)
            {
                if (nominal == null) return false;
                if (!alternative) return Accept(item,nominal);
                if (nominal.Kind == BlueprintPlacementKind.Tile && (nominal.RequiresSubstrate || Main.tileMoss[requested.TileType])) return false;
                foreach (var variant in catalog.Substitution.CandidatesForItem(nominal,item.type,owner.substitutionPolicy))
                    if (Accept(item,variant)) return true;
                return false;
            }

            // Stone is the in-place substrate for moss. Gray brick would
            // yield a different tile and must not satisfy this recipe.
            internal static bool MossBase(CaptureCell target,Tile tile) =>
                tile.nactive() && MossSubstrate(target,tile.type);

            // Use exactly the catalogued single-cell recipe. A seed icon
            // alone is not a recognised producer, and a display-only or
            // ambiguous object must never cause a base to be placed.
            internal static bool SeedRecipe(HostBlueprint owner,CaptureCell target,out BlueprintSubstrateRecipe recipe)
            {
                recipe=null;
                return (target.Layers&CaptureLayer.Tile)!=0 &&
                    BlueprintSubstrateRecipe.TryGet(target.TileType,out recipe) &&
                    owner.MaterialCatalog?.Substrate(target)!=null;
            }

            internal static bool Converts(Item item,int basis) =>
                item.createTile>=0 && (Main.tileMoss[item.createTile] && basis==Terraria.ID.TileID.Stone ||
                    BlueprintSubstrateRecipe.TryGet(item.createTile,out var recipe) && item.consumable &&
                    item.type==recipe.ConversionItem && recipe.BaseTile==basis);

            internal static int MossItem(HostBlueprint owner,CaptureCell target) =>
                owner.MaterialCatalog?.Tile(target)?.UseItemType ?? 0;

            private bool NativeOutput(Item item, BlueprintPlacementDescriptor source,
                out BlueprintPlacementDescriptor result, out int? cycle)
            {
                result = source;
                cycle = null;
                if (item.type != source.UseItemType) return false;
                var wand = item.GetFlexibleTileWand();
                if (item.tileWand > 0)
                {
                    // A fixed wand places its own tile while vanilla debits
                    // one separate stack. The worker owns that stack check.
                    var producer = source.Producer;
                    return wand == null && !item.consumable && !shape.HasValue &&
                        source.Kind == BlueprintPlacementKind.Tile && !source.RequiresObject && !source.RequiresSubstrate &&
                        source.Width == 1 && source.Height == 1 && source.Units == 1 &&
                        producer?.Kind == BlueprintSpecialProducerKind.TileWand && producer.ConsumesBucket && !producer.ConsumesHeld &&
                        producer.BucketItemType == item.tileWand && source.ConsumeItemType == item.tileWand &&
                        item.createTile == source.TileType && item.placeStyle == source.Style;
                }
                if (wand != null)
                {
                    // Books, jars and gnomes are themselves consumed, but a
                    // native cycle picks their appearance. Only accept this
                    // single-stack form, never a separate wand/ammo pair.
                    var producer = source.Producer;
                    if (producer?.Kind != BlueprintSpecialProducerKind.Flexible ||
                        !producer.ConsumesHeld || producer.ConsumesBucket || wand.ConsumesAmmoItem ||
                        producer.BucketItemType != item.type || !item.consumable || source.Units != 1 ||
                        source.ConsumeItemType != item.type || !shape.HasValue ||
                        !Terraria.ObjectData.TileObjectData.CustomPlace(source.TileType,source.Style) ||
                        !producer.TryCycle(0,out var offset) ||
                        !wand.TryGetPlacementOption(player,Player.FlexibleWandRandomSeed,offset,out var option,out var supply) ||
                        supply != item || option.TileIdToPlace != source.TileType || option.TileStyleToPlace != source.Style)
                        return false;
                    cycle = offset;
                    return true;
                }
                if (!BasicPlacement(source)) return false;
                if (source.Kind == BlueprintPlacementKind.Wall) return item.createWall == source.WallType;
                int type = item.createTile, style = item.placeStyle;
                if (type != source.TileType || style != source.Style) return false;
                if (type == Terraria.ID.TileID.Torches) player.BiomeTorchPlaceStyle(ref type,ref style);
                if (type == Terraria.ID.TileID.Campfire) player.BiomeCampfirePlaceStyle(ref type,ref style);
                return type == source.TileType && style == source.Style ||
                    catalog.Substitution.TryEffectiveTile(source,type,style,owner.substitutionPolicy,out result);
            }

            private bool Accept(Item item, BlueprintPlacementDescriptor source)
            {
                if (!NativeOutput(item,source,out var result,out var cycle)) return false;
                var cell = requested;
                var obj = shape;
                if (result != nominal && !catalog.Substitution.TryCreateExecution(requested,shape,result,
                    owner.substitutionPolicy,out cell,out obj)) return false;
                if (shape.HasValue)
                {
                    // This hand owns the original footprint and native origin.
                    // A new proposal cannot silently move either one.
                    var from = shape.Value;
                    if (!obj.HasValue) return false;
                    var to = obj.Value;
                    if (from.X != to.X || from.Y != to.Y || from.Width != to.Width || from.Height != to.Height ||
                        from.OriginX != to.OriginX || from.OriginY != to.OriginY || from.Direction != to.Direction) return false;
                }
                selected = source;
                selectedItem = item;
                Cycle = cycle;
                output = result;
                Cell = cell;
                Object = obj;
                return true;
            }

            internal bool Current(Item item)
            {
                // The player may change the substitution policy during travel.
                // Recheck the very same source and output, never repick here.
                if (owner.MaterialCatalog != catalog || !NativeOutput(item,selected,out var result,out var cycle) ||
                    result != output || cycle != Cycle) return false;
                if (selected == nominal) return true;
                foreach (var variant in catalog.Substitution.CandidatesForItem(nominal,item.type,owner.substitutionPolicy))
                    if (variant == selected) return true;
                return false;
            }

            internal bool Applied(int x, int y) =>
                owner.DemolitionSource.TryRead(x,y,out var actual) &&
                BlueprintMaterialSteps.SameBody(Cell,actual,catalog,output.Kind == BlueprintPlacementKind.Wall) == BlueprintBodyState.Same;

            internal bool LegacyAttachment(int x,int y)
            {
                var tile = Main.tile[x,y];
                var item = selectedItem;
                if (!Object.HasValue || Object.Value.Width != 1 || Object.Value.Height != 1 || tile.active() ||
                    !Current(item) || LavaBlocksPlacement(tile,item) || !LegacyLiquidAllowed(tile,item)) return false;
                if (output.TileType != Terraria.ID.TileID.Torches)
                    return BlueprintPlacementQuery.LegacyPlant(x,y,output.TileType,output.Style);
                // The target is the selected (possibly substituted) style;
                // don't borrow the owner's biome or current build flight.
                return owner.DemolitionSource.TryDescribeTarget(Object.Value,Cell,x-Cell.X,y-Cell.Y,out var target) &&
                    owner.ReadTorchAttachment(x,y,true,out var cells,out var flattened) && !flattened &&
                    MatchTorchAttachment(x,y,output.Style,target,cells);
            }
        }

        internal static float Distance(Rectangle body, int left, int top, int right, int bottom)
        {
            float dx = Math.Max(0, Math.Max(left * 16 - body.Right, body.Left - right * 16));
            float dy = Math.Max(0, Math.Max(top * 16 - body.Bottom, body.Top - bottom * 16));
            return dx * dx + dy * dy;
        }

        // Owned only by a visible action page. No world/tile observation,
        // catalog request or template read is initiated by preview.
        internal sealed class NearbySites
        {
            internal readonly List<CompanionSite> Sites = new List<CompanionSite>();
            private HostBlueprint source;
            private long generation, revision;
            private Rectangle body;
            private bool redReady;
            private IReadOnlyList<RedRegion> regions;
#if DEBUG
            internal int Queries { get; private set; }
#endif
            internal void Clear() { source = null; regions = null; Sites.Clear(); }

            internal void Refresh(HostBlueprint next)
            {
                if (next == null || !next.ControlsEnabled || !next.ProjectionPersistenceReady || next.player == null)
                { Clear(); return; }
                bool ready = next.RedSceneReady;
                Rectangle bounds = next.player.Hitbox;
                if (next == source && generation == next.generation && revision == next.SceneRevision &&
                    regions == next.RedRegions && ready == redReady && bounds == body) return;
                source = next; generation = next.generation; revision = next.SceneRevision;
                regions = next.RedRegions; redReady = ready; body = bounds;
                Sites.Clear();
#if DEBUG
                Queries++;
#endif
                foreach (var blue in next.projectionScene)
                {
                    if (!blue.Positioned || blue.Summary == null || !blue.Opened || blue.CompletedByWorldMatch) continue;
                    float d = Distance(body, blue.OriginX, blue.OriginY, blue.OriginX + blue.Summary.Width, blue.OriginY + blue.Summary.Height);
                    if (d <= 48 * 48) Sites.Add(new CompanionSite(next, blue, null, d));
                }
                if (ready && regions.Count != 0)
                {
                    for (int y = (body.Top - 49) >> 4; y <= (body.Bottom + 48) >> 4; y++)
                        for (int x = (body.Left - 49) >> 4; x <= (body.Right + 48) >> 4; x++)
                        {
                            float d = Distance(body, x, y, x + 1, y + 1);
                            if (d > 48 * 48) continue;
                            var red = next.redMap.At(x, y);
                            if (red == null) continue;
                            int index = Sites.Count - 1;
                            while (index >= 0 && Sites[index].Red != null && Sites[index].Red != red) index--;
                            if (index < 0 || Sites[index].Red == null) Sites.Add(new CompanionSite(next, null, red, d));
                            else
                            {
                                var candidate = new CompanionSite(next, null, red, d);
                                if (CompanionSite.Compare(candidate, Sites[index]) < 0) Sites[index] = candidate;
                            }
                        }
                }
                if (Sites.Count > 1) Sites.Sort(CompanionSite.Compare);
            }
        }
    }
}
