using System;
using System.Collections.Generic;
using System.Globalization;
using JueMingR.Features.WeaponStats;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.Bestiary;
using Terraria.ID;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Terraria 1.4.6.2 read-only observer and detached ShopHelper simulator for:
    //   1) Unarrived Town NPC arrival gap checklist
    //   2) Pre-move NPC happiness preview (exact vanilla ShopHelper + SceneMetrics)
    //   3) Best-fit existing Town NPC recommendations for any hovered valid room
    internal sealed class TownNpcHousingObserver
    {
        private const float TileSize = 16f;
        private const float NeighborRadiusTiles = 25f;
        private const float CrowdingRadiusTiles = 120f;

        private readonly SceneMetrics simMetrics = new SceneMetrics();
        private readonly ShopHelper simShopHelper = new ShopHelper();
        private readonly Player simPlayer = new Player();
        private readonly NPC simNpc = new NPC();

        private uint lastChecklistTick;
        private TownNpcChecklistSummary cachedChecklist;
        private uint lastPylonTick;
        private PylonNetworkSummary cachedPylonNetwork;

        private int lastPreviewNpcIndex = -1;
        private int lastPreviewTileX = int.MinValue;
        private int lastPreviewTileY = int.MinValue;
        private uint lastPreviewTick;
        private NpcMovePreviewResult cachedMovePreview;

        private int lastCandTileX = int.MinValue;
        private int lastCandTileY = int.MinValue;
        private uint lastCandTick;
        private string cachedCandBiome = string.Empty;
        private bool cachedCandEvil;
        private readonly List<NpcRoomCandidate> cachedRoomCandidates = new List<NpcRoomCandidate>(4);

        internal TownNpcChecklistSummary CachedChecklist { get { return cachedChecklist; } }
        internal PylonNetworkSummary CachedPylonNetwork { get { return cachedPylonNetwork; } }
        internal NpcMovePreviewResult CachedMovePreview { get { return cachedMovePreview; } }
        internal IReadOnlyList<NpcRoomCandidate> CachedRoomCandidates { get { return cachedRoomCandidates; } }
        internal string CachedCandidateBiome { get { return cachedCandBiome; } }
        internal bool CachedCandidateIsEvil { get { return cachedCandEvil; } }

        internal void Clear()
        {
            cachedChecklist = null;
            cachedPylonNetwork = null;
            cachedMovePreview = null;
            cachedRoomCandidates.Clear();
            cachedCandBiome = string.Empty;
            cachedCandEvil = false;
            lastChecklistTick = 0;
            lastPylonTick = 0;
            lastPreviewNpcIndex = -1;
            lastPreviewTileX = int.MinValue;
            lastPreviewTileY = int.MinValue;
            lastPreviewTick = 0;
            lastCandTileX = int.MinValue;
            lastCandTileY = int.MinValue;
            lastCandTick = 0;
        }

        internal void ClearMovePreview()
        {
            cachedMovePreview = null;
            lastPreviewNpcIndex = -1;
            lastPreviewTileX = int.MinValue;
            lastPreviewTileY = int.MinValue;
        }

        internal void ClearRoomCandidates()
        {
            cachedRoomCandidates.Clear();
            cachedCandBiome = string.Empty;
            cachedCandEvil = false;
            lastCandTileX = int.MinValue;
            lastCandTileY = int.MinValue;
        }

        // Detects if the player is actively holding a Town NPC banner in the vanilla Housing UI.
        internal static bool TryGetDraggingHousingNpcIndex(out int npcIndex)
        {
            npcIndex = -1;
            if (Main.instance == null || Main.npc == null) return false;
            int idx = Main.instance.mouseNPCIndex;
            int mtype = Main.instance.mouseNPCType;
            if (idx < 0 || idx >= Main.npc.Length || mtype <= 0) return false;
            NPC npc = Main.npc[idx];
            if (npc == null || !npc.active || !npc.townNPC) return false;
            if (npc.type >= 0 && npc.type < NPCID.Sets.IsTownPet.Length && NPCID.Sets.IsTownPet[npc.type]) return false;
            npcIndex = idx;
            return true;
        }

        // Detects when the player has selected the vanilla Housing Query ("?") cursor in Housing UI.
        internal static bool IsHousingQueryCursorActive()
        {
            return Main.playerInventory &&
                Main.EquipPage == 1 &&
                Main.instance != null &&
                Main.instance.mouseNPCIndex == -1 &&
                Main.instance.mouseNPCType == 0;
        }

        internal static void CountNeighborsAtTile(int tileX, int tileY, out int near25, out int far120)
        {
            CountPreviewNeighbors(-1, tileX, tileY, out near25, out far120);
        }

        internal TownNpcChecklistSummary RefreshChecklist(Player player)
        {
            uint now = Main.GameUpdateCount;
            if (cachedChecklist != null && (now - lastChecklistTick) < 30u)
            {
                return cachedChecklist;
            }
            lastChecklistTick = now;

            var snap = new TownNpcWorldSnapshot();
            if (Main.npc != null)
            {
                int limit = Math.Min(Main.maxNPCs, Main.npc.Length);
                for (int i = 0; i < limit; i++)
                {
                    NPC npc = Main.npc[i];
                    if (npc == null || !npc.active || !npc.townNPC) continue;
                    snap.PresentNpcTypes.Add(npc.type);
                    if (TownNpcPlanner.IsStandardTownNpcType(npc.type))
                    {
                        snap.AliveStandardTownNpcCount++;
                    }
                }
            }

            if (Main.townNPCCanSpawn != null)
            {
                for (int t = 0; t < Main.townNPCCanSpawn.Length; t++)
                {
                    if (Main.townNPCCanSpawn[t])
                    {
                        snap.VanillaCanSpawnTypes.Add(t);
                    }
                }
            }

            snap.HardMode = Main.hardMode;
            snap.IsChristmas = Main.xMas;
            try
            {
                BestiaryUnlockProgressReport report = Main.GetBestiaryProgressReport();
                snap.BestiaryCompletionPercent = report.CompletionPercent * 100f;
            }
            catch
            {
                snap.BestiaryCompletionPercent = 0f;
            }

            snap.DownedBoss1 = NPC.downedBoss1;
            snap.DownedBoss2 = NPC.downedBoss2;
            snap.DownedBoss3 = NPC.downedBoss3;
            snap.DownedQueenBee = NPC.downedQueenBee;
            snap.DownedGoblins = NPC.downedGoblins;
            snap.DownedPirates = NPC.downedPirates;
            snap.DownedFrost = NPC.downedFrost;
            snap.DownedMechBossAny = NPC.downedMechBossAny;
            snap.DownedPlantBoss = NPC.downedPlantBoss;

            snap.SavedGoblin = NPC.savedGoblin;
            snap.SavedMechanic = NPC.savedMech;
            snap.SavedWizard = NPC.savedWizard;
            snap.SavedStylist = NPC.savedStylist;
            snap.SavedAngler = NPC.savedAngler;
            snap.SavedBartender = NPC.savedBartender;
            snap.SavedGolfer = NPC.savedGolfer;
            snap.SavedTaxCollector = NPC.savedTaxCollector;

            snap.UnlockedMerchant = NPC.unlockedMerchantSpawn;
            snap.UnlockedNurse = NPC.unlockedNurseSpawn;
            snap.UnlockedDemolitionist = NPC.unlockedDemolitionistSpawn;
            snap.UnlockedArmsDealer = NPC.unlockedArmsDealerSpawn;
            snap.UnlockedDyeTrader = NPC.unlockedDyeTraderSpawn;
            snap.UnlockedPartyGirl = NPC.unlockedPartyGirlSpawn;
            snap.UnlockedTruffle = NPC.unlockedTruffleSpawn;
            snap.UnlockedPrincess = NPC.unlockedPrincessSpawn;

            if (player != null)
            {
                snap.PlayerMaxLife = player.statLifeMax;
                ScanPlayerUnlockItems(player, snap);
            }

            cachedChecklist = TownNpcPlanner.EvaluateArrivalChecklist(snap);
            return cachedChecklist;
        }

        internal PylonNetworkSummary RefreshPylonNetwork(Player player)
        {
            uint now = Main.GameUpdateCount;
            if (cachedPylonNetwork != null && (now - lastPylonTick) < 30u)
            {
                return cachedPylonNetwork;
            }
            lastPylonTick = now;

            var snap = new PylonWorldSnapshot
            {
                HardMode = Main.hardMode
            };

            if (Main.npc != null)
            {
                int limit = Math.Min(Main.maxNPCs, Main.npc.Length);
                for (int i = 0; i < limit; i++)
                {
                    NPC npc = Main.npc[i];
                    if (npc == null || !npc.active || !npc.townNPC) continue;
                    snap.PresentNpcTypes.Add(npc.type);
                }
            }

            try
            {
                BestiaryUnlockProgressReport report = Main.GetBestiaryProgressReport();
                snap.BestiaryCompletionPercent = report.CompletionPercent * 100f;
            }
            catch
            {
                snap.BestiaryCompletionPercent = 0f;
            }

            try
            {
                if (Main.PylonSystem != null && Main.PylonSystem.Pylons != null)
                {
                    List<TeleportPylonInfo> pylons = Main.PylonSystem.Pylons;
                    for (int i = 0; i < pylons.Count; i++)
                    {
                        TeleportPylonInfo info = pylons[i];
                        PylonBiomeKind kind;
                        if (!TryMapPylonType(info.TypeOfPylon, out kind)) continue;
                        snap.PlacedPylons.Add(kind);

                        int needed = 0;
                        if (kind != PylonBiomeKind.Universal && player != null)
                        {
                            try
                            {
                                int req = info.TypeOfPylon == TeleportPylonType.Victory ? 0 : 2;
                                if (req > 0 && !TeleportPylonsSystem.DoesPositionHaveEnoughNPCs(req, info.PositionInTiles))
                                {
                                    int presentNear = CountTownEntitiesNearPylon(info.PositionInTiles.X, info.PositionInTiles.Y);
                                    needed = Math.Max(1, req - presentNear);
                                }
                            }
                            catch
                            {
                            }
                        }
                        if (needed > 0)
                        {
                            snap.MissingNpcCountByPylon[kind] = needed;
                        }

                        List<string> nearbyNames = CollectTownNpcNamesNearPylon(info.PositionInTiles.X, info.PositionInTiles.Y);
                        if (nearbyNames.Count > 0)
                        {
                            List<string> existing;
                            if (!snap.NearbyNpcNamesByPylon.TryGetValue(kind, out existing))
                            {
                                snap.NearbyNpcNamesByPylon[kind] = nearbyNames;
                            }
                            else
                            {
                                for (int k = 0; k < nearbyNames.Count; k++)
                                {
                                    if (!existing.Contains(nearbyNames[k])) existing.Add(nearbyNames[k]);
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
            }

            cachedPylonNetwork = PylonNetworkPlanner.EvaluateNetwork(snap);
            return cachedPylonNetwork;
        }

        internal static bool TryFindHoveredPylonStatus(int tx, int ty, Player player, out string statusText)
        {
            statusText = null;
            if (Main.PylonSystem == null || Main.PylonSystem.Pylons == null) return false;
            try
            {
                List<TeleportPylonInfo> pylons = Main.PylonSystem.Pylons;
                for (int i = 0; i < pylons.Count; i++)
                {
                    TeleportPylonInfo info = pylons[i];
                    if (Math.Abs(info.PositionInTiles.X - tx) <= 3 && Math.Abs(info.PositionInTiles.Y - ty) <= 4)
                    {
                        string name = ResolvePylonDisplayName(info.TypeOfPylon);
                        int req = info.TypeOfPylon == TeleportPylonType.Victory ? 0 : 2;
                        if (req <= 0 || TeleportPylonsSystem.DoesPositionHaveEnoughNPCs(req, info.PositionInTiles))
                        {
                            statusText = "✓ " + name + "已激活（可正常传送）";
                        }
                        else
                        {
                            int near = CountTownEntitiesNearPylon(info.PositionInTiles.X, info.PositionInTiles.Y);
                            int miss = Math.Max(1, req - near);
                            statusText = "⚠ " + name + "未激活：附近需再搬入 " + miss.ToString(CultureInfo.InvariantCulture) + " 位城镇NPC";
                        }
                        return true;
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        private static List<string> CollectTownNpcNamesNearPylon(int px, int py)
        {
            var humans = new List<string>(6);
            var pets = new List<string>(4);
            if (Main.npc == null) return humans;
            int limit = Math.Min(Main.maxNPCs, Main.npc.Length);
            for (int i = 0; i < limit; i++)
            {
                NPC n = Main.npc[i];
                if (n == null || !n.active || !n.townNPC || n.homeless) continue;
                if (n.type == NPCID.TravellingMerchant || n.type == NPCID.SkeletonMerchant || n.type == NPCID.OldMan) continue;
                if (Math.Abs(n.homeTileX - px) > 60 || Math.Abs(n.homeTileY - py) > 45) continue;

                string shortName = PylonNetworkPlanner.GetNpcShortName(n.type);
                string label = !string.IsNullOrEmpty(shortName) ? shortName : Lang.GetNPCNameValue(n.type);
                if (string.IsNullOrWhiteSpace(label)) continue;

                bool isPet = n.type >= 0 && n.type < NPCID.Sets.IsTownPet.Length && NPCID.Sets.IsTownPet[n.type];
                List<string> target = isPet ? pets : humans;
                if (!target.Contains(label))
                {
                    target.Add(label);
                }
            }
            for (int i = 0; i < pets.Count; i++)
            {
                if (!humans.Contains(pets[i])) humans.Add(pets[i]);
            }
            return humans;
        }

        private static int CountTownEntitiesNearPylon(int px, int py)
        {
            if (Main.npc == null) return 0;
            int cnt = 0;
            int limit = Math.Min(Main.maxNPCs, Main.npc.Length);
            for (int i = 0; i < limit; i++)
            {
                NPC n = Main.npc[i];
                if (n == null || !n.active || !n.townNPC || n.homeless) continue;
                if (n.type == NPCID.TravellingMerchant || n.type == NPCID.SkeletonMerchant || n.type == NPCID.OldMan) continue;
                if (Math.Abs(n.homeTileX - px) <= 60 && Math.Abs(n.homeTileY - py) <= 45)
                {
                    cnt++;
                }
            }
            return cnt;
        }

        private static bool TryMapPylonType(TeleportPylonType type, out PylonBiomeKind kind)
        {
            switch (type)
            {
                case TeleportPylonType.SurfacePurity: kind = PylonBiomeKind.Forest; return true;
                case TeleportPylonType.Snow: kind = PylonBiomeKind.Snow; return true;
                case TeleportPylonType.Desert: kind = PylonBiomeKind.Desert; return true;
                case TeleportPylonType.Jungle: kind = PylonBiomeKind.Jungle; return true;
                case TeleportPylonType.Beach: kind = PylonBiomeKind.Ocean; return true;
                case TeleportPylonType.Underground: kind = PylonBiomeKind.Cavern; return true;
                case TeleportPylonType.Hallow: kind = PylonBiomeKind.Hallow; return true;
                case TeleportPylonType.GlowingMushroom: kind = PylonBiomeKind.Mushroom; return true;
                case TeleportPylonType.Victory: kind = PylonBiomeKind.Universal; return true;
                default: kind = PylonBiomeKind.Forest; return false;
            }
        }

        private static string ResolvePylonDisplayName(TeleportPylonType type)
        {
            switch (type)
            {
                case TeleportPylonType.SurfacePurity: return "森林晶塔";
                case TeleportPylonType.Snow: return "雪原晶塔";
                case TeleportPylonType.Desert: return "沙漠晶塔";
                case TeleportPylonType.Jungle: return "丛林晶塔";
                case TeleportPylonType.Beach: return "海洋晶塔";
                case TeleportPylonType.Underground: return "洞穴晶塔";
                case TeleportPylonType.Hallow: return "神圣晶塔";
                case TeleportPylonType.GlowingMushroom: return "蘑菇晶塔";
                case TeleportPylonType.Victory: return "万能晶塔";
                default: return "晶塔";
            }
        }

        internal NpcMovePreviewResult RefreshMovePreview(
            Player localPlayer,
            int sourceNpcIndex,
            int targetTileX,
            int targetTileY,
            bool fromHousingDrag)
        {
            if (localPlayer == null || Main.npc == null || sourceNpcIndex < 0 || sourceNpcIndex >= Main.npc.Length)
            {
                ClearMovePreview();
                return null;
            }

            NPC sourceNpc = Main.npc[sourceNpcIndex];
            if (sourceNpc == null || !sourceNpc.active || !sourceNpc.townNPC ||
                sourceNpc.type == NPCID.TravellingMerchant || sourceNpc.type == NPCID.SkeletonMerchant ||
                sourceNpc.type == NPCID.OldMan ||
                (sourceNpc.type >= 0 && sourceNpc.type < NPCID.Sets.IsTownPet.Length && NPCID.Sets.IsTownPet[sourceNpc.type]))
            {
                ClearMovePreview();
                return null;
            }

            uint now = Main.GameUpdateCount;
            if (cachedMovePreview != null &&
                cachedMovePreview.Valid &&
                lastPreviewNpcIndex == sourceNpcIndex &&
                lastPreviewTileX == targetTileX &&
                lastPreviewTileY == targetTileY &&
                cachedMovePreview.FromHousingDrag == fromHousingDrag &&
                (now - lastPreviewTick) < 15u)
            {
                return cachedMovePreview;
            }

            lastPreviewNpcIndex = sourceNpcIndex;
            lastPreviewTileX = targetTileX;
            lastPreviewTileY = targetTileY;
            lastPreviewTick = now;

            // 1. Evaluate current happiness at the NPC's existing home (or current position if homeless)
            int curHomeX = !sourceNpc.homeless && sourceNpc.homeTileX > 0 ? sourceNpc.homeTileX : (int)(sourceNpc.Center.X / TileSize);
            int curHomeY = !sourceNpc.homeless && sourceNpc.homeTileY > 0 ? sourceNpc.homeTileY : (int)(sourceNpc.Center.Y / TileSize);
            bool curEvil;
            ConfigureSimPlayerForTile(localPlayer, curHomeX, curHomeY, out curEvil);
            int currentPricePct = EvaluatePricePercentForNpc(sourceNpc, curHomeX, curHomeY, sourceNpc.homeless);

            // 2. Scan biome at target room and evaluate preview happiness
            bool targetEvil;
            string biomeLabel = ConfigureSimPlayerForTile(localPlayer, targetTileX, targetTileY, out targetEvil);
            int previewPricePct = EvaluatePricePercentForNpc(sourceNpc, targetTileX, targetTileY, false);

            int near25;
            int far120;
            List<int> nearbyIndices = CountPreviewNeighbors(sourceNpcIndex, targetTileX, targetTileY, out near25, out far120);

            bool curPylon = currentPricePct <= 85;
            bool prevPylon = !targetEvil && previewPricePct <= 85;
            bool prevOvercrowded = near25 > 2;

            var result = new NpcMovePreviewResult
            {
                Valid = true,
                FromHousingDrag = fromHousingDrag,
                NpcIndex = sourceNpcIndex,
                NpcType = sourceNpc.type,
                NpcName = string.IsNullOrEmpty(sourceNpc.GivenOrTypeName) ? (sourceNpc.TypeName ?? "NPC") : sourceNpc.GivenOrTypeName,
                CurrentPricePercent = currentPricePct,
                PreviewPricePercent = previewPricePct,
                DeltaPercent = previewPricePct - currentPricePct,
                CurrentCanSellPylon = curPylon,
                PreviewCanSellPylon = prevPylon,
                PreviewNeighbors25 = near25,
                PreviewFarNeighbors120 = far120,
                PreviewOvercrowded = prevOvercrowded,
                IsEvilBlocked = targetEvil,
                TargetTileX = targetTileX,
                TargetTileY = targetTileY,
                BiomeLabel = biomeLabel,
                VerdictLabel = TownNpcPlanner.BuildMovePreviewVerdict(
                    currentPricePct,
                    previewPricePct,
                    curPylon,
                    prevPylon,
                    prevOvercrowded,
                    targetEvil)
            };

            // 3. Evaluate impact on existing neighbors within 25 tiles of target room (up to 4)
            EvaluateNeighborImpacts(localPlayer, sourceNpc, targetTileX, targetTileY, nearbyIndices, result.NeighborImpacts);

            cachedMovePreview = result;
            return result;
        }

        internal IReadOnlyList<NpcRoomCandidate> RefreshRoomCandidates(
            Player localPlayer,
            int targetTileX,
            int targetTileY,
            int maxCount)
        {
            if (localPlayer == null || Main.npc == null)
            {
                ClearRoomCandidates();
                return cachedRoomCandidates;
            }

            uint now = Main.GameUpdateCount;
            if (lastCandTileX == targetTileX && lastCandTileY == targetTileY && (now - lastCandTick) < 25u)
            {
                return cachedRoomCandidates;
            }

            lastCandTileX = targetTileX;
            lastCandTileY = targetTileY;
            lastCandTick = now;
            cachedRoomCandidates.Clear();

            bool targetEvil;
            cachedCandBiome = ConfigureSimPlayerForTile(localPlayer, targetTileX, targetTileY, out targetEvil);
            cachedCandEvil = targetEvil;
            if (targetEvil)
            {
                return cachedRoomCandidates;
            }

            var raw = new List<NpcRoomCandidate>(26);
            int limit = Math.Min(Main.maxNPCs, Main.npc.Length);
            for (int i = 0; i < limit; i++)
            {
                NPC npc = Main.npc[i];
                if (npc == null || !npc.active || !npc.townNPC) continue;
                if (npc.type == NPCID.TravellingMerchant || npc.type == NPCID.SkeletonMerchant || npc.type == NPCID.OldMan) continue;
                if (npc.type >= 0 && npc.type < NPCID.Sets.IsTownPet.Length && NPCID.Sets.IsTownPet[npc.type]) continue;

                // Skip NPC already living right at this exact room anchor
                if (!npc.homeless && Math.Abs(npc.homeTileX - targetTileX) <= 3 && Math.Abs(npc.homeTileY - targetTileY) <= 3)
                {
                    continue;
                }

                int previewPct = EvaluatePricePercentForNpc(npc, targetTileX, targetTileY, false);
                int near25;
                int far120;
                CountPreviewNeighbors(i, targetTileX, targetTileY, out near25, out far120);

                // Quick current price (using localPlayer's current ShopHelper snapshot or approximate home)
                int curPct = 100;
                try
                {
                    curPct = (int)Math.Round(simShopHelper.GetShoppingSettings(localPlayer, npc).PriceAdjustment * 100.0);
                }
                catch
                {
                    curPct = 100;
                }

                raw.Add(new NpcRoomCandidate
                {
                    NpcIndex = i,
                    NpcType = npc.type,
                    NpcName = string.IsNullOrEmpty(npc.TypeName) ? (npc.GivenOrTypeName ?? "NPC") : npc.TypeName,
                    CurrentPricePercent = curPct,
                    PreviewPricePercent = previewPct,
                    DeltaPercent = previewPct - curPct,
                    PreviewCanSellPylon = previewPct <= 85,
                    PreviewOvercrowded = near25 > 2
                });
            }

            List<NpcRoomCandidate> ranked = TownNpcPlanner.RankRoomCandidates(raw, maxCount);
            for (int i = 0; i < ranked.Count; i++)
            {
                cachedRoomCandidates.Add(ranked[i]);
            }
            return cachedRoomCandidates;
        }

        private int EvaluatePricePercentForNpc(NPC sourceNpc, int homeTileX, int homeTileY, bool homeless)
        {
            try
            {
                simNpc.active = true;
                simNpc.whoAmI = sourceNpc.whoAmI;
                simNpc.type = sourceNpc.type;
                simNpc.townNPC = true;
                simNpc.homeless = homeless;
                simNpc.homeTileX = homeTileX;
                simNpc.homeTileY = homeTileY;
                simNpc.loveStruck = sourceNpc.loveStruck;
                simNpc.width = sourceNpc.width > 0 ? sourceNpc.width : 18;
                simNpc.height = sourceNpc.height > 0 ? sourceNpc.height : 40;
                simNpc.position = new Vector2(homeTileX * TileSize, Math.Max(0f, (homeTileY - 2) * TileSize));

                ShoppingSettings ss = simShopHelper.GetShoppingSettings(simPlayer, simNpc);
                return (int)Math.Round(ss.PriceAdjustment * 100.0);
            }
            catch
            {
                return 100;
            }
        }

        private void EvaluateNeighborImpacts(
            Player localPlayer,
            NPC movedNpc,
            int targetTileX,
            int targetTileY,
            List<int> nearbyIndices,
            List<NpcMoveNeighborImpact> output)
        {
            if (nearbyIndices == null || nearbyIndices.Count == 0 || output == null) return;

            int count = Math.Min(nearbyIndices.Count, 4);
            int[] oldPrices = new int[count];
            int[] oldNear = new int[count];

            // Capture baseline prices for each neighbor before move
            for (int i = 0; i < count; i++)
            {
                NPC nb = Main.npc[nearbyIndices[i]];
                int nx = !nb.homeless && nb.homeTileX > 0 ? nb.homeTileX : (int)(nb.Center.X / TileSize);
                int ny = !nb.homeless && nb.homeTileY > 0 ? nb.homeTileY : (int)(nb.Center.Y / TileSize);
                bool unusedEvil;
                ConfigureSimPlayerForTile(localPlayer, nx, ny, out unusedEvil);
                oldPrices[i] = EvaluatePricePercentForNpc(nb, nx, ny, nb.homeless);
                int f120;
                CountPreviewNeighbors(nearbyIndices[i], nx, ny, out oldNear[i], out f120);
            }

            // Temporarily relocate movedNpc's home coordinates on main thread inside strict try/finally
            int savedHomeX = movedNpc.homeTileX;
            int savedHomeY = movedNpc.homeTileY;
            bool savedHomeless = movedNpc.homeless;
            try
            {
                movedNpc.homeTileX = targetTileX;
                movedNpc.homeTileY = targetTileY;
                movedNpc.homeless = false;

                for (int i = 0; i < count; i++)
                {
                    NPC nb = Main.npc[nearbyIndices[i]];
                    int nx = !nb.homeless && nb.homeTileX > 0 ? nb.homeTileX : (int)(nb.Center.X / TileSize);
                    int ny = !nb.homeless && nb.homeTileY > 0 ? nb.homeTileY : (int)(nb.Center.Y / TileSize);
                    bool unusedEvil;
                    ConfigureSimPlayerForTile(localPlayer, nx, ny, out unusedEvil);
                    int newPrice = EvaluatePricePercentForNpc(nb, nx, ny, nb.homeless);
                    int newNear;
                    int f120;
                    CountPreviewNeighbors(nearbyIndices[i], nx, ny, out newNear, out f120);

                    if (newPrice != oldPrices[i] || (newNear > 2 && oldNear[i] <= 2))
                    {
                        output.Add(new NpcMoveNeighborImpact
                        {
                            NpcName = string.IsNullOrEmpty(nb.TypeName) ? (nb.GivenOrTypeName ?? "NPC") : nb.TypeName,
                            OldPricePercent = oldPrices[i],
                            NewPricePercent = newPrice,
                            OldCanSellPylon = oldPrices[i] <= 85,
                            NewCanSellPylon = newPrice <= 85,
                            BecameOvercrowded = newNear > 2 && oldNear[i] <= 2
                        });
                    }
                }
            }
            finally
            {
                movedNpc.homeTileX = savedHomeX;
                movedNpc.homeTileY = savedHomeY;
                movedNpc.homeless = savedHomeless;
            }
        }

        private static List<int> CountPreviewNeighbors(int ignoreWhoAmI, int homeTileX, int homeTileY, out int near25, out int far120)
        {
            near25 = 0;
            far120 = 0;
            var nearby = new List<int>(4);
            if (Main.npc == null) return nearby;

            Vector2 origin = new Vector2(homeTileX, homeTileY);
            int limit = Math.Min(Main.maxNPCs, Main.npc.Length);
            for (int i = 0; i < limit; i++)
            {
                if (i == ignoreWhoAmI) continue;
                NPC other = Main.npc[i];
                if (other == null || !other.active || !other.townNPC) continue;
                if (other.type == NPCID.TravellingMerchant || other.type == NPCID.SkeletonMerchant || other.type == NPCID.OldMan) continue;
                if (other.type >= 0 && other.type < NPCID.Sets.IsTownPet.Length && NPCID.Sets.IsTownPet[other.type]) continue;

                Vector2 otherHome = other.homeless
                    ? other.Center / TileSize
                    : new Vector2(other.homeTileX, other.homeTileY);
                float dist = Vector2.Distance(origin, otherHome);
                if (dist < NeighborRadiusTiles)
                {
                    near25++;
                    nearby.Add(i);
                }
                else if (dist < CrowdingRadiusTiles)
                {
                    far120++;
                }
            }
            return nearby;
        }

        private string ConfigureSimPlayerForTile(Player referencePlayer, int tileX, int tileY, out bool isEvil)
        {
            isEvil = false;
            try
            {
                simMetrics.Scan(new SceneMetricsScanSettings
                {
                    BiomeScanCenterPositionInWorld = new Vector2((tileX + 0.5f) * TileSize, (tileY + 0.5f) * TileSize),
                    PerspectivePlayer = referencePlayer,
                    ScanNPCPositions = false
                });
            }
            catch
            {
            }

            bool sky = tileY < Main.worldSurface * 0.34999999403953552;
            bool overworld = !sky && tileY <= Main.worldSurface;
            bool dirt = tileY > Main.worldSurface && tileY <= Main.rockLayer;
            bool rock = tileY > Main.rockLayer && tileY <= Main.maxTilesY - 200;
            bool underworld = tileY > Main.maxTilesY - 200;
            bool beach = (tileX < 380 || tileX > Main.maxTilesX - 380) && tileY < Main.rockLayer;

            bool corrupt = simMetrics.EnoughTilesForCorruption;
            bool crimson = simMetrics.EnoughTilesForCrimson;
            bool hallow = simMetrics.EnoughTilesForHallow;
            bool snow = simMetrics.EnoughTilesForSnow;
            bool jungle = simMetrics.EnoughTilesForJungle;
            bool desert = simMetrics.EnoughTilesForDesert;
            bool mushroom = simMetrics.EnoughTilesForGlowingMushroom;
            bool dungeon = simMetrics.EnoughTilesForDungeon;
            bool graveyard = simMetrics.EnoughTilesForGraveyard;

            simPlayer.position = new Vector2(tileX * TileSize, Math.Max(0f, (tileY - 2) * TileSize));
            simPlayer.ZoneSkyHeight = sky;
            simPlayer.ZoneOverworldHeight = overworld;
            simPlayer.ZoneDirtLayerHeight = dirt;
            simPlayer.ZoneRockLayerHeight = rock;
            simPlayer.ZoneUnderworldHeight = underworld;
            simPlayer.ZoneBeach = beach;
            simPlayer.ZoneCorrupt = corrupt;
            simPlayer.ZoneCrimson = crimson;
            simPlayer.ZoneHallow = hallow;
            simPlayer.ZoneSnow = snow;
            simPlayer.ZoneJungle = jungle;
            simPlayer.ZoneDesert = desert;
            simPlayer.ZoneUndergroundDesert = desert && tileY > Main.worldSurface;
            simPlayer.ZoneGlowshroom = mushroom;
            simPlayer.ZoneDungeon = dungeon;
            simPlayer.ZoneGraveyard = graveyard;

            isEvil = corrupt || crimson || dungeon;

            var labels = new List<string>(3);
            if (corrupt) labels.Add("腐化");
            if (crimson) labels.Add("猩红");
            if (dungeon) labels.Add("地牢");
            if (mushroom) labels.Add("发光蘑菇");
            if (hallow) labels.Add("神圣");
            if (jungle) labels.Add("丛林");
            if (snow) labels.Add("雪原");
            if (desert) labels.Add("沙漠");
            if (beach) labels.Add("海洋");
            if (underworld) labels.Add("地狱");
            else if (dirt || rock) labels.Add("地下/洞穴");
            else if (labels.Count == 0) labels.Add(sky ? "太空" : "森林");
            return string.Join("+", labels.ToArray());
        }

        private static void ScanPlayerUnlockItems(Player player, TownNpcWorldSnapshot snap)
        {
            if (player == null || player.inventory == null) return;
            long copper = 0;
            bool explosive = false;
            bool gunOrBullet = false;
            bool dye = false;

            int len = Math.Min(58, player.inventory.Length);
            for (int i = 0; i < len; i++)
            {
                Item item = player.inventory[i];
                if (item == null || item.IsAir || item.stack <= 0) continue;

                int t = item.type;
                if (t == ItemID.CopperCoin) copper += item.stack;
                else if (t == ItemID.SilverCoin) copper += (long)item.stack * 100L;
                else if (t == ItemID.GoldCoin) copper += (long)item.stack * 10000L;
                else if (t == ItemID.PlatinumCoin) copper += (long)item.stack * 1000000L;

                if (!explosive && (t == ItemID.Bomb || t == ItemID.StickyBomb || t == ItemID.BouncyBomb ||
                    t == ItemID.Dynamite || t == ItemID.StickyDynamite || t == ItemID.BouncyDynamite ||
                    t == ItemID.Grenade || t == ItemID.StickyGrenade || t == ItemID.BouncyGrenade ||
                    t == ItemID.BombFish || t == ItemID.ScarabBomb || t == ItemID.Beenade ||
                    t == ItemID.DryBomb || t == ItemID.WetBomb || t == ItemID.LavaBomb || t == ItemID.HoneyBomb))
                {
                    explosive = true;
                }

                if (!gunOrBullet && (item.useAmmo == AmmoID.Bullet || item.ammo == AmmoID.Bullet))
                {
                    gunOrBullet = true;
                }

                if (!dye && (item.dye > 0 || t == ItemID.StrangePlant1 || t == ItemID.StrangePlant2 ||
                    t == ItemID.StrangePlant3 || t == ItemID.StrangePlant4 ||
                    t == ItemID.RedHusk || t == ItemID.CyanHusk || t == ItemID.VioletHusk ||
                    t == ItemID.BlueBerries || t == ItemID.YellowMarigold || t == ItemID.GreenMushroom ||
                    t == ItemID.TealMushroom || t == ItemID.PinkPricklyPear || t == ItemID.SkyBlueFlower ||
                    t == ItemID.LimeKelp || t == ItemID.OrangeBloodroot || t == ItemID.PurpleMucos ||
                    t == ItemID.BlackInk))
                {
                    dye = true;
                }
            }

            snap.PlayerCoinsCopper = copper;
            snap.PlayerHasExplosive = explosive;
            snap.PlayerHasGunOrBullet = gunOrBullet;
            snap.PlayerHasDyeItem = dye;
        }

        internal static string FormatChecklistReadyLine(TownNpcChecklistSummary summary)
        {
            if (summary == null) return string.Empty;
            string prefix = "待入住NPC (" + summary.PresentCount.ToString(CultureInfo.InvariantCulture) + "/" +
                summary.TotalStandardCount.ToString(CultureInfo.InvariantCulture) + "): ";
            if (summary.ReadyEntries.Count > 0)
            {
                var names = new List<string>(5);
                int show = Math.Min(summary.ReadyEntries.Count, 5);
                for (int i = 0; i < show; i++)
                {
                    names.Add(summary.ReadyEntries[i].Name);
                }
                string suffix = summary.ReadyEntries.Count > show
                    ? (" 等" + summary.ReadyEntries.Count.ToString(CultureInfo.InvariantCulture) + "位")
                    : string.Empty;
                return prefix + "可入住(缺房) " + string.Join("·", names.ToArray()) + suffix;
            }
            if (summary.ActionableEntries.Count == 0 && summary.LockedEntries.Count == 0)
            {
                return prefix + "全部标准城镇NPC已入住 ✓";
            }
            return prefix + "当前无等房NPC · 待解锁 " +
                (summary.ActionableEntries.Count + summary.LockedEntries.Count).ToString(CultureInfo.InvariantCulture) + "位";
        }

        internal static string FormatChecklistGapLine(TownNpcChecklistSummary summary)
        {
            if (summary == null) return string.Empty;
            var parts = new List<string>(4);
            int maxActionable = Math.Min(summary.ActionableEntries.Count, 3);
            for (int i = 0; i < maxActionable; i++)
            {
                TownNpcGapEntry e = summary.ActionableEntries[i];
                parts.Add(e.Name + "(" + e.Hint + ")");
            }

            int remainingActionable = summary.ActionableEntries.Count - maxActionable;
            if (parts.Count == 0 && summary.LockedEntries.Count > 0)
            {
                int maxLocked = Math.Min(summary.LockedEntries.Count, 2);
                for (int i = 0; i < maxLocked; i++)
                {
                    TownNpcGapEntry e = summary.LockedEntries[i];
                    parts.Add(e.Name + "(" + e.Hint + ")");
                }
                int remLocked = summary.LockedEntries.Count - maxLocked;
                if (remLocked > 0) parts.Add("+" + remLocked.ToString(CultureInfo.InvariantCulture) + "位后续进度");
                return "下阶段NPC: " + string.Join(" · ", parts.ToArray());
            }

            if (parts.Count == 0) return string.Empty;
            if (remainingActionable > 0) parts.Add("+" + remainingActionable.ToString(CultureInfo.InvariantCulture) + "位可补");
            if (summary.LockedEntries.Count > 0) parts.Add("另有" + summary.LockedEntries.Count.ToString(CultureInfo.InvariantCulture) + "位需推Boss");
            return "缺口清单: " + string.Join(" · ", parts.ToArray());
        }
    }
}
