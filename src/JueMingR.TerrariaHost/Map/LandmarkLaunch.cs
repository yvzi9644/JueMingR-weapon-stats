using System;
using System.IO;
using System.Linq;
using HarmonyLib;
using Terraria;
using Terraria.IO;
using Terraria.Net;
using Terraria.Social;

namespace JueMingR.TerrariaHost.Map
{
    // Vanilla writes its live .wld with FileShare.None. Even a read-only
    // handle permitting all sharing could block a later server save. Capture
    // exactly once before the local server exists, never after connecting.
    internal sealed class LandmarkLaunch : IDisposable
    {
        private static LandmarkLaunch current;
        private readonly Harmony hook = new Harmony("JueMingR.LandmarkLaunch");
        private readonly Func<bool> enabled;
        private readonly LandmarkIo io;
        private readonly string root;
        private WorldFileData selected;
        private Guid id;
        private LandmarkRequest prepared;
        private bool consumed;

        internal LandmarkLaunch(string root, Func<bool> enabled, LandmarkIo io)
        {
            this.root = root; this.enabled = enabled; this.io = io;
            try
            {
                current = this;
                hook.Patch(AccessTools.Method(typeof(Main), "HostAndPlay", Type.EmptyTypes),
                    prefix: new HarmonyMethod(typeof(LandmarkLaunch), nameof(BeforeLaunch)));
            }
            catch { current = null; }
        }

        private static void BeforeLaunch()
        {
            // A missing provider, incompatible file or failed copy must
            // never prevent vanilla from hosting the selected world.
            try { current?.Capture(); }
            catch { }
        }

        internal void Capture()
        {
            Reset();
            selected = Main.ActiveWorldFileData;
            id = selected?.UniqueId ?? Guid.Empty;
            if (!enabled() || id == Guid.Empty || string.IsNullOrEmpty(selected.Path) ||
                !string.Equals(Path.GetExtension(selected.Path), ".wld", StringComparison.OrdinalIgnoreCase)) return;
            byte[] bytes;
            if (selected.IsCloudSave)
            {
                var cloud = SocialAPI.Cloud;
                if (cloud == null) return;
                int size = cloud.GetFileSize(selected.Path);
                if (size <= 0 || size > TerrainScan.MaximumBytes) return;
                bytes = new byte[size];
                cloud.Read(selected.Path, bytes, size);
            }
            else
            {
                if (!Path.IsPathRooted(selected.Path)) return;
                bytes = TerrainScan.CopyBeforeLaunch(selected.Path);
            }
            var pending = new LandmarkRequest(root, id, selected.WorldSizeX, selected.WorldSizeY, true, false, null);
            if (io.Enqueue(() => pending.Read(bytes))) prepared = pending;
        }

        // The flag alone can survive a later social join. Require the file
        // actually selected here, unchanged identity and the local TCP peer.
        internal bool IsOwner => selected != null && ReferenceEquals(selected, Main.ActiveWorldFileData) &&
            selected.UniqueId == id && Netplay.IsHostAndPlay &&
            Netplay.Connection?.Socket?.GetRemoteAddress() is TcpAddress address && address.IsLocalHost();

        internal LandmarkRequest Begin(Guid world, int width, int height, bool multiplayer)
        {
            bool guest = multiplayer && !IsOwner;
            var match = multiplayer && !guest && prepared != null && prepared.World == world &&
                prepared.Width == width && prepared.Height == height ? prepared : null;
            if (match != null && !consumed)
            {
                consumed = true;
                return match;
            }
            var request = new LandmarkRequest(root, world, width, height, multiplayer, guest, match);
            return io.Enqueue(() => request.Read(null)) ? request : null;
        }

        internal void Reset()
        {
            prepared?.Cancel();
            selected = null; prepared = null; consumed = false;
        }

        public void Dispose()
        {
            Reset();
            if (!ReferenceEquals(current, this)) return;
            current = null;
            foreach (var method in hook.GetPatchedMethods().ToArray()) hook.Unpatch(method, HarmonyPatchType.All, hook.Id);
        }
    }
}
