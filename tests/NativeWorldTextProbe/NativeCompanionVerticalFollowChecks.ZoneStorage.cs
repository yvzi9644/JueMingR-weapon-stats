using System;
using System.Collections;
using JueMingR.Features.Fishing;
using JueMingR.Platform.Companions;
using Terraria;
using Terraria.ID;
using Terraria.ObjectData;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private static long zoneTestRevision = 100000;

        internal static void PublishZone(object host, int left, int top, int right, int bottom, string mask, bool forbid = true)
        {
            var assembly = host.GetType().Assembly;
            var current = NavigationType(assembly, "CompanionZones").GetField("current", ReflectionMembers);
            var empty = NavigationType(assembly, "CompanionZoneMap").GetMethod("Empty", ReflectionMembers);
            var flag = NavigationType(assembly, "ZoneKind");
            var map = empty.Invoke(null, new object[] { Main.maxTilesX, Main.maxTilesY });
            if (mask != "None")
            {
                var draft = Make(NavigationType(assembly, "CompanionZoneDraft"), map);
                Require((bool)Call(draft, "Paint", left, top, right, bottom, Enum.Parse(flag, mask), false), "paint zone fixture");
                map = Get(draft, "Map");
            }
            var none = Enum.Parse(flag, "None");
            current.SetValue(null, Call(map, "With", ++zoneTestRevision, forbid, none, none, default(Microsoft.Xna.Framework.Color)));
        }

        private static void CheckZoneStorage(object host, object profiles, Player human)
        {
            const int slot = 14, row = 78;
            // QuickStacking.Transfer indexes the sorting table even when
            // smart stacking is off. The movement fixture normally omits it.
            Terraria.UI.ItemSorting.SetupWhiteLists();
            Require(Terraria.UI.ItemSorting.GetSortingLayerIndex(ItemID.Bass) >= 0, "fish category initialized");
            // The entrance check reads the full vanilla furniture footprint.
            if (!(bool)typeof(TileObjectData).GetField("readOnlyData", ReflectionMembers).GetValue(null))
                TileObjectData.Initialize();
            PublishZone(host, 0, 0, 0, 0, "None");
            using (var run = new Scenario(host, profiles, human, "zone-store", RoomX(60), row + 2,
                () => Fill(20, 110, row + 2, TileID.Stone)))
            {
                var actor = run.Actor;
                var body = run.Body;
                var id = ((CompanionProfile)Get(actor, "Profile")).Id;
                foreach (int mode in new[] { 0, 1, 2, 3 })
                {
                    // Even a distant build reservation matters for shots with
                    // unknown impact. An interaction-only mark must not.
                    PublishZone(host, 10, 10, 10, 10, mode == 1 ? "Build" : mode == 3 ? "Interact" : "None", mode == 0);
                    void CheckUse(int type, bool allowed, bool weapon)
                    {
                        var item = body.inventory[slot] = new Item(type);
                        object[] query = { id, CompanionInventoryArea.Inventory, slot, null };
                        bool manual = (bool)Call(host, "CanUseItemOnce", query);
                        Require(manual == allowed, $"manual terrain admission type={type} mode={mode} detail={query[3]}");
                        if (weapon)
                            Require((bool)Call(host, "LegalResources", actor, slot, item, 0, false) == allowed,
                                $"combat terrain admission type={type} mode={mode}");
                    }
                    foreach (int type in new[] { ItemID.WoodenSword, ItemID.WoodenBoomerang, ItemID.WaterBolt })
                        CheckUse(type, true, true);
                    foreach (int type in new[] { ItemID.Grenade, ItemID.HolyWater, ItemID.UnholyWater,
                        ItemID.BloodWater, ItemID.Axearang })
                        CheckUse(type, mode >= 2, true);
                    foreach (int type in new[] { ItemID.DryBomb, ItemID.ScarabBomb, ItemID.StickyGrenade, ItemID.BouncyGrenade,
                        ItemID.PartyGirlGrenade, ItemID.PurificationPowder, ItemID.VilePowder, ItemID.ViciousPowder })
                        CheckUse(type, mode >= 2, false);
                    // A musket and purification powder share the base shoot
                    // value. Only the real bullet should allow this attack.
                    var oldAmmo = body.inventory[54];
                    body.inventory[54] = new Item();
                    CheckUse(ItemID.Musket, false, true);
                    body.inventory[54] = new Item(ItemID.MusketBall);
                    CheckUse(ItemID.Musket, true, true);
                    body.inventory[54] = new Item(ItemID.GreenSolution);
                    CheckUse(ItemID.Clentaminator, false, true);
                    CheckUse(ItemID.Clentaminator2, false, true);
                    // The first four launchers produce the native SpreadDry
                    // family. Celebration Mk2 converts this same stack to 717.
                    body.inventory[54] = new Item(ItemID.DryRocket);
                    foreach (int type in new[] { ItemID.RocketLauncher, ItemID.GrenadeLauncher,
                        ItemID.ProximityMineLauncher, ItemID.SnowmanCannon })
                        CheckUse(type, mode >= 2, true);
                    CheckUse(ItemID.Celeb2, true, true);
                    body.inventory[54] = oldAmmo;
                }
                var water = body.inventory[slot] = new Item(ItemID.HolyWater) { stack = 3 };
                Require((bool)Call(host, "UseItemOnce", id, CompanionInventoryArea.Inventory, slot),
                    "queue a permitted conversion before adding a build zone");
                PublishZone(host, 10, 10, 10, 10, "Build", false);
                Require(!(bool)Call(host, "RunCompanionItemOnce", actor) &&
                    GetOptional(Get(actor, "Supplies"), "Once") == null && ReferenceEquals(water, body.inventory[slot]) &&
                    water.stack == 3 && ((string)Get(host, "Feedback")).Contains("拆建"),
                    "a hidden build zone cancels queued water before use without consuming it");
                PublishZone(host, 0, 0, 0, 0, "None", false);
                Console.WriteLine("ZONE TERRAIN PASS manual and combat admission, conversion, tree cutting, liquid removal, ammo, queued permit change");
                Require((bool)Call(host, "SetBehavior", id, new CompanionBehavior
                    { AttackEnabled = false, Fishing = new FishingOptions(storeMode: 1) }), "enable catch storage");
                var line = Get(actor, "FishingLine");
                var state = Make(host.GetType().GetNestedType("CompanionFishStorage", ReflectionMembers));
                Set(line, "Storage", state);
                Set(state, "Mode", 1);
                var queued = (IList)Get(state, "Queued");
                void Offer()
                {
                    var fish = body.inventory[slot] = new Item(ItemID.Bass) { stack = 3 };
                    Require((bool)Call(host, "CanStoreFishSource", actor, slot), "source admitted before native deposit");
                    var source = Make(host.GetType().GetNestedType("FishSource", ReflectionMembers));
                    Set(source, "Slot", slot); Set(source, "Item", fish); Set(source, "Type", fish.type); Set(source, "Stack", fish.stack);
                    queued.Add(source);
                    Call(host, "AdvanceFishStorage", actor);
                    Require(queued.Count == 0 && !body.inventoryChestStack[slot], "native local deposit releases the offered source");
                }
                void Place(int x, ushort type)
                {
                    for (int i = 0; i < 2; i++)
                        for (int j = 0; j < 2; j++)
                        {
                            NativeToolsChecks.Tile(x + i, row + j, type);
                            Main.tile[x + i, row + j].frameX = (short)(i * 18);
                            Main.tile[x + i, row + j].frameY = (short)(j * 18);
                        }
                }
                var original = Main.chest[0];
                var other = Main.chest[1];
                try
                {
                    Chest.RemoveChest(0); Chest.RemoveChest(1);
                    Place(50, TileID.Containers);
                    var closed = Chest.CreateWorldChest(0, 50, row);
                    closed.item[0].SetDefaults(ItemID.Bass);
                    PublishZone(host, 51, row + 1, 51, row + 1, "Interact");
                    Offer();
                    Require(body.inventory[slot].stack == 3 && closed.item[0].stack == 1,
                        "marking the far corner excludes the only matching chest");
                    Place(56, TileID.Containers);
                    var open = Chest.CreateWorldChest(1, 56, row);
                    open.item[0].SetDefaults(ItemID.Bass);
                    PublishZone(host, 51, row + 1, 51, row + 1, "Interact");
                    Offer();
                    Require(body.inventory[slot].IsAir && closed.item[0].stack == 1 && open.item[0].stack == 4,
                        $"native local transfer uses only the permitted matching chest: source={body.inventory[slot].stack}, " +
                        $"closed={closed.item[0].stack}, open={open.item[0].stack}, busy={open.IsLockedOrInUse()}, " +
                        $"backoff={((IDictionary)Get(state, "CapacityBackoff")).Count}");
                    // Transfer animations resolve a chest through the native
                    // coordinate index, including at the reused safe locations.
                    Chest.RemoveChest(0); Chest.RemoveChest(1);
                    Require(Chest.FindChest(50, row) == -1 && Chest.FindChest(56, row) == -1, "both chest origins released");
                    Place(50, TileID.Safes);
                    body.bank2.item[0].SetDefaults(ItemID.Bass);
                    Require((bool)Call(host, "FishBankAdmitted", actor, body.bank2, (int)ItemID.Bass) &&
                        Item.CanStack(new Item(ItemID.Bass), body.bank2.item[0]) &&
                        Microsoft.Xna.Framework.Vector2.DistanceSquared(body.Center, new Microsoft.Xna.Framework.Vector2(51 * 16, (row + 1) * 16)) < 600 * 600,
                        $"valid nearby bank with room for fish: feet={body.Bottom}, account={body.bank2.index}");
                    Offer();
                    Require(body.inventory[slot].stack == 3 && body.bank2.item[0].stack == 1, "restricted safe is not a bank entrance");
                    Place(56, TileID.Safes);
                    Require(TileObjectData.TryGetTileBounds(57, row + 1, out var bounds) &&
                        bounds == new Microsoft.Xna.Framework.Rectangle(56, row, 2, 2), "native safe metadata initialized");
                    PublishZone(host, 51, row + 1, 51, row + 1, "Interact");
                    Offer();
                    Require(body.inventory[slot].IsAir && body.bank2.item[0].stack == 4,
                        $"first blocked safe cannot consume a legal second entrance: source={body.inventory[slot].stack}, " +
                        $"stored={body.bank2.item[0].stack}, backoff={((IDictionary)Get(state, "CapacityBackoff")).Count}");
                }
                finally
                {
                    Chest.RemoveChest(0); Chest.RemoveChest(1);
                    if (original != null) Chest.Assign(original);
                    if (other != null) Chest.Assign(other);
                }
                Console.WriteLine("ZONE STORAGE PASS protected and mixed chests, alternate bank, manual and combat item admission");
            }
        }
    }
}
