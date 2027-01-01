using System;
using System.Collections.Generic;
using JueMingR.Features.Blueprint;
using JueMingR.TerrariaHost.Tools;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.Enums;
using Terraria.ID;
using Terraria.ObjectData;

namespace JueMingR.TerrariaHost.Blueprint
{
    // Blueprint chooses current targets. ToolUse alone owns the temporary
    // selection, native input and use token. Neither owner records completion:
    // actual native writes invalidate the existing full world-match proof.
    internal sealed partial class HostBlueprint
    {
        private sealed class BuildSource
        {
            internal int Slot, Type, Stack;
            internal int Maximum;
            internal bool Primary;
            internal bool Cleanup;
            internal Item Item;
        }
        private sealed class BuildFlight
        {
            internal BlueprintBuildTarget Target;
            internal Player Player;
            internal BuildSource Source;
            internal BuildSource[] Dependencies;
            internal ulong DependencySlots;
            internal int Direction;
            internal ToolBuildCursorMode CursorMode;
            internal int SmartDirection, SmartDirectionY;
            internal bool SmartNeutralRequired;
            internal long SmartNeutralFrame = -1;
            internal SmartPlatformInputProof SmartProof;
            internal long SmartLookupFrame = -1;
            internal bool SmartLookupValid, SettledConsumption, EmptySupplySettled, SettledSupplyPreparationPending;
            internal long Token, Generation;
            internal bool Checked, Rejected, Started, Chosen, Entered;
            internal BlueprintBuildOperation Operation { get { return Target.Operation; } }
            internal ToolInputGesture InputGesture;
            internal int AccessoryMaximum;
            internal CaptureCell[,] TorchPreparation;
            internal long TorchPreparationGeneration;
        }
        internal sealed class BuildContainerReceipt
        {
            internal BlueprintProjectionIdentity Identity;
            internal long Session, Token, Flight;
            internal int X, Y, Type, Style, Action;
            internal BlueprintProjectionBounds Bounds;
            internal bool Sent, Resolved;
        }
        private sealed class BuildUnconfirmed
        {
            internal int Left, Top, Right, Bottom;
            internal BlueprintPlacementKind Kind;
            internal ushort Layers;
        }
        private HostTools buildTools;
        private BuildFlight preparedBuild, activeBuild;
        private long buildFlightGeneration;
        // Packet 34 is the one original container request with an explicit
        // success/failure reply. It has no user token, so retain its coordinate
        // obligation even after a projection is removed; a later same-position
        // request cannot accidentally consume the old reply. Session exit ends it.
        private BuildContainerReceipt buildContainer;
        private readonly List<BuildUnconfirmed> buildUnconfirmed = new List<BuildUnconfirmed>();
        private Player buildUnknownPlayer;
        private object buildUnknownWorld, buildUnknownSocket;
        private int buildUnknownMode;
#if DEBUG
        internal long BuildCandidateChecks { get; private set; }
        internal long BuildNativeChoices { get; private set; }
        internal long BuildNativeChecks { get; private set; }
        internal long BuildUsesStarted { get; private set; }
        internal long BuildUnknownResults { get; private set; }
        internal long BuildEligibilityReads { get; private set; }
        internal long BuildReachSourceReads { get; private set; }
#endif
        internal void AttachBuildTools(HostTools tools)
        {
            buildTools = tools;
            if (tools == null) return;
            tools.BuildEnabled = () => (AutoBuildEnabled || AutoDemolishEnabled && RedRegions.Count != 0) && HasSession;
            tools.BuildChoice = ChooseConstruction;
            tools.BuildReady = () => preparedBuild != null && CanBuildAutomatically(tools.Player) ||
                preparedRemoval != null && RemovalEnabled(preparedRemoval) && CanRemoveAutomatically(tools.Player);
            MaterialBuildDemand = () => AutoBuildEnabled && HasSession;
            InitializeBuildSupply();
            InitializeWiringBuild();
            tools.Items.HasConstructionPending=()=>wiringReply!=null;
            tools.Items.ConstructionPendingProtected=WiringPendingMaterial;
            tools.Items.AllowsOwnedConstructionMaterial=AllowsWiringReplyMaterial;
            tools.BuildPendingMaterial=WiringPendingMaterial;
            tools.BuildNeutralLookup=ObserveAutomaticBuildNeutral;
        }
        private bool CanRetainBuildIntent(Player p, bool forPreparation, bool ownedPreparationIntent = false)
        {
            return Shell?.EditingZones != true && AutoBuildEnabled && ControlsEnabled && buildTools != null && buildTools.Available && HasSession &&
                ReferenceEquals(p, player) && !State.Active && !HasActiveCaptureWork && !ProjectionEditing && pendingProjection == null && !deletePending &&
                (ownedPreparationIntent ? buildTools.CanRetainBuildPreparationIntent(p) : buildTools.CanRetainUse(p, false)) &&
                (forPreparation || !buildTools.ManualLeft) && !buildTools.ManualRight && !p.ghost && !p.noBuilding;
        }
        private bool CanBuildAutomatically(Player p, bool prepareOnly = false)
        {
            bool allowed = CanRetainBuildIntent(p, prepareOnly) && buildTools.Input.CanRunAutomaticActions;
#if JMR_BLUEPRINT_DIAGNOSTIC
            BlueprintBuildTrace.Hit(BuildTraceStage.AutomaticGate,allowed?BuildTraceReason.Passed:BuildTraceReason.AutomaticGateFalse);
#endif
            return allowed;
        }
        internal bool OwnsAutomaticBuildInput(Player p)
        { return ReferenceEquals(p, player) && buildTools?.Use.Building == true && buildTools.Use.ActionValid; }
        private void AdvanceAutomaticBuild()
        {
            // Receipt endpoints own cleanup after admission. Once settled or
            // unknown, retain no old projection transport through its hint.
            if(buildMaterialPreparation?.HasWork!=true || buildMaterialPreparation.Unknown || buildMaterialPreparation.Returning)
            ClearBuildSupplyHint();
#if JMR_BLUEPRINT_DIAGNOSTIC
            BlueprintBuildTrace.Hit(BuildTraceStage.Advance);
#endif
            var p = buildTools?.Player;
            AdvanceContainerNames(p);
            if (p == null || !CanRetainBuildIntent(p, true) ||
#if JMR_BLUEPRINT_DIAGNOSTIC
                !BlueprintBuildTrace.Gate(MaterialInventory?.Ready == true,BuildTraceReason.InventoryNotReady,BuildTraceStage.Advance))
#else
                MaterialInventory?.Ready != true)
#endif
            {
#if JMR_BLUEPRINT_DIAGNOSTIC
                BlueprintBuildTrace.Count(p==null?BuildTraceReason.NoPlayer:BuildTraceReason.PreparedCleared);
#endif
                preparedBuild = null;
                if (p != null && CanRetainBuildIntent(p, true, true)) return;
                ClearBuildContinuation(); return;
            }
            // Main.Update can return without a world/input epoch. That is no
            // cancellation: keep the suggestion, but do no discovery/preflight.
            // Pick and each native consumer still validate current permission,
            // source and geometry before this prepared work can own any input.
            // Inventory publication can precede the first qualified placement
            // catalog. No semantic planning is legal in that transition.
            if (!buildTools.Input.CanRunAutomaticActions || MaterialCatalog==null) return;
            substitutionCandidateBudget = 64;
            substitutionPlanningPending = false;
            int allowance = 64;
            AdvanceNearBuildPlan(p,ref allowance);
            if(ContinueBuildSupply(p,ref allowance))return;
            AdvanceAutomaticBuildSelection(p,ref allowance);
        }
        private void AdvanceAutomaticBuildSelection(Player p,ref int allowance)
        {
            try
            {
            // Exact preparation/return remains its original owner's finite
            // responsibility. It cannot grant a foreign business group order.
            if(preparedBuild!=null && BuildFlightCurrent(preparedBuild,false) && PreparedBuildPriorityCurrent(preparedBuild,p))return;
            preparedBuild=null;
            if(BuildContinuationCurrent(p))
            {
                while(allowance>0)
                {
                    BlueprintBuildTarget target;BuildOperationPlan plan;
                    var search=TryPreferredBuild(p,out target,out plan);
                    if(search==PreferredBuildSearch.Found)
                    {
                        BuildFlight preferred;
                        if(PrepareBuildCandidate(target,p,ref allowance,out preferred,plan)){preparedBuild=preferred;return;}
                        if(target.Readiness==BlueprintBuildReadiness.Deferred)return;
                        continue;
                    }
                    if(search==PreferredBuildSearch.BudgetPending || search==PreferredBuildSearch.SourcePending)return;
                    if(search==PreferredBuildSearch.CurrentGroupInvalid)ClearBuildContinuation();
                    break;
                }
            }
            else if(buildContinuation!=null)ClearBuildContinuation();
            // Only a complete, current NoRunnable result reaches ordinary
            // selection. Budget and source uncertainty never serve another
            // material, even at a natural ToolUse selection boundary.
            while(allowance>0)
            {
                BlueprintBuildTarget target;
                if(!TryGetBuildTarget(out target))break;
                if(IsUnfinishedBuildTarget(target))break;
                BuildOperationPlan plan;BlueprintBuildWait wait;ulong slots;
                if(!TryPlanBuild(target,p,PreferredBuildSourceHint(p),out plan,out wait,out slots))
                {if(substitutionPlanningPending || target.Readiness==BlueprintBuildReadiness.Deferred)return;RegisterPlannedBuildWait(target,wait,slots);NotifyBuildAttempt(target);continue;}
                BuildFlight next;
                if(PrepareBuildCandidate(target,p,ref allowance,out next,plan)){preparedBuild=next;return;}
                if(target.Readiness==BlueprintBuildReadiness.Deferred)return;
                NotifyBuildAttempt(target);
            }
            }
            finally
            {
                // A NoRunnable discovery ticket may lend the rest of this
                // Update to ordinary selection. Every early Pending/Deferred
                // exit must return an unbound receipt, never hold it for I/O.
                if(buildMaterialPreparation?.Ready==true && buildSupplyTarget==null && buildSupplyDiscovery==null)
                    buildMaterialPreparation.RequestReturn();
            }
        }
        private bool TryPrepareBuild(BlueprintBuildTarget target, Player p, out BuildFlight result)
        { return TryPrepareSelectedBuild(target, p, out result, null); }
        private bool TryPrepareSelectedBuild(BlueprintBuildTarget target, Player p, out BuildFlight result, BuildOperationPlan plan)
        {
            target = plan?.ExecutionTarget ?? target;
            target.Readiness=BlueprintBuildReadiness.Deferred;
#if JMR_BLUEPRINT_DIAGNOSTIC
            BlueprintBuildTrace.Hit(BuildTraceStage.Prepare);
            DiagnosticTarget(target,BuildTraceStage.Prepare,BuildTraceReason.Candidate);
#endif
            result = null;
            if (!IsBuildTargetCurrent(target))
            {
#if JMR_BLUEPRINT_DIAGNOSTIC
                DiagnosticReject(target,BuildTraceStage.Prepare,BuildTraceReason.TargetStale);
#endif
                return DeferBuildTarget(target);
            }
            if (target.Operation == null && !BasicPlacement(target.Placement))
            {
#if JMR_BLUEPRINT_DIAGNOSTIC
                DiagnosticReject(target,BuildTraceStage.Prepare,BuildTraceReason.Unsupported);
#endif
                return InvalidBuildTarget(target);
            }
            if (IsUnconfirmedTarget(target))
            {
#if JMR_BLUEPRINT_DIAGNOSTIC
                DiagnosticReject(target,BuildTraceStage.Prepare,BuildTraceReason.Unconfirmed);
#endif
                // The original unknown receipt is untouched. Its exact
                // protection blocks only this new admission, not other work.
                target.Readiness=BlueprintBuildReadiness.BlockedNow;return false;
            }
            if (target.Bounds.Left < 6 || target.Bounds.Top < 6 || target.Bounds.Right >= Main.maxTilesX - 6 || target.Bounds.Bottom >= Main.maxTilesY - 6)
            {
#if JMR_BLUEPRINT_DIAGNOSTIC
                DiagnosticReject(target,BuildTraceStage.Prepare,BuildTraceReason.WorldBounds);
#endif
                return InvalidBuildTarget(target);
            }
            if (!BuildRetryReady(target)) return false;
            if (target.Operation != null) return TryPrepareConstructionBuild(target, p, out result, plan);
            // Object members can retain a foreground Body while this lane
            // places their wall. Only a Tile descriptor owns a tile type;
            // Wall deliberately uses -1 and never borrows container gating.
            if (target.Placement.Kind == BlueprintPlacementKind.Tile && target.Body != null &&
                TileID.Sets.IsAContainer[target.Placement.TileType] && buildContainer != null)
            { WaitForBuild(target, BlueprintBuildWait.Container);
#if JMR_BLUEPRINT_DIAGNOSTIC
                DiagnosticReject(target,BuildTraceStage.Prepare,BuildTraceReason.ContainerWaiting);
#endif
                return false; }
            int slot = plan == null ? -1 : PlannedBuildToolSlot(p, plan);
            // The arbiter chose an exact source. Revocation requires a new
            // plan, never silently selecting another same-type live Item.
            if (plan != null && slot < 0) { WaitForBuild(target, BlueprintBuildWait.Material, retryPending: true); return false; }
            var hint = PreferredBuildSourceHint(p);
            if (slot < 0 && hint != null && hint.Type == target.Placement.UseItemType && hint.Slot < MaterialInventory.Slots.Count)
            {
                var snapshot = MaterialInventory.Slots[hint.Slot];
                if (snapshot.Slot == hint.Slot && snapshot.Eligible && snapshot.ItemType == hint.Type && snapshot.Stack > 0) slot = hint.Slot;
            }
                if (slot < 0) foreach (var source in MaterialInventory.Slots)
                if (source.Eligible && source.ItemType == target.Placement.UseItemType && source.Stack > 0 &&
#if JMR_BLUEPRINT_DIAGNOSTIC
                    DiagnosticMaterialEligible(source.ItemType,buildTools.BuildInventoryEligible(source.Slot, p.inventory[source.Slot])))
#else
                    buildTools.BuildInventoryEligible(source.Slot, p.inventory[source.Slot]))
#endif
                { slot = source.Slot; break; }
            if (slot < 0) { WaitForBuild(target, BlueprintBuildWait.Material);
#if JMR_BLUEPRINT_DIAGNOSTIC
                if(BlueprintBuildTrace.Active)BlueprintBuildTrace.Current.Supply(target.Placement.UseItemType,false,buildSupplyRevision,false);
                DiagnosticReject(target,BuildTraceStage.Prepare,BuildTraceReason.MissingMaterial);
#endif
                return false; }
            var item = p.inventory[slot];
            int direction = target.Placement.Direction == (int)TileObjectDirection.PlaceLeft ? -1 :
                target.Placement.Direction == (int)TileObjectDirection.PlaceRight ? 1 : p.direction;
            if (item.createTile == TileID.MinecartTrack) direction = BlueprintTrackMirror.Facing(target.Cell.FrameX, direction);
            if (p.pulley && p.pulleyDir == 2 && direction != p.direction ||
                !p.IsInTileInteractionRange(target.WorldX, target.WorldY, TileReachCheckSettings.Simple, item.tileBoost + p.blockRange))
            { WaitForBuild(target, BlueprintBuildWait.Player);
#if JMR_BLUEPRINT_DIAGNOSTIC
                DiagnosticReject(target,BuildTraceStage.Prepare,BuildTraceReason.PlayerReachOrPulley);
#endif
                return false; }
            if (!NativeBuildGeometry(target, p, item, direction))
            {
#if JMR_BLUEPRINT_DIAGNOSTIC
                DiagnosticReject(target,BuildTraceStage.Prepare,BuildTraceReason.GeometryRejected);
#endif
                return false;
            }
            BuildSource[] dependencies; ulong slots, waiting;
            if (!CaptureBuildDependencies(p, out dependencies, out slots, out waiting))
            { WaitForBuild(target, BlueprintBuildWait.Dependencies, waiting);
#if JMR_BLUEPRINT_DIAGNOSTIC
                DiagnosticReject(target,BuildTraceStage.Prepare,BuildTraceReason.Dependencies);
#endif
                return false; }
            int accessoryMaximum = target.Placement.Kind == BlueprintPlacementKind.Wall ? 5 : Math.Max(1, target.Body?.MemberCount ?? 1);
            if(!BuildAccessoryRestorationReady(target,p,accessoryMaximum))return false;
            foreach (var dependency in dependencies) dependency.Maximum = accessoryMaximum;
            result = new BuildFlight { Target = target, Player = p, Source = SnapshotSource(slot, item), Dependencies = dependencies, DependencySlots = slots, Direction = direction, AccessoryMaximum = accessoryMaximum,
                Generation = ++buildFlightGeneration };
            ApplySmartPlatformInput(result,plan);
#if JMR_BLUEPRINT_DIAGNOSTIC
            DiagnosticFlight(result,BuildTraceStage.Prepare,BuildTraceReason.Prepared);
#endif
            return true;
        }
        private static bool BasicPlacement(BlueprintPlacementDescriptor value)
        { return value != null && !value.Flexible && value.UseItemType > 0 && value.UseItemType == value.ConsumeItemType && value.Units == 1; }
        private static BuildSource SnapshotSource(int slot, Item item)
        { return new BuildSource { Slot = slot, Item = item, Type = item.type, Stack = item.stack }; }
        private bool CaptureBuildDependencies(Player p, out BuildSource[] dependencies, out ulong slots, out ulong waiting)
        {
            slots = waiting = 0; dependencies = Array.Empty<BuildSource>();
            bool paint = p.autoPaint && p.builderAccStatus[3] == 0, actuator = p.autoActuator && p.builderAccStatus[2] == 0;
            if (!paint && !actuator) return true;
            var sources = new List<BuildSource>();
            // A multi-member object or FillEmptySpace can exhaust the first
            // stack and select its successor during this same native call.
            // Lease only those finite potential accessory sources; all other
            // inventory slots retain their existing protection and ownership.
            for (int i = 0; i < 58; i++)
            {
                var item = p.inventory[i];
                if (item == null || item.IsAir || !(paint && item.PaintOrCoating || actuator && item.type == ItemID.Actuator)) continue;
                if (buildTools.Items.Ownership.IsProtected(i) && !(buildMaterialPreparation?.OwnsEndpoint(p.inventory,i)??false)) continue;
                // Vanilla may consume this first source, or a later one after
                // exhausting an earlier stack. Omitting it from the lease does
                // not hide it from the original selector: wait locally instead.
                if(buildMaterialPreparation?.IsDisplaced(item)==true) { waiting = 1UL << i; return false; }
                if (p.inventoryChestStack[i] || buildTools.Items.World.ManualMaterials.Contains(item) || buildTools.ProtectedAfterYield(item))
                { waiting = 1UL << i; return false; }
                sources.Add(SnapshotSource(i, item)); slots |= 1UL << i;
            }
            dependencies = sources.ToArray(); return true;
        }
        private readonly int[] buildAccessoryPaintTypes=new int[58],buildAccessoryPaintAmounts=new int[58];
        private bool BuildAccessoryRestorationReady(BlueprintBuildTarget target,Player p,int maximum)
        {
            if(appearanceRestoration==null || !p.autoPaint || p.builderAccStatus[3]!=0 || maximum<=0)return true;
            int count=0,remaining=maximum;
            // Match the original paint selector's 54..57 then 0..53 order.
            // Only types this finite native generation could actually reach
            // must cover the existing restoration obligation as well.
            for(int pass=0;pass<2 && remaining>0;pass++)
                for(int slot=pass==0?54:0;slot<(pass==0?58:54) && remaining>0;slot++)
                {
                    var item=p.inventory[slot];if(item==null || !item.PaintOrCoating || item.stack<=0)continue;
                    int amount=Math.Min(remaining,item.stack),at=0;remaining-=amount;
                    while(at<count && buildAccessoryPaintTypes[at]!=item.type)at++;
                    if(at==count){buildAccessoryPaintTypes[count]=item.type;buildAccessoryPaintAmounts[count++]=0;}
                    buildAccessoryPaintAmounts[at]+=amount;
                }
            for(int n=0;n<count;n++)
                if(!AppearanceRestorationConsumptionReady(target,p,buildAccessoryPaintTypes[n],buildAccessoryPaintAmounts[n]))return false;
            return true;
        }
        private bool NativeBuildGeometry(BlueprintBuildTarget target, Player p, Item item, int direction, bool wallPositionCurrent = false)
        {
#if JMR_BLUEPRINT_DIAGNOSTIC
            BlueprintBuildTrace.Hit(BuildTraceStage.Geometry);
#endif
            var placement=target.Placement;var sourcePlacement=target.SourcePlacement??placement;
            if(item==null || item.IsAir || item.type!=sourcePlacement.UseItemType || item.GetFlexibleTileWand()!=null || item.tileWand>0)
                return BlockBuildTarget(target,BlueprintBuildWait.Material|BlueprintBuildWait.Capability);
            if(!p.IsInTileInteractionRange(target.WorldX,target.WorldY,TileReachCheckSettings.Simple,item.tileBoost+p.blockRange))
                return BlockBuildTarget(target,BlueprintBuildWait.Player);
            if(placement.Kind==BlueprintPlacementKind.Wall)
            {
                if(item.createWall!=placement.WallType)return InvalidBuildTarget(target);
                if(WallFillPending(target.WorldX,target.WorldY,item))
                    return BlockBuildTarget(target,BlueprintBuildWait.Dynamic);
                return wallPositionCurrent || NativeWallBuildPosition(target);
            }
            if(item.createTile!=sourcePlacement.TileType || item.createTile!=724 && item.placeStyle!=sourcePlacement.Style)return InvalidBuildTarget(target);
            int nativeType=item.createTile,nativeStyle=item.createTile==724?Terraria.GameContent.Tile_Entities.TECritterAnchor.GetLeashedCritterPrototype(item.type).anchorStyle:item.placeStyle;
            if(nativeType==TileID.Torches)p.BiomeTorchPlaceStyle(ref nativeType,ref nativeStyle);
            if(nativeType==TileID.Campfire)p.BiomeCampfirePlaceStyle(ref nativeType,ref nativeStyle);
            if(nativeType!=placement.TileType || nativeStyle!=placement.Style)
            {RequestBuildEligibilityRetry(target);return BlockBuildTarget(target,BlueprintBuildWait.Dynamic);}
            if(BlueprintObjectPayload.EntityType(nativeType) && (!BlueprintNativePayload.ValidEntityItem(nativeType,item.type,target.Cell.FrameY) || target.Cell.Payload.EntityItemType!=item.type)) return InvalidBuildTarget(target);
            if(BlueprintStructureSemantics.Special(nativeType) && nativeType!=TileID.DisplayDoll)
            {
                BlueprintWorldMatchSample empty;
                if(!ReadBuildCell(target.WorldX,target.WorldY,out empty) || (empty.Cell.Layers&CaptureLayer.Tile)!=0)return false;
                if (nativeType == TileID.MinecartTrack)
                {
                    long reads = buildUnavailableReads;
                    return FinishBuildPredicate(target, PreflightBuildOrdinary(target,item) &&
                        HasBuildSupport(target.WorldX,target.WorldY,nativeType,false,false), reads);
                }
                if(nativeType==TileID.ProjectilePressurePad)
                {
                    for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++){BlueprintWorldMatchSample support;if(!ReadBuildCell(target.WorldX+dx,target.WorldY+dy,out support))return false;}
                    TileObject choice;
                    return BlueprintPlacementQuery.CanPlace(target.WorldX,target.WorldY,nativeType,nativeStyle,direction,out choice);
                }
                return PreflightBuildOrdinary(target,item);
            }
            // The catalog's ordinary platform uses legacy PlaceTile even
            // when capture attached one-member object metadata to it.
            bool platform=placement.Platform && TileID.Sets.Platforms[nativeType];
            if(platform && !BuildPlatformForm(target,nativeType))return InvalidBuildTarget(target);
            if(target.Body!=null && !platform)
            {
                var data=TileObjectData.GetTileData(placement.TileType,placement.Style,placement.Alternate);
                if(data==null || target.Bounds.Width!=data.Width || target.Bounds.Height!=data.Height ||
                    target.WorldX-data.Origin.X!=target.Bounds.Left || target.WorldY-data.Origin.Y!=target.Bounds.Top)return InvalidBuildTarget(target);
                long reads=buildUnavailableReads;
                return FinishBuildPredicate(target,PreflightBuildObject(target,p,item,direction),reads);
            }
            BlueprintWorldMatchSample destination;
            if(!ReadBuildCell(target.WorldX,target.WorldY,out destination))return DeferBuildTarget(target);
            if((destination.Cell.Layers&CaptureLayer.Tile)!=0)return BlockBuildTarget(target);
            if(Main.tileFrameImportant[item.createTile] && !TileID.Sets.Platforms[item.createTile] && !placement.PlanterBox)return InvalidBuildTarget(target);
            long ordinaryReads=buildUnavailableReads;
            if(!PreflightBuildOrdinary(target,item))
                return FinishBuildPredicate(target,false,ordinaryReads);
            // A positive support can short circuit. A negative must account
            // for every real native support read, including the platform-only
            // diagonal extension. Unreadable is Deferred, never absent.
            long supportReads=buildUnavailableReads;
            return HasBuildSupport(target.WorldX,target.WorldY,item.createTile,platform,false) ||
                FinishBuildPredicate(target,false,supportReads);
        }
        private bool NativeWallBuildPosition(BlueprintBuildTarget target)
        {
            BlueprintWorldMatchSample destination;
            if(!ReadBuildCell(target.WorldX,target.WorldY,out destination))return DeferBuildTarget(target);
            if((destination.Cell.Layers&CaptureLayer.Wall)!=0)return BlockBuildTarget(target);
            long reads=buildUnavailableReads;
            bool connected=HasBuildSupport(target.WorldX,target.WorldY,-1,false,false);
            return FinishBuildPredicate(target,connected,reads);
        }
        private static bool BuildUsesAnyCardinalNeighbor(int type)
        {
            switch (type)
            {
                case 51: case 697: case 330: case 331: case 332: case 333: case 336:
                case 340: case 342: case 341: case 343: case 344: case 379: case 351: return true;
                default: return false;
            }
        }
        private static bool BuildPlatformForm(BlueprintBuildTarget target, int type)
        {
            return PlatformMaterial(target.Placement,target.Cell,type) && target.Bounds.Width == 1 && target.Bounds.Height == 1 &&
                target.WorldX == target.Bounds.Left && target.WorldY == target.Bounds.Top &&
                (target.Body == null || target.Body.Kind == type && target.Body.Width == 1 && target.Body.Height == 1);
        }

        private static bool PlatformMaterial(BlueprintPlacementDescriptor placement,CaptureCell cell,int type) =>
            placement?.Platform == true && !placement.RequiresObject && cell.TileType == type && cell.FrameY == 18 * placement.Style;

        // Capture assigns even a single platform an object ID. Its FrameX
        // (and reverse placement variant) comes from neighbours after the
        // stroke. Only the hand uses the single-cell profile. The original
        // object still owns conflict checks and final matching.
        internal bool CompanionPlatform(CaptureCell cell,IReadOnlyList<CaptureObject> objects)
        {
            if (cell.UnreliableObject || cell.TileType >= TileID.Sets.Platforms.Length || !TileID.Sets.Platforms[cell.TileType]) return false;
            var obj = DemolitionObject(cell,objects);
            return (cell.ObjectId == 0 || obj is CaptureObject o && DemolitionSource.TryDescribeTarget(o,cell,0,0,out _)) &&
                PlatformMaterial(MaterialCatalog?.Tile(cell,obj),cell,cell.TileType);
        }
        private bool BuildEmpty(int x,int y,bool wall)
        {
            BlueprintWorldMatchSample sample;
            return ReadBuildCell(x,y,out sample) && (sample.Cell.Layers&(wall?CaptureLayer.Wall:CaptureLayer.Tile))==0;
        }
        private bool BuildNeighbor(int x,int y,bool any,bool diagonal=false,bool companion=false)
        {
            int support;
            if (companion)
            {
                if (!TerrainKnown(x,y)) return false;
                var raw = Main.tile[x,y];
                if (!diagonal && raw.wall != 0) return true;
                if (!raw.active()) return false;
                support = raw.type;
            }
            else
            {
                if (!ReadBuildCell(x,y,out var sample)) return false;
                if (!diagonal && (sample.Cell.Layers & CaptureLayer.Wall) != 0) return true;
                if ((sample.Cell.Layers & CaptureLayer.Tile) == 0) return false;
                support = sample.Cell.TileType;
            }
            return diagonal || any || Main.tileSolid[support] || TileID.Sets.IsBeam[support] ||
                Main.tileRope[support] || support == TileID.MinecartTrack;
        }

        // Both builders use the same ordinary native attachment rule. A
        // companion reads the live cells without touching the player's
        // eligibility counters. Adjacent support follows the current world,
        // including a locally placed neighbour until corrected. This never
        // clears its pending layer for replay or certifies completion.
        private bool HasBuildSupport(int x,int y,int type,bool platform,bool companion)
        {
            // Native track placement accepts any foreground or wall in the
            // entire 3x3, including diagonal walls and the target's own wall.
            if (type == TileID.MinecartTrack)
            {
                for (int i=x-1;i<=x+1;i++) for (int j=y-1;j<=y+1;j++)
                    if (BuildNeighbor(i,j,true,false,companion)) return true;
                return false;
            }
            bool any = type < 0 || BuildUsesAnyCardinalNeighbor(type);
            bool Supports(int i,int j,bool diagonal=false) => BuildNeighbor(i,j,any,diagonal,companion);
            if (!any && Supports(x,y) || Supports(x-1,y) || Supports(x+1,y) || Supports(x,y-1) || Supports(x,y+1)) return true;
            if (platform)
                for (int i=x-1;i<=x+1;i++) for (int j=y-1;j<=y+1;j++)
                    if (Supports(i,j,true)) return true;
            return false;
        }
        private ToolIntent ChooseAutomaticBuild(Player p)
        {
#if JMR_BLUEPRINT_DIAGNOSTIC
            BlueprintBuildTrace.Hit(BuildTraceStage.BuildChoice);
#endif
            FinalizeReadyBuildSupply(p);
            var next = preparedBuild;
            if (next == null || !ReferenceEquals(p, next.Player) || !CanBuildAutomatically(p) || p.itemAnimation > 0 || p.itemTime > 0 || p.channel || p.reuseDelay > 0 ||
                !p.releaseUseItem || p.selectedItemState.HasActiveOverride || p.selectedItemState.HasBufferedChange || !BuildFlightCurrent(next, false) || !PreparedBuildPriorityCurrent(next,p,true))
            {
#if JMR_BLUEPRINT_DIAGNOSTIC
                BlueprintBuildTrace.Count(next==null?BuildTraceReason.NoPrepared:BuildTraceReason.ChooseGate);
                DiagnosticTarget(next?.Target,BuildTraceStage.BuildChoice,BuildTraceReason.ChooseGate,next);
#endif
                return null;
            }
            preparedBuild = null;
            var intent = new ToolIntent {
                Kind = ToolKind.Build, Slot = next.Source.Slot, AlternatePlacement = BlueprintObjectPayload.EntityType(next.Target.Cell.TileType), PreciseTarget = next.CursorMode==ToolBuildCursorMode.Precise, CursorMode=next.CursorMode, SmartDirection=next.SmartDirection, SmartDirectionY=next.SmartDirectionY,
                Target = new Vector2(next.Target.WorldX * 16 + 8, next.Target.WorldY * 16 + 8),
                PlayerDirection = next.Direction, MaterialSlots = next.DependencySlots, MaximumConsumption = BuildHeldMaximum(next),
#if JMR_BLUEPRINT_DIAGNOSTIC
                BlueprintDiagnosticFlight=next.Generation,
#endif
                // Choose is only a suggestion. A real writer may run before
                // Acquire invokes Valid; recheck order at this last pre-token
                // boundary. Once admitted, later recovery never retro-aborts
                // a legally selected flight's finite native responsibility.
                Valid = () => CanBuildAutomatically(p) && BuildLeaseCurrent(activeBuild ?? next) &&
                    (next.Token>0 || PreparedBuildPriorityCurrent(next,p,true)),
                Admitted = () => { next.Token = buildTools.Use.Operation; next.SmartNeutralRequired=next.CursorMode==ToolBuildCursorMode.SmartPlatform;
                    activeBuild = next; RememberBuildContinuation(next);
#if JMR_BLUEPRINT_DIAGNOSTIC
                    DiagnosticFlight(next,BuildTraceStage.Acquire,BuildTraceReason.Acquired);
#endif
                },
                Used = () => { if (activeBuild == null) return; activeBuild.Started = true;
#if JMR_BLUEPRINT_DIAGNOSTIC
                    BlueprintBuildTrace.Hit(BuildTraceStage.Started);
                    DiagnosticFlight(activeBuild,BuildTraceStage.Started,BuildTraceReason.Passed);
#endif
#if DEBUG
                    BuildUsesStarted++;
#endif
                },
                NativeBeginning = () => BeginAutomaticBuildCheck(activeBuild),
                NativeTargetReady = () => AutomaticBuildInputGesture(activeBuild)!=ToolInputGesture.HeldPress || SmartPlatformLookupCurrent(activeBuild),
                NativePreparing = BeginNativeBuildPreparation,
                AcquireLease = token => AcquirePreparedBuildLease(next,token),
                ManualTaken = token => buildMaterialPreparation?.HandUseToManual(token),
                InputGesture = () => AutomaticBuildInputGesture(activeBuild ?? next),
                NativeConsumer = (consumer, material, wall, animation) => NativeConstructionConsumer(activeBuild, consumer, material, wall, animation),
                NativeConsumerScope = consumer => BeginConstructionConsumer(activeBuild, consumer),
                NativePlacement = wall => NativeBuildConsumer(activeBuild, wall),
                NativeTileChoice = (objectType, placement, type) => NativeBuildChoice(activeBuild, objectType, placement, type),
                OwnsMaterial = (array, slot) => activeBuild != null && OwnsBuildDependency(activeBuild, array, slot),
                OwnsMaterialIdentity = item => activeBuild != null && OwnsBuildDependency(activeBuild, item),
                ConsumptionValid = () => activeBuild != null && BuildConsumptionValid(activeBuild),
                NativeChecked = () => CheckedAutomaticBuild(activeBuild),
                Completed = (started, unknown) => EndAutomaticBuild(activeBuild, unknown)
            };
            intent.Readiness = () => RefreshAutomaticBuild(p, intent);
            intent.ResolvedTarget = (x,y) => ResolveAutomaticBuildTarget(x,y);
            intent.TargetRejected = reason => RejectAutomaticBuildTarget(activeBuild,reason);
            return intent;
        }
        private static int BuildHeldMaximum(BuildFlight flight)
        { return flight.Operation?.HeldMaximum ?? (flight.Target.Placement.Kind == BlueprintPlacementKind.Wall ? 5 : 1); }
        private void BeginAutomaticBuildCheck(BuildFlight flight)
        {
#if JMR_BLUEPRINT_DIAGNOSTIC
            BlueprintBuildTrace.Hit(BuildTraceStage.NativeBaseline);
#endif
            if (flight == null) return;
            flight.TorchPreparation = null;
            if (flight.Checked) return;
            flight.Entered = false; flight.Source.Stack = flight.Source.Item.stack;
            foreach (var dependency in flight.Dependencies) dependency.Stack = dependency.Item.stack;
#if JMR_BLUEPRINT_DIAGNOSTIC
            DiagnosticFlight(flight,BuildTraceStage.NativeBaseline,BuildTraceReason.Passed);
#endif
        }
        private ToolReadiness RefreshAutomaticBuild(Player p, ToolIntent intent)
        {
#if JMR_BLUEPRINT_DIAGNOSTIC
            BlueprintBuildTrace.Hit(BuildTraceStage.BuildRefresh);
#endif
            var current = activeBuild;
            if (current == null || current.Token != buildTools.Use.Operation || !CanBuildAutomatically(p) || !BuildLeaseCurrent(current)) return ToolReadiness.Invalid;
            if (!current.Checked && !current.Rejected)
            {
                if (!BuildFlightCurrent(current, true)) return ToolReadiness.Invalid;
                if (WiringOperation(current.Operation)) return WiringBuildReadiness(current);
                if (current.Operation?.NativePlacement?.Producer?.Kind == BlueprintSpecialProducerKind.Flexible) return SpecialBuildReadiness(current);
                return ToolReadiness.Ready;
            }
            // A restored current-group candidate can need real inventory
            // preparation, which cannot start while THIS exact old lease owns
            // its natural tail. Yield that lease; Pending here would retain
            // the very owner that the pending preparation needs to release.
            if (buildTools.FallRescue?.CobwebYieldRequested(p, buildTools.Use.Operation) == true) return ToolReadiness.Yield;
            if (current.SettledSupplyPreparationPending) return ToolReadiness.Yield;
            var next = preparedBuild;
            bool settledPaint = next != null && !SameBuildSource(current, next, intent.MaterialSlots);
            if (next == null || settledPaint && !SettledPaintContinuationAllowed(current, next))
            {
                if (current.Operation?.NativePlacement?.Producer?.Kind == BlueprintSpecialProducerKind.Flexible)
                {
                    var cleanup = SpecialBuildReadiness(current);
                    if (cleanup != ToolReadiness.Yield) return cleanup;
                }
                // A settled prepared-material use releases its input lease.
                // ReturnPreparedBuildLease may retain only one frozen search
                // ticket; ToolUse must not idle while that discovery proceeds.
                if(next==null && current.SettledConsumption && buildMaterialPreparation?.Using==true)return ToolReadiness.Yield;
                // A foreign suggestion is not its Acquire boundary. Preserve
                // this vanilla use's natural tail so A can return before then;
                // the existing clock predicate yields at the real boundary.
                return BuildDiscoveryPending() ? ToolReadiness.Pending : ToolReadiness.Yield;
            }
            // A settled paint can change business groups without another
            // ToolUse.Acquire. That is an admission boundary too: use live A
            // capabilities/materials before exchanging this token's mask.
            if (!BuildFlightCurrent(next, false) || !PreparedBuildPriorityCurrent(next,p,settledPaint)) { preparedBuild = null; return BuildDiscoveryPending() ? ToolReadiness.Pending : ToolReadiness.Yield; }
            if (settledPaint && !ContinueSettledPaintLease(current, next, intent))
            { preparedBuild = null; return BuildDiscoveryPending() ? ToolReadiness.Pending : ToolReadiness.Yield; }
            // One native ItemCheck has fully returned before this handoff.
            // The lease stays, but target, baselines and cleanup responsibility
            // belong to the new flight. Original selection/timers stay intact.
            next.EmptySupplySettled |= current.EmptySupplySettled && buildMaterialPreparation?.HasWork == false;
            next.SmartNeutralRequired = !SameSmartPlatformSegment(current,next);
            preparedBuild = null; next.Token = current.Token; activeBuild = next; RememberBuildContinuation(next);
            ConfigurePreparedBuildBudgets(next);
#if JMR_BLUEPRINT_DIAGNOSTIC
            intent.BlueprintDiagnosticFlight=next.Generation;
#endif
            intent.Target = new Vector2(next.Target.WorldX * 16 + 8, next.Target.WorldY * 16 + 8);
            intent.PlayerDirection = next.Direction;
            intent.CursorMode=next.CursorMode;intent.SmartDirection=next.SmartDirection;intent.SmartDirectionY=next.SmartDirectionY;intent.PreciseTarget=next.CursorMode==ToolBuildCursorMode.Precise;
            intent.MaximumConsumption = BuildHeldMaximum(next);
            return ToolReadiness.Ready;
        }
        private bool BuildLeaseCurrent(BuildFlight flight)
        {
            if (flight == null || !ReferenceEquals(flight.Player,player) || !CanBuildAutomatically(flight.Player)) return false;
            var source=flight.Source;var p=flight.Player;
            if(source.Slot<0 || source.Slot>=50 || !ReferenceEquals(p.inventory[source.Slot],source.Item) || source.Item.type!=source.Type || source.Item.stack<=0 ||
                !buildTools.BuildInventoryEligible(source.Slot,source.Item))return false;
            foreach(var dependency in flight.Dependencies)
                if(!BuildDependencyIdentity(flight,dependency,flight.Checked) || !flight.Checked && dependency.Primary && dependency.Item.stack<=0 ||
                    p.inventoryChestStack[dependency.Slot] || buildTools.Items.World.ManualMaterials.Contains(dependency.Item) || buildTools.ProtectedAfterYield(dependency.Item))return false;
            // A checked target may already have naturally retired. Its old
            // world proof grants no new input; only the exact live source can wait.
            return flight.Checked || flight.Rejected || BuildFlightCurrent(flight,true);
        }
        private bool ResolveAutomaticBuildTarget(int x,int y)
        {
            var current=activeBuild;
            if(current==null || current.Checked || current.Rejected || !BuildLeaseCurrent(current) || current.Target.WorldX!=x || current.Target.WorldY!=y)return false;
            if(current.CursorMode!=ToolBuildCursorMode.SmartPlatform)return true;
            var direction=Terraria.GameContent.SmartCursorHelper.LockedDesiredDirection;
            current.SmartLookupValid=Main.SmartCursorIsUsed && Main.SmartCursorShowing && Main.SmartCursorX==x && Main.SmartCursorY==y &&
                direction.HasValue && SmartPlatformRouteAllowed(current.SmartProof,direction.Value.X,direction.Value.Y) && SmartPlatformInputCurrent(current);
            if(current.SmartLookupValid)
            {
                current.SmartDirection=direction.Value.X;current.SmartDirectionY=direction.Value.Y;
                var intent=buildTools.Use.Intent;
                if(intent!=null){intent.SmartDirection=current.SmartDirection;intent.SmartDirectionY=current.SmartDirectionY;}

            }
            current.SmartLookupFrame=buildTools.Input.Frame;
            return current.SmartLookupValid;
        }
        private bool SmartPlatformLookupCurrent(BuildFlight flight)
        {
            if(flight==null)return false;
            if(flight.CursorMode!=ToolBuildCursorMode.SmartPlatform)return true;
            // Only ResolveAutomaticBuildTarget, after the original Lookup,
            // issues this flight-local/frame-local receipt. BorrowAim is not
            // a lookup result and cannot make a late successor consumable.
            return ReferenceEquals(activeBuild,flight) && flight.Token==buildTools.Use.Operation && flight.SmartLookupValid &&
                flight.SmartLookupFrame==buildTools.Input.Frame && SmartPlatformInputCurrent(flight);
        }
        private void RejectAutomaticBuildTarget(BuildFlight flight,ToolTargetRejection reason)
        {
            if(flight==null || !ReferenceEquals(activeBuild,flight) || flight.Token!=buildTools.Use.Operation || flight.Checked || flight.Rejected)return;
            // Rejection is neither a returned native check nor unknown spend.
            // Retire its candidate now, preserve the unfinished world target,
            // and reuse the existing bounded dynamic/native eligibility wake.
            flight.Rejected=true;flight.TorchPreparation=null;
#if JMR_BLUEPRINT_DIAGNOSTIC
            DiagnosticFlight(flight,BuildTraceStage.ResolveAfter,reason==ToolTargetRejection.Resolution?BuildTraceReason.TargetResolution:BuildTraceReason.TargetConsumer);
#endif
            if(!RememberSmartPlatformFallback(flight))RequestBuildEligibilityRetry(flight.Target);
            else
            {
                // Lookahead may already have prepared this same Smart route
                // before its real lookup was rejected. It has no execution
                // token yet: retire that speculation, so the next paid plan
                // consults the newly recorded bounded fallback. Never rewrite
                // the admitted flight or discard another target/material.
                var next=preparedBuild;
                if(next!=null && next.Token==0 && next.CursorMode==ToolBuildCursorMode.SmartPlatform &&
                    ReferenceEquals(next.Target.Range,flight.Target.Range) && next.Target.Identity.Equals(flight.Target.Identity) &&
                    ReferenceEquals(next.Target.Mask,flight.Target.Mask) && next.Target.Ordinal==flight.Target.Ordinal &&
                    next.Target.WorldX==flight.Target.WorldX && next.Target.WorldY==flight.Target.WorldY &&
                    next.Source.Type==flight.Source.Type && next.Target.PlacementRevision==flight.Target.PlacementRevision)
                    preparedBuild=null;
            }
            NotifyBuildAttempt(flight.Target);
        }
        private bool BuildFlightCurrent(BuildFlight flight, bool mayOwn)
        {
#if JMR_BLUEPRINT_DIAGNOSTIC
            BlueprintBuildTrace.Hit(BuildTraceStage.FlightCurrent);
#endif
            var p = flight.Player; var source = flight.Source;
            if ((!IsBuildTargetCurrent(flight.Target) && !NativeTorchPreparationCurrent(flight)) || !ReferenceEquals(p, player) ||
                IsUnconfirmedTarget(flight.Target))
            {
#if JMR_BLUEPRINT_DIAGNOSTIC
                DiagnosticReject(flight.Target,BuildTraceStage.FlightCurrent,BuildTraceReason.TargetStale);
#endif
                return false;
            }
            if (source.Slot < 0 || source.Slot >= 50 ||
                !ReferenceEquals(p.inventory[source.Slot], source.Item) || source.Item.type != source.Type || source.Item.stack <= 0 ||
                !buildTools.BuildInventoryEligible(source.Slot, source.Item))
            { WaitForBuild(flight.Target, BlueprintBuildWait.Material, retryPending: true); return false; }
            if (mayOwn && activeBuild != null && (!ReferenceEquals(activeBuild, flight) || flight.Token != buildTools.Use.Operation)) return false;
            foreach (var dependency in flight.Dependencies)
                if (!BuildDependencyIdentity(flight,dependency,false) || dependency.Primary && dependency.Item.stack <= 0 ||
                    p.inventoryChestStack[dependency.Slot] || buildTools.Items.World.ManualMaterials.Contains(dependency.Item) || buildTools.ProtectedAfterYield(dependency.Item) ||
                    buildTools.Items.Ownership.IsProtected(dependency.Slot) && !buildTools.Use.OwnsBuildSource(p.inventory, dependency.Slot) &&
                    !(buildMaterialPreparation?.OwnsEndpoint(p.inventory,dependency.Slot)??false))
                { WaitForBuild(flight.Target, BlueprintBuildWait.Dependencies, 1UL << dependency.Slot, true); return false; }
            if (p.pulley && p.pulleyDir == 2 && flight.Direction != p.direction || flight.Operation?.Consumer!=ToolBuildConsumer.GrandDesign &&
                !p.IsInTileInteractionRange(flight.Target.WorldX, flight.Target.WorldY, TileReachCheckSettings.Simple, source.Item.tileBoost + p.blockRange))
            { WaitForBuild(flight.Target, BlueprintBuildWait.Player, retryPending: true); return false; }
            if(!BuildAccessoryRestorationReady(flight.Target,p,flight.AccessoryMaximum))return false;
            return flight.Operation == null ? NativeBuildGeometry(flight.Target, p, source.Item, flight.Direction) : ConstructionBuildCurrent(flight);
        }
        private bool NativeBuildConsumer(BuildFlight flight, bool wall)
        {
            if (flight?.Operation != null) return NativeConstructionConsumer(flight, wall ? ToolBuildConsumer.Walls : ToolBuildConsumer.Tiles, null, wall, true);
#if JMR_BLUEPRINT_DIAGNOSTIC
            BlueprintBuildTrace.Hit(BuildTraceStage.Consumer);
            DiagnosticTarget(flight?.Target,BuildTraceStage.Consumer,BuildTraceReason.None,flight);
#endif
            if (flight == null || !ReferenceEquals(activeBuild, flight) || flight.Token != buildTools.Use.Operation || flight.Checked || flight.Rejected ||
                (flight.Target.Placement.Kind == BlueprintPlacementKind.Wall) != wall || !BuildFlightCurrent(flight, true)) return false;
            if(Player.tileTargetX!=flight.Target.WorldX || Player.tileTargetY!=flight.Target.WorldY || !SmartPlatformLookupCurrent(flight))return false;
            if (!flight.Player.ItemTimeIsZero || flight.Player.itemAnimation <= 0 || !flight.Player.controlUseItem) return false;
            flight.Entered = true;
#if JMR_BLUEPRINT_DIAGNOSTIC
            DiagnosticFlight(flight,BuildTraceStage.Consumer,BuildTraceReason.Entered);
#endif
            // Once the consumer starts, its natural observer transaction owns
            // all neighbor/member side effects. No second per-cell success bit.
            return true;
        }
        private bool NativeBuildChoice(BuildFlight flight, bool objectType, TileObject placement, int type)
        {
#if JMR_BLUEPRINT_DIAGNOSTIC
            BlueprintBuildTrace.Hit(BuildTraceStage.Choice);
            if(objectType)DiagnosticTarget(flight?.Target,BuildTraceStage.Choice,BuildTraceReason.None,flight,placement);
#endif
            if (!NativeBuildConsumer(flight, false)) return false;
            if (HoikOperation(flight.Operation)) return !objectType && flight.Operation.Kind == BlueprintBuildOperationKind.HoikBase && type == TileID.Stone;
            if (flight.Operation != null) return NativeSpecialBuildChoice(flight, objectType, placement, type);
            if (type != flight.Target.Placement.TileType) return false;
            if(!SmartPlatformLookupCurrent(flight))return false;
            if (flight.Target.Placement.Platform) return !objectType && BuildPlatformForm(flight.Target, type);
            if (flight.Target.Body == null)
                return type==TileID.ProjectilePressurePad ? objectType && placement.type==type && placement.style==flight.Target.Placement.Style &&
                    placement.xCoord==flight.Target.WorldX && placement.yCoord==flight.Target.WorldY : !objectType;
            if (!objectType) return NativeLegacyBuildChoice(flight, type);
            if (!ExactObjectBuildChoice(flight.Target, placement, type)) return false;
            flight.Chosen = true;
#if JMR_BLUEPRINT_DIAGNOSTIC
            DiagnosticFlight(flight,BuildTraceStage.Choice,BuildTraceReason.NativeChosen);
#endif
#if DEBUG
            BuildNativeChoices++;
#endif
            return true;
        }
        private bool NativeLegacyBuildChoice(BuildFlight flight, int type, bool predictFlattening = false)
        {
            if (type == 82 || type == 227)
            {
                // .8 excludes these two declared metadata types from custom
                // CanPlace. Their original PlaceAlch/PlaceDye qualification is
                // checked separately; the actual legacy write must still have
                // the exact captured descriptor and allowed starting frame.
                var plant = new CaptureCell { X = flight.Target.WorldX, Y = flight.Target.WorldY, Layers = CaptureLayer.Tile, TileType = (ushort)type,
                    FrameX = checked((short)((type == 82 ? 18 : 34) * flight.Target.Placement.Style)), FrameY = 0 };
                return SameLegacyBuildBody(flight.Target.Body, plant);
            }
            // .8 Player explicitly routes the normal torch around custom
            // TileObject.CanPlace. Its deterministic CheckTorch attachment
            // priority must still match the captured metadata form before use.
            if (type != TileID.Torches) return false;
            CaptureCell[,] cells; bool flattened;
            return ReadBuildTorchCells(flight, predictFlattening, out cells, out flattened) && MatchBuildTorchCells(flight, cells);
        }
        private static bool SameLegacyBuildBody(BlueprintWorldObject target, CaptureCell cell)
        {
            var shape = BlueprintCaptureSource.DescribeRead(cell, BlueprintWorldObjectSemantics.TileValue(cell)); BlueprintWorldObject actual;
            return BlueprintWorldObjectSemantics.TryCreate(cell, shape, out actual) && actual != null && target.SamePlacement(actual);
        }
        private static bool BuildActive(CaptureCell cell) { return (cell.Layers & CaptureLayer.Tile) != 0 && !cell.Inactive; }
        private static bool BuildTree(int type, CaptureCell above, CaptureCell below)
        { return type >= 0 && WorldGen.IsTreeType(type) && BuildActive(above) && WorldGen.IsTreeType(above.TileType) && BuildActive(below) && WorldGen.IsTreeType(below.TileType); }
        private static bool OwnsBuildDependency(BuildFlight flight, Item[] array, int slot)
        {
            if (!ReferenceEquals(array, flight.Player.inventory)) return false;
            foreach (var source in flight.Dependencies) if (source.Slot == slot && ReferenceEquals(source.Item, array[slot]) && (source.Item.type == source.Type || source.Item.IsAir)) return true;
            return false;
        }
        private static bool OwnsBuildDependency(BuildFlight flight, Item item)
        {
            foreach (var source in flight.Dependencies)
                if (ReferenceEquals(source.Item, item) && ReferenceEquals(flight.Player.inventory[source.Slot], item) && (item.type == source.Type || item.IsAir)) return true;
            return false;
        }
        private static bool BuildConsumptionValid(BuildFlight flight)
        {
            int paints=0,actuators=0;
            foreach (var source in flight.Dependencies)
            {
                Item current = flight.Player.inventory[source.Slot];
                if (!BuildDependencyIdentity(flight,source,true)) return false;
                int remaining=current.IsAir?0:current.stack,delta=source.Stack-remaining;
                if(delta<0 || delta>source.Maximum)return false;
                if(!source.Primary){if(source.Item.PaintOrCoating || source.Type!=Terraria.ID.ItemID.Actuator)paints+=delta;else actuators+=delta;}
            }
            return paints<=flight.AccessoryMaximum && actuators<=flight.AccessoryMaximum;
        }
        private static bool BuildDependencyIdentity(BuildFlight flight,BuildSource source,bool allowSpent)
        {
            var current=flight.Player.inventory[source.Slot];
            if(current==null)return false;
            if(ReferenceEquals(current,source.Item))return current.type==source.Type || allowSpent && current.IsAir;
            // Only the locked tileWand tail replaces its exhausted primary
            // with a new Air Item. A non-Air replacement is never a spend.
            return allowSpent && source.Primary && current.IsAir && flight.Operation?.NativePlacement?.Producer?.Kind==BlueprintSpecialProducerKind.TileWand;
        }
        private void CheckedAutomaticBuild(BuildFlight flight)
        {
#if JMR_BLUEPRINT_DIAGNOSTIC
            BlueprintBuildTrace.Hit(BuildTraceStage.Checked);
#endif
            if (flight == null || !ReferenceEquals(activeBuild, flight) || flight.Token != buildTools.Use.Operation || flight.Checked || flight.Rejected || !flight.Entered) return;
            if (WiringOperation(flight.Operation) && WiringBuildPending(flight)) return;
            flight.Checked = true;
            flight.TorchPreparation = null;
#if DEBUG
            BuildNativeChecks++;
#endif
            bool spent = BuildSourceSpent(flight,flight.Source);
            foreach (var source in flight.Dependencies) spent |= BuildSourceSpent(flight,source);
            // ToolUse has already validated this returned native generation.
            // Settle its finite prepared endpoints now, while its exact token
            // and consumption budget still belong to this flight. Read-only
            // successor planning cannot perform this execution bookkeeping.
            if (buildMaterialPreparation?.Using == true && !buildMaterialPreparation.ObserveUseConsumption(flight.Token))
            { HoldUnconfirmedBuild(flight); buildTools.Use.Cancel(); return; }
            // The original native consumer still settles its exact material
            // vector after common failure. It cannot publish retry/frontier
            // work or discover a successor for a terminal Runtime.
            if(buildTools.Runtime.HasFailed)return;
#if JMR_BLUEPRINT_DIAGNOSTIC
            DiagnosticFlight(flight,BuildTraceStage.Checked,spent?BuildTraceReason.ConsumptionObserved:BuildTraceReason.NoConsumption);
#endif
            bool applied = flight.Operation == null ? DirectBuildApplied(flight) : ConstructionBuildApplied(flight);
            if(applied)ObserveAppearanceRestorationApplied(flight);
            if(!SmartPlatformResultValid(flight))
            {HoldUnconfirmedBuild(flight);buildTools.Use.Cancel();return;}
            flight.SettledConsumption=spent && applied;
            // Native consumption can leave every prepared inventory endpoint
            // already at its real original remainder (including an empty
            // source). Retire only that inventory debt; the exact ToolUse
            // token still owns its natural tail and retires itself normally.
            if(flight.SettledConsumption && buildMaterialPreparation?.TryCompleteSettledEmptyUse(flight.Token)==true)
            { flight.EmptySupplySettled = true; ClearBuildSupplyHint(); }
            if (spent && !applied)
            {
                // Consumption without an observable body is unknown, never a
                // retry key renewed by the decreasing stack. Protect the real
                // sources and this target; independent targets can still run.
                HoldUnconfirmedBuild(flight);
            }
            // No-consumption native rejection is not an unknown result. Its
            // prerequisite may change outside our local Tile dependencies.
            // Unknown/spent outcomes retain their existing protection and
            // can never be renewed by this bounded eligibility retry.
            if (!spent && !applied) RequestBuildEligibilityRetry(flight.Target);
            else RememberBuildFrontier(flight.Target);
            NotifyBuildAttempt(flight.Target);
        }
        private void HoldUnconfirmedBuild(BuildFlight flight)
        {
#if JMR_BLUEPRINT_DIAGNOSTIC
            DiagnosticFlight(flight,BuildTraceStage.Checked,BuildTraceReason.UnknownOutcome);
#endif
            // A later native failure can make an earlier no-spend check
            // unknown. Revoke only this target's retry permission; another
            // rejected sibling in the same range keeps its own recovery.
            var materials = flight.Target.Range?.Materials;
            if (materials != null && materials.EligibilityRetryOrdinal == flight.Target.Ordinal) materials.EligibilityRetry = false;
            if (!HasUnconfirmedBuild(flight.Target)) buildUnconfirmed.Add(new BuildUnconfirmed { Left = flight.Target.Bounds.Left, Top = flight.Target.Bounds.Top,
                Right = flight.Target.Bounds.Right, Bottom = flight.Target.Bounds.Bottom, Kind = flight.Target.Placement?.Kind ?? BlueprintPlacementKind.Tile, Layers = BuildTargetLayers(flight.Target) });
            // The world target above prevents replay even with a replacement
            // stack. Once debit settlement has ended, other targets may use
            // the same tool. Active 109/110 receipts keep their own guards.
            projectionFeedback = "一次施工结果未确认，已跳过该位置，其他可建部分继续。";
#if DEBUG
            BuildUnknownResults++;
#endif
        }
        private bool IsUnconfirmedTarget(BlueprintBuildTarget target)
        {
            if (HasUnconfirmedBuild(target)) return true;
            if (!HasTaskBuildPredictions && activeTaskBuildCalls.Count==0) return false;
            // Local continuity may plan from a predicted empty tile before
            // Match publishes Unknown. Test the actual occupied rectangle
            // and layer at admission and again at the native use, never the
            // surrounding support range. A 20/10 or owned drop wakes Match.
            var bounds=target.Bounds;
            ushort layers=BuildTargetLayers(target);
            for (int y=bounds.Top;y<bounds.Bottom;y++) for (int x=bounds.Left;x<bounds.Right;x++)
                if ((PendingTaskBuildLayers(x,y)&layers)!=0) return true;
            return false;
        }
        private bool HasUnconfirmedBuild(BlueprintBuildTarget target)
        {
            // Unknown belongs to the actual world layer/footprint, not the
            // disposable projection or a newly selected same-type source.
            // Keep only finite scalar bounds, never retired source/range DTOs.
            foreach (var failure in buildUnconfirmed)
                if ((failure.Layers & BuildTargetLayers(target)) != 0 && failure.Left < target.Bounds.Right && target.Bounds.Left < failure.Right &&
                    failure.Top < target.Bounds.Bottom && target.Bounds.Top < failure.Bottom) return true;
            return false;
        }
        private void EndAutomaticBuild(BuildFlight flight, bool unknown)
        {
#if JMR_BLUEPRINT_DIAGNOSTIC
            BlueprintBuildTrace.Hit(BuildTraceStage.End);
            DiagnosticFlight(flight,BuildTraceStage.End,unknown?BuildTraceReason.UnknownOutcome:BuildTraceReason.Ended);
#endif
            if (flight == null || !ReferenceEquals(activeBuild, flight) || flight.Token != buildTools.Use.Operation) return;
            EndWiringBuildFlight(flight,unknown);
            ReturnPreparedBuildLease(flight,unknown);
            if (unknown) HoldUnconfirmedBuild(flight);
            else if (!buildTools.Runtime.HasFailed && !flight.Checked && !flight.Rejected) WaitForBuild(flight.Target, BlueprintBuildWait.Player, retryPending: true);
            activeBuild = null; if(!buildTools.Runtime.HasFailed)NotifyBuildAttempt(flight.Target);
        }
        internal void CancelAutomaticBuild()
        { ReleaseContainerName(player); preparedBuild = null; ClearBuildContinuation(); StopWiringBuild(false); buildMaterialPreparation?.RequestReturn(); if (buildTools?.Use.Building == true) buildTools.Use.Cancel(); }
        internal void AutomaticBuildChanged()
        { preparedBuild = null; ClearBuildContinuation(); if (AutoBuildEnabled) buildActivationRevision++; else RemoveBuildSources(); MaterialBuildEligibilityRevision++; ObserveMaterialDemand(); }
        private void ClearAutomaticBuild()
        {
            ReleaseRemovalPage(); preparedRemoval = null;
            CancelAutomaticBuild();
            // Common failure revokes producers, not the admitted native use.
            // Keep both its token and matching flight until the original
            // finalizer/selection return can settle wiring and prepared Items.
            // A real session edge first withdraws HasRetainedSession and keeps
            // the original retirement path instead of replaying old returns.
            bool retained = buildTools?.Use.Building==true && buildTools.Runtime.HasFailed && buildTools.Runtime.HasRetainedSession;
            if(!retained){if(buildTools?.Use.Building==true)buildTools.Use.Retire();activeBuild=null;}
            preparedBuild = null;
            // RemoveAll/Clear retires projection work, not an original packet
            // already sent in this connection. Keep that finite responsibility
            // until its decoder reply or the actual session boundary below.
            MaterialBuildEligibilityRevision++; ClearBuildProgressSignals(); RemoveBuildSources();
        }
        private void ClearBuildSession() { ClearContainerNames(); containerOpenDebts.Clear(); containerOpenGeneration = 0; structureCycles.Clear(); buildContainer = null; StopWiringBuild(true); buildMaterialPreparation?.ClearSession(); ClearBuildSupplyHint(); ClearAppearanceRestoration(); }
        private void StartBuildUnknownSession()
        {
            // Match Tools' real identity boundary. A menu/UI interruption or
            // projection removal cannot renew unknown consumption in the same
            // player/world/connection; an actual replacement releases it.
            object socket = Main.netMode == 1 ? Netplay.Connection.Socket : null;
            if (!ReferenceEquals(buildUnknownPlayer, Main.LocalPlayer) || !ReferenceEquals(buildUnknownWorld, Main.ActiveWorldFileData) ||
                !ReferenceEquals(buildUnknownSocket, socket) || buildUnknownMode != Main.netMode) buildUnconfirmed.Clear();
            buildUnknownPlayer = Main.LocalPlayer; buildUnknownWorld = Main.ActiveWorldFileData; buildUnknownSocket = socket; buildUnknownMode = Main.netMode;
        }
        private void RetireAutomaticBuild(BlueprintProjectionIdentity identity)
        {
            RetireAppearanceRestoration(identity);
            RemoveBuildSources(identity);
            if (buildSupplyTarget?.Identity.Equals(identity) == true) ClearBuildSupplyHint();
            if (preparedBuild?.Target.Identity.Equals(identity) == true) preparedBuild = null;
            // Natural completion can retire the just-checked instance between
            // two legal placements. Keep only that returned lease available
            // for Refresh into another current target; unfinished/native work
            // still cancels, and editing/clear/session keep their own gates.
            if (activeBuild?.Target.Identity.Equals(identity) == true && buildTools?.Use.Building == true &&
                (!activeBuild.Checked || buildTools.Use.InNativeUse)) buildTools.Use.Cancel();
        }
        private bool BuildBlocksRetirement(BlueprintProjectionPlacement item)
        {
            if (TaskBuildNativeBlocksRetirement(item)) return true;
            if (namingContainer?.Owner == item) return true;
            if (WiringBuildBlocksRetirement(item.Identity)) return true;
            if(buildMaterialPreparation?.Blocks(item.Identity)==true)return true;
            if (activeBuild != null && activeBuild.Target.Identity.Equals(item.Identity) && buildTools?.Use.InNativeUse == true) return true;
            var receipt = buildContainer;
            if (receipt == null || receipt.Resolved) return false;
            // A newer projection over the same predicted body cannot turn an
            // old in-flight container into proven construction. This O(1)
            // coarse overlap only delays retirement; it creates no Match.
            return receipt.Identity.Equals(item.Identity) || item.OriginX < receipt.Bounds.Right && receipt.Bounds.Left < (long)item.OriginX + item.Summary.Width &&
                item.OriginY < receipt.Bounds.Bottom && receipt.Bounds.Top < (long)item.OriginY + item.Summary.Height;
        }
        internal BuildContainerReceipt BeginBuildContainer(int x, int y, int type, int style)
        {
            var flight = activeBuild;
            if (Main.netMode != 1 || flight == null || buildTools?.Use.InNativeUse != true || !flight.Chosen ||
                flight.Token != buildTools.Use.Operation || flight.Target.WorldX != x || flight.Target.WorldY != y || flight.Target.Placement.TileType != type ||
                flight.Target.Placement.Style != style || buildContainer != null) return null;
            return buildContainer = new BuildContainerReceipt { Identity = flight.Target.Identity, Session = generation, Token = flight.Token, Flight = flight.Generation, X = x, Y = y, Type = type, Style = style,
                Bounds = flight.Target.Bounds, Action = type == TileID.Containers ? 0 : type == TileID.Containers2 ? 4 : 2 };
        }
        internal void EndBuildContainer(BuildContainerReceipt receipt, int result, Exception error)
        {
            if (receipt == null || !ReferenceEquals(receipt, buildContainer)) return;
            if (error != null) { if (activeBuild != null && activeBuild.Token == receipt.Token && activeBuild.Generation == receipt.Flight) HoldUnconfirmedBuild(activeBuild); return; }
            if (result < 0) { receipt.Resolved = true; buildContainer = null; buildContainerRevision++; return; }
            receipt.Sent = true;
        }
        internal BuildContainerReceipt MatchBuildContainer(byte[] bytes, int start, int length)
        {
            var receipt = buildContainer;
            // The original decoder may finish an already-sent request after
            // common failure. This is correlation of one old receipt, never a
            // new construction permit, and checks real identity before outer
            // Runtime observation can retire a changed socket/world.
            bool retained = runtime.HasFailed && runtime.HasRetainedSession && generation==runtime.Generation &&
                buildTools?.MatchesRetainedSession(player)==true && ReferenceEquals(world,Main.ActiveWorldFileData) && ReferenceEquals(connection,Netplay.Connection);
            if (receipt == null || !receipt.Sent || receipt.Resolved || Main.netMode != 1 || receipt.Session != generation || (!HasSession && !retained) || bytes == null || start < 0 || length < 10 || start > bytes.Length - length || bytes[start] != 34) return null;
            return bytes[start + 1] == receipt.Action && ReadBuildShort(bytes, start + 2) == receipt.X && ReadBuildShort(bytes, start + 4) == receipt.Y && ReadBuildShort(bytes, start + 6) == receipt.Style ? receipt : null;
        }
        private static short ReadBuildShort(byte[] data, int at) { return unchecked((short)(data[at] | data[at + 1] << 8)); }
        internal void ReceiveBuildContainer(BuildContainerReceipt receipt, bool accepted, Exception error)
        {
            if (receipt == null || !ReferenceEquals(receipt, buildContainer) || receipt.Session != generation) return;
            if (error != null) { projectionFeedback = "容器施工回执未能确认，相关图纸等待原版同步。"; return; }
            receipt.Resolved = true; buildContainer = null; buildContainerRevision++;
            if (!accepted) projectionFeedback = "原版未接受这次容器放置，图纸已保留。";
        }
    }
}
