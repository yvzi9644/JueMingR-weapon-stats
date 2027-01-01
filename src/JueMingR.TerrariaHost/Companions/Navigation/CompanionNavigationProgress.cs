using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.Companions
{
    internal enum CompanionNavigationFailureScope { None, Action, Route, Standpoint }
    internal enum CompanionNavigationWait { None, WorldData, Planning, TemporaryControl, NativeAction }

    internal readonly struct CompanionNavigationProgress
    {
        internal readonly NavigationQueryStatus QueryStatus;
        internal readonly CompanionNavigationFailureScope Scope;
        internal readonly CompanionNavigationWait Waiting;
        internal readonly Vector2 StageTarget;
        internal readonly int Revision;
        internal readonly long ProgressSequence;
        // Relative to the navigator's acceptance of this request. An old
        // request restored after a pause can have a fresh origin even
        // though it is still spending the same construction allowance.
        internal readonly long ProgressOrigin;

        internal CompanionNavigationProgress(NavigationQueryStatus queryStatus, CompanionNavigationFailureScope scope,
            CompanionNavigationWait waiting, Vector2 stageTarget, int revision, long progressSequence, long progressOrigin = 0)
        {
            QueryStatus = queryStatus;
            Scope = scope;
            Waiting = waiting;
            StageTarget = stageTarget;
            Revision = revision;
            ProgressSequence = progressSequence;
            ProgressOrigin = progressOrigin;
        }
    }
}
