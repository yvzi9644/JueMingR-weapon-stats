using System;
using JueMingR.Features.WeaponStats;
using JueMingR.TerrariaHost.Combat;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Observes Main.HoverItem (bag, chest, shop, equip slot, Goblin Reforge)
    // and computes live theoretical DPS delta & accessory prefix comparisons
    // against the player's currently held weapon.
    internal sealed class HoverDpsPreviewTracker
    {
        private int lastHoverType;
        private int lastHoverPrefix;
        private bool lastHoverWorn;
        private int lastHeldType;
        private int lastHeldPrefix;
        private ulong lastSampleTick;
        private HoverDpsPreviewViewModel cached;

        internal void Clear()
        {
            lastHoverType = 0;
            lastHoverPrefix = 0;
            lastHoverWorn = false;
            lastHeldType = 0;
            lastHeldPrefix = 0;
            lastSampleTick = 0;
            cached = null;
        }

        internal HoverDpsPreviewViewModel Sample(
            Player player,
            WeaponObservationSnapshot heldSnapshot,
            ulong tick)
        {
            if (player == null || !player.active || heldSnapshot == null || !heldSnapshot.HasWeapon)
            {
                Clear();
                return null;
            }

            Item hovered = Main.HoverItem;
            if (hovered == null || hovered.IsAir || hovered.type <= 0)
            {
                cached = null;
                lastHoverType = 0;
                return null;
            }

            if (hovered.vanity || hovered.consumable || hovered.ammo > 0)
            {
                cached = null;
                lastHoverType = 0;
                return null;
            }

            bool isAccessory = hovered.accessory;
            int armorSlot = ResolveArmorSlot(hovered);
            bool isWeapon = false; // Do not compare weapon vs weapon

            if (!isAccessory && armorSlot < 0)
            {
                cached = null;
                lastHoverType = 0;
                return null;
            }

            Item held = player.HeldItem;

            bool worn = hovered.wornArmor;
            int heldType = held != null ? held.type : 0;
            int heldPrefix = held != null ? held.prefix : 0;

            if (cached != null &&
                hovered.type == lastHoverType &&
                hovered.prefix == lastHoverPrefix &&
                worn == lastHoverWorn &&
                heldType == lastHeldType &&
                heldPrefix == lastHeldPrefix &&
                tick >= lastSampleTick &&
                (tick - lastSampleTick) < 12)
            {
                return cached;
            }

            HoverItemObservation obs = BuildObservation(player, hovered, isAccessory, armorSlot, isWeapon, heldSnapshot.IsNight);
            HoverDpsPreviewViewModel vm = HoverDpsDeltaCalculator.Compute(heldSnapshot, obs);

            lastHoverType = hovered.type;
            lastHoverPrefix = hovered.prefix;
            lastHoverWorn = worn;
            lastHeldType = heldType;
            lastHeldPrefix = heldPrefix;
            lastSampleTick = tick;
            cached = vm != null && vm.Visible ? vm : null;
            return cached;
        }

        private static HoverItemObservation BuildObservation(
            Player player,
            Item hovered,
            bool isAccessory,
            int armorSlot,
            bool isWeapon,
            bool isNight)
        {
            string name = Lang.GetItemNameValue(hovered.type);
            string pfxName = hovered.prefix > 0 && hovered.prefix < Lang.prefix.Length
                ? (Lang.prefix[hovered.prefix]?.Value ?? string.Empty)
                : string.Empty;

            var obs = new HoverItemObservation
            {
                ItemType = hovered.type,
                PrefixId = hovered.prefix,
                DisplayName = string.IsNullOrEmpty(name) ? (hovered.Name ?? string.Empty) : name,
                PrefixName = pfxName,
                IsAccessory = isAccessory,
                ArmorSlot = armorSlot,
                IsWeapon = isWeapon
            };

            if (isWeapon)
            {
                bool isWhip = hovered.summon && hovered.shoot > 0 &&
                    hovered.shoot < ProjectileID.Sets.IsAWhip.Length &&
                    ProjectileID.Sets.IsAWhip[hovered.shoot];

                obs.WeaponDamageClass = WeaponStatsObservationReader.ClassifyWeapon(hovered, isWhip);
                obs.WeaponPrefixedDamage = Math.Max(1, hovered.damage);
                obs.WeaponFinalDamage = player.GetWeaponDamage(hovered);
                obs.WeaponLiveDamageMultiplier = player.GetWeaponDamageMultiplier(hovered);
                if (obs.WeaponLiveDamageMultiplier <= 0.01f && obs.WeaponPrefixedDamage > 0 && obs.WeaponFinalDamage > 0)
                {
                    obs.WeaponLiveDamageMultiplier = (float)obs.WeaponFinalDamage / obs.WeaponPrefixedDamage;
                }
                obs.WeaponPrefixedUseTime = Math.Max(1, hovered.useTime);
                obs.WeaponPrefixedUseAnimation = Math.Max(1, hovered.useAnimation > 0 ? hovered.useAnimation : hovered.useTime);
                obs.WeaponLiveTotalCrit = player.GetWeaponCrit(hovered);
                obs.WeaponUsesMeleeSpeed = HostMeleeAttack.UsesMeleeSpeed(hovered);
                obs.WeaponIsMeleeSwing = hovered.melee && !hovered.noMelee && (hovered.useStyle == 1 || hovered.useStyle == 3);
                obs.WeaponScalesWithWhipSpeed = hovered.summon &&
                    hovered.type < ItemID.Sets.SummonerWeaponThatScalesWithAttackSpeed.Length &&
                    ItemID.Sets.SummonerWeaponThatScalesWithAttackSpeed[hovered.type];
                obs.WeaponAttackSpeedCoefficient = obs.WeaponScalesWithWhipSpeed
                    ? 1f
                    : (obs.WeaponUsesMeleeSpeed ? WeaponStatsObservationReader.ResolveMeleeSpeedCoefficient(hovered.type) : 0f);
                return obs;
            }

            if (armorSlot >= 0)
            {
                obs.ProbedBonus = WeaponStatsObservationReader.NativeEquipmentStatProbe.ProbeEquipment(armorSlot, hovered.type, isNight);

                if (player.armor != null && armorSlot < player.armor.Length)
                {
                    Item cur = player.armor[armorSlot];
                    bool isCur = hovered.wornArmor ||
                        (cur != null && !cur.IsAir && (ReferenceEquals(cur, hovered) || (cur.type == hovered.type && hovered.wornArmor)));
                    if (isCur)
                    {
                        obs.IsAlreadyEquipped = true;
                        obs.EquippedSlotIndex = armorSlot;
                    }
                    else if (cur != null && !cur.IsAir && cur.type > 0)
                    {
                        obs.ReplacedItemType = cur.type;
                        obs.ReplacedItemName = Lang.GetItemNameValue(cur.type);
                        obs.ReplacedItemBonus = WeaponStatsObservationReader.NativeEquipmentStatProbe.ProbeEquipment(armorSlot, cur.type, isNight);
                    }

                    int hCur = GetArmorType(player, 0);
                    int bCur = GetArmorType(player, 1);
                    int lCur = GetArmorType(player, 2);
                    if (hCur > 0 && bCur > 0 && lCur > 0)
                    {
                        obs.CurrentSetBonus = WeaponStatsObservationReader.NativeEquipmentStatProbe.ProbeArmorSet(hCur, bCur, lCur);
                    }

                    if (!obs.IsAlreadyEquipped)
                    {
                        int hNew = armorSlot == 0 ? hovered.type : hCur;
                        int bNew = armorSlot == 1 ? hovered.type : bCur;
                        int lNew = armorSlot == 2 ? hovered.type : lCur;
                        if (hNew > 0 && bNew > 0 && lNew > 0)
                        {
                            obs.NewSetBonus = WeaponStatsObservationReader.NativeEquipmentStatProbe.ProbeArmorSet(hNew, bNew, lNew);
                        }
                    }
                }
                return obs;
            }

            // Accessory
            obs.ProbedBonus = WeaponStatsObservationReader.NativeEquipmentStatProbe.ProbeEquipment(3, hovered.type, isNight);

            if (player.armor != null)
            {
                int limit = Math.Min(10, player.armor.Length);
                for (int slot = 3; slot < limit; slot++)
                {
                    if (!player.IsItemSlotUnlockedAndUsable(slot)) continue;
                    Item eq = player.armor[slot];
                    if (eq == null || eq.IsAir || eq.type <= 0) continue;

                    if (ReferenceEquals(eq, hovered) || (hovered.wornArmor && eq.type == hovered.type && eq.prefix == hovered.prefix))
                    {
                        obs.IsAlreadyEquipped = true;
                        obs.EquippedSlotIndex = slot;
                        break;
                    }

                    if (eq.type == hovered.type && obs.SameTypeEquippedSlot < 0)
                    {
                        obs.SameTypeEquippedSlot = slot;
                        obs.SameTypeEquippedPrefixId = eq.prefix;
                        obs.SameTypeEquippedPrefixName = eq.prefix > 0 && eq.prefix < Lang.prefix.Length
                            ? (Lang.prefix[eq.prefix]?.Value ?? string.Empty)
                            : string.Empty;
                    }
                }
            }

            return obs;
        }

        private static int ResolveArmorSlot(Item item)
        {
            if (item == null || item.accessory) return -1;
            if (item.headSlot >= 0) return 0;
            if (item.bodySlot >= 0) return 1;
            if (item.legSlot >= 0) return 2;
            return -1;
        }

        private static int GetArmorType(Player player, int slot)
        {
            if (player.armor == null || slot < 0 || slot >= player.armor.Length) return 0;
            Item eq = player.armor[slot];
            return eq != null && !eq.IsAir ? eq.type : 0;
        }
    }
}
