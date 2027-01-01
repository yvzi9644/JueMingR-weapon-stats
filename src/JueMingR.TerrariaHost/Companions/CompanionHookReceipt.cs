using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    // One physical shot, independent of the travelling request that initiated
    // it. The only admission is the hand's actual delivery. Observing an item
    // in the equipped slot, a proposal number or a replacement hook is not one.
    internal sealed class CompanionHookReceipt
    {
        private long generation;
        private int latest, admitted;
        private bool bound;
        private Projectile anchor;
        private int key;
        internal bool Bound => bound;

        internal void Observe(in CompanionMovementDelivery delivery, long body, int issued, long action)
        {
            if (delivery.Generation != body || !delivery.ToolAdmitted ||
                delivery.Activation != CompanionMovementActivation.Hook ||
                delivery.Sequence != issued || issued <= latest || delivery.ActionId != action) return;
            Reset();
            latest = admitted = issued;
            generation = body;
        }

        // A transition to holding still ends travel. Only the already bound
        // work object can ask to keep the attachment. An unclaimed shot may
        // still land in vanilla, but cannot be adopted by a new task.
        internal void LeaveTravel()
        {
            if (!bound) Reset();
        }

        internal void Reset()
        {
            bound = false;
            anchor = null;
            admitted = 0;
        }

        internal bool Matches(Player body, CompanionMobilityState native) =>
            admitted > 0 && generation == native.Generation && admitted == native.Sequence &&
            native.Action == CompanionMovementActivation.Hook &&
            native.Result == CompanionMobilityResult.Completed &&
            native.ReachedHookAnchor(body) && native.SourceCurrent(body) &&
            !native.AwaitingEquipmentObservation &&
            (!bound || anchor == native.Hook && key == native.HookKey);

        // Only called while the current work and real projectile have both
        // been checked. A later binding allocates a distinct identity even
        // if Terraria reuses the same projectile slot.
        internal sealed class Binding
        {
            private readonly CompanionHookReceipt receipt;
            private readonly int shot;

            internal Binding(CompanionHookReceipt owner)
            {
                receipt = owner;
                shot = owner.admitted;
            }

            internal bool Current(Player body, CompanionMobilityState native) =>
                receipt.bound && shot == receipt.admitted && receipt.Matches(body, native);
        }

        internal Binding Bind(Player body, CompanionMobilityState native)
        {
            if (bound || !Matches(body, native)) return null;
            anchor = native.Hook;
            key = native.HookKey;
            bound = true;
            return new Binding(this);
        }
    }
}
