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

        internal CompanionNavigationProgress(NavigationQueryStatus queryStatus, CompanionNavigationFailureScope scope,
            CompanionNavigationWait waiting, Vector2 stageTarget, int revision, long progressSequence)
        {
            QueryStatus = queryStatus;
            Scope = scope;
            Waiting = waiting;
            StageTarget = stageTarget;
            Revision = revision;
            ProgressSequence = progressSequence;
        }
    }
}
