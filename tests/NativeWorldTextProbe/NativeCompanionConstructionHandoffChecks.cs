using System;
using JueMingR.Features.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeBlueprintBuildChecks
    {
        private enum StopHook { Launch, Pull, Coast }

        // A pillar prevents a ground approach. The short wing starts a
        // climb, but a jump already brings the target into legal reach.
        private static void ConstructionJumpPlacement(object context, object host, object input, object actor,
            Player owner, Player body, Player other, Func<object> dispatch, Func<bool> following)
        {
            const int floor = 96, column = 96, row = floor - 7;
            Call(host, "ClearProjection");
            body.RemoveAllGrapplingHooks();
            for (int x = 42; x < 155; x++)
            for (int y = 45; y < 119; y++)
            {
                Main.tile[x,y] = new Tile();
                if (y >= floor || x == column + 4 && y >= row + 2 ||
                    x >= column && x <= column + 10 && y == row + 2 ||
                    x == column && y == row + 1)
                    NativeToolsChecks.Tile(x, y, TileID.Stone);
            }
            foreach (var item in body.inventory) item.TurnToAir();
            body.inventory[12].SetDefaults(ItemID.DirtBlock);
            body.inventory[12].stack = 2;
            body.armor[3] = new Item(ItemID.CreativeWings);
            body.miscEquips[4] = new Item();
            owner.Bottom = new Vector2((column + 3) * 16, (row + 2) * 16);
            body.Bottom = new Vector2((column + 6.25f) * 16, floor * 16);
            other.Bottom = new Vector2(55 * 16, floor * 16);
            foreach (var player in new[] { owner, body, other })
            {
                player.velocity = Vector2.Zero;
                player.fallStart = player.fallStart2 = (int)(player.position.Y / 16);
            }
            Call(Get(Get(actor, "Behavior"), "Navigator"), "ResetPosition");
            Call(Get(actor, "Mobility"), "Reset", Get(actor, "Generation"));
            Place(context, host, input, Asset(host,
                new CaptureCell { Layers = CaptureLayer.Tile, TileType = TileID.Dirt },
                new CaptureCell { X = 2, Y = 2, Layers = CaptureLayer.Tile, TileType = TileID.Stone }), column, row);
            Require(!(bool)Get(dispatch(), "Recalling") && !Main.tile[column,row].active(), "local canopy order");
            var job = Get(actor, "TaskWork");
            bool airborne = false;
            int uses = 0;
            for (int t = 0; t < 480 && GetOptional(actor, "TaskWork") != null; t++)
            {
                Step(context, input);
                var hand = GetOptional(actor, "TaskWorldHand");
                var trip = GetOptional(actor, "TaskTravel");
                bool jumping = body.velocity.Y < 0 && body.Bottom.Y < floor * 16 && body.wingTimeMax == 25;
                body.Update(body.whoAmI);
                other.Update(other.whoAmI);
                if (hand == null || !(bool)Get(hand, "Submitted") ||
                    (uint)Get(hand, "NativeAt") != Main.GameUpdateCount) continue;
                uses++;
                airborne |= jumping && trip != null && (bool)Get(trip, "LocalHold") &&
                    (Point)Get(hand, "Point") == new Point(column, row);
            }
            Console.WriteLine($"COMPANION canopy airborne={airborne} uses={uses} state={Get(job,"State")}");
            Require(airborne && uses == 1 && body.inventory[12].stack == 1 && Main.tile[column,row].active() &&
                Main.tile[column,row].type == TileID.Dirt && (string)Get(job, "State") == "succeeded" &&
                GetOptional(actor, "TaskWorldHand") == null && GetOptional(actor, "TaskTravel") == null &&
                GetOptional(actor, "TaskWork") == null && following(), "one local placement during ascent and normal completion");
        }

        // Change only the incoming shot number during a synchronous guard
        // query. Restore it before any native update or construction action.
        private static void RejectWrongShot(Player body, object mobility, object receipt, object binding)
        {
            int shot = (int)Get(mobility, "Sequence");
            try
            {
                Set(mobility, "Sequence", shot + 1);
                if (binding == null)
                    Require(Call(receipt, "Bind", body, mobility) == null && !(bool)Get(receipt, "Bound"),
                        "a different shot cannot claim this anchor even once");
                else Require(!(bool)Call(binding, "Current", body, mobility),
                    "a later shot cannot inherit the real hand");
            }
            finally { Set(mobility, "Sequence", shot); }
            Require((bool)Call(receipt, "Matches", body, mobility) &&
                (binding == null || (bool)Call(binding, "Current", body, mobility)),
                "original delivered shot remains valid");
        }

        // Stop the real order on a native observation. A hook in flight can
        // still attach after cancellation. Its release and any subsequent
        // shot to follow the owner must not reactivate the construction hand.
        private static void CancelClimb(object actor, Player body, object job, Vector2 goal, int floor,
            Point target, StopHook phase, Action tick, Action stop, Func<bool> following)
        {
            var nav = Get(Get(actor, "Behavior"), "Navigator");
            var mobility = Get(actor, "Mobility");
            var anchor = new Point((int)goal.X / 16, (int)goal.Y / 16);
            int life = body.statLife, shots = 0, steady = 0, stopped = -1;
            bool live = false, attached = false, released = false, supported = false;
            for (int t = 0; t < 540; t++)
            {
                var before = body.Bottom;
                tick();
                var hook = (Projectile)GetOptional(mobility, "Hook");
                bool active = hook?.active == true;
                if (active && !live)
                {
                    Require(shots == 0 || stopped >= 0 && released && supported,
                        "an independent follow shot waits for the old pull to settle");
                    shots++;
                }
                if (shots == 1 && active && hook.ai[0] == 2f && hook.Center.ToTileCoordinates() == anchor)
                    attached = true;
                if (attached && live && !active && shots == 1)
                    released = Get(mobility, "Action").ToString() == "ReleaseHook" &&
                        Get(mobility, "Result").ToString() == "Completed";
                live = active;
                Require(!body.dead && body.statLife >= life && !(bool)Get(actor, "Faulted") &&
                    Vector2.Distance(before, body.Bottom) < 24 && Main.tile[anchor.X,anchor.Y].active() &&
                    Main.tile[target.X,target.Y].active() && GetOptional(actor, "TaskWorldHand") == null,
                    "continuous safe movement with the work and support intact");
                if (stopped < 0 && (phase == StopHook.Launch && active && hook.ai[0] == 0f ||
                    phase == StopHook.Pull && attached && active && hook.ai[0] == 2f &&
                        body.Bottom.Y < floor * 16 - 64 && body.velocity.Y < 0 ||
                    phase == StopHook.Coast && released && !active && body.Bottom.Y > goal.Y && body.velocity.Y < 0))
                {
                    Require(Get(actor, "TaskWork") == job && shots == 1, "stop during the original climb");
                    stop();
                    stopped = t;
                    Require(GetOptional(nav, "ReservedHook") == null, "withdraw the destination on cancellation");
                }
                if (stopped < 0) continue;
                Require((string)Get(job, "State") == "cancelled" && GetOptional(actor, "TaskWork") == null &&
                    GetOptional(actor, "TaskWorldHand") == null && GetOptional(actor, "TaskTravel") == null && following(),
                    "no more work after cancellation, even while the first shot is live");
                supported |= released && !active && body.velocity.Y == 0 && body.Bottom.Y == floor * 16;
                steady = !active && body.velocity == Vector2.Zero && body.Bottom.Y == goal.Y &&
                    Math.Abs(body.Bottom.X - goal.X) < 18 ? steady + 1 : 0;
            }
            Console.WriteLine($"COMPANION cancel phase={phase} at={stopped} shots={shots} release={released} steady={steady}");
            Require(stopped >= 0 && released && steady >= 50 && GetOptional(nav, "ReservedHook") == null,
                "cancel at the specified phase, confirm release and regain stable follow");
        }
    }
}
