using System;
using System.Collections.Generic;
using Terraria;
using Terraria.DataStructures;
using Benefits = Terraria.DataStructures.ArmorSetBonuses.Benefits;
using Effect = Terraria.DataStructures.ArmorSetBonus.ArmorSetEffect;

namespace JueMingR.TerrariaHost.Combat
{
    internal sealed partial class SocialEquipment
    {
        // Only required pieces participate in the overlap check. In particular,
        // two hat/robe sets can legitimately share their unrelated leg armor.
        private struct SetGrant
        {
            internal Effect Effect;
            internal Item Head, Body, Legs;

            internal bool Overlaps(SetGrant other) =>
                Head != null && ReferenceEquals(Head, other.Head) ||
                Body != null && ReferenceEquals(Body, other.Body) ||
                Legs != null && ReferenceEquals(Legs, other.Legs);
        }

        // At most two columns in each of three native loadouts. Clear every
        // reference before returning to vanilla's single shared cleanup pass.
        private readonly SetGrant[] grants = new SetGrant[6];

        private static void ApplySet(Player player, ArmorSetBonus primary)
        {
            bool social = Enabled(player) || ArmorEnabled(player);
            bool all = LoadoutsEnabled(player);
            if (!social && !all) return;
            var owner = current;
            int count = 0;
            try
            {
                int active = player.CurrentLoadoutIndex;
                // Vanilla already applied this set, including its priority over
                // dashes in the same column. Never invoke the primary again.
                if (primary != null)
                    owner.grants[count++] = Grant(primary, player.GetEffectiveArmor(0),
                        player.GetEffectiveArmor(1), player.GetEffectiveArmor(2));
                int dashRank = player.dashType == 0 ? int.MaxValue :
                    player.dashType == 3 || player.dashType == 5 ? 0 : DashRank(player);
                if (social) owner.ApplyColumn(player, active, 10, 1, ref count, ref dashRank);
                if (!all) return;
                for (int i = 0; i < player.Loadouts.Length; i++)
                    if (i != active) owner.ApplyColumn(player, i, 0, 2 + i, ref count, ref dashRank);
                if (social)
                    for (int i = 0; i < player.Loadouts.Length; i++)
                        if (i != active) owner.ApplyColumn(player, i, 10, 5 + i, ref count, ref dashRank);
            }
            catch (Exception error) { owner.Disable(error); }
            finally { Array.Clear(owner.grants, 0, count); }
        }

        private static SetGrant Grant(ArmorSetBonus bonus, Item head, Item body, Item legs) => new SetGrant
        {
            Effect = bonus.Effect, Head = bonus.Head == 0 ? null : head,
            Body = bonus.Body == 0 ? null : body, Legs = bonus.Legs == 0 ? null : legs
        };

        private void ApplyColumn(Player player, int loadout, int slot, int rank, ref int count, ref int dashRank)
        {
            var head = Effective(player, loadout, slot);
            var body = Effective(player, loadout, slot + 1);
            var legs = Effective(player, loadout, slot + 2);
            var bonus = ArmorSetBonuses.GetCompleteSet(new ArmorSetBonus.QueryContext
            {
                HeadItem = head?.type ?? 0, BodyItem = body?.type ?? 0, LegItem = legs?.type ?? 0
            });
            if (bonus == null) return;
            var grant = Grant(bonus, head, body, legs);
            var effect = grant.Effect;
            bool repeated = false, leaf = false;
            for (int i = 0; i < count; i++)
            {
                var earlier = grants[i].Effect;
                if (Conflicts(earlier, effect)) return;
                if (earlier == effect)
                {
                    // A shared chest may qualify a different class helmet for
                    // another reward, but cannot fund the same reward twice.
                    if (grant.Overlaps(grants[i])) return;
                    repeated = true;
                }
                if (Chlorophyte(earlier)) leaf = true;
            }
            grants[count++] = grant;
            if (leaf && Chlorophyte(effect))
            {
                // The leaf buff is common to all three variants. Only the
                // class-specific numeric part remains for subsequent sets.
                if (effect == LeafMelee) player.endurance += 0.05f;
                if (effect == LeafSummon) player.maxMinions += 2;
                return;
            }
            if (repeated && !Stackable.Contains(effect))
            {
                // Solar charge, bee achievement checks and all other stateful
                // handlers run once. Spectre's penalty belongs to healing mode.
                if (effect == Solar) player.endurance += 0.12f;
                if (effect == Bee) player.minionDamage += 0.1f;
                return;
            }
            int dash = player.dashType;
            effect(player);
            // Set handlers run later than accessory handlers. Keep a higher
            // priority dash, but retain damage, crit and solar shield changes.
            if (effect == Crystal || effect == Solar && player.dashType == 3)
            {
                if (dashRank < rank) player.dashType = dash;
                else dashRank = rank;
            }
        }

        // Cache delegates outside the update. These 1.4.6.2 handlers contain
        // only numeric changes, idempotent flags and the guarded crystal dash.
        // Unknown actions are deliberately not replayed on a duplicate set.
        private static readonly HashSet<Effect> Stackable = new HashSet<Effect>
        {
            Benefits.Tiki, Benefits.Spooky, Benefits.Spider, Benefits.ObsidianOutlaw,
            Benefits.SquireTier2, Benefits.ApprenticeTier2, Benefits.HuntressTier2, Benefits.MonkTier2,
            Benefits.SquireTier3, Benefits.ApprenticeTier3, Benefits.HuntressTier3, Benefits.MonkTier3,
            Benefits.Turtle, Benefits.CobaltCaster, Benefits.CobaltMelee, Benefits.MythrilCaster,
            Benefits.MythrilMelee, Benefits.AdamantiteCaster, Benefits.AdamantiteMelee,
            Benefits.HallowedSummoner, Benefits.CrystalAssassin, Benefits.Frost, Benefits.Jungle,
            Benefits.Molten, Benefits.Mining, Benefits.Wizard, Benefits.MagicHat, Benefits.Ninja,
            Benefits.Necro, Benefits.Pumpkin, Benefits.Platinum, Benefits.MetalTier2, Benefits.MetalTier1, Benefits.Wood
        };

        private static readonly Effect Solar = Benefits.Solar, Bee = Benefits.Bee, Crystal = Benefits.CrystalAssassin,
            Leaf = Benefits.Chlorophyte, LeafMelee = Benefits.ChlorophyteMelee, LeafSummon = Benefits.ChlorophyteSummon,
            BeetleDamage = Benefits.BeetleDamage, BeetleDefense = Benefits.BeetleDefense,
            Heal = Benefits.SpectreHealing, Hurt = Benefits.SpectreDamage, Vortex = Benefits.Vortex, Shroomite = Benefits.Shroomite;

        private static bool Chlorophyte(Effect effect) => effect == Leaf || effect == LeafMelee || effect == LeafSummon;

        private static bool Conflicts(Effect first, Effect second) =>
            first == BeetleDamage && second == BeetleDefense || first == BeetleDefense && second == BeetleDamage ||
            first == Heal && second == Hurt || first == Hurt && second == Heal ||
            first == Vortex && second == Shroomite || first == Shroomite && second == Vortex;

        // The native shot reads only the current functional robe. Additional
        // effective robes contribute independent bits, even when no set is worn.
        private static void GemStaff(Player __instance, int shoot, ref float __result)
        {
            bool social = Enabled(__instance) || ArmorEnabled(__instance);
            bool all = LoadoutsEnabled(__instance);
            if (!social && !all) return;
            var flags = new Projectile.GemStaffFeatures { Bits = __result };
            int active = __instance.CurrentLoadoutIndex;
            if (social) MergeRobe(Effective(__instance, active, 11), shoot, ref flags);
            if (all)
                for (int i = 0; i < __instance.Loadouts.Length; i++)
                {
                    if (i == active) continue;
                    MergeRobe(Effective(__instance, i, 1), shoot, ref flags);
                    if (social) MergeRobe(Effective(__instance, i, 11), shoot, ref flags);
                }
            __result = flags.Bits;
        }

        private static void MergeRobe(Item robe, int shoot, ref Projectile.GemStaffFeatures flags)
        {
            if (robe == null) return;
            int match;
            switch (robe.type)
            {
                case 1282: flags.Homing = true; match = 121; break;
                case 1283: flags.AoeExplosion = true; match = 122; break;
                case 1284: flags.SwirlTwins = true; match = 123; break;
                case 1285: flags.FastThenSlow = true; match = 124; break;
                case 1286: flags.ArPenSpread = true; match = 125; break;
                case 1287: flags.BiggerHitbox = true; match = 126; break;
                case 4256: flags.CanBounce = true; match = 597; break;
                default: return;
            }
            if (!flags.AllGems && shoot == match) flags.RepeatsGem = true;
        }
    }
}
