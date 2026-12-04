using System;
using System.Reflection;
using JueMingR.Features.WeaponStats;
using JueMingR.TerrariaHost.Combat;
using Terraria;
using Terraria.DataStructures;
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

        internal static bool TryRead(Player player, WeaponStatsTracker tracker, out WeaponObservationSnapshot snapshot, int bossRefPresetIndex = 0, int bossRefFtwMode = 0)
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
            snapshot.StatMana = Math.Max(0, player.statMana);
            snapshot.StatManaMax = Math.Max(0, player.statManaMax2);
            snapshot.ManaRegenPerSecond = Math.Max(0f, player.manaRegen * 0.5f);
            snapshot.ManaCostMultiplier = player.manaCost > 0.01f ? player.manaCost : 1f;
            snapshot.PlayerMaxLife = Math.Max(1, player.statLifeMax2);
            snapshot.PlayerDefense = Math.Max(0, player.statDefense);
            snapshot.PlayerEndurance = Math.Max(0f, Math.Min(0.95f, player.endurance));
            snapshot.PlayerLifeRegenPerSecond = Math.Max(0f, player.lifeRegen * 0.5f);
            bool isMaster = Main.masterMode;
            bool isExpert = Main.expertMode;
            bool isWorldFtw = Main.getGoodWorld;
            bool isWorldLegendary = Main.Difficulty >= GameDifficultyLevel.Legendary;
            bool ftwActive = bossRefFtwMode == 1 ? true : (bossRefFtwMode == 2 ? false : isWorldFtw);
            snapshot.IsMasterMode = isMaster;
            snapshot.IsExpertMode = isExpert;
            snapshot.IsWorldFtw = isWorldFtw;
            snapshot.IsWorldLegendary = isWorldLegendary;
            snapshot.BossRefFtwActive = ftwActive;
            snapshot.DefenseEffectiveness = isMaster ? 1.0f : (isExpert ? 0.75f : 0.5f);
            PopulateBossReference(snapshot, bossRefPresetIndex, isMaster, isExpert, isWorldFtw, isWorldLegendary, ftwActive);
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

            // On the live Player after Player.Update finishes, vanilla Terraria 1.4.4+ has
            // already converted player.meleeSpeed into the final use-time multiplier (< 1 = faster):
            //   player.meleeSpeed = 1 / (1 + rawMeleeSpeedBonus * BonusMeleeSpeedMultiplier[held.type])
            // (Confirmed by HostMeleeAttack: (int)(item.useAnimation * player.meleeSpeed).)
            float liveEffectiveFromMelee = player.meleeSpeed > 0.05f ? (1f / player.meleeSpeed) : 1f;

            if (snapshot.ScalesWithWhipSpeed)
            {
                // Confirmed by HostMeleeAttack: (int)(item.useAnimation * player.summonerWeaponSpeedBonus * player.whipUseTimeMultiplier)
                // Vanilla Player.Update already folds melee speed (e.g. Feral Claws) into summonerWeaponSpeedBonus,
                // so do NOT multiply by liveEffectiveFromMelee again.
                float whipFactor = Math.Max(0.05f, player.summonerWeaponSpeedBonus * player.whipUseTimeMultiplier);
                float totalWhipSpeed = 1f / whipFactor;
                snapshot.WeaponAttackSpeedCoefficient = 1f;
                snapshot.LiveCumulativeSpeedMultiplier = totalWhipSpeed;
                snapshot.LiveEffectiveSpeedMultiplier = totalWhipSpeed;
                snapshot.LiveWhipSpeedMultiplier = totalWhipSpeed;
            }
            else if (snapshot.UsesMeleeSpeed)
            {
                float coeff = ResolveMeleeSpeedCoefficient(held.type);
                snapshot.WeaponAttackSpeedCoefficient = coeff;
                snapshot.LiveEffectiveSpeedMultiplier = liveEffectiveFromMelee;
                snapshot.LiveCumulativeSpeedMultiplier = coeff > 0.01f
                    ? Math.Max(0.1f, 1f + (liveEffectiveFromMelee - 1f) / coeff)
                    : liveEffectiveFromMelee;
            }
            else
            {
                snapshot.WeaponAttackSpeedCoefficient = 0f;
                snapshot.LiveCumulativeSpeedMultiplier = liveEffectiveFromMelee;
                snapshot.LiveEffectiveSpeedMultiplier = 1f;
            }

            snapshot.WeaponBaseCrit = hasPrototype ? prototype.crit : 0;
            snapshot.WeaponPrefixCrit = Math.Max(0, held.crit - snapshot.WeaponBaseCrit);
            snapshot.LiveTotalCritPercent = player.GetWeaponCrit(held);
            snapshot.WeaponBaseMana = Math.Max(0, held.mana);
            snapshot.WeaponLiveManaCost = held.mana > 0 ? Math.Max(0, (int)Math.Floor((held.mana * snapshot.ManaCostMultiplier) + 1e-4f)) : 0;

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

        private static void PopulateBossReference(WeaponObservationSnapshot snapshot, int bossRefPresetIndex, bool isMaster, bool isExpert, bool isWorldFtw, bool isWorldLegendary, bool ftwActive)
        {
            // Underlying base difficulty tier before FTW's +1 shift:
            // In FTW worlds: Legendary(4.0)=Master+FTW, Master(3.0)=Expert+FTW, Expert(2.0)=Classic+FTW
            int baseTier = isWorldFtw
                ? (isWorldLegendary ? 3 : (isMaster ? 2 : (isExpert ? 1 : 0)))
                : (isMaster ? 3 : (isExpert ? 2 : 1));
            string diffPrefix = ftwActive
                ? (baseTier >= 3 ? "传奇·" : (baseTier == 2 ? "FTW专家·" : (baseTier == 1 ? "FTW经典·" : "FTW旅途·")))
                : (baseTier >= 3 ? "大师·" : (baseTier == 2 ? "专家·" : "经典·"));
            BossDamagePreset[] presets = WeaponStatsCatalog.BossPresets;
            snapshot.BossRefPresetCount = presets.Length;

            // 1. Manual preset override (1..BossPresets.Length)
            if (bossRefPresetIndex > 0 && bossRefPresetIndex <= presets.Length)
            {
                ApplyBossPreset(snapshot, presets[bossRefPresetIndex - 1], diffPrefix, isMaster, isExpert, false, false, "手动");
                return;
            }

            // 2. Auto mode: detect an active live Boss in Main.npc first
            if (Main.npc != null)
            {
                int limit = Math.Min(Main.maxNPCs, Main.npc.Length);
                int liveFallbackDamage = 0;
                string liveFallbackName = null;
                for (int i = 0; i < limit; i++)
                {
                    NPC npc = Main.npc[i];
                    if (npc == null || !npc.active) continue;
                    int matchedPresetId = MapNpcTypeToBossPresetId(npc.type);
                    if (matchedPresetId > 0 && matchedPresetId <= presets.Length)
                    {
                        ApplyBossPreset(snapshot, presets[matchedPresetId - 1], diffPrefix, isMaster, isExpert, true, true, "实战");
                        return;
                    }
                    if (npc.boss && npc.damage > liveFallbackDamage)
                    {
                        liveFallbackDamage = npc.damage;
                        liveFallbackName = !string.IsNullOrEmpty(npc.FullName) ? npc.FullName : "当前Boss";
                    }
                }

                if (liveFallbackDamage > 0)
                {
                    string shortName = liveFallbackName.Length > 5 ? liveFallbackName.Substring(0, 5) : liveFallbackName;
                    snapshot.BossRefPresetId = 0;
                    snapshot.BossRefStageTag = "实战";
                    snapshot.BossRefHitDamage = Math.Max(1, (int)Math.Round(liveFallbackDamage * 0.65f));
                    snapshot.BossRefMedHitDamage = Math.Max(1, (int)Math.Round(liveFallbackDamage * 0.85f));
                    snapshot.BossRefHeavyHitDamage = liveFallbackDamage;
                    snapshot.BossRefShortName = shortName;
                    snapshot.BossRefLabel = diffPrefix + shortName;
                    snapshot.BossRefDisplayName = "实战 · " + liveFallbackName;
                    snapshot.BossRefLightLabel = "弹幕/普攻";
                    snapshot.BossRefMedLabel = "常规接触";
                    snapshot.BossRefHeavyLabel = "重击/本体";
                    snapshot.BossRefIsAuto = true;
                    snapshot.BossRefIsLiveBoss = true;
                    snapshot.BossRefFtwSummary = "当前为非预设实战Boss，伤害取自游戏实时面板。";
                    return;
                }
            }

            // 3. Auto mode fallback: select next progression Boss from world flags
            int autoIdx;
            if (NPC.downedMoonlord || NPC.downedAncientCultist) autoIdx = 18;
            else if (NPC.downedGolemBoss) autoIdx = NPC.downedFishron ? 17 : 15;
            else if (NPC.downedPlantBoss) autoIdx = 14;
            else if (NPC.downedMechBoss1 && NPC.downedMechBoss2 && NPC.downedMechBoss3) autoIdx = 13;
            else if (Main.hardMode)
            {
                if (!NPC.downedMechBoss1) autoIdx = 11;      // Destroyer
                else if (!NPC.downedMechBoss2) autoIdx = 10; // Twins
                else autoIdx = 12;                           // Skeletron Prime
            }
            else if (NPC.downedBoss3) autoIdx = 8;           // Wall of Flesh
            else if (NPC.downedBoss2) autoIdx = NPC.downedQueenBee ? 7 : 5; // Queen Bee -> Skeletron
            else if (NPC.downedBoss1) autoIdx = WorldGen.crimson ? 4 : 3;   // BoC or EoW
            else if (NPC.downedSlimeKing) autoIdx = 2;       // Eye of Cthulhu
            else autoIdx = 1;                                // King Slime

            ApplyBossPreset(snapshot, presets[autoIdx - 1], diffPrefix, isMaster, isExpert, true, false, "自动");
        }

        private static void ApplyBossPreset(
            WeaponObservationSnapshot snapshot,
            BossDamagePreset preset,
            string diffPrefix,
            bool isMaster,
            bool isExpert,
            bool isAuto,
            bool isLiveBoss,
            string modeTag)
        {
            snapshot.BossRefPresetId = preset.Id;
            snapshot.BossRefStageTag = preset.StageTag;
            snapshot.BossRefHitDamage = isMaster ? preset.MasterLight : (isExpert ? preset.ExpertLight : preset.ClassicLight);
            snapshot.BossRefMedHitDamage = isMaster ? preset.MasterMed : (isExpert ? preset.ExpertMed : preset.ClassicMed);
            snapshot.BossRefHeavyHitDamage = isMaster ? preset.MasterHeavy : (isExpert ? preset.ExpertHeavy : preset.ClassicHeavy);
            snapshot.BossRefShortName = preset.ShortName;
            snapshot.BossRefLabel = diffPrefix + preset.ShortName;
            snapshot.BossRefDisplayName = modeTag + " · " + preset.Name;
            snapshot.BossRefLightLabel = preset.LightLabel;
            snapshot.BossRefMedLabel = preset.MedLabel;
            snapshot.BossRefHeavyLabel = preset.HeavyLabel;
            snapshot.BossRefIsAuto = isAuto;
            snapshot.BossRefIsLiveBoss = isLiveBoss;
            snapshot.BossRefFtwSummary = preset.FtwSummary ?? string.Empty;
        }

        private static int MapNpcTypeToBossPresetId(int npcType)
        {
            switch (npcType)
            {
                case 50: // King Slime
                    return 1;
                case 4: // Eye of Cthulhu
                    return 2;
                case 13:
                case 14:
                case 15: // Eater of Worlds
                    return 3;
                case 266: // Brain of Cthulhu
                    return 4;
                case 222: // Queen Bee
                    return 5;
                case 668: // Deerclops
                    return 6;
                case 35:
                case 36: // Skeletron
                    return 7;
                case 113:
                case 114: // Wall of Flesh
                    return 8;
                case 657: // Queen Slime
                    return 9;
                case 125:
                case 126: // The Twins
                    return 10;
                case 134:
                case 135:
                case 136: // The Destroyer
                    return 11;
                case 127:
                case 128:
                case 129:
                case 130:
                case 131: // Skeletron Prime
                    return 12;
                case 262: // Plantera
                    return 13;
                case 245:
                case 246:
                case 247:
                case 248: // Golem
                    return 14;
                case 370: // Duke Fishron
                    return 15;
                case 636: // Empress of Light
                    return 16;
                case 439: // Lunatic Cultist
                    return 17;
                case 396:
                case 397:
                case 398: // Moon Lord
                    return 18;
                default:
                    return 0;
            }
        }

        internal static WeaponDamageClass ClassifyWeapon(Item item, bool isWhip)
        {
            if (isWhip) return WeaponDamageClass.Whip;
            if (item.melee) return WeaponDamageClass.Melee;
            if (item.ranged) return WeaponDamageClass.Ranged;
            if (item.magic) return WeaponDamageClass.Magic;
            if (item.summon) return WeaponDamageClass.Summon;
            return WeaponDamageClass.Generic;
        }

        internal static float ResolveMeleeSpeedCoefficient(int itemType)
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
        internal static class NativeEquipmentStatProbe
        {
            private struct StatSnap
            {
                internal float MeleeDmg, RangedDmg, MagicDmg, SummonDmg;
                internal float ArrowMult, BulletMult, SpecialistMult;
                internal float MeleeSpeed, WhipSpeed;
                internal int MeleeCrit, RangedCrit, MagicCrit;
                internal int MaxMinions;
                internal float ManaCost;
                internal int MaxMana;
                internal int Defense;
                internal float Endurance;
                internal int LifeRegen;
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
            private static Item dummyArrow;
            private static Item dummyBullet;
            private static Item dummyRocket;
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
                dummyArrow = new Item(); dummyArrow.damage = 100; dummyArrow.ranged = true; dummyArrow.useAmmo = AmmoID.Arrow;
                dummyBullet = new Item(); dummyBullet.damage = 100; dummyBullet.ranged = true; dummyBullet.useAmmo = AmmoID.Bullet;
                dummyRocket = new Item(); dummyRocket.damage = 100; dummyRocket.ranged = true; dummyRocket.useAmmo = AmmoID.Rocket;
                dummyMagic = new Item(); dummyMagic.damage = 100; dummyMagic.magic = true;
                dummySummon = new Item(); dummySummon.damage = 100; dummySummon.summon = true;
            }

            private static StatSnap Capture(Player p)
            {
                EnsureDummies();
                float ms = p.meleeSpeed > 0.05f ? p.meleeSpeed : 1f;
                float wf = Math.Max(0.05f, p.summonerWeaponSpeedBonus * p.whipUseTimeMultiplier);
                float rangedDmg = p.GetWeaponDamageMultiplier(dummyRanged);
                float safeRanged = Math.Max(0.01f, rangedDmg);
                return new StatSnap
                {
                    MeleeDmg = p.GetWeaponDamageMultiplier(dummyMelee),
                    RangedDmg = rangedDmg,
                    ArrowMult = p.GetWeaponDamageMultiplier(dummyArrow) / safeRanged,
                    BulletMult = p.GetWeaponDamageMultiplier(dummyBullet) / safeRanged,
                    SpecialistMult = p.GetWeaponDamageMultiplier(dummyRocket) / safeRanged,
                    MagicDmg = p.GetWeaponDamageMultiplier(dummyMagic),
                    SummonDmg = p.GetWeaponDamageMultiplier(dummySummon),
                    MeleeSpeed = ms,
                    WhipSpeed = 1f / wf,
                    MeleeCrit = p.GetWeaponCrit(dummyMelee),
                    RangedCrit = p.GetWeaponCrit(dummyRanged),
                    MagicCrit = p.GetWeaponCrit(dummyMagic),
                    MaxMinions = p.maxMinions,
                    ManaCost = p.manaCost,
                    MaxMana = p.statManaMax2,
                    Defense = p.statDefense,
                    Endurance = p.endurance,
                    LifeRegen = p.lifeRegen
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

                float arrowMult = after.ArrowMult / Math.Max(0.01f, before.ArrowMult);
                float bulletMult = after.BulletMult / Math.Max(0.01f, before.BulletMult);
                float specMult = after.SpecialistMult / Math.Max(0.01f, before.SpecialistMult);

                float dMeleeSpd = after.MeleeSpeed - before.MeleeSpeed;
                float dWhipSpd = after.WhipSpeed - before.WhipSpeed;

                float dMeleeCrit = after.MeleeCrit - before.MeleeCrit;
                float dRangedCrit = after.RangedCrit - before.RangedCrit;
                float dMagicCrit = after.MagicCrit - before.MagicCrit;
                int dMinions = after.MaxMinions - before.MaxMinions;
                float dManaCost = after.ManaCost - before.ManaCost;
                int dMaxMana = after.MaxMana - before.MaxMana;
                int dDefense = after.Defense - before.Defense;
                float dEndurance = after.Endurance - before.Endurance;
                float dLifeRegen = (after.LifeRegen - before.LifeRegen) * 0.5f;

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

                bool hasAmmoMult = Math.Abs(arrowMult - 1f) > 0.004f ||
                    Math.Abs(bulletMult - 1f) > 0.004f ||
                    Math.Abs(specMult - 1f) > 0.004f;

                bool any = Math.Abs(allDmg) > 0.004f || Math.Abs(dMelee) > 0.004f || Math.Abs(dRanged) > 0.004f ||
                    Math.Abs(dMagic) > 0.004f || Math.Abs(dSummon) > 0.004f || Math.Abs(dMeleeSpd) > 0.004f ||
                    Math.Abs(dWhipSpd) > 0.004f || Math.Abs(allCrit) >= 0.5f || Math.Abs(dMeleeCrit) >= 0.5f ||
                    Math.Abs(dRangedCrit) >= 0.5f || Math.Abs(dMagicCrit) >= 0.5f || dMinions != 0 || hasAmmoMult || Math.Abs(dManaCost) > 0.004f || dMaxMana != 0 || dDefense != 0 || Math.Abs(dEndurance) > 0.004f || Math.Abs(dLifeRegen) >= 0.25f;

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
                    minionSlots: dMinions > 0 ? dMinions : 0,
                    arrowDamageMultiplier: Math.Abs(arrowMult - 1f) > 0.004f ? arrowMult : 1f,
                    bulletDamageMultiplier: Math.Abs(bulletMult - 1f) > 0.004f ? bulletMult : 1f,
                    specialistDamageMultiplier: Math.Abs(specMult - 1f) > 0.004f ? specMult : 1f,
                    manaCostDelta: Math.Abs(dManaCost) > 0.004f ? dManaCost : 0f,
                    maxManaDelta: dMaxMana,
                    defenseDelta: dDefense,
                    enduranceDelta: Math.Abs(dEndurance) > 0.004f ? dEndurance : 0f,
                    lifeRegenDelta: Math.Abs(dLifeRegen) >= 0.25f ? dLifeRegen : 0f);
            }
        }
    }
}
