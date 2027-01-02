using System;
using JueMingR.TerrariaHost.Items;
using Terraria;

namespace JueMingR.TerrariaHost.Instruments
{
    // ItemPendingGuards sees the same null playback owner as an uninstalled
    // host. This fixture cannot grant a protected item the native-use bypass.
    internal static class InstrumentHooks
    {
        internal static HostInstrumentPlayer Playback => null;
    }
    internal sealed class HostInstrumentPlayer
    {
        private HostInstrumentPlayer() { }
        internal InstrumentUse Active => throw new InvalidOperationException("Instrument playback is not installed.");
    }
    internal sealed class InstrumentUse
    {
        private InstrumentUse() { }
        internal bool AdmitNativeUse(HostItems items, Player player, Item item) =>
            throw new InvalidOperationException("Use the native instrument fixture.");
    }
}
