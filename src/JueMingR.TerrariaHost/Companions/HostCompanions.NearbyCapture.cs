using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.Fishing;
using JueMingR.TerrariaHost.Tools;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        internal sealed class NearbyCapture
        {
            internal uint Next;
            internal readonly int[] Nets = new int[3];
            internal readonly NetGeometry[] Geometry = { new NetGeometry(), new NetGeometry(), new NetGeometry() };
            // Negative evidence only. A missed or unconfirmed swing cannot
            // repeatedly break fishing on the same nearby spawn. No target
            // is ever offered to the navigator or queued for another frame.
            internal readonly (NPC Body, int Generation)[] Attempted = new (NPC, int)[Main.maxNPCs];
#if DEBUG
            internal int Probes, Visits;
#endif
        }

        private bool CanCaptureNearby(Actor a)
        {
            var line = a.FishingLine;
            var activity = a.Fishing;
            // Match the fishing defender's quiet period so a brief gap
            // between attacks does not lend its release edge to the net.
            if (a.LastCaptureThreat is uint threat && Main.GameUpdateCount - threat < 36) return false;
            if (!a.Preferences.AutoCaptureEnabled || !CanBorrowTool(a) || a.TaskTravel != null ||
                a.TaskWork != null || a.TaskCombat != null || a.Combat.StartedAttack || a.Target != null ||
                line.Staged != FishingHand.None || line.Cutting || line.PullReceived || line.Issued == FishingHand.Pull)
                return false;
            if (activity == null) return line.Bobbers.Count == 0 && line.Issued == FishingHand.None;
            if (activity.Defending || activity.Threats.Danger || activity.Threats.Count > 0 ||
                activity.Duke != null || !activity.Hold || activity.SeatPending || FishingPagePauses(a)) return false;
            // Missing bait leaves an idle hand. A live cast, on the other
            // hand, must be a qualified waiting float, including filtered
            // bites that would otherwise silently fall through the scheduler.
            if (line.Bobbers.Count == 0) return line.Issued == FishingHand.None;
            if (!line.Confirmed || line.LastWet != Main.GameUpdateCount || !ReferenceEquals(line.CastActivity, activity) ||
                !RodCurrent(a)) return false;
            foreach (var bobber in line.Bobbers)
            {
                var b = bobber.Body;
                if (!FishingObservation.Live(b, a.Body) || b.Projectile.ai[0] != 0 || b.Projectile.ai[1] < 0)
                    return false;
            }
            return true;
        }

        private static int NetIndex(Item item) => item.type == ItemID.GoldenBugNet ? 0 : item.type == ItemID.FireproofBugNet ? 1 : 2;

        private bool NetReaches(Actor a, Item item, NPC npc, int direction)
        {
            if (!TaskNpcObserved(npc) || !AutoCapture.Catchable(npc, item)) return false;
            var geometry = a.Capture.Geometry[NetIndex(item)];
            // Do not start on a predicted arrival. It must intersect now
            // and have a real opportunity during a future native frame.
            return geometry.InReach(a.Body, item, npc.Hitbox, direction, Main.GameUpdateCount) &&
                geometry.OpportunityFacing(a.Body, item, npc, 0, direction);
        }

        private bool TryCaptureNearby(Actor a)
        {
            uint now = Main.GameUpdateCount;
            if (a.Tool != null || a.Capture != null && unchecked((int)(now - a.Capture.Next)) < 0 ||
                !CanCaptureNearby(a)) return false;
            var p = a.Body;
            var state = a.Capture ?? (a.Capture = new NearbyCapture());
            state.Next = now + 4;
#if DEBUG
            state.Probes++;
#endif
            var nets = state.Nets;
            nets[0] = nets[1] = nets[2] = -1;
            for (int i = 0; i < CompanionBehavior.MainInventorySlots; i++)
            {
                var item = p.inventory[i];
                if (!NetGeometry.IsNet(item) || !ToolSlotAvailable(a, i)) continue;
                int index = NetIndex(item), old = nets[index];
                if (old < 0 || p.GetAdjustedItemScale(item) > p.GetAdjustedItemScale(p.inventory[old])) nets[index] = i;
            }
            if (nets[0] < 0 && nets[1] < 0 && nets[2] < 0) return false;

            var table = TaskNpcTable;
            if (table == null) return false;
            var nearby = p.Hitbox;
            nearby.Inflate(128, 128);
            NPC target = null;
            int slot = -1, fastest = int.MaxValue;
            bool lava = false;
            for (int i = 0; i < Main.maxNPCs; i++)
            {
#if DEBUG
                state.Visits++;
#endif
                var n = table[i];
                if (n == null || !n.active || n.life <= 0 || n.catchItem <= 0 || !nearby.Intersects(n.Hitbox))
                {
                    state.Attempted[i] = default;
                    continue;
                }
                // Vanilla applies burns for every overlapped lava bait,
                // including one other than the intended normal critter.
                if (n.catchItem >= ItemID.Sets.IsLavaBait.Length) continue;
                if (ItemID.Sets.IsLavaBait[n.catchItem]) lava = true;
                if (ReferenceEquals(state.Attempted[i].Body, n) && state.Attempted[i].Generation == n.generation) continue;
                int dir = n.Center.X < p.Center.X ? -1 : 1;
                for (int k = 0; k < nets.Length; k++)
                {
                    int index = nets[k];
                    if (index < 0) continue;
                    var item = p.inventory[index];
                    int frames = NetGeometry.Frames(p, item);
                    if (frames >= fastest || !NetReaches(a, item, n, dir)) continue;
                    fastest = frames;
                    target = n;
                    slot = index;
                }
            }
            if (slot < 0 || lava && p.inventory[slot].type == ItemID.BugNet) return false;
            state.Attempted[target.whoAmI] = (target, target.generation);
            state.Next = now + (uint)fastest + 8;
            return StageTool(a, slot, target.Center, target);
        }
    }
}
