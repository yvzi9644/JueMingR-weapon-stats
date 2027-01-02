using System;
using System.Collections.Generic;

namespace JueMingR.Platform.Instruments
{
    // An opaque selection can only supply a bounded copy and a display name.
    // The worker never needs the original path or a write capability.
    public interface IInstrumentFile
    {
        byte[] Read(int maximumBytes, out string name);
    }

    public interface IInstrumentFileDialog
    {
        bool TryShow(Guid request, IntPtr owner, long generation);
        // Cancellation returns neither files nor an error. Selected items
        // stay in shell order even if an individual file is no longer there.
        bool TryTake(out Guid request, out long generation, out IReadOnlyList<IInstrumentFile> files, out string error);
        void RequestClose(Guid request);
        void BeginStop();
    }
}
