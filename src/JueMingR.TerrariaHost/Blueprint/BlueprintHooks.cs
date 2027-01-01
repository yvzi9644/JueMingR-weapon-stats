using System;
using System.Reflection;
using HarmonyLib;
using JueMingR.Features.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.Blueprint
{
    internal static class BlueprintHooks
    {
        private static HostBlueprint host;
        private static readonly Harmony harmony = new Harmony("JueMingR.Blueprint.WorldActions");
        private static int heldDepth;
        internal static void Install(HostBlueprint owner)
        {
            host = owner;
            BlueprintPlacementQuery.Install();
            Patch(typeof(TriggersSet), "CopyInto", new[] { typeof(Player) }, null, nameof(Copied));
            Patch(typeof(TriggersSet), "CopyIntoDuringChat", new[] { typeof(Player) }, null, nameof(Copied));
            Patch(typeof(Player), "LookForTileInteractions", Type.EmptyTypes, nameof(PlayerGate));
            Patch(typeof(Player), "ItemCheck_ManageRightClickFeatures", Type.EmptyTypes, nameof(PlayerGate));
            Patch(typeof(Player), "TileInteractionsUse", new[] { typeof(int), typeof(int) }, nameof(TileUse));
            Patch(typeof(Player), "ItemCheck_TryStartUse", new[] { typeof(Item), typeof(bool) }, nameof(TryUse));
            Patch(typeof(Player), "dropItemCheck", Type.EmptyTypes, nameof(DropBefore), nameof(ScopeAfter), nameof(ScopeFinal));
            Patch(typeof(Main), "HoverOverNPCs", new[] { typeof(Rectangle) }, nameof(HoverBefore), nameof(ScopeAfter), nameof(ScopeFinal));
            Patch(typeof(Main), "TryInteractingWithVoidLens", new[] { typeof(Projectile) }, nameof(HoverBefore), nameof(ScopeAfter), nameof(ScopeFinal));
            Patch(typeof(Main), "TryInteractingWithMoneyTrough", new[] { typeof(Projectile) }, nameof(HoverBefore), nameof(ScopeAfter), nameof(ScopeFinal));
            Patch(typeof(Main), "TryDespawningProjectile", new[] { typeof(Projectile), typeof(int) }, nameof(HoverBefore), nameof(ScopeAfter), nameof(ScopeFinal));
            Patch(typeof(Chest), "AfterPlacement_Hook", new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int) }, nameof(ContainerBefore), nameof(ContainerAfter), nameof(ContainerFinal));
            Patch(typeof(MessageBuffer), "GetData", new[] { typeof(int), typeof(int), typeof(int).MakeByRefType() }, nameof(ReceiveBefore), nameof(ReceiveAfter), nameof(ReceiveFinal));
            Patch(typeof(NetMessage),"DecompressTileBlock_Inner",new[] { typeof(System.IO.BinaryReader),typeof(int),typeof(int),typeof(int),typeof(int) },after:nameof(TaskSectionDecoded));
        }
        private static void Patch(Type type, string name, Type[] args, string before = null, string after = null, string final = null)
        {
            var method = type.GetMethod(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, args, null);
            if (method == null || method.GetMethodBody() == null) throw new MissingMethodException("blueprint-world-abi:" + name);
            StartupHooks.Patch(harmony, method, Hook(before), Hook(after), null, Hook(final));
        }
        private static HarmonyMethod Hook(string name) { return name == null ? null : new HarmonyMethod(typeof(BlueprintHooks).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }
        internal static bool Blocks(Player player) { return host != null && host.Local(player) && host.WorldActionsBlocked; }
        internal static void Gate(Player player)
        {
            if (host == null || !host.Local(player)) return;
            int mask = host.BlockedActions;
            // Editor/tail protection remains local to this world consumer.
            // An exact admitted build supplies its scoped press after CopyInto;
            // pure material-view pointer ownership stays in F5Shell instead.
            if ((mask & 1) != 0 && !host.OwnsAutomaticBuildInput(player)) player.controlUseItem = false;
            if ((mask & 2) != 0) player.controlUseTile = false;
        }
        private static void Copied(Player __0) { Gate(__0); }
        private static void PlayerGate(Player __instance) { Gate(__instance); }
        private static bool TileUse(Player __instance) { return !Blocks(__instance) || (host.BlockedActions & 2) == 0; }
        private static bool TryUse(Player __instance, ref bool __result)
        {
            // QuickHeal/QuickMana share TryStartUse. Only the held ItemCheck
            // scope is denied; independent medicine shortcuts retain vanilla.
            if (heldDepth == 0 || !Blocks(__instance) || (host.BlockedActions & 1) == 0) return true;
            __result = false; return false;
        }
        internal sealed class MouseLease
        {
            private bool ended;
            private readonly bool left, right, held;
            private readonly int mask;
            internal MouseLease(int mask, bool held)
            {
                this.mask = mask; this.held = held; left = Main.mouseLeft; right = Main.mouseRight;
                if (held) heldDepth++;
                if ((mask & 1) != 0) Main.mouseLeft = false;
                if ((mask & 2) != 0) Main.mouseRight = false;
            }
            internal void End()
            {
                if (ended) return; ended = true;
                if (held) heldDepth--;
                // Return only the temporary values still owned by this lease.
                // Native animation, channel and release flags are never restored.
                if ((mask & 1) != 0 && !Main.mouseLeft) Main.mouseLeft = left;
                if ((mask & 2) != 0 && !Main.mouseRight) Main.mouseRight = right;
            }
        }
        internal static MouseLease BeginHeld(Player player)
        { if (!Blocks(player)) return null; Gate(player); return new MouseLease(host.BlockedActions, true); }
        private static void DropBefore(Player __instance, out MouseLease __state)
        {
            // dropItemCheck also returns carried slots and maintains noThrow.
            // Mask its direct right-click world branch; always run that upkeep.
            __state = Blocks(__instance) ? new MouseLease(host.BlockedActions & 2, false) : null;
        }
        private static void HoverBefore(out MouseLease __state)
        {
            // These are exact world hover consumers, never DrawMouseOver/Draw:
            // inventory, resource and menu clicks keep their native raw state.
            Gate(Main.LocalPlayer);
            __state = Blocks(Main.LocalPlayer) ? new MouseLease(host.BlockedActions & 2, false) : null;
        }
        private static void ScopeAfter(MouseLease __state) { __state?.End(); }
        private static Exception ScopeFinal(MouseLease __state, Exception __exception) { __state?.End(); return __exception; }
        private static void ContainerBefore(int __0, int __1, int __2, int __3, out HostBlueprint.BuildContainerReceipt __state)
        { __state = host?.BeginBuildContainer(__0, __1, __2, __3); }
        private static void ContainerAfter(int __result, HostBlueprint.BuildContainerReceipt __state)
        { host?.EndBuildContainer(__state, __result, null); }
        private static Exception ContainerFinal(HostBlueprint.BuildContainerReceipt __state, Exception __exception)
        { if (__exception != null) host?.EndBuildContainer(__state, -1, __exception); return __exception; }
        private struct ReceivedWorld
        {
            internal HostBlueprint Owner;
            internal HostBlueprint.BuildContainerReceipt Receipt;
            internal bool Accepted;
            internal TerrainImage Terrain, PreviousSection;
        }
        private sealed class TerrainImage
        {
            internal int Kind,Start,Length;
            internal byte[] Bytes;
            internal BlueprintProjectionBounds Bounds;
            internal object Socket;
        }
        [ThreadStatic] private static TerrainImage receivingTaskSection;
        private static void ReceiveBefore(MessageBuffer __instance, int __0, int __1, out ReceivedWorld __state)
        {
            __state = default(ReceivedWorld);
            if (Main.netMode != 1 || __instance.whoAmI != 256 || host == null) return;
            var bytes=__instance.readBuffer;
            var receipt = host.MatchBuildContainer(bytes, __0, __1);
            if (receipt != null) __state = new ReceivedWorld { Owner = host, Receipt = receipt,
                Accepted = unchecked((short)(bytes[__0 + 8] | bytes[__0 + 9] << 8)) >= 0 };
            if (!host.HasTaskBuildPredictions || __1<1 || __0<0 || __0>bytes.Length-__1 ||
                !ReferenceEquals(__instance,NetMessage.buffer[256])) return;
            int kind=bytes[__0];
            if (kind==17 && __1>=9 && bytes[__0+1]==20)
            {
                int x=BitConverter.ToInt16(bytes,__0+2),y=BitConverter.ToInt16(bytes,__0+4);
                if (!WorldGen.InWorld(x,y,3)) return;
                __state.Terrain=new TerrainImage{Kind=kind,Bounds=new BlueprintProjectionBounds(x,y,1,1),Socket=Netplay.Connection?.Socket,Bytes=bytes,Start=__0,Length=__1};
            }
            else if (kind==20 && __1>=8)
            {
                int x=BitConverter.ToInt16(bytes,__0+1),y=BitConverter.ToInt16(bytes,__0+3),width=bytes[__0+5],height=bytes[__0+6];
                if (!WorldGen.InWorld(x,y,3) || width==0 || height==0 || x+width>Main.maxTilesX || y+height>Main.maxTilesY)return;
                var bounds=new BlueprintProjectionBounds(x,y,width,height);
                if(!host.TaskBuildImageRelevant(bounds))return;
                __state.Terrain=new TerrainImage{Kind=kind,Bounds=bounds,Socket=Netplay.Connection?.Socket,Bytes=bytes,Start=__0,Length=__1};
            }
            else if (kind==10)
            {
                // Do not parse the compressed image or infer its extent from
                // the requested section. The actual native decoder supplies it.
                __state.PreviousSection=receivingTaskSection;
                __state.Terrain=receivingTaskSection=new TerrainImage{Kind=kind,Socket=Netplay.Connection?.Socket};
            }
            if(__state.Terrain!=null)__state.Owner=host;
        }
        private static void TaskSectionDecoded(int __1,int __2,int __3,int __4,bool __runOriginal)
        {
            if(__runOriginal && receivingTaskSection!=null && __1>=0 && __2>=0 && __3>0 && __4>0 &&
                (long)__1+__3<=Main.maxTilesX && (long)__2+__4<=Main.maxTilesY)
                receivingTaskSection.Bounds=new BlueprintProjectionBounds(__1,__2,__3,__4);
        }
        private static void ReceiveAfter(ReceivedWorld __state)
        { if(__state.Receipt!=null)__state.Owner.ReceiveBuildContainer(__state.Receipt, __state.Accepted, null); }
        private static Exception ReceiveFinal(ReceivedWorld __state, Exception __exception, bool __runOriginal,int __2)
        {
            var terrain=__state.Terrain;
            if(terrain?.Kind==10)receivingTaskSection=__state.PreviousSection;
            if (__exception != null && __state.Receipt!=null)__state.Owner.ReceiveBuildContainer(__state.Receipt, false, __exception);
            if (__exception==null && __runOriginal && terrain!=null && terrain.Kind==__2 && terrain.Bounds.Width!=0)
            {
                if(terrain.Kind==17)
                {
                    if (ReferenceEquals(terrain.Socket,Netplay.Connection?.Socket))
                        __state.Owner.ReceiveDemolitionEcho(20,terrain.Bounds.Left,terrain.Bounds.Top,BitConverter.ToInt16(terrain.Bytes,terrain.Start+6));
                }
                else if(terrain.Kind==10)__state.Owner.ReceiveTaskBuildImage(terrain.Bounds,null,terrain.Socket);
                else if(TryReadTaskPaintFields(terrain,out var paint))__state.Owner.ReceiveTaskBuildImage(terrain.Bounds,paint,terrain.Socket);
            }
            return __exception;
        }
        private static bool TryReadTaskPaintFields(TerrainImage image,out byte[] paint)
        {
            // Original AreaTileChange writes three flag bytes per cell and
            // only writes paint when flags2 contains it. Read presence only;
            // the original decoder, not this helper, owns every tile value.
            paint=new byte[image.Bounds.Width*image.Bounds.Height];
            int at=image.Start+8,end=image.Start+image.Length;
            for(int i=0;i<paint.Length;i++)
            {
                if(at>end-3)return false;
                byte flags=image.Bytes[at],paintFlags=image.Bytes[at+1];at+=3;
                paint[i]=(byte)(paintFlags&12);
                if((paintFlags&4)!=0)at++;
                if((paintFlags&8)!=0)at++;
                if((flags&1)!=0)
                {
                    if(at>end-2)return false;
                    int type=BitConverter.ToUInt16(image.Bytes,at);at+=2;
                    if(type>=Main.tileFrameImportant.Length)return false;
                    if(Main.tileFrameImportant[type])at+=4;
                }
                if((flags&4)!=0)at+=2; // wall type
                if((flags&8)!=0)at+=2; // liquid amount and kind
                if(at>end)return false;
            }
            return at==end;
        }
        internal static void Uninstall() { harmony.UnpatchAll(harmony.Id); host = null; heldDepth = 0; }
    }
}
