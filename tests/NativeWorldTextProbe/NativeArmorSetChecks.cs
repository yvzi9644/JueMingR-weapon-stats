using System;
using HarmonyLib;
using Terraria;
using Terraria.DataStructures;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeArmorSetChecks
    {
        private static int queries, solar, guardian;
        private static void Query() { queries++; }
        private static void Solar() { solar++; }
        private static void Guardian() { guardian++; }

        internal static void Run(object context)
        {
            var p = Main.LocalPlayer;
            var owner = Get(context, "CombatExperiments");
            var armor = p.armor; var loadouts = p.Loadouts; var hide = p.hideVisibleAccessory; var dye = p.dye;
            int index = p.CurrentLoadoutIndex, cooldown = p.nebulaCD, charge = p.solarCounter;
            int existing = p.ownedProjectileCounts[623];
            bool accessories = Enabled(3), duplicates = Enabled(4), all = Enabled(5);
            var probe = new Harmony("JueMingR.Tests.ArmorSetCounts");
            var query = AccessTools.Method(typeof(ArmorSetBonuses), nameof(ArmorSetBonuses.GetCompleteSet));
            var shield = AccessTools.Method(typeof(Player), nameof(Player.ApplySetBonus_Solar));
            var stardust = AccessTools.Method(typeof(Player), nameof(Player.ApplySetBonus_Stardust));
            try
            {
                probe.Patch(query, prefix: new HarmonyMethod(typeof(NativeArmorSetChecks), nameof(Query)));
                probe.Patch(shield, prefix: new HarmonyMethod(typeof(NativeArmorSetChecks), nameof(Solar)));
                probe.Patch(stardust, prefix: new HarmonyMethod(typeof(NativeArmorSetChecks), nameof(Guardian)));
                Toggle(3, false); Toggle(4, true); Toggle(5, true);
                Fresh(p);
                Fill(p, 727);
                Apply(p);
                int one = p.armor[0].defense + p.armor[1].defense + p.armor[2].defense;
                Require(p.statDefense == (one + 1) * 6, "six independent wood sets and all eighteen pieces");
                Toggle(3, true); Toggle(4, false);
                Apply(p);
                Require(p.statDefense == (one + 1) * 3 && p.armor[10].type == 727,
                    "turning off duplicate armor filters only identical social pieces and sets");
                Toggle(3, false);
                CheckSharing(p);
                Toggle(4, true);
                CheckState(p);
                Toggle(3, true);
                CheckPriority(p);
                Toggle(3, false); Toggle(4, false); Toggle(5, false);
                Fresh(p);
                Window(p, 1, 0, 0);
            }
            finally
            {
                probe.Unpatch(query, HarmonyPatchType.All, probe.Id);
                probe.Unpatch(shield, HarmonyPatchType.All, probe.Id);
                probe.Unpatch(stardust, HarmonyPatchType.All, probe.Id);
                p.armor = armor; p.Loadouts = loadouts; p.hideVisibleAccessory = hide; p.dye = dye;
                p.CurrentLoadoutIndex = index; p.nebulaCD = cooldown; p.solarCounter = charge;
                p.ownedProjectileCounts[623] = existing;
                Toggle(3, accessories); Toggle(4, duplicates); Toggle(5, all);
            }

            bool Enabled(int field) => (bool)Call(owner, "IsEnabled", field);
            void Toggle(int field, bool on)
            {
                if (Enabled(field) == on) return;
                NativeQuickItemChecks.Until(() => { Call(owner, "Poll"); return (bool)Call(owner, "CanConfigure", field); });
                Call(owner, "Set", field, on);
                NativeQuickItemChecks.Until(() => { Call(owner, "Poll"); return Enabled(field) == on; });
            }
        }

        private static void CheckSharing(Player p)
        {
            Fresh(p);
            Equip(p.armor, 0, 727, 728, 729);
            for (int i = 0; i < 3; i++) p.armor[i].favorited = true;
            Apply(p);
            int one = p.armor[0].defense + p.armor[1].defense + p.armor[2].defense;
            Require(p.statDefense == one + 1, "full sharing grants pieces and set only once");
            p.Loadouts[0].Armor[0].SetDefaults(727);
            p.Loadouts[2].Armor[0].SetDefaults(727);
            Apply(p);
            Require(p.statDefense == one + 2 * p.armor[0].defense + 1, "three separate helmets share one set bonus");
            p.armor[1].favorited = false;
            p.armor[0].TurnToAir();
            Apply(p);
            Require(p.statDefense == one + p.Loadouts[0].Armor[0].defense, "lost sharing cannot splice incomplete columns");

            Fresh(p);
            Equip(p.armor, 0, 238, 1282, 729);
            p.armor[2].favorited = true;
            Equip(p.Loadouts[0].Armor, 0, 238, 1283, 0);
            Equip(p.Loadouts[2].Armor, 0, 2275, 1284, 0);
            Pieces(p);
            int crit = p.magicCrit, mana = p.statManaMax2;
            p.UpdateArmorSets(p.whoAmI);
            var bits = new Projectile.GemStaffFeatures { Bits = (float)Call(p, "PackGemStaffFeatures", 123) };
            Require(p.magicCrit == crit + 20 && p.statManaMax2 == mana + 60 && bits.Homing &&
                bits.AoeExplosion && bits.SwirlTwins && bits.RepeatsGem, "two-piece recipes ignore a shared third slot and merge all robe flags");

            Fresh(p);
            Equip(p.armor, 0, 558, 551, 552);
            p.armor[1].favorited = p.armor[2].favorited = true;
            p.Loadouts[0].Armor[0].SetDefaults(4873);
            p.Loadouts[2].Armor[0].SetDefaults(4873);
            Pieces(p);
            int minions = p.maxMinions;
            p.UpdateArmorSets(p.whoAmI);
            Require(p.onHitDodge && p.maxMinions == minions + 2, "shared hallowed pieces qualify different bonuses, summoner counted once");

            Fresh(p);
            Equip(p.armor, 0, 88, 410, 411);
            Equip(p.Loadouts[0].Armor, 0, 88, 410, 411);
            Pieces(p);
            float speed = p.pickSpeed;
            p.UpdateArmorSets(p.whoAmI);
            Require(Math.Abs(p.pickSpeed - speed + 0.2f) < 0.0001f, "independent miner sets stack the speed bonus");
        }

        private static void CheckState(Player p)
        {
            Fresh(p);
            Fill(p, 2763);
            Window(p, 6, 1, 0);
            Require(p.solarCounter == 32, "six solar sets advance charge once per update");
            Pieces(p);
            float endurance = p.endurance;
            p.UpdateArmorSets(p.whoAmI);
            Require(Math.Abs(p.endurance - endurance - 0.72f) < 0.0001f, "six independent solar numeric bonuses");
            Fill(p, 3381);
            Window(p, 6, 0, 1);
            Require(p.solarCounter == 0 && p.setStardust && p.FindBuffIndex(187) >= 0, "guardian maintained and solar withdrawn");
            Fill(p, 2760);
            p.nebulaCD = 10;
            Apply(p);
            Require(p.nebulaCD == 9 && p.setNebula && p.FindBuffIndex(187) < 0, "one nebula cooldown and native guardian cleanup");
            Fresh(p);
            Equip(p.armor, 0, 1002, 1004, 1005);
            Equip(p.armor, 10, 5524, 1004, 1005);
            Equip(p.Loadouts[0].Armor, 0, 1001, 1004, 1005);
            Pieces(p);
            int minions = p.maxMinions;
            endurance = p.endurance;
            p.UpdateArmorSets(p.whoAmI);
            Require(p.setChlorophyte && p.FindBuffIndex(60) >= 0 && p.maxMinions == minions + 2 &&
                Math.Abs(p.endurance - endurance - 0.05f) < 0.0001f, "chlorophyte variants retain their independent numeric bonuses");
        }

        private static void CheckPriority(Player p)
        {
            Fresh(p);
            Equip(p.armor, 10, 4982, 4983, 4984);
            Equip(p.Loadouts[2].Armor, 0, 4982, 4983, 4984);
            p.Loadouts[0].Armor[3].SetDefaults(977);
            Apply(p);
            Require(p.dashType == 5, "current social crystal beats another loadout's functional dash");
            p.armor[3].SetDefaults(3097);
            Pieces(p);
            int crit = p.meleeCrit;
            p.UpdateArmorSets(p.whoAmI);
            Require(p.dashType == 2 && p.meleeCrit == crit + 20, "current shield wins without dropping either crystal crit bonus");
            p.armor[3].TurnToAir();
            p.armor[10].TurnToAir();
            Apply(p);
            Require(p.dashType == 1, "lower-numbered functional dash wins after unequipping the current winner");
            Equip(p.armor, 10, 2763, 2764, 2765);
            Apply(p);
            Require(p.setSolar && p.dashType == 1, "an uncharged solar shield does not displace a usable dash");
            Pieces(p);
            p.solarShields = 1;
            p.UpdateArmorSets(p.whoAmI);
            Require(p.dashType == 3, "the charged current solar shield takes priority");

            Fresh(p);
            Equip(p.armor, 10, 1503, 1504, 1505);
            Equip(p.Loadouts[0].Armor, 0, 2189, 1504, 1505);
            Equip(p.Loadouts[2].Armor, 0, 1503, 1504, 1505);
            Equip(p.Loadouts[0].Armor, 10, 2757, 2758, 2759);
            Equip(p.Loadouts[2].Armor, 10, 1548, 1549, 1550);
            Pieces(p);
            float damage = p.magicDamage;
            p.UpdateArmorSets(p.whoAmI);
            Require(p.ghostHeal && !p.ghostHurt && Math.Abs(p.magicDamage - damage + 0.4f) < 0.0001f &&
                p.setVortex && !p.shroomiteStealth, "one healing penalty and first social stealth mode");
            // Use the same two native swaps as TrySwitchingLoadout without
            // the live sound, network and particle notifications.
            p.Loadouts[1].Swap(p); p.Loadouts[0].Swap(p); p.CurrentLoadoutIndex = 0;
            Pieces(p);
            damage = p.magicDamage;
            p.UpdateArmorSets(p.whoAmI);
            Require(!p.ghostHeal && p.ghostHurt && p.magicDamage == damage, "new primary wins without the displaced healing penalty");
            Fresh(p);
            Equip(p.armor, 10, 2199, 2201, 2202);
            Equip(p.Loadouts[0].Armor, 0, 2199, 2200, 2202);
            p.beetleCounter = 0;
            Apply(p);
            Require(p.beetleDefense && !p.beetleOffense && p.beetleCounter == 1, "one beetle mode advances");
        }

        private static void Fresh(Player p)
        {
            var fresh = new Player();
            p.CurrentLoadoutIndex = 1; p.armor = fresh.armor; p.Loadouts = fresh.Loadouts;
            p.hideVisibleAccessory = fresh.hideVisibleAccessory; p.dye = fresh.dye; p.solarCounter = 0;
        }

        private static void Fill(Player p, int head)
        {
            foreach (var column in new[] { p.armor, p.Loadouts[0].Armor, p.Loadouts[2].Armor })
                for (int slot = 0; slot <= 10; slot += 10) Equip(column, slot, head, head + 1, head + 2);
        }

        private static void Equip(Item[] column, int slot, int head, int body, int legs)
        {
            column[slot].SetDefaults(head); column[slot + 1].SetDefaults(body);
            if (legs != 0) column[slot + 2].SetDefaults(legs);
        }

        private static void Pieces(Player p)
        {
            p.ResetEffects();
            p.beetleDefense = p.beetleOffense = p.setSolar = false;
            p.ownedProjectileCounts[623] = 1; // Existing guardian, no projectile spawn.
            p.UpdateEquips(p.whoAmI);
        }

        private static void Apply(Player p) { Pieces(p); p.UpdateArmorSets(p.whoAmI); }

        private static void Window(Player p, int sets, int shields, int guardians)
        {
            queries = solar = guardian = 0;
            for (int i = 0; i < 32; i++) Apply(p);
            Require(queries == sets * 32 && solar == shields * 32 && guardian == guardians * 32,
                "32 native updates, queries " + queries + ", solar " + solar + ", guardian " + guardian);
        }
    }
}
