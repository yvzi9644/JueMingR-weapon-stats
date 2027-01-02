using System;
using System.Reflection;
using HarmonyLib;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.UI;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeSocialEquipmentChecks
    {
        private static int chestReads;
        private static void CountChest(int slot) { if (slot == 11) chestReads++; }
        private static int resolutions, grants;
        private static void CountResolution() { resolutions++; }
        private static void CountGrant() { grants++; }

        // With an empty vanity chest, ApplyArmorSoundAndDustChanges reads
        // slot 11 once per update. Subtract that native baseline below.
        internal static void Run(object context)
        {
            object owner = Get(context, "CombatExperiments");
            var hooks = Get(owner, "SocialEquipment");
            Require((bool)Get(hooks, "Ready"), "equipment hooks installed: " + GetOptional(hooks, "Error"));
            NativeCombatLiveContextChecks.InitializeMount();
            NativeCombatWorkerAssetChecks.Initialize();
            if (ArmorSetBonuses.All.Count == 0) ArmorSetBonuses.Initialize();
            ArmorSetBonuses.BuildLookup();
            Player original = Main.LocalPlayer;
            Player[] roster = (Player[])Main.player.Clone();
            var wingStats = ArmorIDs.Wing.Sets.Stats;
            var originalArmor = original.armor;
            var loadouts = original.Loadouts;
            var visibility = original.hideVisibleAccessory;
            bool extraAccessory = original.extraAccessory;
            int beard = original.beardGrowthTimer, guardians = original.ownedProjectileCounts[623];
            int mode = Main.GameMode, network = Main.netMode;
            var hover = Main.HoverItem;
            string name = Main.hoverItemName;
            var probe = new Harmony("JueMingR.Tests.SocialEquipment");
            var target = AccessTools.Method(typeof(Player), nameof(Player.GetEffectiveArmor),
                new[] { typeof(int), typeof(int?).MakeByRefType() });
            try
            {
                Terraria.Initializers.WingStatsInitializer.Load();
                probe.Patch(target, prefix: new HarmonyMethod(typeof(NativeSocialEquipmentChecks), nameof(CountChest)));
                Main.GameMode = 0;
                var p = SocialPlayer();
                p.armor[13].SetDefaults(ItemID.CelestialStone);
                p.armor[13].Prefix(PrefixID.Warding);
                Item stone = p.armor[13];
                SampleWindow(p, 0, 0);
                ItemSlot.MouseHover(p.armor, 11, 13);
                Require(Main.HoverItem.social, "locked native hover remains social");
                NativeCombatExperimentHotkeyChecks.Reveal(context);
                Enable(context, true);
                SampleWindow(p, 64, 8);
                Require(ReferenceEquals(p.armor[13], stone) && stone.prefix == PrefixID.Warding && p.armor[3].IsAir,
                    "warding celestial stone stays in its real slot");
                ItemSlot.MouseHover(p.armor, 11, 13);
                Require(!Main.HoverItem.social && Main.HoverItem.prefix == PrefixID.Warding, "effective hover keeps prefix without social warning");
                p.armor[14].SetDefaults(ItemID.ManaFlower);
                p.armor[15].SetDefaults(ItemID.FishingBobber);
                p.armor[16].SetDefaults(5104);
                p.armor[17].SetDefaults(576);
                p.beardGrowthTimer = 300;
                Apply(p);
                Require(p.manaFlower && Math.Abs(p.manaCost - 0.92f) < 0.0001f && p.fishingSkill == 10 &&
                    p.overrideFishingBobber == 986, "functional flags reach native aggregation and social bobber visual");
                Require(p.beardGrowthTimer == 300 && p.armor[16].type == 5104 && p.armor[17].type == 576,
                    "social equipment never becomes an item transformation source");
                p.armor[3].SetDefaults(ItemID.CelestialStone);
                Apply(p);
                ItemSlot.MouseHover(p.armor, 11, 13);
                Require(p.statDefense == 4 && Main.HoverItem.social, "duplicate social accessory and prefix rejected together");
                // Vanilla client information sharing reads .active on all
                // 255 entries without checking for missing Player instances.
                for (int i = 0; i < Main.maxPlayers; i++)
                    if (Main.player[i] == null) Main.player[i] = new Player { whoAmI = i };
                Main.netMode = 1;
                p.armor[3].TurnToAir();
                Apply(p);
                Require(p.statDefense == 8, "native client path retains local effects without server emulation");
                Main.netMode = network;
                foreach (int who in new[] { Main.myPlayer, 1 })
                {
                    var other = new Player { whoAmI = who, active = true };
                    other.armor[13].SetDefaults(ItemID.CelestialStone);
                    SampleWindow(other, 0, 0);
                    ItemSlot.MouseHover(other.armor, 11, 13);
                    Require(Main.HoverItem.social, "other inventory hover is unchanged");
                }
                CheckAccessorySources();
                CheckBonuses(context);
                RestoreEquipment();
                Enable(context, true);
                CheckConsumers(context);
                Enable(context, false);
                CheckLoadouts(context, hooks.GetType());
                NativeArmorSetChecks.Run(context);
                NativeArmorWearChecks.Run(context);
                Require((bool)Get(hooks, "Ready"), "equipment still operational: " + GetOptional(hooks, "Error"));
            }
            finally
            {
                probe.Unpatch(target, HarmonyPatchType.All, probe.Id);
                ArmorIDs.Wing.Sets.Stats = wingStats;
                Array.Copy(roster, Main.player, roster.Length);
                RestoreEquipment();
                Main.GameMode = mode;
                Main.netMode = network;
                Main.HoverItem = hover;
                Main.hoverItemName = name;
            }
            Console.WriteLine("PASS social equipment: native updates, eight combinations, shared and independent pieces, sets, tooltip, identity and read bounds.");

            void RestoreEquipment()
            {
                original.armor = originalArmor;
                original.Loadouts = loadouts;
                original.hideVisibleAccessory = visibility;
                original.extraAccessory = extraAccessory;
                original.beardGrowthTimer = beard;
                original.ownedProjectileCounts[623] = guardians;
            }
        }

        private static void Enable(object context, bool enabled)
        {
            object owner = Get(context, "CombatExperiments");
            NativeQuickItemChecks.Until(() => { Call(owner, "Poll"); return (bool)Call(owner, "CanConfigure", 3); });
            Call(owner, "Set", 3, enabled);
            NativeQuickItemChecks.Until(() => { Call(owner, "Poll"); return (bool)Get(owner, "EquipmentEnabled") == enabled; });
        }

        private static void CheckLoadouts(object context, Type hooks)
        {
            var owner = Get(context, "CombatExperiments");
            var p = Main.LocalPlayer;
            int index = p.CurrentLoadoutIndex;
            var armor = p.armor;
            var groups = p.Loadouts;
            var hide = p.hideVisibleAccessory;
            bool extra = p.extraAccessory;
            var velocity = p.velocity;
            bool hideMerman = p.hideMerman;
            var probe = new Harmony("JueMingR.Tests.LoadoutSources");
            var resolve = AccessTools.Method(hooks, "Resolve");
            var grant = AccessTools.Method(typeof(Player), "GrantPrefixBenefits", new[] { typeof(Item) });
            try
            {
                probe.Patch(resolve, prefix: new HarmonyMethod(typeof(NativeSocialEquipmentChecks), nameof(CountResolution)));
                probe.Patch(grant, prefix: new HarmonyMethod(typeof(NativeSocialEquipmentChecks), nameof(CountGrant)));
                SocialPlayer();
                p.CurrentLoadoutIndex = 1;
                foreach (var group in new[] { p.armor, p.Loadouts[0].Armor, p.Loadouts[2].Armor })
                {
                    group[0].SetDefaults(ItemID.CopperHelmet);
                    group[10].SetDefaults(ItemID.CopperHelmet);
                    group[11].SetDefaults(ItemID.IronChainmail);
                    group[3].SetDefaults(ItemID.WarriorEmblem);
                    group[3].Prefix(PrefixID.Warding);
                    group[13].SetDefaults(ItemID.ManaFlower);
                    group[13].Prefix(PrefixID.Warding);
                }
                for (int mask = 0; mask < 8; mask++)
                {
                    bool social = (mask & 1) != 0, matching = (mask & 2) != 0, all = (mask & 4) != 0;
                    Toggle(3, social); Toggle(4, matching); Toggle(5, all);
                    int n = all ? 3 : 1;
                    int defense = (1 + (matching ? 1 : 0)) * p.armor[0].defense +
                        (matching || social ? p.armor[11].defense : 0) + (social ? 8 : 4);
                    // Count actual native prefix applications separately from
                    // logical source resolutions and the vanilla chest reads.
                    // Every non-primary participating column adds a set query.
                    int columns = n * (matching || social ? 2 : 1);
                    int slots = mask == 0 ? 0 : n * (social ? 20 : matching ? 13 : 10);
                    resolutions = grants = 0;
                    for (int i = 0; i < 32; i++) Apply(p);
                    Require(p.statDefense == defense * n && Math.Abs(p.meleeDamage - 1f - 0.15f * n) < 0.0001f &&
                        p.manaFlower == social && Math.Abs(p.manaCost - (social ? 0.92f : 1f)) < 0.0001f,
                        "equipment mask " + mask + ": defense " + p.statDefense + "/" + defense * n +
                        ", damage " + p.meleeDamage + ", mana " + p.manaCost);
                    Require(resolutions == 32 * (slots + 3 * (columns - 1)) && grants == 32 * n * (social ? 2 : 1),
                        "equipment mask " + mask + ": source resolutions " + resolutions + ", prefix grants " + grants);
                }
                CheckTriggers(p);
                SocialPlayer();
                p.velocity.Y = 1f;
                p.armor[13].SetDefaults(ItemID.FairyWings);
                p.Loadouts[0].Armor[3].SetDefaults(ItemID.DemonWings);
                p.Loadouts[2].Armor[3].SetDefaults(ItemID.FrozenWings);
                p.Loadouts[2].Armor[4].SetDefaults(ItemID.RocketBoots);
                p.Loadouts[2].Armor[5].SetDefaults(ItemID.NeptunesShell);
                Apply(p);
                Require(p.wingsLogic == p.armor[13].wingSlot && p.wingTimeMax == p.GetWingStats(p.wingsLogic).FlyTime &&
                    p.wings == p.wingsLogic && p.rocketBoots == 1 && p.vanityRocketBoots == 0 && p.hideMerman,
                    "active social flight outranks other groups and extra boots and shells have no visuals");
                p.armor[13].TurnToAir();
                p.hideMerman = false;
                p.armor[3].SetDefaults(ItemID.NeptunesShell);
                Apply(p);
                Require(p.wings == 0 && p.wingsLogic == p.Loadouts[0].Armor[3].wingSlot &&
                    p.wingTimeMax == p.GetWingStats(p.wingsLogic).FlyTime && !p.hideMerman,
                    "first alternative takes over airborne flight without leaking visuals or hiding the current shell");
                SocialPlayer();
                var donor = p.Loadouts[2].Armor[3];
                donor.SetDefaults(ItemID.WarriorEmblem);
                donor.Prefix(PrefixID.Warding);
                donor.favorited = true;
                grants = 0;
                for (int i = 0; i < 32; i++) Apply(p);
                Require(grants == 32 && p.statDefense == 4 && Math.Abs(p.meleeDamage - 1.15f) < 0.0001f &&
                    p.armor[3].IsAir && p.Loadouts[0].Armor[3].IsAir && ReferenceEquals(p.GetEffectiveArmor(3), donor),
                    "one favorite grants once across three views without filling either empty slot");
                donor.favorited = false;
                Apply(p);
                Require(p.statDefense == 4 && p.GetEffectiveArmor(3).IsAir, "independent donor still counts after unsharing");
                Toggle(5, false);
                Apply(p);
                Require(p.statDefense == 0 && Math.Abs(p.meleeDamage - 1f) < 0.0001f,
                    "disabling loadouts withdraws the independent donor");
                donor.favorited = true;
                Apply(p);
                Require(p.statDefense == 4 && ReferenceEquals(p.GetEffectiveArmor(3), donor),
                    "native shared item remains effective with loadouts disabled");
            }
            finally
            {
                probe.Unpatch(resolve, HarmonyPatchType.All, probe.Id);
                probe.Unpatch(grant, HarmonyPatchType.All, probe.Id);
                p.armor = armor; p.Loadouts = groups; p.CurrentLoadoutIndex = index;
                p.hideVisibleAccessory = hide; p.extraAccessory = extra;
                p.velocity = velocity; p.hideMerman = hideMerman;
                Toggle(3, false); Toggle(4, false); Toggle(5, false);
            }

            void Toggle(int field, bool on)
            {
                if ((bool)Call(owner, "IsEnabled", field) == on) return;
                NativeQuickItemChecks.Until(() => { Call(owner, "Poll"); return (bool)Call(owner, "CanConfigure", field); });
                Call(owner, "Set", field, on);
                NativeQuickItemChecks.Until(() => { Call(owner, "Poll"); return (bool)Call(owner, "IsEnabled", field) == on; });
            }
        }

        private static Player SocialPlayer()
        {
            // Keep the body registered by the live session. A replacement
            // object with the same whoAmI is intentionally ineligible.
            var p = Main.LocalPlayer;
            var fresh = new Player();
            p.armor = fresh.armor;
            p.Loadouts = fresh.Loadouts;
            p.hideVisibleAccessory = fresh.hideVisibleAccessory;
            p.extraAccessory = false;
            p.solarCounter = 0;
            return p;
        }

        private static void Apply(Player p, bool existingGuardian = false)
        {
            p.ResetEffects();
            // ResetProjectileCaches clears the count in ResetEffects. The
            // native update repopulates it before evaluating the set.
            if (existingGuardian) p.ownedProjectileCounts[623] = 1;
            p.setSolar = false; // Player.Update clears this outside ResetEffects.
            p.UpdateEquips(p.whoAmI);
            p.UpdateArmorSets(p.whoAmI);
        }

        private static void SampleWindow(Player p, int reads, int defense)
        {
            chestReads = 0;
            for (int i = 0; i < 32; i++) Apply(p);
            int extraReads = chestReads - 32;
            Require(p.statDefense == defense && extraReads == reads,
                "32 native updates: defense " + p.statDefense + "/" + defense + " extra social chest reads " + extraReads + "/" + reads);
        }

        private static void CheckAccessorySources()
        {
            var p = SocialPlayer();
            p.extraAccessory = true;
            p.armor[18].SetDefaults(ItemID.CelestialStone);
            p.armor[19].SetDefaults(ItemID.FishingBobber);
            p.armor[13].SetDefaults(ItemID.ManaFlower);
            p.armor[13].expertOnly = true;
            Apply(p);
            Require(!p.manaFlower && p.statDefense == 0 && p.fishingSkill == 0, "classic excludes expert items and extra slots");
            Main.GameMode = 1;
            Apply(p);
            Require(p.manaFlower && p.statDefense == 4 && p.fishingSkill == 0, "expert unlocked slot only");
            Main.GameMode = 2;
            p.extraAccessory = false;
            Apply(p);
            Require(p.statDefense == 0 && p.fishingSkill == 10, "master does not bypass demon heart");
            Main.GameMode = 0;
            p = SocialPlayer();
            var shared = p.Loadouts[1].Armor[13];
            shared.SetDefaults(ItemID.CelestialStone);
            shared.favorited = true;
            Apply(p);
            Require(p.statDefense == 4 && p.armor[13].IsAir && ReferenceEquals(p.GetEffectiveArmor(13), shared),
                "native shared favorite can grant a benefit without moving");
            shared.favorited = false;
            Apply(p);
            Require(p.statDefense == 0, "unfavorite invalidates on next update");
            p.armor[3].SetDefaults(ItemID.DemonWings);
            p.armor[13].SetDefaults(ItemID.FairyWings);
            p.armor[14].SetDefaults(977);
            p.hideVisibleAccessory[3] = true;
            Apply(p);
            Require(p.wingsLogic == p.armor[3].wingSlot && p.wings == p.armor[13].wingSlot &&
                p.hideVisibleAccessory[3] && p.dashType == 1, "functional flight, social appearance and social dash");
            p.armor[3].TurnToAir();
            p.armor[4].SetDefaults(3097);
            Apply(p);
            Require(p.wingsLogic == p.armor[13].wingSlot && p.dashType == 2, "functional shield dash wins and social flight activates");
        }

        private static void EquipSet(Player p, int slot, int first)
        {
            for (int i = 0; i < 3; i++) p.armor[slot + i].SetDefaults(first + i);
        }

        private static void CheckBonuses(object context)
        {
            var p = SocialPlayer();
            EquipSet(p, 0, 727);
            EquipSet(p, 10, 733);
            int defense = 0;
            for (int i = 0; i < 3; i++) defense += p.armor[i].defense + p.armor[10 + i].defense;
            Apply(p);
            Require(p.statDefense == defense + 2, "different wood sets share a method but each gives one defense");
            p = SocialPlayer();
            p.armor[0].SetDefaults(2367);
            p.armor[11].SetDefaults(2368);
            p.armor[12].SetDefaults(2369);
            Apply(p);
            Require(p.fishingSkill == 15 && !p.anglerSetSpawnReduction, "no mixed-column set completion");
            p.armor[0].TurnToAir();
            p.armor[10].SetDefaults(2367);
            Apply(p);
            Require(p.fishingSkill == 15 && p.anglerSetSpawnReduction, "social angler set and pieces");
            p = SocialPlayer();
            p.armor[1].SetDefaults(1283);
            p.armor[11].SetDefaults(1282);
            p.armor[10].SetDefaults(238);
            Apply(p);
            var gem = new Projectile.GemStaffFeatures { Bits = (float)Call(p, "PackGemStaffFeatures", 121) };
            Require(gem.AoeExplosion && gem.Homing && gem.RepeatsGem, "native projectile keeps both functional and social robe bits");
            p = SocialPlayer();
            EquipSet(p, 0, 2757);
            EquipSet(p, 10, 1548);
            Apply(p);
            Require(p.setVortex && !p.shroomiteStealth, "functional vortex keeps its shared stealth state");
            p = SocialPlayer();
            EquipSet(p, 0, 2763);
            EquipSet(p, 10, 2763);
            Apply(p);
            Require(p.solarCounter == 1, "identical solar set advances only once");
            p = SocialPlayer();
            EquipSet(p, 0, 2763);
            EquipSet(p, 10, 3381);
            Apply(p, existingGuardian: true);
            Require(p.setStardust && p.setSolar && p.solarCounter == 1 && p.FindBuffIndex(187) >= 0,
                "solar charge and stardust survive the common cleanup");
            Enable(context, false);
            Apply(p);
            Require(!p.setStardust && p.setSolar && p.solarCounter == 2 && p.FindBuffIndex(187) < 0,
                "vanilla cleanup drops only the disabled set");
            p.armor[13].SetDefaults(ItemID.CelestialStone);
            ItemSlot.MouseHover(p.armor, 11, 13);
            Require(Main.HoverItem.social, "native warning restored");
            p = SocialPlayer();
            p.armor[13].SetDefaults(ItemID.CelestialStone);
            SampleWindow(p, 0, 0);
        }
    }
}
