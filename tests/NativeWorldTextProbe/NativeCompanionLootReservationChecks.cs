using System;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionLootReservationChecks
    {
        private static Player observedBody, observedOwner;
        private static int bodyReads, ownerReads;

        private static void Count(Player __instance)
        {
            if (ReferenceEquals(__instance, observedBody)) bodyReads++;
            if (ReferenceEquals(__instance, observedOwner)) ownerReads++;
        }

        internal static void Run(Player body)
        {
            const int slot = 399;
            var owner = Main.LocalPlayer;
            var oldDrop = Main.item[slot];
            var oldBody = body.Center;
            var oldOwner = owner.Center;
            var bodyBag = (Item[])body.inventory.Clone();
            var ownerBag = (Item[])owner.inventory.Clone();
            var measuring = new Harmony("JueMingR.Tests.NativeCompanionLootReservation");
            observedBody = body;
            observedOwner = owner;
            bodyReads = ownerReads = 0;
            measuring.Patch(AccessTools.Method(typeof(Player), "ItemSpace", new[] { typeof(Item) }),
                prefix: new HarmonyMethod(typeof(NativeCompanionLootReservationChecks), nameof(Count)));
            try
            {
                owner.Center = new Vector2(1200, 900);
                body.Center = new Vector2(1050, 900);
                for (int i = 0; i < 50; i++)
                {
                    owner.inventory[i] = new Item();
                    body.inventory[i] = new Item();
                }
                NativeQuickItemChecks.BeginWorldStep();
                for (int i = 0; i < 40; i++)
                    Require(Update(ItemID.CopperPickaxe, 950) == body.whoAmI,
                        "actual world drops can still be reserved for the nearest teammate beyond pickup range");
                int idleBody = bodyReads, idleOwner = ownerReads;
                Require(idleBody == 0 && idleOwner == 0,
                    "forty ordinary drop updates share real empty-slot witnesses without repeating full native inventory searches");
                Require(Update(ItemID.CopperPickaxe, 1250) == owner.whoAmI &&
                    Update(ItemID.CopperPickaxe, 950, body.whoAmI) == owner.whoAmI,
                    "distance ordering and the original active grab-delay owner are preserved");

                // Fill the exact cached slot during the same world update.
                // The remainder of the bag still has native space.
                body.inventory[0] = new Item(ItemID.GoldPickaxe);
                Require(Update(ItemID.CopperPickaxe, 950) == body.whoAmI && bodyReads > idleBody,
                    "a filled witness slot immediately falls back to the remaining real inventory");
                for (int i = 0; i < 50; i++) body.inventory[i] = new Item(ItemID.GoldPickaxe);
                Require(Update(ItemID.CopperPickaxe, 950) == owner.whoAmI,
                    "a physically closer but full teammate cannot take the original owner's reservation");

                // This release has no sample defaults setting uniqueStack.
                // Exercise the native metadata branch on an actual dropped
                // item and a second copy in the actor's real inventory.
                int unique = ItemID.Wood;
                body.inventory[0] = new Item(unique);
                body.inventory[1] = new Item();
                NativeQuickItemChecks.BeginWorldStep();
                Require(Update(unique, 950, unique: true) == owner.whoAmI,
                    "native unique-stack metadata still invokes the duplicate gate despite an empty slot");
                body.Center = owner.Center;
                Require(Update(ItemID.CopperPickaxe, 950) == owner.whoAmI,
                    "equal geometric scores preserve the incumbent owner");
                Console.WriteLine($"LOOT reservation native inventory requests steady={idleBody}/{idleOwner}, fallbacks={bodyReads}/{ownerReads}");
            }
            finally
            {
                Main.item[slot] = oldDrop;
                body.Center = oldBody;
                owner.Center = oldOwner;
                Array.Copy(bodyBag, body.inventory, bodyBag.Length);
                Array.Copy(ownerBag, owner.inventory, ownerBag.Length);
                measuring.UnpatchAll(measuring.Id);
                observedBody = observedOwner = null;
            }

            int Update(int type, float x, int grabDelayPlayer = -1, bool unique = false)
            {
                var drop = new WorldItem(new Item(type) { uniqueStack = unique })
                {
                    whoAmI = slot, Center = new Vector2(x, 900), grabDelayPlayer = grabDelayPlayer,
                    grabDelayTime = grabDelayPlayer >= 0 ? 30 : 0
                };
                Main.item[slot] = drop;
                drop.UpdateItem(slot);
                return drop.playerIndexTheItemIsReservedFor;
            }
        }
    }
}
