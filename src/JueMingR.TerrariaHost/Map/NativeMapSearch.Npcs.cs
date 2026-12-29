using System;
using JueMingR.Features.Exploration;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;

namespace JueMingR.TerrariaHost.Map
{
    internal sealed partial class NativeMapSearch
    {
        // Use the display predicate of the fullscreen map, not friendliness,
        // boss flags, or combat eligibility. One pass at publication only.
        private void MergeNpcs()
        {
            if (Main.npc == null) return;
            for (int i = 0; i < Math.Min(Main.maxNPCs, Main.npc.Length); i++)
            {
                var npc = Main.npc[i];
                if (npc == null || !npc.active || npc.life <= 0 || !Icon(npc, out var point, out var town)) continue;
                string name = town ? npc.FullName : npc.GivenOrTypeName;
                if (!Contains(name) && !Contains(npc.TypeName) && !Contains(npc.GivenName)) continue;
                var result = new MapSearchTarget(name, npc, i, npc.generation);
                result.UpdateNpc(true, point.X, point.Y, npc.Center.X / 16f, npc.Center.Y / 16f);
                scan.IncludeNpc(result);
            }
        }

        // Session replacement clears all targets in the caller. Within a
        // session the slot can be reused, even by the same type. Conversely,
        // a living instance may change form and temporarily lose its icon.
        internal static bool Refresh(MapSearchTarget target)
        {
            if (!target.IsNpc) return true;
            int i = target.Slot;
            var npc = Main.npc != null && i >= 0 && i < Main.maxNPCs && i < Main.npc.Length ? Main.npc[i] : null;
            if (npc == null || !npc.active || npc.life <= 0 || !target.IsInstance(npc) || npc.generation != target.Generation)
                return false;
            bool visible = Icon(npc, out var point, out _);
            target.UpdateNpc(visible, point.X, point.Y, npc.Center.X / 16f, npc.Center.Y / 16f);
            return true;
        }

        private static bool Icon(NPC npc, out Vector2 point, out bool town)
        {
            point = Vector2.Zero;
            town = npc.townNPC && TownNPCProfiles.GetHeadIndexSafe(npc) > 0;
            if (!town && npc.GetBossHeadTextureIndex() == -1) return false;
            var center = npc.Center;
            point = center + npc.netOffset + new Vector2(0f, npc.gfxOffY);
            if (npc.type == 134)
            {
                // The Destroyer's icon uses at most the first fifteen centers.
                point = center;
                int count = 1;
                var segment = npc;
                while (count < 15)
                {
                    int slot = (int)segment.ai[0];
                    if (slot < 0 || slot >= Main.maxNPCs || slot >= Main.npc.Length) break;
                    segment = Main.npc[slot];
                    if (segment == null || !segment.active || segment.type < 134 || segment.type > 136) break;
                    point += segment.Center; count++;
                }
                point /= count;
            }
            point /= 16f;
            // The task applies the exploration gate to both projections.
            // An explored icon alone must not disclose an unseen body.
            return !ExplorationMapHooks.Loading && Explored(point) && Explored(center / 16f);
        }

        private static bool Explored(Vector2 p)
        {
            var current = Main.Map;
            return current != null && p.X >= 10 && p.Y >= 10 && p.X < Main.maxTilesX - 10 && p.Y < Main.maxTilesY - 19 &&
                p.X < current.MaxWidth && p.Y < current.MaxHeight && current[(int)p.X, (int)p.Y].Light > 40;
        }
    }
}
