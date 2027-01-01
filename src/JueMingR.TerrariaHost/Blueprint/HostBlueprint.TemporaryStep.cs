using System;
using JueMingR.Features.Blueprint;

namespace JueMingR.TerrariaHost.Blueprint
{
    internal sealed partial class HostBlueprint
    {
        // An escape step is a one-cell construction dependency. The build
        // stamp sees actual changes in presence/type/shape, including a
        // remove-and-restore in one update. A drawing frame, adjacent write
        // or unsuccessful strike must not consume the worker's ownership.
        internal sealed class TemporaryStepWatch : IDisposable
        {
            private readonly BlueprintWorldChangeObserver changes;
            private readonly long id, stamp;
            internal TemporaryStepWatch(HostBlueprint source, int x, int y)
            {
                changes = source.projectionChanges;
                id = ++source.projectionMatchWatch;
                changes.Watch(id,new BlueprintProjectionBounds(x,y,1,1),null,0,1,null,
                    (bounds,layers) => (layers & 1)!=0,null);
                if (!changes.TryGetBuildStamp(id,0,out stamp)) stamp = -1;
            }
            internal bool Current => stamp>=0 && changes.IsBuildCurrent(id,0,stamp);
            public void Dispose() => changes.Unwatch(id);
        }
    }
}
