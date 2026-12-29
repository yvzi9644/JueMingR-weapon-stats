using System;
using JueMingR.TerrariaHost.Companions;
using Terraria;
using Terraria.DataStructures;
using Terraria.UI;
using Benefits = Terraria.DataStructures.ArmorSetBonuses.Benefits;

namespace JueMingR.TerrariaHost.Combat
{
    // No equipment ownership here. Current and projected consumers use the
    // same eligibility check against the native effective (possibly shared) slots.
    internal sealed partial class SocialEquipment : IDisposable
    {
        private static SocialEquipment current;
        private readonly Func<bool> enabled;
        private Action<Player, Item> prefix, armor;
        internal bool Ready { get; private set; }
        internal Exception Error { get; private set; }

        internal static bool Enabled(Player player)
        {
            var owner = current;
            // Companion scopes may temporarily replace Main.myPlayer. Slot
            // identity alone also accepts the preview copies used by the UI.
            return owner != null && owner.Ready && player != null && player.active && !player.dead && !player.ghost &&
                !Main.gameMenu && player.whoAmI == Main.myPlayer && ReferenceEquals(Main.LocalPlayer, player) &&
                CompanionHooks.CurrentActor == null && owner.enabled() && CompanionHooks.SupplyActor(player) == null;
        }

        internal static Item ActiveItem(Player player, int slot) => ActiveItem(player, slot, out _);

        internal static Item ActiveItem(Player player, int slot, out int? sharedFrom)
        {
            sharedFrom = null;
            if (slot < 10 || slot >= 20 || !Enabled(player)) return null;
            Item item = player.GetEffectiveArmor(slot, out int? shared);
            if (!Eligible(player, slot, item, null)) return null;
            sharedFrom = shared;
            return item;
        }

        // The fishing planner supplies the whole proposed effective layout.
        // Never compare its candidate to the loadout that is about to leave.
        internal static bool IsActiveItem(Player player, int slot, Item item, Item[] projectedArmor) =>
            slot >= 10 && slot < 20 && Enabled(player) && Eligible(player, slot, item, projectedArmor);

        private static bool Usable(Player player, int slot, Item item) =>
            item != null && !item.IsAir && !item.vanity && (!item.expertOnly || Main.expertMode) &&
            player.IsItemSlotUnlockedAndUsable(slot);

        private static bool Eligible(Player player, int slot, Item item, Item[] projected)
        {
            if (!Usable(player, slot, item)) return false;
            if (slot == 10) return item.headSlot >= 0;
            if (slot == 11) return item.bodySlot >= 0;
            if (slot == 12) return item.legSlot >= 0;
            if (!item.accessory) return false;
            for (int i = 3; i < 10; i++)
            {
                Item other = projected == null ? player.GetEffectiveArmor(i) : projected[i];
                if (Usable(player, i, other) && other.accessory && !ItemSlot.CanEquipBothAccessories(item, other, false))
                    return false;
            }
            // Vanilla allows an additional Yoraiz0r visual wing in vanity.
            // Only one pair may supply flight, even with no functional wings.
            if (item.wingSlot > 0)
            {
                for (int i = 13; i < slot; i++)
                {
                    Item earlier = projected == null ? player.GetEffectiveArmor(i) : projected[i];
                    if (Usable(player, i, earlier) && earlier.accessory && earlier.wingSlot > 0) return false;
                }
            }
            return true;
        }

        // Game thread scratch, cleared on every exit. Never exposed as a
        // cross-tick cache: shared items can change even when armor[] is empty.
        private readonly Item[] slots = new Item[20];
        private static void ApplyEquipment(Player player)
        {
            if (!Enabled(player)) return;
            var owner = current;
            Item[] items = owner.slots;
            try
            {
                for (int i = 3; i < 20; i++) items[i] = player.GetEffectiveArmor(i);
                for (int i = 10; i < 20; i++)
                {
                    Item item = items[i];
                    if (!Eligible(player, i, item, items)) { items[i] = null; continue; }
                    if (item.accessory) owner.prefix(player, item);
                    owner.armor(player, item);
                }
                // Run before the normal functional loop. Its final dash,
                // speed and other single-valued choices retain precedence.
                for (int i = 13; i < 20; i++)
                    if (items[i] != null) Functional(player, i, items[i]);
            }
            catch (Exception error) { owner.Disable(error); }
            finally { Array.Clear(items, 3, 17); }
        }

        private void Disable(Exception error)
        {
            Error = error;
            Ready = false;
        }

        private static int Piece(Player player, int slot)
        {
            Item item = player.GetEffectiveArmor(slot);
            return Eligible(player, slot, item, null) ? item.type : 0;
        }

        private static void ApplySet(Player player, ArmorSetBonus primary)
        {
            if (!Enabled(player)) return;
            try
            {
                // Zero represents a missing piece; some native sets only
                // require two. Never fill a gap from the functional armor.
                var social = ArmorSetBonuses.GetCompleteSet(new ArmorSetBonus.QueryContext
                {
                    HeadItem = Piece(player, 10), BodyItem = Piece(player, 11), LegItem = Piece(player, 12)
                });
                if (social == null || !Compatible(primary, social)) return;
                int dash = player.dashType;
                social.Effect(player);
                // Crystal Assassin and Solar can replace an existing dash.
                if (dash != 0) player.dashType = dash;
            }
            catch (Exception error) { current.Disable(error); }
        }

        // Cache method-group conversions: the target compiler otherwise
        // allocates delegates on each two-set comparison.
        private static readonly ArmorSetBonus.ArmorSetEffect Wood = Benefits.Wood, Tier1 = Benefits.MetalTier1,
            Tier2 = Benefits.MetalTier2, BeetleDamage = Benefits.BeetleDamage, BeetleDefense = Benefits.BeetleDefense,
            Heal = Benefits.SpectreHealing, Hurt = Benefits.SpectreDamage, Vortex = Benefits.Vortex, Shroomite = Benefits.Shroomite;

        private static bool Compatible(ArmorSetBonus primary, ArmorSetBonus social)
        {
            if (primary == null) return true;
            var first = primary.Effect;
            var second = social.Effect;
            // Distinct materials share a flat-defense method. Other variants
            // sharing one handler (e.g. Nebula) must not advance it twice.
            if (first == second)
                return primary.Body != social.Body &&
                    (first == Wood || first == Tier1 || first == Tier2);
            return !(first == BeetleDamage && second == BeetleDefense || first == BeetleDefense && second == BeetleDamage ||
                     first == Heal && second == Hurt || first == Hurt && second == Heal ||
                     first == Vortex && second == Shroomite || first == Shroomite && second == Vortex);
        }

        private static void Hover(Item[] inv, int context, int slot)
        {
            if (context != 9 && context != 11) return;
            var player = Main.LocalPlayer;
            if (player == null || !ReferenceEquals(player.armor, inv)) return;
            var hover = Main.HoverItem;
            if (hover != null && hover.social && hover.tooltipSlot == slot && hover.tooltipContext == context &&
                ActiveItem(player, slot)?.type == hover.type)
                hover.social = false; // ItemSlot made this clone solely for the tooltip.
        }

        // The shot bypasses equipment flags and reads just the functional
        // robe. Merge into the native packed bits without touching either item.
        private static void GemStaff(Player __instance, int shoot, ref float __result)
        {
            var robe = ActiveItem(__instance, 11);
            if (robe == null) return;
            var flags = new Projectile.GemStaffFeatures { Bits = __result };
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
            __result = flags.Bits;
        }
    }
}
