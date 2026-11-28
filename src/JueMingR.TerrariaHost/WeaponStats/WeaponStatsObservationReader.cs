using System;
using System.Reflection;
using JueMingR.Features.WeaponStats;
using JueMingR.TerrariaHost.Combat;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Reads live vanilla Terraria Player/Item/Armor/Accessory/Buff/Summon facts
    // into a pure WeaponObservationSnapshot. Optional 1.4.4/1.4.5 fields are read
    // via cached reflection so compilation remains compatible across minor patches.
    internal static class WeaponStatsObservationReader
    {
        private static readonly float[] BonusMeleeSpeedSet = ResolveFloatSet("BonusMeleeSpeedMultiplier");
        private static readonly MethodInfo GetDpsMethod = typeof(Player).GetMethod("getDPS", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
        private static readonly FieldInfo MinionDamageField = typeof(Player).GetField("minionDamage", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo AllDamageField = typeof(Player).GetField("allDamage", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo PlayerSlotsMinionsField = typeof(Player).GetField("slotsMinions", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo ProjMinionSlotsField = typeof(Projectile).GetField("minionSlots", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        internal static bool TryRead(Player player, WeaponStatsTracker tracker, out WeaponObservationSnapshot snapshot)
        {
            snapshot = new WeaponObservationSnapshot();
            if (player == null || !player.active || Main.gameMenu || Main.dedServ)
            {
                return false;
            }

            Item held = player.HeldItem;
            snapshot.IsDay = Main.dayTime;
            snapshot.IsNight = !Main.dayTime;
            snapshot.IsInWater = player.wet;
            snapshot.PlayerLuck = player.luck;
            snapshot.IsVortexStealth = player.vortexStealthActive;
            snapshot.ShroomiteStealthFactor = player.shroomiteStealth && player.stealth < 1f ? Math.Max(0f, Math.Min(1f, 1f - player.stealth)) : 0f;

            // Summon stats (always collected even if not holding a weapon)
            snapshot.MaxMinions = Math.Max(1, player.maxMinions);
            float summedMinionSlots = ReadActiveMinions(player, snapshot.ActiveMinions);
            float liveSlotsMinions = ReadFloatField(player, PlayerSlotsMinionsField, -1f);
            snapshot.UsedMinionSlots = liveSlotsMinions >= 0f ? liveSlotsMinions : summedMinionSlots;
            snapshot.WhipRangeBonus = Math.Max(0f, player.whipRangeMultiplier - 1f);
            float minionMult = ReadFloatField(player, MinionDamageField, 1f);
            float allDmgMult = ReadFloatField(player, AllDamageField, 1f);
            snapshot.MinionDamageBonus = Math.Max(0f, (minionMult + allDmgMult - 2f));
            snapshot.SummonTagSlots = 1;
            snapshot.SummonTagSlotSource = "基础 1";
            snapshot.SummonTagDurationMultiplier = 1f;
            snapshot.SummonTagDurationSeconds = 4f;

            // DPS / DoT
            snapshot.VanillaDps = ReadVanillaDps(player);
            if (tracker != null)
            {
                snapshot.PluginDps = tracker.PluginDps;
                snapshot.DotCurrentDps = tracker.DotCurrentDps;
                snapshot.DotAverageDps = tracker.DotAverageDps;
            }

            if (held == null || held.IsAir || held.type <= 0 || held.damage <= 0)
            {
                snapshot.HasWeapon = false;
                return true;
            }

            snapshot.HasWeapon = true;
            snapshot.WeaponType = held.type;
            snapshot.UsesArrowAmmo = held.useAmmo == AmmoID.Arrow || held.useAmmo == AmmoID.Stake;
            snapshot.UsesBulletAmmo = held.useAmmo == AmmoID.Bullet;
            snapshot.UsesSpecialistAmmo = held.ranged && !snapshot.UsesArrowAmmo && !snapshot.UsesBulletAmmo;
            snapshot.WeaponName = Lang.GetItemNameValue(held.type);
            snapshot.WeaponPrefixId = held.prefix;
            snapshot.WeaponPrefixName = held.prefix > 0 && held.prefix < Lang.prefix.Length
                ? (Lang.prefix[held.prefix]?.Value ?? string.Empty)
                : string.Empty;

            bool isWhip = held.summon && held.shoot > 0 && held.shoot < ProjectileID.Sets.IsAWhip.Length && ProjectileID.Sets.IsAWhip[held.shoot];
            snapshot.DamageClass = ClassifyWeapon(held, isWhip);

            Item prototype;
            bool hasPrototype = ContentSamples.ItemsByType.TryGetValue(held.type, out prototype) && prototype != null;

            snapshot.BaseDamage = hasPrototype ? prototype.damage : held.damage;
            snapshot.PrefixedDamage = held.damage;
            snapshot.FinalWeaponDamage = player.GetWeaponDamage(held);
            snapshot.LiveDamageMultiplier = player.GetWeaponDamageMultiplier(held);
            if (snapshot.LiveDamageMultiplier <= 0.01f && snapshot.PrefixedDamage > 0 && snapshot.FinalWeaponDamage > 0)
            {
                snapshot.LiveDamageMultiplier = (float)snapshot.FinalWeaponDamage / snapshot.PrefixedDamage;
            }

            snapshot.BaseUseTime = hasPrototype ? prototype.useTime : held.useTime;
            snapshot.PrefixedUseTime = held.useTime;
            snapshot.BaseUseAnimation = hasPrototype ? prototype.useAnimation : held.useAnimation;
            snapshot.PrefixedUseAnimation = held.useAnimation;

            snapshot.UsesMeleeSpeed = HostMeleeAttack.UsesMeleeSpeed(held);
            snapshot.IsMeleeSwing = held.melee && !held.noMelee && (held.useStyle == 1 || held.useStyle == 3);
            snapshot.ScalesWithWhipSpeed = held.summon && held.type < ItemID.Sets.SummonerWeaponThatScalesWithAttackSpeed.Length &&
                ItemID.Sets.SummonerWeaponThatScalesWithAttackSpeed[held.type];

            // Vanilla Terraria stores player.meleeSpeed as the time multiplier (reciprocal of speed).
            float rawMeleeSpeed = player.meleeSpeed > 0.05f ? player.meleeSpeed : 1f;
            float cumulativeMeleeSpeed = 1f / rawMeleeSpeed;

            if (snapshot.ScalesWithWhipSpeed)
            {
                float whipFactor = Math.Max(0.05f, player.summonerWeaponSpeedBonus * player.whipUseTimeMultiplier);
                snapshot.WeaponAttackSpeedCoefficient = 1f;
                snapshot.LiveCumulativeSpeedMultiplier = 1f / whipFactor;
                snapshot.LiveEffectiveSpeedMultiplier = 1f / whipFactor;
                snapshot.LiveWhipSpeedMultiplier = 1f / whipFactor;
            }
            else if (snapshot.UsesMeleeSpeed)
            {
                float coeff = ResolveMeleeSpeedCoefficient(held.type);
                snapshot.WeaponAttackSpeedCoefficient = coeff;
                // In Terraria 1.4.4+, player.meleeSpeed on the player may already reflect the
                // held item's BonusMeleeSpeedMultiplier or remain the raw meleeSpeed depending
                // on version. Compute cumulative cleanly from rawMeleeSpeed and coeff.
                snapshot.LiveCumulativeSpeedMultiplier = cumulativeMeleeSpeed;
                snapshot.LiveEffectiveSpeedMultiplier = Math.Max(0.1f, 1f + (cumulativeMeleeSpeed - 1f) * coeff);
            }
            else
            {
                snapshot.WeaponAttackSpeedCoefficient = 0f;
                snapshot.LiveCumulativeSpeedMultiplier = cumulativeMeleeSpeed;
                snapshot.LiveEffectiveSpeedMultiplier = 1f;
            }

            snapshot.WeaponBaseCrit = hasPrototype ? prototype.crit : 0;
            snapshot.WeaponPrefixCrit = Math.Max(0, held.crit - snapshot.WeaponBaseCrit);
            snapshot.LiveTotalCritPercent = player.GetWeaponCrit(held);

            // Read Armor (slots 0..2) and Accessories (slots 3..9)
            if (player.armor != null)
            {
                int armorLimit = Math.Min(10, player.armor.Length);
                for (int slot = 0; slot < armorLimit; slot++)
                {
                    Item eq = player.armor[slot];
                    if (eq == null || eq.IsAir || eq.type <= 0) continue;
                    if (slot >= 3 && !player.IsItemSlotUnlockedAndUsable(slot)) continue;

                    string eqName = Lang.GetItemNameValue(eq.type);
                    string eqPrefix = eq.prefix > 0 && eq.prefix < Lang.prefix.Length
                        ? (Lang.prefix[eq.prefix]?.Value ?? string.Empty)
                        : string.Empty;

                    SourceBonusDefinition probed = NativeEquipmentStatProbe.ProbeEquipment(slot, eq.type, snapshot.IsNight);
                    var obs = new EquipmentItemObservation(slot, eq.type, eq.prefix, eqName, eqPrefix, probed);
                    if (slot < 3) snapshot.Armor.Add(obs);
                    else snapshot.Accessories.Add(obs);
                }

                // Probe armor set bonus & exact 1.4.6.1 Shroomite headpiece multiplier natively
                if (player.armor.Length >= 3)
                {
                    int hId = player.armor[0] != null && !player.armor[0].IsAir ? player.armor[0].type : 0;
                    if (hId == 1546 && snapshot.UsesArrowAmmo)
                        snapshot.ProbedShroomiteMultiplier = NativeEquipmentStatProbe.ProbeAmmoHeadpieceMultiplier(1546, AmmoID.Arrow);
                    else if (hId == 1547 && snapshot.UsesBulletAmmo)
                        snapshot.ProbedShroomiteMultiplier = NativeEquipmentStatProbe.ProbeAmmoHeadpieceMultiplier(1547, AmmoID.Bullet);
                    else if (hId == 1548 && snapshot.UsesSpecialistAmmo)
                        snapshot.ProbedShroomiteMultiplier = NativeEquipmentStatProbe.ProbeAmmoHeadpieceMultiplier(1548, AmmoID.Rocket);
                    int bId = player.armor[1] != null && !player.armor[1].IsAir ? player.armor[1].type : 0;
                    int lId = player.armor[2] != null && !player.armor[2].IsAir ? player.armor[2].type : 0;
                    if (hId > 0 && bId > 0 && lId > 0)
                    {
                        snapshot.ProbedArmorSetBonus = NativeEquipmentStatProbe.ProbeArmorSet(hId, bId, lId);
                        if (snapshot.ProbedArmorSetBonus != null)
                        {
                            snapshot.ProbedArmorSetName = "套装奖励";
                        }
                    }
                }
            }

            // Read active Buffs
            if (player.buffType != null && player.buffTime != null)
            {
                int buffLimit = Math.Min(player.buffType.Length, player.buffTime.Length);
                for (int i = 0; i < buffLimit; i++)
                {
                    int bType = player.buffType[i];
                    int bTime = player.buffTime[i];
                    if (bType <= 0 || bTime <= 0) continue;
                    snapshot.Buffs.Add(new ActiveBuffObservation(bType, bTime, Lang.GetBuffName(bType)));
                }
            }

            return true;
        }

        private static float ReadActiveMinions(Player player, System.Collections.Generic.List<ActiveMinionUsageEntry> output)
        {
            if (player == null || Main.projectile == null) return 0f;
            // Group by localized display name so multi-segment minions (e.g. Stardust Dragon
            // head/body/tail) merge cleanly into a single row with accurate total slot usage.
            var counts = new System.Collections.Generic.Dictionary<string, int>(StringComparer.Ordinal);
            var totals = new System.Collections.Generic.Dictionary<string, float>(StringComparer.Ordinal);
            var perUnit = new System.Collections.Generic.Dictionary<string, float>(StringComparer.Ordinal);
            var repType = new System.Collections.Generic.Dictionary<string, int>(StringComparer.Ordinal);
            var order = new System.Collections.Generic.List<string>();
            float totalUsed = 0f;

            int limit = Math.Min(Main.maxProjectiles, Main.projectile.Length);
            for (int i = 0; i < limit; i++)
            {
                Projectile p = Main.projectile[i];
                if (p == null || !p.active || p.owner != player.whoAmI || !p.minion) continue;
                float slots = ReadProjectileSlots(p);
                if (slots <= 0.001f) continue;

                totalUsed += slots;
                int type = p.type;
                string pName = !string.IsNullOrEmpty(p.Name) ? p.Name : Lang.GetProjectileName(type).Value;
                string key = string.IsNullOrEmpty(pName) ? ("召唤物 #" + type) : pName;
                int cnt;
                if (!counts.TryGetValue(key, out cnt))
                {
                    order.Add(key);
                    perUnit[key] = slots;
                    repType[key] = type;
                }
                counts[key] = cnt + 1;
                float prev;
                totals.TryGetValue(key, out prev);
                totals[key] = prev + slots;
            }

            for (int i = 0; i < order.Count; i++)
            {
                string key = order[i];
                output.Add(new ActiveMinionUsageEntry(repType[key], key, counts[key], totals[key], perUnit[key]));
            }
            return totalUsed;
        }

        private static float ReadProjectileSlots(Projectile p)
        {
            if (ProjMinionSlotsField == null) return 0f;
            try
            {
                // Terraria 1.4.6 stores Projectile.minionSlots as int, while 1.4.5.8 uses float.
                object val = ProjMinionSlotsField.GetValue(p);
                if (val is float) return (float)val;
                if (val is int) return (int)val;
                return 0f;
            }
            catch
            {
                return 0f;
            }
        }

        private static WeaponDamageClass ClassifyWeapon(Item item, bool isWhip)
        {
            if (isWhip) return WeaponDamageClass.Whip;
            if (item.melee) return WeaponDamageClass.Melee;
            if (item.ranged) return WeaponDamageClass.Ranged;
            if (item.magic) return WeaponDamageClass.Magic;
            if (item.summon) return WeaponDamageClass.Summon;
            return WeaponDamageClass.Generic;
        }

        private static float ResolveMeleeSpeedCoefficient(int itemType)
        {
            if (BonusMeleeSpeedSet != null && itemType >= 0 && itemType < BonusMeleeSpeedSet.Length)
            {
                float value = BonusMeleeSpeedSet[itemType];
                if (value >= 0f && value <= 2f) return value;
            }
            float fallback;
            if (WeaponStatsCatalog.TryGetKnownMeleeSpeedCoefficient(itemType, out fallback))
            {
                return fallback;
            }
            return 1f;
        }

        private static int ReadVanillaDps(Player player)
        {
            if (GetDpsMethod == null) return 0;
            try
            {
                object value = GetDpsMethod.Invoke(player, null);
                return value is int ? Math.Max(0, (int)value) : 0;
            }
            catch
            {
                return 0;
            }
        }

        private static float ReadFloatField(Player player, FieldInfo field, float fallback)
        {
            if (field == null) return fallback;
            try
            {
                object value = field.GetValue(player);
                return value is float ? (float)value : fallback;
            }
            catch
            {
                return fallback;
            }
        }

        private static float[] ResolveFloatSet(string fieldName)
        {
            try
            {
                FieldInfo field = typeof(ItemID.Sets).GetField(fieldName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                return field?.GetValue(null) as float[];
            }
            catch
            {
                return null;
            }
        }

        // Dynamically probes Terraria 1.4.6.1's own Player.UpdateEquips /
        // ApplyEquipFunctional / UpdateArmorSets on an isolated dummy Player so
        // 100% of vanilla armors, armor sets, and accessories (including 1.4.5/1.4.6.1
        // additions) are recognized automatically and cached per item type.
        private static class NativeEquipmentStatProbe
        {
            private struct StatSnap
            {
                internal float MeleeDmg, RangedDmg, MagicDmg, SummonDmg;
                internal float MeleeSpeed, WhipSpeed;
                internal int MeleeCrit, RangedCrit, MagicCrit;
                internal int MaxMinions;
            }

            private static readonly System.Collections.Generic.Dictionary<long, SourceBonusDefinition> ItemCache =
                new System.Collections.Generic.Dictionary<long, SourceBonusDefinition>();
            private static readonly System.Collections.Generic.Dictionary<string, SourceBonusDefinition> SetCache =
                new System.Collections.Generic.Dictionary<string, SourceBonusDefinition>(StringComparer.Ordinal);
            private static readonly MethodInfo UpdateEquipsMethod = typeof(Player).GetMethod(
                "UpdateEquips",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(int) },
                null);
            private static readonly MethodInfo UpdateArmorSetsMethod = typeof(Player).GetMethod(
                "UpdateArmorSets",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(int) },
                null);

            private static Item dummyMelee;
            private static Item dummyRanged;
            private static Item dummyMagic;
            private static Item dummySummon;

            internal static SourceBonusDefinition ProbeEquipment(int slot, int itemType, bool isNight)
            {
                if (itemType <= 0) return null;
                bool isArmor = slot < 3;
                long key = ((long)itemType << 4) | (isArmor ? (long)(slot + 1) : 0L) | (isNight ? 8L : 0L);
                SourceBonusDefinition cached;
                if (ItemCache.TryGetValue(key, out cached)) return cached;

                SourceBonusDefinition computed = ComputeItemDelta(slot, itemType);
                ItemCache[key] = computed;
                return computed;
            }

            private static readonly System.Collections.Generic.Dictionary<int, float> AmmoHeadCache =
                new System.Collections.Generic.Dictionary<int, float>();

            internal static float ProbeAmmoHeadpieceMultiplier(int headId, int ammoType)
            {
                int key = (headId << 8) ^ ammoType;
                float cached;
                if (AmmoHeadCache.TryGetValue(key, out cached)) return cached;

                float result = 1.15f;
                try
                {
                    if (UpdateEquipsMethod != null)
                    {
                        var probe = new Player();
                        probe.active = true;
                        probe.whoAmI = 255;
                        ClearArmor(probe);
                        probe.ResetEffects();

                        var testWeapon = new Item();
                        testWeapon.damage = 100;
                        testWeapon.ranged = true;
                        testWeapon.useAmmo = ammoType;
                        float before = probe.GetWeaponDamageMultiplier(testWeapon);

                        var head = new Item();
                        head.SetDefaults(headId);
                        head.prefix = 0;
                        probe.armor[0] = head;
                        UpdateEquipsMethod.Invoke(probe, new object[] { probe.whoAmI });
                        float after = probe.GetWeaponDamageMultiplier(testWeapon);

                        if (before > 0.01f && after > before)
                        {
                            result = after / before;
                        }
                    }
                }
                catch
                {
                    result = 1.15f;
                }
                AmmoHeadCache[key] = result;
                return result;
            }

            internal static SourceBonusDefinition ProbeArmorSet(int headId, int bodyId, int legsId)
            {
                string key = headId + ":" + bodyId + ":" + legsId;
                SourceBonusDefinition cached;
                if (SetCache.TryGetValue(key, out cached)) return cached;

                SourceBonusDefinition computed = ComputeSetDelta(headId, bodyId, legsId);
                SetCache[key] = computed;
                return computed;
            }

            private static void EnsureDummies()
            {
                if (dummyMelee != null) return;
                dummyMelee = new Item(); dummyMelee.damage = 100; dummyMelee.melee = true;
                dummyRanged = new Item(); dummyRanged.damage = 100; dummyRanged.ranged = true;
                dummyMagic = new Item(); dummyMagic.damage = 100; dummyMagic.magic = true;
                dummySummon = new Item(); dummySummon.damage = 100; dummySummon.summon = true;
            }

            private static StatSnap Capture(Player p)
            {
                EnsureDummies();
                float ms = p.meleeSpeed > 0.05f ? (1f / p.meleeSpeed) : 1f;
                float wf = Math.Max(0.05f, p.summonerWeaponSpeedBonus * p.whipUseTimeMultiplier);
                return new StatSnap
                {
                    MeleeDmg = p.GetWeaponDamageMultiplier(dummyMelee),
                    RangedDmg = p.GetWeaponDamageMultiplier(dummyRanged),
                    MagicDmg = p.GetWeaponDamageMultiplier(dummyMagic),
                    SummonDmg = p.GetWeaponDamageMultiplier(dummySummon),
                    MeleeSpeed = ms,
                    WhipSpeed = 1f / wf,
                    MeleeCrit = p.GetWeaponCrit(dummyMelee),
                    RangedCrit = p.GetWeaponCrit(dummyRanged),
                    MagicCrit = p.GetWeaponCrit(dummyMagic),
                    MaxMinions = p.maxMinions
                };
            }

            private static SourceBonusDefinition ComputeItemDelta(int slot, int itemType)
            {
                try
                {
                    if (UpdateEquipsMethod == null) return null;
                    var probe = new Player();
                    probe.active = true;
                    probe.whoAmI = 255;
                    ClearArmor(probe);
                    probe.ResetEffects();
                    StatSnap before = Capture(probe);

                    var item = new Item();
                    item.SetDefaults(itemType);
                    item.prefix = 0;

                    int probeSlot = slot < 3 ? slot : 3;
                    probe.armor[probeSlot] = item;
                    UpdateEquipsMethod.Invoke(probe, new object[] { probe.whoAmI });

                    StatSnap after = Capture(probe);
                    return BuildDelta(before, after);
                }
                catch
                {
                    return null;
                }
            }

            private static SourceBonusDefinition ComputeSetDelta(int headId, int bodyId, int legsId)
            {
                try
                {
                    if (UpdateEquipsMethod == null || UpdateArmorSetsMethod == null) return null;
                    var probe = new Player();
                    probe.active = true;
                    probe.whoAmI = 255;
                    ClearArmor(probe);

                    var h = new Item(); h.SetDefaults(headId); h.prefix = 0;
                    var b = new Item(); b.SetDefaults(bodyId); b.prefix = 0;
                    var l = new Item(); l.SetDefaults(legsId); l.prefix = 0;
                    probe.armor[0] = h;
                    probe.armor[1] = b;
                    probe.armor[2] = l;

                    probe.ResetEffects();
                    UpdateEquipsMethod.Invoke(probe, new object[] { probe.whoAmI });
                    StatSnap beforeSet = Capture(probe);

                    UpdateArmorSetsMethod.Invoke(probe, new object[] { probe.whoAmI });
                    StatSnap afterSet = Capture(probe);

                    return BuildDelta(beforeSet, afterSet);
                }
                catch
                {
                    return null;
                }
            }

            private static void ClearArmor(Player p)
            {
                FillItems(p.armor);
                FillItems(p.inventory);
                FillItems(p.dye);
                FillItems(p.miscEquips);
                FillItems(p.miscDyes);
                if (p.bank != null) FillItems(p.bank.item);
                if (p.bank2 != null) FillItems(p.bank2.item);
                if (p.bank3 != null) FillItems(p.bank3.item);
                if (p.bank4 != null) FillItems(p.bank4.item);
            }

            private static void FillItems(Item[] array)
            {
                if (array == null) return;
                for (int i = 0; i < array.Length; i++)
                {
                    if (array[i] == null || !array[i].IsAir)
                    {
                        array[i] = new Item();
                    }
                }
            }

            private static SourceBonusDefinition BuildDelta(StatSnap before, StatSnap after)
            {
                float dMelee = after.MeleeDmg - before.MeleeDmg;
                float dRanged = after.RangedDmg - before.RangedDmg;
                float dMagic = after.MagicDmg - before.MagicDmg;
                float dSummon = after.SummonDmg - before.SummonDmg;

                float dMeleeSpd = after.MeleeSpeed - before.MeleeSpeed;
                float dWhipSpd = after.WhipSpeed - before.WhipSpeed;

                float dMeleeCrit = after.MeleeCrit - before.MeleeCrit;
                float dRangedCrit = after.RangedCrit - before.RangedCrit;
                float dMagicCrit = after.MagicCrit - before.MagicCrit;
                int dMinions = after.MaxMinions - before.MaxMinions;

                // Separate shared "all" bonus vs class-specific bonus for clean display
                float allDmg = 0f;
                if (dMelee > 0.004f && Math.Abs(dMelee - dRanged) < 0.004f && Math.Abs(dMelee - dMagic) < 0.004f && Math.Abs(dMelee - dSummon) < 0.004f)
                {
                    allDmg = dMelee;
                    dMelee = dRanged = dMagic = dSummon = 0f;
                }

                float allCrit = 0f;
                if (dMeleeCrit >= 1f && Math.Abs(dMeleeCrit - dRangedCrit) < 0.5f && Math.Abs(dMeleeCrit - dMagicCrit) < 0.5f)
                {
                    allCrit = dMeleeCrit;
                    dMeleeCrit = dRangedCrit = dMagicCrit = 0f;
                }

                bool any = Math.Abs(allDmg) > 0.004f || Math.Abs(dMelee) > 0.004f || Math.Abs(dRanged) > 0.004f ||
                    Math.Abs(dMagic) > 0.004f || Math.Abs(dSummon) > 0.004f || Math.Abs(dMeleeSpd) > 0.004f ||
                    Math.Abs(dWhipSpd) > 0.004f || Math.Abs(allCrit) >= 0.5f || Math.Abs(dMeleeCrit) >= 0.5f ||
                    Math.Abs(dRangedCrit) >= 0.5f || Math.Abs(dMagicCrit) >= 0.5f || dMinions != 0;

                if (!any) return null;

                return new SourceBonusDefinition(
                    allDamage: Math.Abs(allDmg) > 0.004f ? allDmg : 0f,
                    meleeDamage: Math.Abs(dMelee) > 0.004f ? dMelee : 0f,
                    rangedDamage: Math.Abs(dRanged) > 0.004f ? dRanged : 0f,
                    magicDamage: Math.Abs(dMagic) > 0.004f ? dMagic : 0f,
                    summonDamage: Math.Abs(dSummon) > 0.004f ? dSummon : 0f,
                    allSpeed: 0f,
                    meleeSpeed: Math.Abs(dMeleeSpd) > 0.004f ? dMeleeSpd : 0f,
                    whipSpeed: Math.Abs(dWhipSpd) > 0.004f ? dWhipSpd : 0f,
                    allCrit: Math.Abs(allCrit) >= 0.5f ? allCrit : 0f,
                    meleeCrit: Math.Abs(dMeleeCrit) >= 0.5f ? dMeleeCrit : 0f,
                    rangedCrit: Math.Abs(dRangedCrit) >= 0.5f ? dRangedCrit : 0f,
                    magicCrit: Math.Abs(dMagicCrit) >= 0.5f ? dMagicCrit : 0f,
                    minionSlots: dMinions > 0 ? dMinions : 0);
            }
        }
    }
}
