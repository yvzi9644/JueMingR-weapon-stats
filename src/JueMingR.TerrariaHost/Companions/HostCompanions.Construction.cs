using System;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        // Only ordinary stack materials in this body's main inventory. A
        // platform preserves the jump lane and outranks a solid foothold.
        private static int StepPriority(Item item)
        {
            if (item == null || item.IsAir || !item.consumable || item.favorited) return 0;
            if (item.type == ItemID.WoodPlatform && item.createTile == TileID.Platforms) return 4;
            if (item.type == ItemID.Rope && item.createTile == TileID.Rope) return 3;
            if (item.type == ItemID.DirtBlock && item.createTile == TileID.Dirt) return 2;
            return item.type == ItemID.StoneBlock && item.createTile == TileID.Stone ? 1 : 0;
        }

        private bool BindStep(Actor actor, int chosen)
        {
            var body = actor.Body;
            var state = actor.Mobility;
            int expected = chosen + 1 == state.Observed.RopeSlotPlusOne ? ItemID.Rope :
                chosen + 1 == state.Observed.StepSlotPlusOne ? state.Observed.StepSourceType : 0;
            if (chosen < 0 || chosen >= CompanionBehavior.MainInventorySlots || expected == 0 ||
                body.inventory[chosen]?.type != expected ||
                !BindMobilitySource(actor, body.inventory[chosen], chosen)) return false;
            state.ConstructionTile = state.Source.createTile;
            state.ConstructionSent = state.ConstructionEcho = false;
            if (Constructing(actor) && !CanRecoverStep(actor)) return false;
            return StepCurrent(actor);
        }

        private bool StepCurrent(Actor actor)
        {
            var state = actor.Mobility;
            var body = actor.Body;
            var cell = state.Target.ToTileCoordinates();
            return !actor.DrainingActions && !body.noItems && !body.cursed && !body.mount.Active &&
                !body.pulley && !body.wet && body.gravDir == 1 && !body.CCed && !body.tongued && !body.shimmering &&
                !body.isLockedToATile && actor.TaskWorldHand == null && body.altFunctionUse == 0 &&
                (Main.netMode != 1 || actor.Connection?.Finished == false) &&
                state.SourceCurrent(body) && StepPriority(state.Source) != 0 &&
                state.Source.createTile == state.ConstructionTile &&
                SupplyAdmitted(actor, body.inventory, 0, state.SourceSlot, ownsSelected: true) &&
                ActorTileReachReady(body) && body.IsInTileInteractionRange(cell.X, cell.Y, ActorTileReach(body), state.Source.tileBoost + body.blockRange) &&
                WorldActionPermitted(cell, "place_tile", null) &&
                TemporaryStepAllowed(actor,cell) &&
                actor.Behavior.Navigator.StepSiteCurrent(body, cell, state.ConstructionTile == TileID.Rope) &&
                Collision.EmptyTile(cell.X, cell.Y);
        }

        // The generic mobility hand normally denies all placement. This one
        // ItemCheck pulse may call the original PlaceThing at its exact empty
        // target only; no animation tail, alternate use, replacement or mining.
        internal bool AllowStepPlacement(Actor actor)
        {
            var state = actor.Mobility;
            var cell = state.Target.ToTileCoordinates();
            return state.Action == CompanionMovementActivation.PlaceStep && state.Result == CompanionMobilityResult.Started &&
                state.Started == Main.GameUpdateCount && actor.Body.controlUseItem && actor.Body.selectedItem == state.SourceSlot &&
                Player.tileTargetX == cell.X && Player.tileTargetY == cell.Y && StepCurrent(actor);
        }

        // Placement on a client is initially a prediction. The companion sends
        // from its own connection and waits for the matching placement on the
        // primary world stream. Never generate a packet or refund on timeout.
        private static bool StepMessage(CompanionMobilityState state, byte[] bytes, int start, int length)
        {
            if (state.Action != CompanionMovementActivation.PlaceStep || state.Result != CompanionMobilityResult.Started) return false;
            int offset = bytes[start] == MessageID.TileManipulation && length >= 8 && bytes[start + 1] == 1 ? 2 :
                bytes[start] == MessageID.PlaceObject && length >= 7 ? 1 : 0;
            if (offset == 0) return false;
            var cell = state.Target.ToTileCoordinates();
            return BitConverter.ToInt16(bytes, start + offset) == cell.X && BitConverter.ToInt16(bytes, start + offset + 2) == cell.Y &&
                BitConverter.ToInt16(bytes, start + offset + 4) == state.ConstructionTile;
        }

        internal static void ObserveStepPrediction(Actor actor, byte[] packet)
        {
            CaptureScaffold(actor,packet);
            var state = actor.Mobility;
            if (state.Started == Main.GameUpdateCount && StepMessage(state, packet, 2, packet.Length - 2))
            {
                CaptureTemporaryStep(actor,packet);
                CompanionPendingSteps.Predict(state.Target.ToTileCoordinates());
            }
        }

        internal static void ObserveStepSend(Actor actor, byte[] packet)
        {
            var state = actor.Mobility;
            if (state.Started == Main.GameUpdateCount && StepMessage(state, packet, 2, packet.Length - 2)) state.ConstructionSent = true;
        }

        internal void ObserveStepEcho(byte[] packet, int start, int length)
        {
            CompanionPendingSteps.ReconcileEdit(packet, start, length);
            foreach (var actor in actors.Values)
            {
                var state = actor.Mobility;
                bool matches = state.ConstructionSent && StepMessage(state, packet, start, length);
                OrderOf(actor)?.Exit?.ObserveEdit(packet,start,length,matches && !state.ConstructionEcho);
                OrderOf(actor)?.Scaffold?.ObserveEdit(actor.TaskWorldHand,packet,start,length);
                if (matches) state.ConstructionEcho = true;
            }
        }

        private static bool StepPlaced(Actor actor)
        {
            var state = actor.Mobility;
            var cell = state.Target.ToTileCoordinates();
            if (Main.netMode == 1 && !(state.ConstructionSent && state.ConstructionEcho) ||
                !CompanionNativeContact.Loaded(cell.X, cell.Y)) return false;
            Tile tile = Main.tile[cell.X, cell.Y];
            Item source = actor.Body.inventory[state.SourceSlot];
            return tile.active() && tile.type == state.ConstructionTile &&
                (state.SourceStack == 1 ? source.IsAir :
                    ReferenceEquals(source, state.Source) && source.type == state.SourceType && source.stack == state.SourceStack - 1);
        }
    }
}
