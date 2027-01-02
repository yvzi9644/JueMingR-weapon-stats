using System;
using JueMingR.Features.Guidance;
using JueMingR.TerrariaHost.Combat;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Guidance
{
    internal sealed class EffectiveEquipmentReader
    {
        internal readonly int[] Types = new int[EquipmentWarning.MaximumEquipment];
        internal int Count { get; private set; }
#if DEBUG
        internal int EffectiveItemReads { get; private set; }
#endif
        internal bool Read(Player player)
        {
            Count = 0;
            int end = SocialEquipment.Enabled(player) || SocialEquipment.ArmorEnabled(player) ? 20 : 10;
            if (player.armor == null || player.armor.Length < end || player.miscEquips == null || player.miscEquips.Length < 5) return false;
            // This reader counts effective entries inspected by the warning.
            // The equipment owner resolves favorites and excludes conflicts
            // before yielding an item. It owns the separate slot-scan cost.
            foreach (var entry in SocialEquipment.Enumerate(player))
            {
#if DEBUG
                EffectiveItemReads++;
#endif
                if (Valid(entry.Item)) Types[Count++] = entry.Item.type;
            }
            for (int slot = 0; slot < 5; slot++)
            {
                Item item = player.miscEquips[slot]; if (!Valid(item) || item.expertOnly && !Main.expertMode) continue;
                bool effective;
                if (slot < 2)
                {
                    int buff = item.buffType;
                    effective = !player.hideMisc[slot] && buff > 0 &&
                        (slot == 0 ? buff < Main.vanityPet.Length && Main.vanityPet[buff] : buff < Main.lightPet.Length && Main.lightPet[buff]) && (item.type != 603 || Main.runningCollectorsEdition);
                }
                else if (slot < 4)
                { int mount = item.mountType; effective = mount >= 0 && mount < MountID.Sets.Cart.Length && MountID.Sets.Cart[mount] == (slot == 2); }
                else effective = item.shoot >= 0 && item.shoot < Main.projHook.Length && Main.projHook[item.shoot];
                if (effective) Types[Count++] = item.type;
            }
            return true;
        }
        private static bool Valid(Item item) { return item != null && !item.IsAir && item.stack > 0 && item.type > 0 && item.type < ItemID.Count; }
    }
}
