using System;
using Terraria;
using Terraria.ID;
using Terraria.UI;

namespace JueMingR.TerrariaHost.Combat
{
    internal sealed partial class SocialEquipment
    {
        internal struct Equipped
        {
            internal Item Item;
            internal int Slot, Loadout, SourceLoadout, Rank;
        }

        // A short-lived, allocation-free cursor. Each loadout has twenty
        // physical slots. Sharing never changes the slot number, so one bit
        // per source marks both current native grants and extension grants.
        internal struct EquipmentView
        {
            private readonly Player player;
            private readonly int active;
            private readonly Item[] projection;
            private readonly bool accessories, armor, all;
            private int rank, offset;
            private ulong seen, functional;
            public Equipped Current { get; private set; }

            internal EquipmentView(Player player, int active, Item[] projection)
            {
                this.player = player; this.active = active; this.projection = projection;
                accessories = Enabled(player); armor = ArmorEnabled(player); all = LoadoutsEnabled(player);
                rank = offset = 0; seen = functional = 0; Current = default(Equipped);
            }

            public EquipmentView GetEnumerator() => this;
            public bool MoveNext()
            {
                while (rank < (all ? 8 : 2))
                {
                    bool social = rank == 1 || rank >= 5;
                    int index = rank < 2 ? active : rank < 5 ? rank - 2 : rank - 5;
                    if (rank >= 2 && index == active || offset >= (social && !accessories ? armor ? 3 : 0 : 10))
                    { rank++; offset = 0; continue; }
                    int slot = (social ? 10 : 0) + offset++;
                    int source;
                    var item = Resolve(player, index, slot, active, projection, armor, out source, functional);
                    if (item == null) continue;
                    // The functional column always precedes its matching social
                    // column. Store 0 for empty, 1..3 for a physical source.
                    // Even a repeated display can block a conflicting accessory.
                    if (!social) functional |= (ulong)(source + 1) << (2 * (10 * index + slot));
                    ulong key = 1UL << (20 * source + slot);
                    if ((seen & key) != 0) continue;
                    seen |= key;
                    Current = new Equipped { Item = item, Slot = slot, Loadout = index, SourceLoadout = source, Rank = rank };
                    return true;
                }
                return false;
            }
        }

        internal static EquipmentView Enumerate(Player player, int projectedLoadout = -1, Item[] projectedArmor = null) =>
            new EquipmentView(player, projectedLoadout < 0 ? player.CurrentLoadoutIndex : projectedLoadout, projectedArmor);

        internal static Item ActiveItem(Player player, int slot) => ActiveItem(player, slot, out _);
        internal static Item ActiveItem(Player player, int slot, out int? sharedFrom)
        {
            sharedFrom = null;
            if (player == null || slot < 10 || slot >= 20) return null;
            var item = Effective(player, player.CurrentLoadoutIndex, slot, out int source);
            if (item != null && source != player.CurrentLoadoutIndex) sharedFrom = source;
            return item;
        }

        internal static Item Effective(Player player, int loadout, int slot) => Effective(player, loadout, slot, out _);
        internal static Item Effective(Player player, int loadout, int slot, out int sourceLoadout, Item[] projectedArmor = null)
        {
            sourceLoadout = loadout;
            bool armor = ArmorEnabled(player);
            if (slot >= 10 && !Enabled(player) && !(slot < 13 && armor)) return null;
            return Resolve(player, loadout, slot, loadout, projectedArmor, armor, out sourceLoadout);
        }

        // Resolve one column independently for set queries: a shared piece
        // still completes a second set even if its individual stats were used.
        private static Item Resolve(Player player, int loadout, int slot, int projectedLoadout,
            Item[] projectedArmor, bool armor, out int source, ulong? functional = null)
        {
            var item = Read(player, loadout, slot, projectedLoadout, projectedArmor, armor, out source);
            if (!Usable(slot, item)) return null;
            if (slot < 10) return item;
            if (slot < 13)
                return !armor && FunctionalAt(slot - 10)?.type == item.type ? null : item;
            for (int i = 3; i < 10; i++)
            {
                var other = FunctionalAt(i);
                if (other != null && !ItemSlot.CanEquipBothAccessories(item, other, false)) return null;
            }
            if (item.wingSlot > 0)
                for (int i = 13; i < slot; i++)
                {
                    var other = Read(player, loadout, i, projectedLoadout, projectedArmor, armor, out _);
                    if (Usable(i, other) && other.wingSlot > 0) return null;
                }
            return item;

            Item FunctionalAt(int i)
            {
                if (!functional.HasValue)
                {
                    var other = Read(player, loadout, i, projectedLoadout, projectedArmor, armor, out _);
                    return Usable(i, other) ? other : null;
                }
                int code = (int)(functional.Value >> (2 * (10 * loadout + i))) & 3;
                return code == 0 ? null : Physical(player, code - 1, projectedLoadout, projectedArmor)[i];
            }
        }

        private static bool Usable(int slot, Item item) =>
            item != null && !item.IsAir && !item.vanity && (!item.expertOnly || Main.expertMode) &&
            (slot % 10 == 0 ? item.headSlot >= 0 : slot % 10 == 1 ?
            item.bodySlot >= 0 : slot % 10 == 2 ? item.legSlot >= 0 : item.accessory);

        // A real switch swaps player.armor twice. The current loadout's
        // temporary storage is not an extra equipment set. A fishing projection
        // may additionally replace one real array, including as a shared donor.
        private static Item[] Physical(Player p, int loadout, int projectedLoadout, Item[] projectedArmor) =>
            projectedArmor != null && loadout == projectedLoadout ? projectedArmor :
            loadout == p.CurrentLoadoutIndex ? p.armor : p.Loadouts[loadout].Armor;

        private static Item Favorite(Player player, int loadout, int slot, int projectedLoadout,
            Item[] projectedArmor, out int source)
        {
            for (int i = 0; i < player.Loadouts.Length; i++)
            {
                if (i == loadout) continue;
                var candidate = Physical(player, i, projectedLoadout, projectedArmor)[slot];
                if (candidate == null || candidate.IsAir || !candidate.favorited) continue;
                source = i;
                return candidate;
            }
            source = loadout;
            return null;
        }

        private static Item Read(Player p, int loadout, int slot, int projectedLoadout,
            Item[] projectedArmor, bool armor, out int source)
        {
            source = loadout;
            if (!p.IsItemSlotUnlockedAndUsable(slot)) return null;
            if (loadout == p.CurrentLoadoutIndex && projectedArmor == null)
            {
                var actual = p.GetEffectiveArmor(slot, out int? shared);
                source = shared ?? loadout;
                return actual;
            }
            var local = Physical(p, loadout, projectedLoadout, projectedArmor);
            if (!local[slot].IsAir) return local[slot];
            var item = Favorite(p, loadout, slot, projectedLoadout, projectedArmor, out int donor);
            if (item == null || !CanShare(local, slot, item, armor)) return null;
            // Vanilla CanShareArmor stops at the first favorite even on a
            // conflict, including a collision with an earlier borrowed slot.
            for (int i = slot; i % 10 > 3;)
            {
                i--;
                if (!local[i].IsAir) continue;
                var earlier = Favorite(p, loadout, i, projectedLoadout, projectedArmor, out _);
                if (earlier != null && !ItemSlot.CanEquipBothAccessories(item, earlier, slot >= 10)) return null;
            }
            source = donor;
            return item;
        }

        private static bool CanShare(Item[] slots, int slot, Item item, bool armor)
        {
            int own = slot < 10 ? 0 : 10, other = 10 - own;
            if (slot % 10 < 3)
                return armor && !item.vanity && !item.accessory || ItemID.Sets.DualEquipArmor[item.type] ||
                    !ItemSlot.HasSameItemInSlot(item, new ArraySegment<Item>(slots, other, 3));
            return item.accessory && ItemSlot.CanEquipAccessoryInSlot(item, own == 10, new ArraySegment<Item>(slots, own + 3, 7), slot) &&
                !ItemSlot.HasSameItemInSlot(item, new ArraySegment<Item>(slots, other + 3, 7));
        }
    }
}
