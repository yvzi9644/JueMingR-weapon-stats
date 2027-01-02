using System;
using JueMingR.TerrariaHost.Companions;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Combat
{
    // No equipment ownership here. Current and projected consumers use the
    // same eligibility check against the native effective (possibly shared) slots.
    internal sealed partial class SocialEquipment : IDisposable
    {
        private static SocialEquipment current;
        private readonly Func<bool> enabled, armorEnabled, loadoutsEnabled;
        private Action<Player, Item> prefix, armor;
        internal bool Ready { get; private set; }
        internal Exception Error { get; private set; }

        // The three host switches also guard the live session and successful
        // preference read. Keep the reference check here: previews can have
        // the same whoAmI, and companion scopes can replace Main.myPlayer.
        internal static bool IsLocalOwner(Player player) =>
            player != null && player.active && !player.dead && !player.ghost && !Main.gameMenu &&
            player.whoAmI == Main.myPlayer && ReferenceEquals(Main.LocalPlayer, player) &&
            CompanionHooks.CurrentActor == null && CompanionHooks.SupplyActor(player) == null;

        internal static bool Enabled(Player player) => current != null && current.Ready && current.enabled() && ReferenceEquals(player, Main.LocalPlayer);
        internal static bool ArmorEnabled(Player player) => current != null && current.Ready && current.armorEnabled() && ReferenceEquals(player, Main.LocalPlayer);
        internal static bool LoadoutsEnabled(Player player) => current != null && current.Ready && current.loadoutsEnabled() && ReferenceEquals(player, Main.LocalPlayer);

        // These 1.4.6.2 handlers advance a timer, try a random spawn, modify
        // tiles, refresh a buff or cast light. Claim the ability in priority
        // order, before the reverse-order functional pass. A different item
        // can own the same trigger without sharing its other effects.
        [Flags]
        private enum Trigger { None = 0, Shadow = 1, Flowers = 2, Spores = 4, Gelatin = 8, Ice = 16, Light = 32 }

        private static Trigger Ability(int type)
        {
            switch (type)
            {
                case ItemID.BoneHelm: return Trigger.Shadow;
                case ItemID.FlowerBoots:
                case ItemID.FairyBoots: return Trigger.Flowers;
                case ItemID.SporeSac: return Trigger.Spores;
                case ItemID.VolatileGelatin: return Trigger.Gelatin;
                case ItemID.FrozenTurtleShell:
                case ItemID.FrozenShield: return Trigger.Ice;
                case ItemID.Magiluminescence: return Trigger.Light;
                default: return Trigger.None;
            }
        }

        private Item iceSource;

        // Vanilla has already granted current functional pieces. Only the
        // remaining columns enter this bounded scratch list, and only for the
        // current player update. A shared favorite belongs to the first column
        // that used it. Never copy it into the empty slot borrowing its effect.
        private readonly Equipped[] extras = new Equipped[50];
        private static void ApplyEquipment(Player player)
        {
            if (!Enabled(player) && !ArmorEnabled(player) && !LoadoutsEnabled(player)) return;
            var owner = current;
            int count = 0;
            Trigger claimed = Trigger.None;
            int wings = player.wings, boots = player.vanityRocketBoots;
            bool wolf = false, merfolk = false, hideWolf = player.hideWolf, hideMerfolk = player.hideMerman;
            try
            {
                foreach (var entry in Enumerate(player))
                {
                    Item item = entry.Item;
                    Trigger ability = Ability(item.type);
                    bool duplicate = (claimed & ability) != 0;
                    claimed |= ability;
                    if (entry.Rank == 0)
                    {
                        bool both = item.type == ItemID.MoonShell || item.type == ItemID.CelestialShell;
                        wolf |= both || item.type == ItemID.MoonCharm;
                        merfolk |= both || item.type == ItemID.NeptunesShell;
                        continue;
                    }
                    if (item.accessory)
                    {
                        owner.prefix(player, item);
                        if (!duplicate && ability == Trigger.Ice) owner.iceSource = item;
                        // These three items have only the named action and its
                        // boolean in ApplyEquipFunctional. The shield and the
                        // boots also have unrelated functionality; keep it.
                        if (!duplicate || (ability != Trigger.Spores && ability != Trigger.Gelatin && ability != Trigger.Light))
                            owner.extras[count++] = entry;
                    }
                    if (duplicate && (ability == Trigger.Shadow || ability == Trigger.Flowers))
                    {
                        // For precisely these three item IDs the only other
                        // GrantArmorBenefits writes are the two base stats.
                        // Do not call SpawnHallucination or place flowers again.
                        player.statDefense += item.defense;
                        player.lifeRegen += item.lifeRegen;
                    }
                    else owner.armor(player, item);
                }
                // Single-valued functional effects (flight, dash) are written
                // last by the winning column. Preserve native slot order within
                // a column and the subsequent vanilla functional pass/aggregates.
                for (int end = count; end > 0;)
                {
                    int first = end - 1;
                    while (first > 0 && owner.extras[first - 1].Rank == owner.extras[end - 1].Rank) first--;
                    for (int i = first; i < end; i++)
                    {
                        var entry = owner.extras[i];
                        Functional(player, entry.Slot, entry.Item);
                    }
                    end = first;
                }
            }
            catch (Exception error) { owner.Disable(error); }
            finally
            {
                // Hidden items still write airborne wings and boot visuals.
                // A non-current transformation stays hidden unless vanilla
                // itself owns that ability and should apply its visibility bit.
                player.wings = wings;
                player.vanityRocketBoots = boots;
                if (wolf) player.hideWolf = hideWolf;
                if (merfolk) player.hideMerman = hideMerfolk;
                owner.iceSource = null;
                Array.Clear(owner.extras, 0, count);
            }
        }

        private static int DashRank(Player player)
        {
            // The set pass follows accessory aggregation. Crystal Assassin
            // and Solar must compare to the actual winning accessory column.
            foreach (var entry in Enumerate(player))
                if (entry.Item.type == 977 || entry.Item.type == 3097 || entry.Item.type == 984) return entry.Rank;
            return int.MaxValue;
        }
        private void Disable(Exception error)
        {
            Error = error;
            Ready = false;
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

    }
}
