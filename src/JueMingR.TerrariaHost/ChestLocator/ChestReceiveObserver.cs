using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using JueMingR.Features.ChestLocator;
using Terraria;

namespace JueMingR.TerrariaHost.ChestLocator
{
    internal sealed class ChestReceiveObserver : IDisposable
    {
        private const string Owner = "JueMingR.ChestLocator.Receive";
        private static ChestReceiveObserver current;
        private readonly Harmony harmony = new Harmony(Owner);
        private readonly List<MethodInfo> patches = new List<MethodInfo>();
        private readonly Queue<Receipt> receipts = new Queue<Receipt>();
        private readonly object gate = new object();
        private object connection, world, chests, tiles;
        private int contamination;
        private bool coverageLost;
        internal readonly ChestKnowledge Knowledge = new ChestKnowledge();
        internal bool Ready { get; private set; }
        internal bool Trusted { get; private set; } = true;
        internal bool Pending { get { lock (gate) return coverageLost || Volatile.Read(ref contamination) != 0 || receipts.Count != 0; } }
        internal string BlockReason
        {
            get
            {
                if (!Ready) return "箱内容接收功能不可用，暂不能定位";
                if (!Trusted || Volatile.Read(ref contamination) != 0) return "箱内容接收来源已失效；请重新连接后再定位";
                return Pending ? "箱内容同步正在处理；处理完后请重新定位" : null;
            }
        }
        internal long Generation { get; private set; }
        internal long LocalMutation { get; private set; }
        private long tick;
        internal long Tick { get { return Interlocked.Read(ref tick); } set { Interlocked.Exchange(ref tick, value); } }
        internal static bool TaskContentsCurrent(Chest chest)
        {
            var observer = current;
            if (observer == null || !observer.Ready || chest == null) return false;
            lock (observer.gate)
                return observer.Trusted && !observer.coverageLost && Volatile.Read(ref observer.contamination) == 0 &&
                    observer.receipts.Count == 0 && ReferenceEquals(observer.connection, Netplay.Connection) &&
                    ReferenceEquals(observer.world, Main.ActiveWorldFileData) && ReferenceEquals(observer.chests, Main.chest) &&
                    ReferenceEquals(observer.tiles, Main.tile) && observer.Knowledge.Complete(chest.index, chest, chest.x, chest.y);
        }
        internal ChestReceiveObserver()
        {
            if (current != null) return;
            StartupHooks.Install(() =>
            {
                current = this;
                Patch(typeof(MessageBuffer), "GetData", new[] { typeof(int), typeof(int), typeof(int).MakeByRefType() }, nameof(Before), nameof(After));
                Patch(typeof(RemoteServer), "ClientReadCallBack", new[] { typeof(object), typeof(int) }, nameof(ReadBefore), null);
                // Both native quick-stack and our selective storage converge on
                // this overload. Invalidate at admission even if the write later
                // fails; an old content result must not survive uncertainty.
                var source = typeof(Terraria.GameContent.QuickStacking).GetNestedType("SourceInventory", BindingFlags.NonPublic);
                if (source == null) throw new MissingMemberException("selective-storage-source-abi");
                Patch(typeof(Terraria.GameContent.QuickStacking), "QuickStackToNearbyChests", new[] { typeof(Player), source, typeof(bool) }, nameof(LocalWrite), null);
                Patch(typeof(Terraria.GameContent.CraftingRequests), "CraftItem", new[] { typeof(Recipe), typeof(int), typeof(bool) }, nameof(LocalWrite), null);
            }, error => Dispose(), () => Ready = true);
        }
        private void Patch(Type type, string name, Type[] signature, string before, string after)
        {
            var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static, null, signature, null);
            if (method == null) throw new MissingMethodException(type.FullName, name);
            patches.Add(method); StartupHooks.Patch(harmony, method, Hook(before), Hook(after));
        }
        private static HarmonyMethod Hook(string name) { return name == null ? null : new HarmonyMethod(typeof(ChestReceiveObserver).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)); }
        private static void LocalWrite() { if (current != null) current.LocalMutation++; }
        private static void ReadBefore(RemoteServer __instance)
        {
            var owner = current;
            if (owner != null && Main.netMode == 1 && !Netplay.Disconnect && !ReferenceEquals(__instance, Netplay.Connection))
                Interlocked.Exchange(ref owner.contamination, 1);
        }
        private static int Signed(byte[] bytes, int offset) { return (short)(bytes[offset] | bytes[offset + 1] << 8); }
        private static void Before(MessageBuffer __instance, int __0, int __1, out Receipt __state)
        {
            __state = default(Receipt); var owner = current;
            if (owner == null || !owner.Ready || Main.netMode != 1 || __instance.whoAmI != 256 || __0 < 0 || __1 < 5 || __0 > __instance.readBuffer.Length - __1) return;
            byte[] bytes = __instance.readBuffer; int kind = bytes[__0];
            if (kind != 155 && kind != 32 || kind == 32 && __1 < 9) return;
            int index = Signed(bytes, __0 + 1);
            if (index < 0 || index >= Main.chest.Length || Main.chest[index] == null) return;
            var chest = Main.chest[index];
            __state = new Receipt { Kind = kind, Index = index, Chest = chest, Connection = Netplay.Connection, World = Main.ActiveWorldFileData, Chests = Main.chest, Tiles = Main.tile, Tick = owner.Tick,
                Size = kind == 155 ? Signed(bytes, __0 + 3) : chest.maxItems,
                Slot = kind == 32 ? bytes[__0 + 3] : -1, Quantity = kind == 32 ? Signed(bytes, __0 + 4) : 0,
                Prefix = kind == 32 ? bytes[__0 + 6] : 0, Type = kind == 32 ? Signed(bytes, __0 + 7) : 0 };
        }
        private static void After(Receipt __state, bool __runOriginal)
        {
            var owner = current;
            if (owner == null || !__runOriginal || __state.Chest == null || !ReferenceEquals(__state.Connection, Netplay.Connection) || !ReferenceEquals(__state.World, Main.ActiveWorldFileData) ||
                !ReferenceEquals(__state.Chests, Main.chest) || !ReferenceEquals(__state.Tiles, Main.tile)) return;
            try
            {
                Chest chest = Main.chest[__state.Index];
                if (!ReferenceEquals(chest, __state.Chest) || chest.maxItems != __state.Size || chest.item == null || chest.item.Length < chest.maxItems) return;
                if (__state.Kind == 32)
                {
                    if (__state.Slot < 0 || __state.Slot >= chest.maxItems) return;
                    Item item = chest.item[__state.Slot];
                    if (item == null || item.type != __state.Type || item.stack != __state.Quantity || item.prefix != __state.Prefix) return;
                }
                lock (owner.gate)
                {
                    // Losing our bounded observation queue does not contaminate
                    // native packet provenance. Retire all old coverage before
                    // consuming later receipts; only a new capacity + every slot
                    // can rebuild it. Do not rehabilitate an old-source failure.
                    if (owner.receipts.Count >= 4096) { owner.receipts.Clear(); owner.coverageLost = true; return; }
                    owner.receipts.Enqueue(__state);
                }
            }
            catch { lock (owner.gate) { owner.receipts.Clear(); owner.coverageLost = true; } }
        }
        internal void Update()
        {
            // The bounded batch and loss boundary share the producer gate so a
            // concurrent overflow cannot mix pre-loss completeness with new slots.
            lock (gate)
            {
                bool reconnected = !ReferenceEquals(connection, Netplay.Connection);
                if (reconnected || !ReferenceEquals(world, Main.ActiveWorldFileData) || !ReferenceEquals(chests, Main.chest) || !ReferenceEquals(tiles, Main.tile))
                {
                    connection = Netplay.Connection; world = Main.ActiveWorldFileData; chests = Main.chest; tiles = Main.tile;
                    // .8 ClientLoopSetup clears buffer[256] and creates a new
                    // RemoteServer. World/array changes alone cannot cleanse a
                    // connection whose global buffer received old-source bytes.
                    Knowledge.Clear(); if (reconnected) Trusted = true; Generation++;
                }
                if (Interlocked.Exchange(ref contamination, 0) != 0) { Trusted = false; Knowledge.Clear(); Generation++; }
                if (coverageLost) { coverageLost = false; Knowledge.Clear(); Generation++; }
                for (int i = 0; i < 256 && receipts.Count != 0; i++)
                {
                    Receipt receipt = receipts.Dequeue();
                    if (!Trusted || !ReferenceEquals(receipt.Connection, connection) || !ReferenceEquals(receipt.World, world) || !ReferenceEquals(receipt.Chests, chests) ||
                        !ReferenceEquals(receipt.Tiles, tiles) || !ReferenceEquals(Main.chest[receipt.Index], receipt.Chest)) continue;
                    if (receipt.Kind == 155) Knowledge.Capacity(receipt.Index, receipt.Chest, receipt.Chest.x, receipt.Chest.y, receipt.Size, receipt.Tick);
                    else Knowledge.Slot(receipt.Index, receipt.Chest, receipt.Slot, receipt.Tick);
                }
            }
        }
        internal struct Receipt
        { internal int Kind, Index, Size, Slot, Type, Quantity, Prefix; internal long Tick; internal Chest Chest; internal object Connection, World, Chests, Tiles; }
        public void Dispose()
        { Ready = false; foreach (var method in patches) harmony.Unpatch(method, HarmonyPatchType.All, Owner); patches.Clear(); if (ReferenceEquals(current, this)) current = null; }
    }
}
