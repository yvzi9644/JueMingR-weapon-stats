using System;
using System.Collections.Generic;
using HarmonyLib;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.Movement;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.NetModules;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private static readonly Action<Player, int, int> launchCart = AccessTools.MethodDelegate<Action<Player, int, int>>(
            AccessTools.Method(typeof(Player), "LaunchMinecartHook"));

        private void RefreshMobilitySources(Actor actor)
        {
            var state = actor.Mobility;
            var p = actor.Body;
            // Item transactions invalidate planning immediately; native pickup
            // is discovered on a low-frequency refresh. Start always rechecks
            // the exact array, source reference, prefix and live item gate.
            if (Main.GameUpdateCount < state.NextSourceScan && state.SourceGestureRevision == ItemGestureRevision &&
                state.SourceChaos == p.chaosState && !actor.TileReachPending) return;
            state.NextSourceScan = Main.GameUpdateCount + 8;
            state.SourceGestureRevision = ItemGestureRevision;
            state.SourceChaos = p.chaosState;
            var hook = p.QuickGrapple_GetItemToUse();
            state.Observed.HookType = hook != null && !hook.IsAir ? hook.shoot : 0;
            state.Observed.HookRange = SmartFallGrapple.Range(state.Observed.HookType);
            var mountChoices = state.MountChoiceScratch;
            mountChoices.Clear();
            Item equippedMount = p.miscEquips[3];
            if (ValidMountItem(equippedMount) && SupplyAdmitted(actor, p.miscEquips, -1, 3))
                ObserveMount(p, equippedMount, -1, mountChoices);
            state.Observed.RodSlot = -1;
            state.Observed.StepSlotPlusOne = state.Observed.StepSourceType = state.Observed.RopeSlotPlusOne = 0;
            int material = CompanionZones.Current.ForbidBuild ? 4 : 0;
            int discord = -1;
            for (int slot = 0; slot < CompanionBehavior.MainInventorySlots; slot++)
            {
                Item item = p.inventory[slot];
                if (item == null || item.IsAir) continue;
                // Reuse this inventory pass. An actor with no available
                // material must never suspend movement to request a step.
                if (material < 4)
                {
                    int rank = StepPriority(item);
                    // A rope has a different contact height and interaction
                    // gate. Keep the best foothold even when a rope exists.
                    if (item.type == ItemID.Rope)
                    {
                        if (rank > 0 && state.Observed.RopeSlotPlusOne == 0 && SupplyAdmitted(actor, p.inventory, 0, slot))
                            state.Observed.RopeSlotPlusOne = slot + 1;
                    }
                    else if (rank > material && SupplyAdmitted(actor, p.inventory, 0, slot))
                    {
                        material = rank;
                        state.Observed.StepSlotPlusOne = slot + 1;
                        state.Observed.StepSourceType = item.type;
                    }
                }
                if (ValidMountItem(item) && SupplyAdmitted(actor, p.inventory, 0, slot))
                    ObserveMount(p, item, slot, mountChoices);
                if (state.Observed.RodSlot < 0 && item.type == ItemID.RodOfHarmony && SupplyAdmitted(actor, p.inventory, 0, slot))
                    state.Observed.RodSlot = slot;
                if (discord < 0 && item.type == ItemID.RodofDiscord && SupplyAdmitted(actor, p.inventory, 0, slot)) discord = slot;
            }
            if (state.Observed.RodSlot < 0 && !p.chaosState) state.Observed.RodSlot = discord;
            state.Observed.CanUseRod = state.Observed.RodSlot >= 0 && !p.noItems && !p.cursed;
            // Share a stable, immutable observation with in-flight queries.
            // Repeated scans of unchanged equipment must not restart them.
            var previous = state.Observed.MountChoices;
            bool changed = previous == null || previous.Length != mountChoices.Count;
            for (int i = 0; !changed && i < previous.Length; i++) changed = !previous[i].Equals(mountChoices[i]);
            if (changed) state.Observed.MountChoices = mountChoices.Count == 0 ? Array.Empty<CompanionMountChoice>() : mountChoices.ToArray();
        }

        private static void ObserveMount(Player body, Item item, int slot, List<CompanionMountChoice> choices)
        {
            var data = CompanionMobilityState.MountData(item.mountType);
            if (data == null) return;
            // Two sources of the same admitted type offer the same native
            // motion. Keep the first current source; unlike different types,
            // these alternatives share shape, physics and startup conditions.
            for (int i = 0; i < choices.Count; i++) if (choices[i].Type == item.mountType) return;
            int type = item.mountType;
            // The book uses Hover instead of CanFly. The shark's hover is
            // limited to native swimming frames and isn't dry flight.
            bool hover = data.usesHover && type != MountID.LavaShark;
            int flight = CompanionMobilityState.FlightBudget(body, type, data);
            var normal = body.DefaultSize;
            var shape = CompanionMobilityState.MountSize(body, normal, data);
            int width = (int)shape.X, height = (int)shape.Y;
            if (width <= 0 || height <= 0) return;
            bool compact = width <= normal.X && height < normal.Y;
            choices.Add(new CompanionMountChoice(slot, item.mountType, width, height, flight,
                data.runSpeed, data.acceleration, data.swimSpeed, hover, compact));
        }

        private static bool ValidMountItem(Item item) => item != null && !item.IsAir && item.mountType >= 0 &&
            item.mountType < MountID.Sets.Cart.Length && !MountID.Sets.Cart[item.mountType] && (!item.expertOnly || Main.expertMode);

        private static bool ActiveRod(Player body, Item item) => item != null && !item.IsAir &&
            (item.type == ItemID.RodOfHarmony || item.type == ItemID.RodofDiscord && !body.chaosState);

        private bool BindMobilitySource(Actor actor, Item selected, int explicitSlot)
        {
            if (selected == null || selected.IsAir) return false;
            var p = actor.Body;
            int slot = explicitSlot >= 0 ? explicitSlot : Array.IndexOf(p.inventory, selected);
            var items = slot >= 0 ? p.inventory : p.miscEquips;
            if (slot < 0) slot = Array.IndexOf(items, selected);
            if (slot < 0 || slot >= items.Length || !ReferenceEquals(items[slot], selected) ||
                !SupplyAdmitted(actor, items, ReferenceEquals(items, p.inventory) ? 0 : -1, slot)) return false;
            actor.Mobility.BindSource(items, slot);
            return true;
        }

        private static bool IsMobilityHand(CompanionMovementActivation action) => action == CompanionMovementActivation.Rod ||
            action == CompanionMovementActivation.Hook || action == CompanionMovementActivation.QuickMount ||
            action == CompanionMovementActivation.Dismount || action == CompanionMovementActivation.QuickCart ||
            action == CompanionMovementActivation.PlaceStep;

        private static bool HandlessMount(int type) => type == MountID.Rat || type == MountID.Bat || type == MountID.Pixie;

        private static bool HandlessShape(Player body) => body.mount.Active && HandlessMount(body.mount.Type);

        private static bool CanLeaveHandlessShape(Player body)
        {
            if (!HandlessShape(body) || body.cursed || body.CCed || body.tongued || body.shimmering || body.isLockedToATile ||
                body.gravDir < 0 || body.stairFall || body.velocity.Y < -.001f || body.velocity.Y > 1f ||
                body.wet && !body.gills && body.breath < body.breathMax / 3 || !DismountKnown(body)) return false;

            // Native hover uses -.001 Y even when Bat or Pixie is stationary.
            // Only actual support for the expanded body admits the exit.
            using (CompanionCollisionScope.Save())
            {
                if (!Collision.TryChangingSizeFromBottomCenter(body.Hitbox, 20, 42, out var normal)) return false;
                var pose = new Vector2(normal.X, normal.Y);
                var next = pose + new Vector2(body.velocity.X, 0f);
                var down = new Vector2(0f, 2f);
                return CompanionMobilityGeometry.ClearBody(pose, normal.Width, normal.Height, 16) &&
                    CompanionMobilityGeometry.ClearBody(next, normal.Width, normal.Height, 16) &&
                    Collision.TileCollision(pose, down, normal.Width, normal.Height).Y < down.Y &&
                    Collision.TileCollision(next, down, normal.Width, normal.Height).Y < down.Y;
            }
        }

        private bool StageMobility(Actor actor, CompanionMobilityFrame frame, bool maintenance, bool handNeedsShapeExit, bool attackReady,
            out CompanionMovementDelivery delivery)
        {
            actor.Behavior.Navigator.GuardZoneInput(actor.Body, actor.Mobility.Observed, ref frame);
            bool occupiesHand = StageMobilityInputs(actor, frame, maintenance, handNeedsShapeExit, attackReady, out var deferral);
            delivery = new CompanionMovementDelivery(actor.Body, actor.Mobility, frame, deferral);
            return occupiesHand;
        }

        private bool StageMobilityInputs(Actor actor, CompanionMobilityFrame frame, bool maintenance, bool handNeedsShapeExit, bool attackReady,
            out CompanionMovementDeferral deferral)
        {
            var p = actor.Body;
            var state = actor.Mobility;
            deferral = CompanionMovementDeferral.None;
            // AI keys do not run through TriggersSet.CopyInto. Only the real
            // unpressed frame arms the next native hotkey edge.
            p.releaseDash |= !p.controlDash;
            p.controlDash = frame.Dash != 0 && state.Observed.DashReady;
            p.controlLeft = (p.controlDash ? frame.Dash : frame.Move) < 0;
            p.controlRight = (p.controlDash ? frame.Dash : frame.Move) > 0;
            p.controlJump = frame.Jump;
            p.controlUp = frame.Vertical < 0;
            // Down can suppress the release bounce. Never deliver it alone
            // when the corresponding native Jump edge is deferred.
            p.controlDown = frame.Activation != CompanionMovementActivation.ReleaseHook && (frame.Drop || frame.Vertical > 0);

            state.Prepared = false;
            if (state.PreviousSelection >= 0)
            {
                if (frame.Activation != CompanionMovementActivation.None) deferral = CompanionMovementDeferral.HandBusy;
                return true;
            }
            if (state.Result == CompanionMobilityResult.Started)
            {
                // Mount.SetMount expands the cart's hitbox upward after the
                // track hook positions it. The native magnet may take a few
                // gravity steps to settle; an initial left/right edge while
                // on the wrong ground would immediately dismount it again.
                if (state.Action == CompanionMovementActivation.QuickCart && p.mount.Cart && !p.onTrack)
                {
                    p.controlLeft = p.controlRight = p.controlUp = p.controlDown = p.controlJump = false;
                    deferral = CompanionMovementDeferral.NativeTransition;
                }
                else if (frame.Activation != CompanionMovementActivation.None && frame.Sequence != state.Sequence)
                    deferral = CompanionMovementDeferral.NativeTransition;
                return false;
            }
            bool shapeExit = handNeedsShapeExit && !frame.EmergencyHand && !frame.Jump && !frame.Drop && frame.Dash == 0 &&
                (frame.Activation == CompanionMovementActivation.None || frame.Activation == CompanionMovementActivation.Dismount) &&
                CanLeaveHandlessShape(p);
            if (state.ShapeHandExit && state.Result == CompanionMobilityResult.Rejected)
            {
                if (shapeExit && state.Target == p.position) return false;
                if (!shapeExit) state.Result = CompanionMobilityResult.Idle;
            }
            if (shapeExit) frame.Activation = CompanionMovementActivation.Dismount;
            if (frame.Activation == CompanionMovementActivation.None) return false;
            // A hand-driven exit is admitted by the live handless mount.
            // A previous completed exit could not have left that mount active.
            // Keep the planner's command deduplication for route actions.
            if (!shapeExit && !state.ShapeHandExit && state.Sequence == frame.Sequence && state.Action == frame.Activation &&
                (state.Result == CompanionMobilityResult.Completed || state.Result == CompanionMobilityResult.Rejected)) return false;

            state.Sequence = frame.Sequence;
            state.FacilitySent = state.PylonRequested = false;
            state.Action = frame.Activation;
            state.ShapeHandExit = shapeExit;
            state.Target = shapeExit ? p.position : new Vector2(frame.WorldX, frame.WorldY);
            state.PylonSource = frame.PylonSource;
            state.Portal = frame.Portal;
            state.PadOffset = frame.PadOffset;
            if (state.Action == CompanionMovementActivation.Door)
            {
                state.DoorFamily = frame.DoorFamily;
                state.DoorPass = frame.DoorPass != 0 ? frame.DoorPass : frame.Move;
            }
            state.Result = CompanionMobilityResult.Deferred;
            if (!SupplyActorReady(actor) || Main.netMode == 1 && actor.Connection?.Finished != false || p.ghost || p.spectating >= 0 ||
                p.CCed || p.tongued || p.shimmering || p.isLockedToATile)
            {
                deferral = CompanionMovementDeferral.NativeCondition;
                return false;
            }
            bool hand = IsMobilityHand(state.Action);
            // The queued manual use remains the hand owner, including the
            // native dismount it needs. Other movement actions still defer.
            if (hand && maintenance && !shapeExit)
            {
                deferral = CompanionMovementDeferral.HandBusy;
                return false;
            }
            if (hand && (!FreeHand(p) || !p.releaseUseItem))
            {
                deferral = CompanionMovementDeferral.ReleaseInput;
                return true; // Take a real release step without cancelling the native animation.
            }

            switch (state.Action)
            {
                case CompanionMovementActivation.Hook:
                    var hook = p.QuickGrapple_GetItemToUse();
                    // A wall climb aims along the face; keep the anchor distinct
                    // from that cursor so a different attachment cannot confirm it.
                    state.Aim = state.Target;
                    if (hook == null || !(frame.ClimbWall
                        ? CompanionMotionProbe.WallHookAim(p, state.Target, hook.shoot, SmartFallGrapple.Range(hook.shoot), out state.Aim)
                        : CompanionMobilityGeometry.HookAnchor(p, state.Target, hook.shoot, SmartFallGrapple.Range(hook.shoot), swept: true)) ||
                        !BindMobilitySource(actor, hook, -1)) return RejectMobility(state);
                    break;
                case CompanionMovementActivation.PlaceStep:
                    if (attackReady || !BindStep(actor, frame.ItemSlot)) return RejectMobility(state);
                    break;
                case CompanionMovementActivation.QuickCart:
                    if (!CompanionMobilityGeometry.TrackEntry(p, state.Target) ||
                        (CompanionMobilityGeometry.CartType(p) != MountID.MinecartWood || !p.miscEquips[2].IsAir) &&
                        !BindMobilitySource(actor, p.miscEquips[2], -1)) return RejectMobility(state);
                    break;
                case CompanionMovementActivation.QuickMount:
                    if (p.mount.Active || p.gravDir < 0 || p.noItems || p.cursed) return RejectMobility(state);
                    var mount = frame.ItemSlot >= 0 && frame.ItemSlot < CompanionBehavior.MainInventorySlots ? p.inventory[frame.ItemSlot] :
                        frame.MountTypePlusOne != 0 ? p.miscEquips[3] : p.QuickMount_GetItemToUse();
                    if (attackReady && mount != null && HandlessMount(mount.mountType))
                    {
                        deferral = CompanionMovementDeferral.HandBusy;
                        return false;
                    }
                    if (!ValidMountItem(mount) || frame.MountTypePlusOne != 0 && frame.MountTypePlusOne != mount.mountType + 1 ||
                        !CanMountKnown(p, mount.mountType) || !BindMobilitySource(actor, mount, frame.ItemSlot)) return RejectMobility(state);
                    break;
                case CompanionMovementActivation.Dismount:
                    if (!shapeExit && !CanDismountKnown(p)) return RejectMobility(state);
                    break;
                case CompanionMovementActivation.Rod:
                    int slot = frame.ItemSlot;
                    if (slot < 0 || slot >= CompanionBehavior.MainInventorySlots || !ActiveRod(p, p.inventory[slot]) ||
                        !BindMobilitySource(actor, p.inventory[slot], slot) ||
                        !CompanionMobilityGeometry.RodAim(p, state.Target, correct: false, out state.Aim)) return RejectMobility(state);
                    break;
                case CompanionMovementActivation.ReleaseHook:
                    if (p.grappling[0] < 0)
                    {
                        // Jump releases an attached hook. An in-flight hook
                        // is still a real projectile and can only retract or
                        // attach through its own native update.
                        if (!state.Observed.GrappleAttached && !state.Observed.GrappleInFlight) state.Result = CompanionMobilityResult.Completed;
                        p.controlJump = false;
                        return false;
                    }
                    if (!state.OwnsAttachedHooks(p, out _)) return RejectMobility(state);
                    if (!p.releaseJump) { deferral = CompanionMovementDeferral.ReleaseInput; return false; }
                    p.controlJump = true;
                    p.controlDown = frame.Drop;
                    break;
                case CompanionMovementActivation.Gravity:
                    if (p.gravDir == state.Target.Y) { state.Result = CompanionMobilityResult.Completed; return false; }
                    if (!state.Observed.CanChangeGravity) return RejectMobility(state);
                    p.controlUp = p.releaseUp;
                    if (!p.controlUp) { deferral = CompanionMovementDeferral.ReleaseInput; return false; }
                    break;
            }

            if (state.Action == CompanionMovementActivation.Rod || state.Action == CompanionMovementActivation.PlaceStep ||
                state.Action == CompanionMovementActivation.QuickMount && frame.ItemSlot >= 0)
            {
                state.PreviousSelection = p.selectedItem;
                state.HandPressed = true;
                if (state.Action == CompanionMovementActivation.PlaceStep && OrderOf(actor)?.Exit is ConstructionExit exit)
                {
                    exit.Offered = true;
                    exit.StepCell = state.Target.ToTileCoordinates();
                    exit.Backdrop = Main.tile[exit.StepCell.X,exit.StepCell.Y].wall;
                }
                p.selectedItemState.Select(state.SourceSlot);
                p.controlUseItem = true;
                state.Started = Main.GameUpdateCount;
                state.Result = CompanionMobilityResult.Started;
                return true;
            }
            state.Prepared = true;
            return hand;
        }

        private static bool RejectMobility(CompanionMobilityState state)
        { state.Result = CompanionMobilityResult.Rejected; state.NextSourceScan = 0; return false; }

        internal static void RetireMobilityHand(Actor actor)
        {
            var state = actor.Mobility;
            if (state.PreviousSelection >= 0) actor.Body.selectedItemState.Select(state.PreviousSelection);
            state.PreviousSelection = -1;
            state.HandPressed = state.Prepared = false;
        }

        private static bool FinishMobilityHand(Actor actor)
        {
            var state = actor.Mobility;
            if (state.PreviousSelection < 0) return false;
            if (!FreeHand(actor.Body) || state.HandPressed) return true;
            actor.Body.selectedItemState.Select(state.PreviousSelection);
            state.PreviousSelection = -1;
            return false;
        }

        internal bool PrepareMobilityItem(Actor actor, out Vector2 aim)
        {
            var state = actor.Mobility;
            var body = actor.Body;
            aim = state.Action == CompanionMovementActivation.Rod ? state.Aim : body.Center;
            if (state.PreviousSelection < 0) return false;
            body.controlUseItem = state.HandPressed && state.Generation == actor.Generation && SupplyActorReady(actor) &&
                state.SourceCurrent(body) && body.selectedItem == state.SourceSlot && !body.noItems && !body.cursed && !body.CCed;
            state.HandPressed = false;
            if (state.Action == CompanionMovementActivation.PlaceStep)
            {
                aim = state.Target;
                body.controlUseItem = body.controlUseItem && state.Result == CompanionMobilityResult.Started &&
                    state.Started == Main.GameUpdateCount && StepCurrent(actor);
            }
            if (body.controlUseItem && state.Action == CompanionMovementActivation.Rod)
            {
                // Never turn a late obstruction into a different, unplanned
                // teleport. Recheck at the native hand, after movement.
                body.controlUseItem = ActiveRod(body, state.Source) && body.gravDir == 1f &&
                    CompanionMobilityGeometry.RodAim(body, state.Target, correct: false, out aim);
                state.ExpectedExit = aim - new Vector2(body.width / 2, body.height);
                body.controlUseItem = body.controlUseItem && CompanionFacilityLanding.Safe(body, state.ExpectedExit, body.velocity);
                state.Aim = aim;
            }
            if (body.controlUseItem && state.Action == CompanionMovementActivation.QuickMount)
                body.controlUseItem = !body.mount.Active && body.gravDir > 0 && CanMountKnown(body, state.Source.mountType);
            return true;
        }

        internal void SubmitMobility(Actor actor)
        {
            var state = actor.Mobility;
            var body = actor.Body;
            if (state.DoorNeedsClose && state.Generation == actor.Generation) ClosePassedDoor(actor);
            if (!state.Prepared || state.Generation != actor.Generation) return;
            state.Prepared = false;
            if (!SupplyActorReady(actor) || body.CCed || body.tongued || body.shimmering || Main.netMode == 1 && actor.Connection?.Finished != false)
            { RejectMobility(state); return; }

            state.Started = Main.GameUpdateCount;
            state.Result = CompanionMobilityResult.Started;
            Point tile = state.Target.ToTileCoordinates();
            switch (state.Action)
            {
                case CompanionMovementActivation.Hook:
                    if (!state.SourceCurrent(body) || !ReferenceEquals(state.Source, body.QuickGrapple_GetItemToUse())) { RejectMobility(state); break; }
                    using (CompanionHooks.Enter(actor, state.Aim)) CompanionHooks.MobilityGrapple(body);
                    if (!state.LiveHook(body)) RejectMobility(state);
                    break;
                case CompanionMovementActivation.QuickCart:
                    if (!CompanionMobilityGeometry.TrackEntry(body, state.Target)) { RejectMobility(state); break; }
                    using (CompanionHooks.Enter(actor, state.Target)) launchCart(body, tile.X, tile.Y);
                    if (!state.LiveHook(body)) RejectMobility(state);
                    break;
                case CompanionMovementActivation.QuickMount:
                    if (body.mount.Active || body.gravDir < 0 || body.noItems || body.cursed || !state.SourceCurrent(body) ||
                        !ReferenceEquals(state.Source, body.QuickMount_GetItemToUse()) || !CanMountKnown(body, state.Source.mountType))
                    { RejectMobility(state); break; }
                    using (CompanionHooks.Enter(actor, body.Center)) CompanionHooks.MobilityQuickMount(body);
                    break;
                case CompanionMovementActivation.Dismount:
                    // This original movement stage precedes UpdateBuffs.
                    // A newly received disabling buff may already own this
                    // body even though Player.CCed updates later this step.
                    if (body.FindBuffIndex(BuffID.Frozen) >= 0 || body.FindBuffIndex(BuffID.Webbed) >= 0 ||
                        body.FindBuffIndex(BuffID.Stoned) >= 0)
                    {
                        state.Result = CompanionMobilityResult.Deferred;
                        break;
                    }
                    if (state.ShapeHandExit ? !CanLeaveHandlessShape(body) : !DismountKnown(body))
                    { RejectMobility(state); break; }
                    using (CompanionHooks.Enter(actor, body.Center))
                        if (body.mount.TryDismountWithResult(body) != Mount.DismountCheckResult.Succeeded) RejectMobility(state);
                    break;
                case CompanionMovementActivation.Door:
                    OpenRouteDoor(actor, tile);
                    break;
                case CompanionMovementActivation.Pylon:
                    if (state.AmbiguousPylonExit(state.Target.ToTileCoordinates()) ||
                        !CompanionMobilityGeometry.PylonAt(body, state.Target, out var info, state.PylonSource) ||
                        !PylonSourceAdmitted(body, state.PylonSource)) { RejectMobility(state); break; }
                    state.ExpectedExit = CompanionMobilityGeometry.PylonTopLeft(body, info);
                    if (!CompanionFacilityLanding.Safe(body, state.ExpectedExit, Vector2.Zero)) { RejectMobility(state); break; }
                    if (Main.netMode == 0)
                    {
                        state.PylonRequested = true;
                        using (CompanionHooks.Enter(actor, state.Target)) Main.PylonSystem.RequestTeleportation(info, body);
                        if (state.Result != CompanionMobilityResult.Completed) RejectMobility(state);
                    }
                    else if (!PublishFacilityPosition(actor) || !SendPylon(actor, info)) RejectMobility(state);
                    else { state.PylonRequested = true; state.FacilityQueued(); }
                    break;
                case CompanionMovementActivation.Portal:
                    if (!CompanionMobilityGeometry.PortalEntry(body, state.Target, state.Portal, out var start, out var end, out state.ExpectedExit))
                    { state.Result = CompanionMobilityResult.Deferred; break; }
                    using (CompanionHooks.Enter(actor, state.Target)) CompanionHooks.MobilityPortal(body, start, end);
                    if (state.Result != CompanionMobilityResult.Completed) RejectMobility(state);
                    break;
                case CompanionMovementActivation.Teleporter:
                    if (!CompanionTeleporter.TryDestination(body, tile, out state.ExpectedExit) ||
                        state.AmbiguousPadExit(state.ExpectedExit) ||
                        state.PadOffset.HasValue && Vector2.DistanceSquared(state.ExpectedExit - body.position, state.PadOffset.Value) > 1f ||
                        Main.netMode == 1 && !PublishFacilityPosition(actor))
                    { RejectMobility(state); break; }
                    using (var scope = CompanionHooks.Enter(actor, state.Target))
                    {
                        if (Main.netMode == 0) CompanionHooks.MobilitySwitch(tile);
                        else
                        {
                            // The server's 59 echo is consumed by the primary
                            // world decoder. Running HitSwitch here as well
                            // would toggle the shared switch frame twice.
                            NetMessage.SendData(59, -1, -1, null, tile.X, tile.Y);
                            if (!scope.PacketAccepted) RejectMobility(state);
                            else state.FacilityQueued();
                        }
                    }
                    break;
            }
        }

        private void OpenRouteDoor(Actor actor, Point tile)
        {
            var body = actor.Body;
            var state = actor.Mobility;
            if (!CompanionDoor.TryRead(tile, out var door) || state.DoorFamily != CompanionDoorFamily.None && state.DoorFamily != door.Family)
            { RejectMobility(state); return; }
            if (door.Open) { state.Result = CompanionMobilityResult.Completed; return; }
            if (state.DoorPass == 0 || !door.AtApproach(body, state.DoorPass))
            { state.Result = CompanionMobilityResult.Deferred; return; }
            if (!ActorTileReachReady(body) || !door.InReach(body, ActorTileReach(body))) { RejectMobility(state); return; }
            // A client's local tiles remain closed until the authoritative
            // update arrives. Only the actor with the outstanding request
            // can own that open receipt; a companion can use the same opening.
            if (Main.netMode == 1)
                foreach (var other in actors.Values)
                    if (other != actor && !other.Closing && other.Mobility.Action == CompanionMovementActivation.Door &&
                        other.Mobility.Result == CompanionMobilityResult.Started && other.Mobility.Target == door.Target)
                    { state.Result = CompanionMobilityResult.Deferred; return; }
            state.DoorFamily = door.Family;
            state.Target = door.Target;
            int direction = state.DoorPass;
            if (!door.SwingClear(direction)) direction = -direction;
            if (!door.SwingClear(direction)) { RejectMobility(state); return; }
            if (door.Family == CompanionDoorFamily.Gate && !DoorApertureEmpty(door)) { RejectMobility(state); return; }

            state.DoorStyle = door.Style;
            state.DoorSwing = direction;
            state.DoorRevision = state.PositionRevision;
            using (var scope = CompanionHooks.Enter(actor, door.Target))
            {
                bool sent = scope.TileInteractionReady && CompanionHooks.MobilityDoor(door, direction, close: false);
                if (!sent || Main.netMode == 1 && !scope.PacketAccepted) RejectMobility(state);
            }
        }

        private static bool DoorApertureEmpty(CompanionDoor door)
        {
            Rectangle aperture = door.Aperture;
            for (int x = aperture.Left / 16; x < aperture.Right / 16; x++)
                for (int y = aperture.Top / 16; y < aperture.Bottom / 16; y++)
                    if (!Collision.EmptyTile(x, y, ignoreTiles: true)) return false;
            return true;
        }

        private void ClosePassedDoor(Actor actor)
        {
            var body = actor.Body;
            var state = actor.Mobility;
            var opened = state.DoorOpened;
            if (Main.GameUpdateCount - state.DoorOpenedAt > 120 || !SupplyActorReady(actor) || body.CCed || body.tongued ||
                body.shimmering || body.isLockedToATile || Main.netMode == 1 && actor.Connection?.Finished != false ||
                state.DoorRevision != state.PositionRevision || !CompanionDoor.TryRead(opened.Hinge, out var door) || !door.Open ||
                door.Family != opened.Family || door.Hinge != opened.Hinge || door.Style != opened.Style || door.Tiles != opened.Tiles)
            { state.DoorNeedsClose = false; return; }

            // Clear the actual closing footprint and one body step on the
            // far side before releasing this actor's one close opportunity.
            // A changed owner direction can also withdraw through the original
            // side; the opening request was necessarily within eight pixels.
            Rectangle aperture = door.Aperture;
            int passage = state.DoorOpenedPass;
            bool crossed = door.Family == CompanionDoorFamily.Trapdoor ?
                (passage > 0 ? body.Top.Y > aperture.Bottom + 4 : body.Bottom.Y < aperture.Top - 4) :
                body.Left.X > aperture.Right + 12 || body.Right.X < aperture.Left - 12;
            if (!crossed || actor.Behavior.Navigator.EnteringDoor(door, body) || !ActorTileReachReady(body) ||
                !door.InReach(body, ActorTileReach(body)) || !DoorApertureEmpty(door)) return;
            state.DoorNeedsClose = false;
            using (var scope = CompanionHooks.Enter(actor, door.Target))
                if (scope.TileInteractionReady) CompanionHooks.MobilityDoor(door, passage, close: true);
        }

        // HandleTeleportRequest accepts ANY eligible source in range. In
        // overlapping ranges a successful destination alone cannot witness
        // the specified source. Never rely on the local tower order or let
        // an interaction-excluded tower authorize a transfer.
        private static bool PylonSourceAdmitted(Player body, Point? source)
        {
            if (!PylonOverlap(body, source, out var from)) return false;
            if (!from.HasValue) return true;
            return !MissingPylonBiome(from.Value).HasValue && PylonAdmission.Accepts(from.Value, body);
        }

        private static bool PylonOverlap(Player body, Point? source, out TeleportPylonInfo? from)
        {
            int inReach = 0;
            from = null;
            foreach (var info in Main.PylonSystem.Pylons)
            {
                int x = info.PositionInTiles.X, y = info.PositionInTiles.Y;
                if (!body.InTileEntityInteractionRange(x, y, 3, 4, TileReachCheckSettings.Pylons)) continue;
                if (CompanionZones.Current.Intersects(x, y, x + 2, y + 3, ZoneKind.Interact)) return false;
                ++inReach;
                if (source == new Point(x, y)) from = info;
            }
            if (inReach < 2) from = null;
            return true;
        }

        internal static Point? MissingPylonBiome(Player body, Point source) =>
            Main.netMode == 1 && PylonOverlap(body, source, out var from) && from.HasValue ? MissingPylonBiome(from.Value) : null;

        private static Point? MissingPylonBiome(TeleportPylonInfo info) =>
            RequiresPylonScan(info.TypeOfPylon) ? MissingEnvironmentSection(new Point(info.PositionInTiles.X, info.PositionInTiles.Y)) : null;

        private static bool RequiresPylonScan(TeleportPylonType type) =>
            type != TeleportPylonType.Victory && type != TeleportPylonType.Underground &&
            type != TeleportPylonType.Underworld && type != TeleportPylonType.Beach;

        private static class PylonAdmission
        {
            // Only a real ambiguous dispatch pays for the original admission
            // checks. Keep their biome scan off the human's SceneMetrics and
            // the live pylon system's scratch. Never scan a missing section.
            private static readonly TeleportPylonsSystem probe = new TeleportPylonsSystem();
            private static readonly SceneMetrics scene = AccessTools.FieldRefAccess<TeleportPylonsSystem, SceneMetrics>("_sceneMetrics")(probe);
            private static readonly Func<TeleportPylonInfo, Player, int> count =
                AccessTools.MethodDelegate<Func<TeleportPylonInfo, Player, int>>(AccessTools.Method(typeof(TeleportPylonsSystem), "HowManyNPCsDoesPylonNeed"), probe);
            private static readonly Func<TeleportPylonInfo, int, bool> enough =
                AccessTools.MethodDelegate<Func<TeleportPylonInfo, int, bool>>(AccessTools.Method(typeof(TeleportPylonsSystem), "DoesPylonHaveEnoughNPCsAroundIt"), probe);
            private static readonly Func<TeleportPylonInfo, Player, bool> biome =
                AccessTools.MethodDelegate<Func<TeleportPylonInfo, Player, bool>>(AccessTools.Method(typeof(TeleportPylonsSystem), "DoesPylonAcceptTeleportation"), probe);

            internal static bool Accepts(TeleportPylonInfo info, Player player)
            {
                if (!enough(info, count(info, player))) return false;
                if (RequiresPylonScan(info.TypeOfPylon))
                    scene.Scan(new SceneMetricsScanSettings { BiomeScanCenterPositionInWorld = info.PositionInTiles.ToWorldCoordinates() });
                return biome(info, player);
            }
        }

        // A module identifies only the destination. A 59 identifies the
        // switch, not the occupant. Publish this actor's actual position in
        // the same FIFO first. Acceptance here is never a server receipt.
        private static bool PublishFacilityPosition(Actor actor)
        {
            var connection = actor.Connection;
            var body = actor.Body;
            var position = body.position;
            if (connection == null || connection.Finished) return false;
            using (var scope = CompanionHooks.Enter(actor, actor.Aim))
            {
                NetMessage.SendData(MessageID.PlayerControls, -1, -1, null, body.whoAmI);
                return scope.PacketAccepted && ReferenceEquals(actor.Connection, connection) && !connection.Finished &&
                    ReferenceEquals(body, actor.Body) && body.position == position && actor.Generation == actor.Mobility.Generation;
            }
        }

        private static bool SendPylon(Actor actor, TeleportPylonInfo info)
        {
            // NetManager's module path bypasses NetMessage.SendPacketToServer.
            // Transfer only the initialized frame before the native pool recycles.
            var packet = NetTeleportPylonModule.SerializeUseRequest(info);
            try
            {
                packet.ShrinkToFit();
                var frame = new byte[packet.Length];
                Buffer.BlockCopy(packet.Buffer.Data, 0, frame, 0, frame.Length);
                return actor.Connection.TrySend(frame);
            }
            finally { packet.Recycle(); }
        }

        private void ObserveMobility(Actor actor)
        {
            var state = actor.Mobility;
            var body = actor.Body;
            if (state.HandPressed)
            {
                // This Update skipped the item stage altogether. The input
                // expired with that world step and must not claim a later hand.
                state.HandPressed = false;
                RejectMobility(state);
            }
            state.ObserveBody(body, !FreeHand(body) || ManualHandBusy(actor));
            state.Observed.CanUseCart = !body.mount.Active && body.gravDir > 0 && !state.Observed.Controlled &&
                CompanionMobilityGeometry.CartType(body) >= 0;
            state.Observed.CanDismount = CanDismountKnown(body);
            if (state.Result != CompanionMobilityResult.Started) return;

            bool done;
            int allowance = 0;
            switch (state.Action)
            {
                case CompanionMovementActivation.PlaceStep:
                    done = StepPlaced(actor);
                    if (done) RememberTemporaryStep(actor);
                    allowance = Main.netMode == 1 && state.ConstructionSent ? 90 : 0;
                    break;
                case CompanionMovementActivation.Hook:
                    done = state.ReachedHookAnchor(body) && ProjectileActor(state.Hook) == actor;
                    allowance = state.LiveHook(body) && state.Hook.ai[0] == 0f ? 120 : 0;
                    break;
                case CompanionMovementActivation.ReleaseHook: done = !state.Observed.GrappleAttached && !state.Observed.GrappleInFlight; break;
                case CompanionMovementActivation.QuickMount: done = body.mount.Active && body.mount.Type == state.Source?.mountType; break;
                case CompanionMovementActivation.Dismount: done = !body.mount.Active; break;
                case CompanionMovementActivation.QuickCart:
                    done = body.mount.Cart && body.onTrack;
                    allowance = body.mount.Cart || state.LiveHook(body) ? 120 : 0;
                    break;
                case CompanionMovementActivation.Gravity: done = body.gravDir == state.Target.Y; break;
                case CompanionMovementActivation.Door:
                    done = CompanionDoor.TryRead(state.Target.ToTileCoordinates(), out var door) && door.Open &&
                        door.Family == state.DoorFamily && door.Target == state.Target && state.DoorRevision == state.PositionRevision &&
                        (door.Family != CompanionDoorFamily.Door || door.Style == state.DoorStyle &&
                            (door.Hinge.X == door.Tiles.Left ? 1 : -1) == state.DoorSwing);
                    if (done)
                    {
                        state.DoorNeedsClose = true;
                        state.DoorOpened = door;
                        state.DoorOpenedPass = state.DoorPass;
                        state.DoorOpenedAt = Main.GameUpdateCount;
                    }
                    allowance = Main.netMode == 1 ? 45 : 0;
                    break;
                case CompanionMovementActivation.Pylon:
                case CompanionMovementActivation.Teleporter: done = false; allowance = 120; break;
                case CompanionMovementActivation.Rod: done = false; allowance = 2; break;
                default: return;
            }
            if (done)
            {
                if (state.ShapeHandExit) state.PositionRevision++;
                state.Result = CompanionMobilityResult.Completed;
            }
            else if (Main.GameUpdateCount - state.Started >= allowance) RejectMobility(state);
        }

        private static bool CanDismountKnown(Player body)
        {
            if (!body.mount.Active || !DismountKnown(body)) return false;
            using (CompanionCollisionScope.Save()) return body.mount.CanDismount(body);
        }

        private static bool DismountKnown(Player body) => CompanionMobilityGeometry.DismountFits(body);

        private static bool CanMountKnown(Player body, int type)
        {
            if (!CompanionMobilityGeometry.MountFits(body, type)) return false;
            using (CompanionCollisionScope.Save()) return body.mount.CanMount(type, body);
        }
    }
}
