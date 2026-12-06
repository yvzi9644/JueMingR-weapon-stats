using System.Collections.Generic;

namespace JueMingR.Features.WeaponStats
{
    // Verified Terraria 1.4.4-1.4.6.2 Boss debuff, direct weapon & debuff ammo catalog.
    // Pure logic (no Terraria assembly references).
    public static class BossDebuffCatalog
    {
        public const int BuffAuto = 0;
        public const int BuffOnFire = 24;
        public const int BuffCursedInferno = 39;
        public const int BuffFrostburn = 44;
        public const int BuffIchor = 69;
        public const int BuffVenom = 70;
        public const int BuffShadowFlame = 153;
        public const int BuffPenetrated = 169;
        public const int BuffCelled = 183;
        public const int BuffDaybreak = 189;
        public const int BuffBetsysCurse = 203;
        public const int BuffOiled = 204;
        public const int BuffLeatherWhipTag = 307;
        public const int BuffSwordWhipTag = 309;
        public const int BuffScytheWhipTag = 310;
        public const int BuffFlameWhipTag = 313;
        public const int BuffThornWhipTag = 315;
        public const int BuffRainbowWhipTag = 316;
        public const int BuffMaceWhipTag = 319;
        public const int BuffHellfire = 323;
        public const int BuffFrostbite = 324;
        public const int BuffBoneWhipTag = 326;
        public const int BuffCoolWhipTag = 340;
        public const int BuffCobWhipTag = 357;
        public const int BuffCorruptWhipTag = 358;
        public const int BuffCrimsonWhipTag = 359;
        public const int BuffMeteorWhipTag = 360;
        public const int BuffFlowerWhipTag = 361;
        public const int BuffEelWhipTag = 362;
        public const int BuffConstellationWhipTag = 363;
        public const int BuffMoonLordWhipTag = 364;
        public const int BuffFlowerWhipProc = 367;
        public const int BuffMoonLordWhipProc = 368;
        public const int BuffMeteorWhipProc = 369;

        public const int ItemCursedFlames = 519;
        public const int ItemGoldenShower = 1336;
        public const int ItemBetsysWrath = 3870;

        public const int AmmoCursedArrow = 545;
        public const int AmmoCursedBullet = 546;
        public const int AmmoIchorArrow = 1334;
        public const int AmmoIchorBullet = 1335;
        public const int AmmoVenomArrow = 1341;
        public const int AmmoVenomBullet = 1342;
        public const int AmmoCursedDart = 3010;
        public const int AmmoIchorDart = 3011;

        public const int MaskIchor = 1;
        public const int MaskBetsy = 2;
        public const int MaskCursed = 4;
        public const int MaskVenom = 8;
        public const int MaskAll = MaskIchor | MaskBetsy | MaskCursed | MaskVenom;
        public const int DefaultTargetMask = MaskIchor | MaskBetsy | MaskCursed;

        public static readonly int[] SelectableTargetBuffIds =
        {
            BuffAuto,
            BuffIchor,
            BuffBetsysCurse,
            BuffCursedInferno
        };

        public static readonly int[] MultiSelectBuffIds =
        {
            BuffIchor,
            BuffBetsysCurse,
            BuffCursedInferno,
            BuffVenom
        };

        private static readonly Dictionary<int, BossDebuffDefinition> Debuffs = BuildDebuffs();
        private static readonly Dictionary<int, OffhandWeaponRule> OffhandWeapons = BuildOffhandWeapons();
        private static readonly Dictionary<int, int> DebuffByAmmoItemId = BuildDebuffAmmoMap();

        private static Dictionary<int, BossDebuffDefinition> BuildDebuffs()
        {
            var map = new Dictionary<int, BossDebuffDefinition>();
            Add(map, new BossDebuffDefinition(BuffBetsysCurse, "双足翼龙诅咒", "-40防", BossDebuffCategory.DefenseShred, 10f, 100, true));
            Add(map, new BossDebuffDefinition(BuffIchor, "灵液", "-15防", BossDebuffCategory.DefenseShred, 10f, 95, true));
            Add(map, new BossDebuffDefinition(BuffCursedInferno, "咒火", "24/s", BossDebuffCategory.DamageOverTime, 7f, 85, true));
            Add(map, new BossDebuffDefinition(BuffOiled, "涂油", "火易伤", BossDebuffCategory.DamageOverTime, 8f, 80, false));
            Add(map, new BossDebuffDefinition(BuffDaybreak, "破晓", "破晓", BossDebuffCategory.DamageOverTime, 5f, 78, false));
            Add(map, new BossDebuffDefinition(BuffVenom, "毒液", "30/s", BossDebuffCategory.DamageOverTime, 10f, 75, true));
            Add(map, new BossDebuffDefinition(BuffFrostbite, "冻伤", "25/s", BossDebuffCategory.DamageOverTime, 10f, 72, false));
            Add(map, new BossDebuffDefinition(BuffHellfire, "狱炎", "15/s", BossDebuffCategory.DamageOverTime, 8f, 70, false));
            Add(map, new BossDebuffDefinition(BuffShadowFlame, "暗影焰", "15/s", BossDebuffCategory.DamageOverTime, 6f, 68, false));
            Add(map, new BossDebuffDefinition(BuffCelled, "星尘细胞", "细胞", BossDebuffCategory.DamageOverTime, 6f, 65, false));
            Add(map, new BossDebuffDefinition(BuffPenetrated, "贯穿", "标枪", BossDebuffCategory.DamageOverTime, 15f, 60, false));
            Add(map, new BossDebuffDefinition(BuffFrostburn, "霜冻", "8/s", BossDebuffCategory.DamageOverTime, 8f, 55, false));
            Add(map, new BossDebuffDefinition(BuffOnFire, "着火", "4/s", BossDebuffCategory.DamageOverTime, 6f, 50, false));

            Add(map, new BossDebuffDefinition(BuffRainbowWhipTag, "万花筒标记", "鞭标", BossDebuffCategory.WhipTag, 4f, 90, false));
            Add(map, new BossDebuffDefinition(BuffMaceWhipTag, "晨星标记", "鞭标", BossDebuffCategory.WhipTag, 4f, 89, false));
            Add(map, new BossDebuffDefinition(BuffCoolWhipTag, "冷鞭标记", "鞭标", BossDebuffCategory.WhipTag, 4f, 88, false));
            Add(map, new BossDebuffDefinition(BuffScytheWhipTag, "暗黑收割标记", "鞭标", BossDebuffCategory.WhipTag, 4f, 87, false));
            Add(map, new BossDebuffDefinition(BuffSwordWhipTag, "迪朗达尔标记", "鞭标", BossDebuffCategory.WhipTag, 4f, 86, false));
            Add(map, new BossDebuffDefinition(BuffFlameWhipTag, "鞭炮标记", "鞭标", BossDebuffCategory.WhipTag, 4f, 85, false));
            Add(map, new BossDebuffDefinition(BuffBoneWhipTag, "骨鞭标记", "鞭标", BossDebuffCategory.WhipTag, 4f, 84, false));
            Add(map, new BossDebuffDefinition(BuffThornWhipTag, "荆棘标记", "鞭标", BossDebuffCategory.WhipTag, 4f, 83, false));
            Add(map, new BossDebuffDefinition(BuffLeatherWhipTag, "皮鞭标记", "鞭标", BossDebuffCategory.WhipTag, 4f, 82, false));
            Add(map, new BossDebuffDefinition(BuffMoonLordWhipTag, "月总鞭标记", "鞭标", BossDebuffCategory.WhipTag, 4f, 92, false));
            Add(map, new BossDebuffDefinition(BuffConstellationWhipTag, "星尘鞭标记", "鞭标", BossDebuffCategory.WhipTag, 4f, 91, false));
            Add(map, new BossDebuffDefinition(BuffEelWhipTag, "电鳗鞭标记", "鞭标", BossDebuffCategory.WhipTag, 4f, 89, false));
            Add(map, new BossDebuffDefinition(BuffFlowerWhipTag, "花鞭标记", "鞭标", BossDebuffCategory.WhipTag, 4f, 87, false));
            Add(map, new BossDebuffDefinition(BuffMeteorWhipTag, "流星鞭标记", "鞭标", BossDebuffCategory.WhipTag, 4f, 84, false));
            Add(map, new BossDebuffDefinition(BuffCrimsonWhipTag, "猩红鞭标记", "鞭标", BossDebuffCategory.WhipTag, 4f, 83, false));
            Add(map, new BossDebuffDefinition(BuffCorruptWhipTag, "腐化鞭标记", "鞭标", BossDebuffCategory.WhipTag, 4f, 83, false));
            Add(map, new BossDebuffDefinition(BuffCobWhipTag, "蛛网鞭标记", "鞭标", BossDebuffCategory.WhipTag, 4f, 81, false));
            Add(map, new BossDebuffDefinition(BuffMoonLordWhipProc, "月总鞭蓄能", "鞭标", BossDebuffCategory.WhipTag, 4f, 80, false));
            Add(map, new BossDebuffDefinition(BuffFlowerWhipProc, "花鞭蓄能", "鞭标", BossDebuffCategory.WhipTag, 4f, 79, false));
            Add(map, new BossDebuffDefinition(BuffMeteorWhipProc, "流星鞭蓄能", "鞭标", BossDebuffCategory.WhipTag, 4f, 78, false));
            return map;
        }

        private static Dictionary<int, OffhandWeaponRule> BuildOffhandWeapons()
        {
            var map = new Dictionary<int, OffhandWeaponRule>();
            map[ItemBetsysWrath] = new OffhandWeaponRule(ItemBetsysWrath, "双足翼龙怒气", BuffBetsysCurse, 100);
            map[ItemGoldenShower] = new OffhandWeaponRule(ItemGoldenShower, "黄金雨", BuffIchor, 90);
            map[ItemCursedFlames] = new OffhandWeaponRule(ItemCursedFlames, "诅咒焰", BuffCursedInferno, 80);
            return map;
        }

        private static Dictionary<int, int> BuildDebuffAmmoMap()
        {
            var map = new Dictionary<int, int>();
            map[AmmoIchorBullet] = BuffIchor;
            map[AmmoIchorArrow] = BuffIchor;
            map[AmmoIchorDart] = BuffIchor;
            map[AmmoCursedBullet] = BuffCursedInferno;
            map[AmmoCursedArrow] = BuffCursedInferno;
            map[AmmoCursedDart] = BuffCursedInferno;
            map[AmmoVenomBullet] = BuffVenom;
            map[AmmoVenomArrow] = BuffVenom;
            return map;
        }

        private static void Add(Dictionary<int, BossDebuffDefinition> map, BossDebuffDefinition def)
        {
            map[def.BuffId] = def;
        }

        public static bool TryGetDebuff(int buffId, out BossDebuffDefinition definition)
        {
            return Debuffs.TryGetValue(buffId, out definition);
        }

        public static bool TryGetOffhandWeapon(int itemId, out OffhandWeaponRule rule)
        {
            return OffhandWeapons.TryGetValue(itemId, out rule);
        }

        public static bool TryGetDebuffForAmmo(int ammoItemId, out int buffId)
        {
            return DebuffByAmmoItemId.TryGetValue(ammoItemId, out buffId);
        }

        public static int BuffIdToMaskBit(int buffId)
        {
            switch (buffId)
            {
                case BuffIchor: return MaskIchor;
                case BuffBetsysCurse: return MaskBetsy;
                case BuffCursedInferno: return MaskCursed;
                case BuffVenom: return MaskVenom;
                default: return 0;
            }
        }

        public static int NormalizeTargetMask(int mask)
        {
            int clean = mask & MaskAll;
            return clean == 0 ? MaskIchor : clean;
        }

        public static int MaskFromLegacyBuffId(int legacyBuffId)
        {
            switch (legacyBuffId)
            {
                case BuffIchor: return MaskIchor;
                case BuffBetsysCurse: return MaskBetsy;
                case BuffCursedInferno: return MaskCursed;
                case BuffVenom: return MaskVenom;
                default: return DefaultTargetMask;
            }
        }

        public static bool IsBuffSelectedInMask(int mask, int buffId)
        {
            int bit = BuffIdToMaskBit(buffId);
            return bit != 0 && (NormalizeTargetMask(mask) & bit) != 0;
        }

        public static int ToggleMaskBit(int mask, int buffId)
        {
            int bit = BuffIdToMaskBit(buffId);
            if (bit == 0) return NormalizeTargetMask(mask);
            int current = NormalizeTargetMask(mask);
            int next = current ^ bit;
            return next == 0 ? current : next;
        }

        public static int NormalizeTargetBuffId(int buffId)
        {
            if (buffId == BuffIchor || buffId == BuffBetsysCurse || buffId == BuffCursedInferno || buffId == BuffVenom)
            {
                return buffId;
            }
            return BuffAuto;
        }

        public static int ResolveTargetBuffId(int configuredBuffId, int detectedWeaponItemId)
        {
            int normalized = NormalizeTargetBuffId(configuredBuffId);
            if (normalized != BuffAuto) return normalized;

            OffhandWeaponRule rule;
            if (TryGetOffhandWeapon(detectedWeaponItemId, out rule))
            {
                return rule.PrimaryBuffId;
            }
            return BuffIchor;
        }

        public static string GetTargetBuffDisplayName(int buffId)
        {
            switch (buffId)
            {
                case BuffAuto: return "自动匹配";
                case BuffIchor: return "灵液";
                case BuffBetsysCurse: return "双足翼龙诅咒";
                case BuffCursedInferno: return "咒火";
                case BuffVenom: return "毒液";
                default:
                    BossDebuffDefinition def;
                    return TryGetDebuff(buffId, out def) ? def.ShortName : "灵液";
            }
        }

        public static bool ShouldTriggerAutoRefresh(
            bool hasEligibleTarget,
            bool targetImmune,
            int remainingTicks,
            int thresholdSeconds)
        {
            if (!hasEligibleTarget || targetImmune) return false;
            int clampedThreshold = WeaponStatsPreferences.ClampOffhandThresholdSeconds(thresholdSeconds);
            return remainingTicks <= clampedThreshold * 60;
        }
    }
}
