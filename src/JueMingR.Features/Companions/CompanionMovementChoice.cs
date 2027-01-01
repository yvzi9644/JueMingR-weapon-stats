using System;

namespace JueMingR.Features.Companions
{
    // The caller supplies independent observations for a single receiver, not
    // a priority from an equipment algorithm. No action name, ordinal, task
    // kind or mutable game object can affect the comparison.
    public struct CompanionMovementChoice
    {
        private bool found, retained, contact, corridor, use;
        private float approach, margin;

        // A confirmed handoff outranks an unverified shortcut. Compare the
        // effort left to reach the *entrance* before native tool cost and
        // reserve. Identical observations have no distinct physical preference.
        public bool Offer(bool continuing, bool received, bool connected, bool needsUse,
            float gap, float speed, float reserve)
        {
            if (!(gap >= 0 && speed > 0 && reserve >= 0) || float.IsInfinity(gap) ||
                float.IsInfinity(speed) || float.IsInfinity(reserve)) return false;
            float remaining = gap / speed;
            if (float.IsInfinity(remaining)) return false;
            bool better = !found ? true :
                continuing != retained ? continuing :
                received != contact ? received :
                connected != corridor ? connected :
                remaining != approach ? remaining < approach :
                needsUse != use ? !needsUse : reserve > margin;
            if (!better) return false;
            found = true;
            retained = continuing;
            contact = received;
            corridor = connected;
            approach = remaining;
            use = needsUse;
            margin = reserve;
            return true;
        }
    }
}
