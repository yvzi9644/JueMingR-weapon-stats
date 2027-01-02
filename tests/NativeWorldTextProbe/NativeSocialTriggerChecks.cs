using System;
using HarmonyLib;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeSocialEquipmentChecks
    {
        private static int sporeCalls, flowerCalls, iceCalls;
        private static Item sporeSource;

        // Count each random chance and its actual item. Suppress only the
        // random world/projectile branch, not the enclosing equipment update.
        private static bool SporeAttempt(Item __0)
        {
            sporeCalls++;
            sporeSource = __0;
            return false;
        }
        private static void FlowerAttempt() { flowerCalls++; }
        private static void IceRefresh(int __0) { if (__0 == BuffID.IceBarrier) iceCalls++; }

        private static void CheckTriggers(Player p)
        {
            int mode = Main.GameMode, life = p.statLife, index = p.CurrentLoadoutIndex;
            int shadow = p.insanityShadowCooldown, gelatin = p.volatileGelatinCounter;
            var dyes = p.dye;
            var velocity = p.velocity;
            var buffs = p.buffType;
            var times = p.buffTime;
            var probe = new Harmony("JueMingR.Tests.LoadoutTriggers");
            var spores = AccessTools.Method(typeof(Player), nameof(Player.SporeSac));
            var flowers = AccessTools.Method(typeof(Player), nameof(Player.DoBootsEffect));
            var ice = AccessTools.Method(typeof(Player), nameof(Player.AddBuff), new[] { typeof(int), typeof(int), typeof(bool) });
            try
            {
                probe.Patch(spores, prefix: new HarmonyMethod(typeof(NativeSocialEquipmentChecks), nameof(SporeAttempt)));
                probe.Patch(flowers, prefix: new HarmonyMethod(typeof(NativeSocialEquipmentChecks), nameof(FlowerAttempt)));
                probe.Patch(ice, prefix: new HarmonyMethod(typeof(NativeSocialEquipmentChecks), nameof(IceRefresh)));
                Main.GameMode = 1;
                SocialPlayer();
                p.CurrentLoadoutIndex = 1;
                var fresh = new Player();
                p.dye = fresh.dye;
                p.buffType = fresh.buffType;
                p.buffTime = fresh.buffTime;
                p.velocity.Y = 1f; // No actual tile placement by flower boots.
                p.statLife = 1;
                foreach (var group in new[] { p.armor, p.Loadouts[0].Armor, p.Loadouts[2].Armor })
                {
                    group[3].SetDefaults(ItemID.VolatileGelatin);
                    group[3].Prefix(PrefixID.Warding);
                    group[4].SetDefaults(ItemID.BoneHelm);
                    group[4].Prefix(PrefixID.Warding);
                    group[5].SetDefaults(ItemID.SporeSac);
                    group[6].SetDefaults(group == p.armor ? ItemID.FlowerBoots : ItemID.FairyBoots);
                    group[7].SetDefaults(group == p.armor ? ItemID.FrozenTurtleShell : ItemID.FrozenShield);
                }
                p.insanityShadowCooldown = 100;
                p.volatileGelatinCounter = 0;
                sporeCalls = flowerCalls = iceCalls = 0;
                for (int n = 0; n < 32; n++) Apply(p);
                int defense = 24 + p.armor[7].defense + 2 * p.Loadouts[0].Armor[7].defense;
                Require(p.volatileGelatinCounter == 32 && p.insanityShadowCooldown == 68 &&
                    sporeCalls == 32 && ReferenceEquals(sporeSource, p.armor[5]) && flowerCalls == 32 && iceCalls == 32 &&
                    p.statDefense == defense && p.noKnockback && p.rocketBoots == 2,
                    "32 expert updates with three trigger sources: " + p.volatileGelatinCounter + "/" +
                    p.insanityShadowCooldown + "/" + sporeCalls + "/" + flowerCalls + "/" + iceCalls + "/" + p.statDefense);

                // Keep the native container swaps but omit network, sound and
                // particle notifications in this isolated CPU probe.
                p.Loadouts[1].Swap(p); p.Loadouts[2].Swap(p); p.CurrentLoadoutIndex = 2;
                Apply(p);
                Require(sporeCalls == 33 && ReferenceEquals(sporeSource, p.armor[5]) &&
                    p.volatileGelatinCounter == 33 && p.insanityShadowCooldown == 67, "switching changes trigger owner without resetting time");
                Clear(p.armor);
                Apply(p);
                Require(sporeCalls == 34 && ReferenceEquals(sporeSource, p.Loadouts[0].Armor[5]) &&
                    p.volatileGelatinCounter == 34 && p.insanityShadowCooldown == 66 && iceCalls == 34 && flowerCalls == 34,
                    "first remaining loadout receives one turn after removing the winner");
                Clear(p.Loadouts[0].Armor); Clear(p.Loadouts[1].Armor);
                Apply(p);
                Require(sporeCalls == 34 && iceCalls == 34 && flowerCalls == 34 &&
                    p.volatileGelatinCounter == 34 && p.insanityShadowCooldown == 66 && p.statDefense == 0,
                    "removing the last trigger stops all extra activation and prefix grants");
            }
            finally
            {
                probe.Unpatch(spores, HarmonyPatchType.All, probe.Id);
                probe.Unpatch(flowers, HarmonyPatchType.All, probe.Id);
                probe.Unpatch(ice, HarmonyPatchType.All, probe.Id);
                sporeSource = null;
                Main.GameMode = mode;
                p.CurrentLoadoutIndex = index; p.dye = dyes; p.velocity = velocity;
                p.statLife = life; p.buffType = buffs; p.buffTime = times;
                p.insanityShadowCooldown = shadow; p.volatileGelatinCounter = gelatin;
            }

            void Clear(Item[] group)
            {
                for (int slot = 3; slot <= 7; slot++) group[slot].TurnToAir();
            }
        }
    }
}
