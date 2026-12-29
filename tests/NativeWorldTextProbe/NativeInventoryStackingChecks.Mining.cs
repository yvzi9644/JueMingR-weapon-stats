using System;
using System.Collections;
using System.Linq;
using HarmonyLib;
using JueMingR.Features.Items;
using JueMingR.Platform.Items;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeInventoryStackingChecks
    {
        private static int queries;
        private static void CountNearby() => queries++;

        // Preserve the real pickup, native packet decoder and Host update.
        // Empty outer callbacks and the arrival of individual replies are
        // controlled here. No server, Steam peer or real world is opened.
        private static void Mining(object context, object tools, object input, object items, object world,
            object storage, ItemAutomationFeature feature, ItemOperationOwnership ownership)
        {
            var audit = new Harmony("JueMingR.Tests.MiningStorage");
            var query = AccessTools.Method(typeof(NearbyChests), "GetChestsInRangeOf");
            var receiver = new MessageBuffer { whoAmI = 256 };
            void Reply(Player p, int slot, int type, int count)
            {
                NativeChestLocatorChecks.Receive(receiver, 5, w =>
                {
                    w.Write((byte)p.whoAmI); w.Write((short)(PlayerItemSlotID.Inventory0 + slot));
                    w.Write((short)count); w.Write((byte)0); w.Write((short)type); w.Write((byte)0);
                });
            }
            Player Start()
            {
                Main.netMode = 0; Call(context, "UpdateRuntime");
                var p = NativeToolExecutionChecks.Reset(context, tools, input, ItemID.CopperPickaxe, 0, 0);
                Netplay.Connection = new RemoteServer { PendingTermination = true };
                NetMessage.buffer[256] = new MessageBuffer();
                Main.sectionManager = new WorldSections(1, 1); Main.sectionManager.SetAllSectionsLoaded();
                Main.netMode = 1; Call(context, "UpdateRuntime");
                Configure(items, ItemAutomationSettings.Default.WithEnabled(ItemActionKind.Stack, true));
                packets.Clear();
                return p;
            }
            void Advance() => Call(context, "UpdateRuntime");
            try
            {
                audit.Patch(query, prefix: new HarmonyMethod(typeof(NativeInventoryStackingChecks), nameof(CountNearby)));
                Player miner = Start();
                miner.position = new Vector2(647, 640);
                // Last native index. The chest origin+16 is 601px away.
                Main.chest[7999] = Chest.CreateOutOfArray(7999, 77, 39, 40);
                queries = 0;
                for (int i = 0; i < 20; i++) { Pickup(miner, ItemID.SnowBlock, 1); Advance(); }
                for (int i = 0; i < 60; i++) Advance();
                Require(queries == 1 && packets.Count == 0 && !ownership.StoreBlocked &&
                    !miner.inventoryChestStack.Any(b => b) && GetOptional(storage, "pending") == null &&
                    miner.inventory.Single(x => x.type == ItemID.SnowBlock).stack == 20,
                    "known no chest: repeated mining, stable waits and idle updates cause one query, no lock or network work");
                miner.position.X++;
                for (int i = 0; i < 6; i++) Advance();
                int source = Array.FindIndex(miner.inventory, x => x.type == ItemID.SnowBlock);
                Require(queries == 2 && packets.Select(b => b[2]).SequenceEqual(new byte[] { 5, 85 }) && miner.inventoryChestStack[source],
                    "movement into the exact 600px radius wakes the retained opportunity even with unknown contents");
                Reply(miner, source, ItemID.SnowBlock, 20); Advance();
                Main.chest[7999] = null;

                miner = Start();
                Main.sectionManager = new WorldSections(1, 1);
                Pickup(miner, ItemID.StoneBlock, 1); Advance();
                source = Array.FindIndex(miner.inventory, x => x.type == ItemID.StoneBlock);
                Require(ownership.StoreBlocked && packets.Any(b => b[2] == 85), "unloaded region cannot disprove a server target");
                Reply(miner, source, ItemID.StoneBlock, 1); Advance();
            }
            finally { audit.Unpatch(query, HarmonyPatchType.All, audit.Id); }

            Main.chest[7999] = Chest.CreateOutOfArray(7999, 44, 40, 40);
            foreach (string path in new[] { "empty", "target", "fragment", "split-replies", "foreign", "expiry" })
            {
                Player p = Start();
                int type = path == "fragment" ? ItemID.DirtBlock : path == "split-replies" ? ItemID.StoneBlock : ItemID.SnowBlock;
                int a = path == "fragment" ? 10 : 1, b = a == 1 ? 2 : 1;
                p.inventory[a].SetDefaults(type); p.inventory[a].stack = 9;
                if (path == "split-replies")
                {
                    p.inventory[20].SetDefaults(type); p.inventory[20].stack = p.inventory[20].maxStack;
                }
                Pickup(p, type, 1); Advance();
                Require(p.inventoryChestStack[a] && p.inventory[a].stack == 10, "actual pickup admitted the original stack " + path);
                Pickup(p, type, 1);
                Require(p.inventory[b].stack == 1 && p.inventory[a].stack == 10, "locked source produces exactly one fragment " + path);
                packets.Clear();
                int moved = path == "target" ? 3 : 0;
                Reply(p, a, type, 10 - moved);
                if (path == "split-replies")
                {
                    Advance();
                    Require(!ownership.IsProtected(a) && ownership.IsProtected(20), "only the full second source is still held");
                    Pickup(p, type, 1);
                    Reply(p, 20, type, p.inventory[20].maxStack);
                }
                Call(input, "BeginUpdate"); Advance();
                Require(!ownership.StoreBlocked && ownership.StoreResult.ConfirmedQuantity == moved &&
                    ((ICollection)Get(storage, "deferredConsolidations")).Count == 1 && packets.Count == 0,
                    "empty update seals authority and releases Store before cleanup " + path);
                if (path == "expiry") for (int i = 0; i < 620; i++) Advance();
                if (path == "foreign") p.GetItem(new Item(type), new GetItemSettings(NoText: true, NoSound: true));
                if (path == "target" || path == "fragment") Pickup(p, type, 1);
                NativeQuickItemChecks.Sample(input, new Microsoft.Xna.Framework.Input.Keys[0]);
                NativeQuickItemChecks.BeginWorldStep();
                Call(storage, "Update");
                Require(((ICollection)Get(storage, "deferredConsolidations")).Count == 0 &&
                    ownership.StoreResult.ConfirmedQuantity == moved, "first admitted step retains server accounting " + path);
                if (path == "foreign")
                    Require(p.inventory[a].stack == 11 && p.inventory[b].stack == 1 && packets.Count == 0, "foreign gain cancels just the touched target");
                else
                {
                    int expected = path == "empty" || path == "expiry" ? 11 : 12 - moved;
                    Require(p.inventory[a].stack == expected && p.inventory[b].IsAir && packets.Count == 2,
                        "first admitted step consumes only proven pickup growth " + path);
                    Slot(p, a); Slot(p, b);
                }
                Console.WriteLine("PASS client mining/reply/first-world-step " + path);
            }
        }
    }
}
