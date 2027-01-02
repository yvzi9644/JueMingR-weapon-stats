using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using JueMingR.Features.WeaponStats;
using JueMingR.Platform.Settings;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.ItemDropRules;
using Terraria.GameInput;
using Terraria.ID;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // MiniHUD-style world-space overlay + compact floating control bar for:
    //   1. Vanilla 1.4.6.2 Effective Safe Zone (No-Spawn): union of GetSpawnArea safeArea (124x78)
    //      and CheckNotSpawningOnScreen (~128x81), anchored at player top-left tile / Center
    //   2. Vanilla 1.4.6.2 Active Spawn Zone: 168 x 104 tiles anchored at player.position.ToTileCoordinates()
    //   3. Vanilla 1.4.6.2 Biome Detection Area: 169 x 124 tiles (SceneMetrics.ZoneScanSize)
    //   4. Stuck / Off-screen Hostile Mob locator + live mob/slot counter
    //   5. Pin/Lock center tile (AFK spot anchor) so players can fly out and build boundaries
    internal sealed class SpawnZoneOverlayHud
    {
        // Stuck-mob / banner scan half-extents scaled to 1.4.6.2 1920x1200 active area
        private const int ActiveRangeX = 126;
        private const int ActiveRangeY = 79;
        // Vanilla 1.4.6.2 SceneMetrics.TownNPCRectSize = (3840, 2400) px = 240 x 150 tiles (+/-120 X, +/-75 Y)
        private const float DefaultTownRangeX = 120f;
        private const float DefaultTownRangeY = 75f;
        // 2D biome contour map: +/-120 x +/-72 tiles (241x145 exact grid via time-sliced 2D prefix sums)
        private const int ContourHalfX = 120;
        private const int ContourHalfY = 72;
        private const int ContourChannels = 12;
        private const int PrefixSliceCount = 8;
        private const int EvalSliceCount = 4;

        private const float TileSize = 16f;
        private const float PanelWidth = 508f;
        private const float PadX = 10f;
        private const float PadY = 7f;
        private const float ScreenMargin = 8f;
        private const int MaxOffscreenIndicators = 12;

        private static readonly Color WindowTint = new Color(235, 235, 235, 238);
        private static Color TitleColor { get { return UiTheme.TopAccent; } }
        private static Color HintColor { get { return UiTheme.TextMuted; } }
        private static Color DividerColor { get { return UiTheme.Divider; } }
        private static Color BtnIdleBg { get { return UiTheme.BtnIdleBg; } }
        private static Color BtnIdleBorder { get { return UiTheme.BtnIdleBorder; } }
        private static Color BtnIdleText { get { return UiTheme.TextMuted; } }

        private static readonly Color SafeColor = new Color(70, 230, 160);
        private static readonly Color SpawnColor = new Color(255, 155, 56);
        private static readonly Color BiomeColor = new Color(194, 130, 255);
        private static readonly Color TransitionColor = new Color(88, 245, 220);
        private static readonly Color WaterBtnColor = new Color(96, 215, 255);
        private static readonly Color NpcHappyBtnColor = new Color(255, 198, 112);
        private static readonly Color ArenaBuffBtnColor = new Color(255, 132, 168);
        private static readonly Color TorchLuckBtnColor = new Color(255, 214, 92);
        private static readonly Color HousingBtnColor = new Color(136, 234, 152);
        private static readonly Color ClentaminatorBtnColor = new Color(92, 232, 245);
        private static readonly Color PickupBtnColor = new Color(255, 168, 226);
        private static readonly Color TreeClearBtnColor = new Color(122, 232, 148);
        private static readonly Color BuildReachBtnColor = new Color(128, 206, 255);
        private static readonly Color StorageBtnColor = new Color(255, 206, 118);
        private static readonly Color SpawnSurfaceBtnColor = new Color(255, 96, 108);
        private static readonly Color BuildRulerBtnColor = new Color(110, 240, 232);
        private static readonly Color WireDiagBtnColor = new Color(255, 134, 102);
        private static readonly Color HerbBloomBtnColor = new Color(168, 242, 118);
        private const int TorchLuckHalfRange = 20;
        private const float NpcNeighborRadiusTiles = 25f;
        private const float NpcCrowdingRadiusTiles = 120f;
        private static readonly Color StuckMobColor = new Color(255, 92, 92);
        private static readonly Color FarMobColor = new Color(255, 206, 86);
        private static readonly Color PinColor = new Color(255, 216, 77);

        private struct MobMarker
        {
            public string Name;
            public Vector2 WorldCenter;
            public Rectangle WorldHitbox;
            public int DistTiles;
            public bool InSpawnRange;
        }

        private struct BiomeTileStat
        {
            public string Label;
            public int Count;
            public int Threshold;
            public Color Color;
        }

        private struct BiomeDetailLine
        {
            public string Text;
            public Color Color;
        }

        private sealed class SceneMetricReader
        {
            public readonly string Label;
            public readonly Color Color;
            public readonly int FallbackThreshold;
            public readonly int SkyblockThreshold;
            public readonly string[] CountNames;
            public readonly string[] ThresholdNames;
            public PropertyInfo CountProp;
            public FieldInfo CountField;
            public PropertyInfo ThresholdProp;
            public FieldInfo ThresholdField;

            public SceneMetricReader(string label, Color color, int fallbackThreshold, int skyblockThreshold, string[] countNames, string[] thresholdNames)
            {
                Label = label;
                Color = color;
                FallbackThreshold = fallbackThreshold;
                SkyblockThreshold = skyblockThreshold;
                CountNames = countNames;
                ThresholdNames = thresholdNames;
            }
        }

        private static bool sceneReadersInit;
        private static readonly SceneMetricReader[] SceneReaders =
        {
            new SceneMetricReader("神圣", new Color(255, 165, 240), 125, 0, new[] { "HolyTileCount" }, new[] { "HallowTileThreshold" }),
            new SceneMetricReader("腐化", new Color(175, 130, 255), 300, 0, new[] { "EvilTileCount" }, new[] { "CorruptionTileThreshold" }),
            new SceneMetricReader("猩红", new Color(255, 110, 110), 300, 0, new[] { "BloodTileCount" }, new[] { "CrimsonTileThreshold" }),
            new SceneMetricReader("丛林", new Color(120, 235, 110), 140, 0, new[] { "JungleTileCount" }, new[] { "JungleTileThreshold" }),
            new SceneMetricReader("雪原", new Color(165, 230, 255), 1500, 300, new[] { "SnowTileCount" }, new[] { "SnowTileThreshold" }),
            new SceneMetricReader("沙漠", new Color(255, 215, 125), 1500, 300, new[] { "SandTileCount" }, new[] { "DesertTileThreshold" }),
            new SceneMetricReader("蘑菇", new Color(115, 165, 255), 100, 0, new[] { "MushroomTileCount" }, new[] { "MushroomTileThreshold" }),
            new SceneMetricReader("地牢", new Color(175, 195, 215), 250, 0, new[] { "DungeonTileCount" }, new[] { "DungeonTileThreshold" }),
            new SceneMetricReader("陨石", new Color(255, 150, 95), 75, 0, new[] { "MeteorTileCount" }, new[] { "MeteorTileThreshold" }),
            new SceneMetricReader("墓地", new Color(195, 195, 205), 7, 0, new[] { "GraveyardTileCount", "GraveMarkerCount" }, new[] { "GraveyardTileMin", "GraveyardTileThreshold" }),
            new SceneMetricReader("微光", new Color(220, 175, 255), 300, 0, new[] { "ShimmerTileCount" }, new[] { "ShimmerTileThreshold" })
        };

        private readonly HostWeaponStats host;
        private readonly List<MobMarker> cachedMobs = new List<MobMarker>(64);
        private readonly List<BiomeTileStat> cachedBiomeStats = new List<BiomeTileStat>(12);
        private struct BiomeBoundaryInfo
        {
            public bool Computed;
            public bool Found;
            public int DistTiles;
            public int BoundaryTile;
            public string TransitionLabel;
        }

        private readonly List<BiomeDetailLine> cachedBiomeDetails = new List<BiomeDetailLine>(6);
        private int cachedDungeonTiles;
        private int cachedSandTiles;
        private int cachedSandThreshold = 1500;
        private int cachedTownNpcCount;
        private readonly SceneMetrics anchorScene = new SceneMetrics();
        private uint lastBiomeScanTick;
        private int lastBiomeAnchorX = int.MinValue;
        private int lastBiomeAnchorY = int.MinValue;

        private struct ContourSegment
        {
            public float X1;
            public float Y1;
            public float X2;
            public float Y2;
            public Color Color;
            public bool TouchesAnchorBiome;
            public string Label;
            public bool IsHorizontal;
        }

        // Static tile-to-biome-channel bitmask lookup (initialized once)
        private static bool tileMaskInit;
        private static ushort[] tileBiomeMask;
        private static bool oceanFnInit;
        private static Func<int, int, bool> nativeOceanDepths;

        // Time-sliced 2D biome contour map (Prefix-Sum + merged segments)
        private readonly BiomeBoundaryInfo[] boundaries = new BiomeBoundaryInfo[4];
        private readonly List<ContourSegment> contourSegments = new List<ContourSegment>(128);
        private readonly List<Vector2> cachedTownNpcTiles = new List<Vector2>(32);
        private readonly List<Vector2> drawnLabelSpots = new List<Vector2>(24);
        private int[] contourPrefix;
        private int[] contourGridSig;
        private readonly int[] contourNativeCenterCounts = new int[11];
        private bool contourHasNativeCenter;
        private readonly int[] contourCalibOffset = new int[11];
        private int contourPrefixStride;
        private int contourPrefixRows;
        private int contourBoxMinX;
        private int contourBoxMinY;
        private int contourBoxW;
        private int contourBoxH;
        private int contourGridMinX;
        private int contourGridMinY;
        private int contourGridW;
        private int contourGridH;
        private int contourScanHalfL;
        private int contourScanHalfT;
        private int contourScanW;
        private int contourScanH;
        private int contourAnchorX = int.MinValue;
        private int contourAnchorY = int.MinValue;
        private int contourCenterX = int.MinValue;
        private int contourCenterY = int.MinValue;
        private uint contourCompletedTick;
        private int contourBuildPhase = 13; // 0..7 prefix slices, 8..11 grid eval slices, 12 segment merge, 13 idle
        private int contourNextRow;
        private int contourNextEvalRow;
        private bool contourReady;

        private struct LiquidPoolInfo
        {
            public bool Valid;
            public bool FromBobber;
            public int LiquidType; // 0=Water, 1=Lava, 2=Honey, 3=Shimmer
            public int TileCount;
            public bool Capped;
            public bool IsOcean;
            public int SurfaceLeftX;
            public int SurfaceRightX;
            public int SurfaceY;
            public Vector2 AnchorWorld;
            public string SummaryText;
            public Color Color;
        }

        private LiquidPoolInfo cachedPool;
        private int lastPoolSampleX = int.MinValue;
        private int lastPoolSampleY = int.MinValue;
        private uint lastPoolScanTick;

        private struct NpcHappinessInfo
        {
            public int WhoAmI;
            public string Name;
            public Vector2 BodyTopWorld;
            public Vector2 HomeWorld;
            public bool HasHome;
            public bool IsPet;
            public int PricePercent;
            public int Neighbors25;
            public int FarNeighbors120;
            public bool Overcrowded;
            public bool CanSellPylon;
        }

        private readonly ShopHelper npcShopHelper = new ShopHelper();
        private readonly List<NpcHappinessInfo> cachedNpcHappiness = new List<NpcHappinessInfo>(32);
        private uint lastNpcHappyTick;
        private int focusedNpcIndex = -1;

        private struct ArenaBuffTile
        {
            public int Kind; // 0=Campfire,1=HeartLantern,2=StarBottle,3=Bast,4=Sunflower,5=WaterCandle,6=PeaceCandle,7=ShadowCandle,8=Gnome
            public int TileX;
            public int TileY;
            public Vector2 CenterWorld;
        }

        private readonly List<ArenaBuffTile> cachedArenaBuffs = new List<ArenaBuffTile>(128);
        private readonly HashSet<long> cachedArenaBuffKeys = new HashSet<long>();
        private int cachedArenaBuffWorldId = int.MinValue;
        private readonly bool[] arenaBuffActiveAtPlayer = new bool[9];
        private uint lastArenaBuffTick;
        private int lastArenaBuffX = int.MinValue;
        private int lastArenaBuffY = int.MinValue;
        private MissingBannerSummary cachedArenaBannerSummary;
        private uint lastArenaBannerScanTick;
        private readonly HashSet<int> arenaOwnedBannerItems = new HashSet<int>();
        private readonly List<MissingBannerEntry> arenaRawMissingBanners = new List<MissingBannerEntry>(16);
        private static int resolvedHeartLanternStyle = -1;
        private static int resolvedStarBottleStyle = -1;

        private struct TorchScanMarker
        {
            public int TileX;
            public int TileY;
            public int Style;
            public int Verdict; // +1 good, -1 bad, 0 neutral
        }

        private readonly List<TorchScanMarker> cachedTorchMarkers = new List<TorchScanMarker>(64);
        private int cachedGoodTorchCount;
        private int cachedBadTorchCount;
        private bool cachedTorchLuckEligible;
        private bool cachedTorchBlockedBiome;
        private float cachedNativeTorchLuck;
        private float cachedNativeTotalLuck;
        private uint lastTorchScanTick;
        private int lastTorchScanX = int.MinValue;
        private int lastTorchScanY = int.MinValue;
        private static bool luckReflectInit;
        private static FieldInfo playerTorchLuckField;
        private static PropertyInfo playerTorchLuckProp;
        private static FieldInfo playerLuckField;
        private static PropertyInfo playerLuckProp;

        private struct HousingDiagInfo
        {
            public bool ValidSample;
            public bool Enclosed;
            public bool IsValid;
            public int TotalTiles;
            public int InteriorTiles;
            public int MinX;
            public int MaxX;
            public int MinY;
            public int MaxY;
            public bool HasLight;
            public bool HasTable;
            public bool HasChair;
            public bool HasDoor;
            public bool HasWallGap;
            public int EvilScore;
            public string StatusText;
        }

        private HousingDiagInfo cachedHousing;
        private int lastHousingTileX = int.MinValue;
        private int lastHousingTileY = int.MinValue;
        private uint lastHousingTick;

        private int activeClentaminatorRange; // 0=none, 60=Clentaminator, 95=Terraformer
        private int activeClentaminatorWidth; // 5 or 7

        private struct PickupRangeState
        {
            public bool Valid;
            public int ItemPx;
            public int HeartPx;
            public int ManaPx;
            public int CoinPx;
            public bool HasTreasureMagnet;
        }

        private PickupRangeState cachedPickup;
        private static Item probeGrabNormal;
        private static Item probeGrabHeart;
        private static Item probeGrabMana;
        private static Item probeGrabCoin;

        private struct TreeSaplingCheck
        {
            public int TileX;
            public int TileY;
            public int ReqHeight;
            public int BlockX;
            public int BlockY;
            public bool CanGrow;
            public string Reason;
        }

        private readonly List<TreeSaplingCheck> cachedSaplings = new List<TreeSaplingCheck>(96);
        private TreeSaplingCheck cachedPreviewSapling;
        private bool hasPreviewSapling;
        private int cachedSaplingOkCount;
        private int cachedSaplingBadCount;
        private uint lastTreeScanTick;
        private int lastTreeScanX = int.MinValue;
        private int lastTreeScanY = int.MinValue;

        private struct BuildReachState
        {
            public bool Valid;
            public int MinX;
            public int MaxX;
            public int MinY;
            public int MaxY;
            public int RangeX;
            public int RangeY;
            public int Boost;
            public string ModeLabel;
            public bool IsToolOrBlock;
        }

        private BuildReachState cachedBuildReach;

        private struct StorageRangeState
        {
            public bool Valid;
            public int ChestsInRange;
            public int CraftMinX;
            public int CraftMinY;
            public int CraftMaxX;
            public int CraftMaxY;
            public bool AteArtisanBread;
        }

        private StorageRangeState cachedStorage;
        private readonly List<Point> cachedChestsInRange = new List<Point>(64);
        private uint lastStorageScanTick;
        private int lastStorageScanX = int.MinValue;
        private int lastStorageScanY = int.MinValue;

        private static readonly FieldInfo PlayerSlotsMinionsField = typeof(Player).GetField("slotsMinions", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo ProjMinionSlotsField = typeof(Projectile).GetField("minionSlots", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private int peakPotionDelay = 3600;

        private bool hoveringPinBtn;

        private bool dragging;
        private Vector2 dragOffset;
        private bool leftTail;
        private bool prevLeftDown;
        private bool prevRightDown;
        private bool prevMiddleDown;
        private bool collapsed;

        private bool anchorPinned;
        private int pinnedTileX;
        private int pinnedTileY;
        private Vector2 pinnedPlayerPosition;
        private Vector2 pinnedPlayerCenter;

        private int liveHostileCount;
        private float liveHostileSlots;

        private F5Rect titleBarRect;
        private F5Rect safeBtnRect;
        private F5Rect spawnBtnRect;
        private F5Rect biomeBtnRect;
        private F5Rect contourBtnRect;
        private F5Rect poolBtnRect;
        private F5Rect npcHappyBtnRect;
        private F5Rect arenaBuffBtnRect;
        private F5Rect torchLuckBtnRect;
        private F5Rect housingBtnRect;
        private F5Rect clentaminatorBtnRect;
        private F5Rect pickupBtnRect;
        private F5Rect treeClearBtnRect;
        private F5Rect buildReachBtnRect;
        private F5Rect storageBtnRect;
        private F5Rect spawnSurfaceBtnRect;
        private F5Rect buildRulerBtnRect;
        private F5Rect wireDiagBtnRect;
        private F5Rect herbBloomBtnRect;

        private struct WireTileNode
        {
            public int X;
            public int Y;
            public byte ColorMask;
            public bool HasActuator;
        }

        private struct WireDeviceMarker
        {
            public int X;
            public int Y;
            public string Label;
            public Color Color;
        }

        private struct StatueCapInfo
        {
            public bool Valid;
            public int TileX;
            public int TileY;
            public string Name;
            public string CooldownText;
            public int Count300;
            public int Count800;
            public int CountWorld;
        }

        private struct HerbTileMarker
        {
            public int X;
            public int Y;
            public byte Stage; // 0=immature(82), 1=mature(83), 2=blooming(84)
            public byte Species; // 0..6
        }

        private readonly List<WireTileNode> cachedWireTiles = new List<WireTileNode>(512);
        private readonly List<WireDeviceMarker> cachedWireDevices = new List<WireDeviceMarker>(64);
        private StatueCapInfo cachedStatueCap;
        private int cachedWireActuatorCount;
        private int lastWireHoverX = int.MinValue;
        private int lastWireHoverY = int.MinValue;
        private uint lastWireScanTick;

        private readonly List<HerbTileMarker> cachedHerbs = new List<HerbTileMarker>(256);
        private int cachedHerbBloomCount;
        private int cachedHerbMatureCount;
        private int cachedHerbImmatureCount;
        private uint lastHerbScanTick;

        // Build ruler (2-point measurement) + symmetry axis state
        // 0 = idle (symmetry only), 1 = point A set (live measuring to cursor), 2 = A & B locked
        private int rulerStage;
        private int rulerAx;
        private int rulerAy;
        private int rulerBx;
        private int rulerBy;
        private bool rulerDragging;
        private int rulerDragGrabX;
        private int rulerDragGrabY;
        private int rulerDragOrigAx;
        private int rulerDragOrigAy;
        private int rulerDragOrigBx;
        private int rulerDragOrigBy;

        private struct SpawnSurfaceSpan
        {
            public int Y;
            public int X0;
            public int X1;
            public bool InWater;
            public bool BelowCenter;
        }

        private readonly List<SpawnSurfaceSpan> cachedSpawnLeaks = new List<SpawnSurfaceSpan>(256);
        private int cachedSpawnLeakTotalTiles;
        private int cachedSpawnLeakUpperTiles;
        private int cachedSpawnLeakLowerTiles;
        private int cachedSpawnLeakWaterTiles;
        private int lastSpawnLeakAnchorX = int.MinValue;
        private int lastSpawnLeakAnchorY = int.MinValue;
        private Rectangle lastSpawnLeakSpawnRect;
        private Rectangle lastSpawnLeakSafeRect;
        private uint lastSpawnLeakTick;
        private F5Rect mobBtnRect;
        private F5Rect pinBtnRect;

        internal bool Visible { get; private set; }
        internal bool IsDragging { get { return dragging || rulerDragging; } }
        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }
        internal F5Rect Bounds { get; private set; }

        internal SpawnZoneOverlayHud(HostWeaponStats host)
        {
            this.host = host;
        }

        internal void Clear()
        {
            Visible = false;
            OwnsPointer = false;
            ConsumeLeft = false;
            dragging = false;
            rulerDragging = false;
            leftTail = false;
            prevLeftDown = false;
            prevRightDown = false;
            Bounds = default(F5Rect);
            cachedMobs.Clear();
            cachedBiomeStats.Clear();
            cachedBiomeDetails.Clear();
            cachedDungeonTiles = 0;
            cachedSandTiles = 0;
            cachedTownNpcCount = 0;
            lastBiomeAnchorX = int.MinValue;
            contourAnchorX = int.MinValue;
            contourAnchorY = int.MinValue;
            contourCenterX = int.MinValue;
            contourCenterY = int.MinValue;
            contourBuildPhase = 13;
            contourReady = false;
            contourSegments.Clear();
            cachedPool = default(LiquidPoolInfo);
            lastPoolSampleX = int.MinValue;
            lastPoolSampleY = int.MinValue;
            cachedNpcHappiness.Clear();
            focusedNpcIndex = -1;
            for (int i = 0; i < 4; i++) boundaries[i] = default(BiomeBoundaryInfo);
            lastBiomeAnchorY = int.MinValue;
            cachedPickup = default(PickupRangeState);
            cachedSaplings.Clear();
            hasPreviewSapling = false;
            cachedSaplingOkCount = 0;
            cachedSaplingBadCount = 0;
            lastTreeScanX = int.MinValue;
            lastTreeScanY = int.MinValue;
            cachedBuildReach = default(BuildReachState);
            cachedStorage = default(StorageRangeState);
            cachedChestsInRange.Clear();
            lastStorageScanX = int.MinValue;
            lastStorageScanY = int.MinValue;
            liveHostileCount = 0;
            liveHostileSlots = 0f;
        }

        internal void ResetAnchor()
        {
            anchorPinned = false;
        }

        private bool TryGetAnchorTile(Player player, out int anchorX, out int anchorY, out int playerTileX, out int playerTileY)
        {
            anchorX = 0;
            anchorY = 0;
            playerTileX = 0;
            playerTileY = 0;
            if (player == null || !player.active) return false;

            playerTileX = (int)(player.Center.X / TileSize);
            playerTileY = (int)(player.Center.Y / TileSize);

            if (anchorPinned)
            {
                anchorX = pinnedTileX;
                anchorY = pinnedTileY;
            }
            else
            {
                anchorX = playerTileX;
                anchorY = playerTileY;
            }
            return true;
        }

        private void RefreshMobSnapshot(Player player, int anchorX, int anchorY, Rectangle spawnTiles)
        {
            cachedMobs.Clear();
            liveHostileCount = 0;
            liveHostileSlots = 0f;
            if (Main.npc == null || player == null) return;

            int activeHalfX = Math.Max(ActiveRangeX, (spawnTiles.Width / 2) + 30);
            int activeHalfY = Math.Max(ActiveRangeY, (spawnTiles.Height / 2) + 22);
            Vector2 anchorWorld = new Vector2((anchorX + 0.5f) * TileSize, (anchorY + 0.5f) * TileSize);
            for (int i = 0; i < Main.maxNPCs && i < Main.npc.Length; i++)
            {
                NPC npc = Main.npc[i];
                if (npc == null || !npc.active || npc.life <= 0 || npc.hide) continue;
                if (npc.friendly || npc.townNPC || npc.CountsAsACritter) continue;
                if (npc.type == NPCID.TargetDummy || npc.type == NPCID.WindyBalloon || npc.type == NPCID.BoundTownSlimePurple) continue;
                if (npc.dontTakeDamage && npc.immortal) continue;
                if (npc.npcSlots <= 0f) continue;

                float dxTiles = (npc.Center.X - anchorWorld.X) / TileSize;
                float dyTiles = (npc.Center.Y - anchorWorld.Y) / TileSize;

                // Count active hostile slots within active radar range around the anchor
                if (Math.Abs(dxTiles) > activeHalfX || Math.Abs(dyTiles) > activeHalfY) continue;

                liveHostileCount++;
                liveHostileSlots += npc.npcSlots;

                if (npc.boss) continue;

                int distTiles = (int)Math.Round(Math.Sqrt(dxTiles * dxTiles + dyTiles * dyTiles));
                int npcTileX = (int)(npc.Center.X / TileSize);
                int npcTileY = (int)(npc.Center.Y / TileSize);
                bool inSpawn = spawnTiles.Contains(npcTileX, npcTileY);
                string name = string.IsNullOrEmpty(npc.GivenOrTypeName) ? "敌怪" : npc.GivenOrTypeName;
                cachedMobs.Add(new MobMarker
                {
                    Name = name,
                    WorldCenter = npc.Center,
                    WorldHitbox = npc.Hitbox,
                    DistTiles = distTiles,
                    InSpawnRange = inSpawn
                });
            }

            if (cachedMobs.Count > 1)
            {
                cachedMobs.Sort(CompareMobMarkers);
            }
        }

        private static int CompareMobMarkers(MobMarker a, MobMarker b)
        {
            if (a.InSpawnRange != b.InSpawnRange) return a.InSpawnRange ? -1 : 1;
            return a.DistTiles.CompareTo(b.DistTiles);
        }

        internal void UpdateInteraction(bool canInteract)
        {
            if (!host.SpawnZoneEnabled || Main.hideUI || Main.mapFullscreen || Main.gameMenu || Main.dedServ)
            {
                Clear();
                return;
            }

            if (!canInteract || (Main.instance == null || !Main.instance.IsActive) || !FocusHelper.IsSelectedApplication ||
                Main.gamePaused || Main.ingameOptionsWindow || Main.inFancyUI || Main.blockInput || !Visible)
            {
                dragging = false;
                rulerDragging = false;
                OwnsPointer = false;
                ConsumeLeft = false;
                leftTail = false;
                prevLeftDown = false;
                prevRightDown = false;
                prevMiddleDown = PlayerInput.MouseInfo.MiddleButton == ButtonState.Pressed;
                return;
            }

            Matrix uiMatrix = Main.UIScaleMatrix;
            if (uiMatrix.M11 <= 0f || uiMatrix.M22 <= 0f) return;

            MouseState mouse = PlayerInput.MouseInfo;
            float mx = mouse.X / uiMatrix.M11;
            float my = mouse.Y / uiMatrix.M22;

            bool middleDown = mouse.MiddleButton == ButtonState.Pressed;
            bool middleJustPressed = middleDown && !prevMiddleDown;
            prevMiddleDown = middleDown;
            bool leftDown = mouse.LeftButton == ButtonState.Pressed;
            bool leftPressed = leftDown && !prevLeftDown;
            bool rightDown = mouse.RightButton == ButtonState.Pressed;
            bool altDown = Main.keyState.IsKeyDown(Keys.LeftAlt) || Main.keyState.IsKeyDown(Keys.RightAlt);
            bool dragHold = middleDown || (altDown && leftDown);
            bool dragStart = middleJustPressed || (altDown && leftPressed);

            Vector2 screenNow = ScreenSize();
            float curUiW = screenNow.X / uiMatrix.M11;
            float curUiH = screenNow.Y / uiMatrix.M22;
            bool inside = Bounds.Contains(mx, my);
            bool clickedControl = false;
            bool showRulerNow = host != null && host.Preferences.Value.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerBuildRuler);
            if (!showRulerNow || rulerStage != 2)
            {
                rulerDragging = false;
            }

            if (rulerDragging)
            {
                if (!dragHold)
                {
                    rulerDragging = false;
                }
                else
                {
                    int htx = Player.tileTargetX;
                    int hty = Player.tileTargetY;
                    int moveDx = htx - rulerDragGrabX;
                    int moveDy = hty - rulerDragGrabY;
                    int minOrigX = Math.Min(rulerDragOrigAx, rulerDragOrigBx);
                    int maxOrigX = Math.Max(rulerDragOrigAx, rulerDragOrigBx);
                    int minOrigY = Math.Min(rulerDragOrigAy, rulerDragOrigBy);
                    int maxOrigY = Math.Max(rulerDragOrigAy, rulerDragOrigBy);
                    if (minOrigX + moveDx < 1) moveDx = 1 - minOrigX;
                    if (maxOrigX + moveDx > Main.maxTilesX - 2) moveDx = (Main.maxTilesX - 2) - maxOrigX;
                    if (minOrigY + moveDy < 1) moveDy = 1 - minOrigY;
                    if (maxOrigY + moveDy > Main.maxTilesY - 2) moveDy = (Main.maxTilesY - 2) - maxOrigY;
                    rulerAx = rulerDragOrigAx + moveDx;
                    rulerBx = rulerDragOrigBx + moveDx;
                    rulerAy = rulerDragOrigAy + moveDy;
                    rulerBy = rulerDragOrigBy + moveDy;
                }
            }
            else if (!dragging)
            {
                if (inside && dragStart)
                {
                    dragging = true;
                    dragOffset = new Vector2(mx - Bounds.X, my - Bounds.Y);
                }
                else if (!inside && dragStart && showRulerNow && rulerStage == 2)
                {
                    int htx = Player.tileTargetX;
                    int hty = Player.tileTargetY;
                    int rMinX = Math.Min(rulerAx, rulerBx);
                    int rMaxX = Math.Max(rulerAx, rulerBx);
                    int rMinY = Math.Min(rulerAy, rulerBy);
                    int rMaxY = Math.Max(rulerAy, rulerBy);
                    if (htx >= rMinX && htx <= rMaxX && hty >= rMinY && hty <= rMaxY)
                    {
                        rulerDragging = true;
                        rulerDragGrabX = htx;
                        rulerDragGrabY = hty;
                        rulerDragOrigAx = rulerAx;
                        rulerDragOrigAy = rulerAy;
                        rulerDragOrigBx = rulerBx;
                        rulerDragOrigBy = rulerBy;
                    }
                }
                else if (inside && !altDown && leftPressed)
                {
                    if (titleBarRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        collapsed = !collapsed;
                    }
                    else if (!collapsed && safeBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.ToggleSpawnZoneLayer(WeaponStatsPreferences.SpawnLayerSafe);
                    }
                    else if (!collapsed && spawnBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.ToggleSpawnZoneLayer(WeaponStatsPreferences.SpawnLayerSpawn);
                    }
                    else if (!collapsed && spawnSurfaceBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.ToggleSpawnZoneLayer(WeaponStatsPreferences.SpawnLayerSpawnSurface);
                    }
                    else if (!collapsed && biomeBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.ToggleSpawnZoneLayer(WeaponStatsPreferences.SpawnLayerBiome);
                    }
                    else if (!collapsed && contourBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.ToggleSpawnZoneLayer(WeaponStatsPreferences.SpawnLayerBiomeContour);
                    }
                    else if (!collapsed && poolBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.ToggleSpawnZoneLayer(WeaponStatsPreferences.SpawnLayerLiquidPool);
                    }
                    else if (!collapsed && wireDiagBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.ToggleSpawnZoneLayer(WeaponStatsPreferences.SpawnLayerWireDiag);
                    }
                    else if (!collapsed && herbBloomBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.ToggleSpawnZoneLayer(WeaponStatsPreferences.SpawnLayerHerbBloom);
                    }
                    else if (!collapsed && arenaBuffBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.ToggleSpawnZoneLayer(WeaponStatsPreferences.SpawnLayerArenaBuffs);
                    }
                    else if (!collapsed && npcHappyBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.ToggleSpawnZoneLayer(WeaponStatsPreferences.SpawnLayerNpcHappiness);
                    }
                    else if (!collapsed && torchLuckBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.ToggleSpawnZoneLayer(WeaponStatsPreferences.SpawnLayerTorchLuck);
                    }
                    else if (!collapsed && housingBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.ToggleSpawnZoneLayer(WeaponStatsPreferences.SpawnLayerHousing);
                    }
                    else if (!collapsed && clentaminatorBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.ToggleSpawnZoneLayer(WeaponStatsPreferences.SpawnLayerClentaminator);
                    }
                    else if (!collapsed && pickupBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.ToggleSpawnZoneLayer(WeaponStatsPreferences.SpawnLayerPickupRange);
                    }
                    else if (!collapsed && treeClearBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.ToggleSpawnZoneLayer(WeaponStatsPreferences.SpawnLayerTreeClearance);
                    }
                    else if (!collapsed && buildReachBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.ToggleSpawnZoneLayer(WeaponStatsPreferences.SpawnLayerBuildReach);
                    }
                    else if (!collapsed && buildRulerBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.ToggleSpawnZoneLayer(WeaponStatsPreferences.SpawnLayerBuildRuler);
                    }
                    else if (!collapsed && storageBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.ToggleSpawnZoneLayer(WeaponStatsPreferences.SpawnLayerStorageRange);
                    }
                    else if (!collapsed && mobBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.ToggleSpawnZoneLayer(WeaponStatsPreferences.SpawnLayerStuckMobs);
                    }
                    else if (!collapsed && pinBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        ToggleAnchorPin();
                    }
                }
                else if (inside && !altDown && rightDown && !prevRightDown && !collapsed && pinBtnRect.Contains(mx, my))
                {
                    PinAtCurrentPlayer();
                }
                else if (inside && !altDown && rightDown && !prevRightDown && !collapsed && buildRulerBtnRect.Contains(mx, my))
                {
                    rulerStage = 0;
                }
                else if (!inside && altDown && rightDown && !prevRightDown &&
                    host != null && host.Preferences.Value.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerBuildRuler))
                {
                    int htx = Player.tileTargetX;
                    int hty = Player.tileTargetY;
                    if (htx >= 0 && htx < Main.maxTilesX && hty >= 0 && hty < Main.maxTilesY)
                    {
                        if (rulerStage == 0)
                        {
                            rulerAx = htx;
                            rulerAy = hty;
                            rulerBx = htx;
                            rulerBy = hty;
                            rulerStage = 1;
                        }
                        else if (rulerStage == 1)
                        {
                            rulerBx = htx;
                            rulerBy = hty;
                            rulerStage = 2;
                        }
                        else
                        {
                            rulerStage = 0;
                        }
                    }
                }
            }
            else
            {
                if (!dragHold)
                {
                    dragging = false;
                    host.SaveSpawnZonePosition(new WindowPosition((int)Math.Round(Bounds.X), (int)Math.Round(Bounds.Y)));
                }
                else
                {
                    float nx = Math.Max(ScreenMargin, Math.Min(curUiW - Bounds.Width - ScreenMargin, mx - dragOffset.X));
                    float ny = Math.Max(ScreenMargin, Math.Min(curUiH - Bounds.Height - ScreenMargin, my - dragOffset.Y));
                    host.SetDraftSpawnZonePosition(new WindowPosition((int)Math.Round(nx), (int)Math.Round(ny)));
                }
            }

            if (!leftDown)
            {
                leftTail = false;
            }
            else if (clickedControl || dragging || rulerDragging)
            {
                leftTail = true;
            }

            hoveringPinBtn = inside && !altDown && !collapsed && pinBtnRect.Contains(mx, my);
            bool overInteractive = inside && !altDown && (
                titleBarRect.Contains(mx, my) ||
                (!collapsed && (
                    safeBtnRect.Contains(mx, my) ||
                    spawnBtnRect.Contains(mx, my) ||
                    spawnSurfaceBtnRect.Contains(mx, my) ||
                    biomeBtnRect.Contains(mx, my) ||
                    contourBtnRect.Contains(mx, my) ||
                    poolBtnRect.Contains(mx, my) ||
                    wireDiagBtnRect.Contains(mx, my) ||
                    herbBloomBtnRect.Contains(mx, my) ||
                    arenaBuffBtnRect.Contains(mx, my) ||
                    npcHappyBtnRect.Contains(mx, my) ||
                    torchLuckBtnRect.Contains(mx, my) ||
                    housingBtnRect.Contains(mx, my) ||
                    clentaminatorBtnRect.Contains(mx, my) ||
                    pickupBtnRect.Contains(mx, my) ||
                    treeClearBtnRect.Contains(mx, my) ||
                    buildReachBtnRect.Contains(mx, my) ||
                    buildRulerBtnRect.Contains(mx, my) ||
                    storageBtnRect.Contains(mx, my) ||
                    mobBtnRect.Contains(mx, my) ||
                    pinBtnRect.Contains(mx, my))));

            ConsumeLeft = leftTail || clickedControl || ((dragging || rulerDragging) && leftDown) || (overInteractive && leftDown && !altDown);
            OwnsPointer = dragging || rulerDragging || leftTail || clickedControl || overInteractive;
            prevLeftDown = leftDown;
            prevRightDown = rightDown;
        }

        private void ToggleAnchorPin()
        {
            if (anchorPinned)
            {
                anchorPinned = false;
            }
            else
            {
                PinAtCurrentPlayer();
            }
        }

        private void PinAtCurrentPlayer()
        {
            Player player = Main.LocalPlayer;
            if (player == null || !player.active) return;
            pinnedTileX = (int)(player.Center.X / TileSize);
            pinnedTileY = (int)(player.Center.Y / TileSize);
            pinnedPlayerPosition = player.position;
            pinnedPlayerCenter = player.Center;
            anchorPinned = true;
        }

        // Called in InterfaceScaleType.Game (world-space transform already active)
        internal bool DrawWorld()
        {
            if (!WorldPresentation.CanDraw || Main.spriteBatch == null) return true;
            bool showMiniHud = host.SpawnZoneEnabled;
            bool showMicroBars = host.PlayerMicroBarsEnabled;
            if (!showMiniHud && !showMicroBars) return true;

            Player player = Main.LocalPlayer;
            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            if (pixel == null || player == null || !player.active) return true;

            if (showMicroBars)
            {
                DrawPlayerMicroBars(Main.spriteBatch, pixel, font, player);
            }

            if (!showMiniHud) return true;

            int anchorX;
            int anchorY;
            int playerTileX;
            int playerTileY;
            if (!TryGetAnchorTile(player, out anchorX, out anchorY, out playerTileX, out playerTileY)) return true;

            WeaponStatsPreferences prefs = host.Preferences.Value;
            bool showSafe = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerSafe);
            bool showSpawn = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerSpawn);
            bool showSpawnSurface = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerSpawnSurface);
            bool showBiome = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerBiome);
            bool showContour = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerBiomeContour);
            bool showPool = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerLiquidPool);
            bool showArenaBuffs = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerArenaBuffs);
            bool showNpcHappy = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerNpcHappiness);
            bool showTorchLuck = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerTorchLuck);
            bool showHousing = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerHousing);
            bool showClentaminator = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerClentaminator);
            bool showPickup = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerPickupRange);
            bool showTreeClear = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerTreeClearance);
            bool showBuildReach = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerBuildReach);
            bool showBuildRuler = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerBuildRuler);
            bool showWireDiag = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerWireDiag);
            bool showHerbBloom = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerHerbBloom);
            bool showStorage = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerStorageRange);
            bool showMobs = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerStuckMobs);

            SpawnZoneTileBounds zoneBounds = ComputeLiveSpawnZoneBounds(player);
            Rectangle safeTiles = new Rectangle(zoneBounds.SafeLeft, zoneBounds.SafeTop, zoneBounds.SafeWidth, zoneBounds.SafeHeight);
            Rectangle spawnTiles = new Rectangle(zoneBounds.SpawnLeft, zoneBounds.SpawnTop, zoneBounds.SpawnWidth, zoneBounds.SpawnHeight);

            RefreshMobSnapshot(player, zoneBounds.OriginX, zoneBounds.OriginY, spawnTiles);
            RefreshBiomeTileCounts(player, anchorX, anchorY, showBiome);
            StepBiomeContour2D(player, anchorX, anchorY, showContour);
            if (showPool)
            {
                RefreshLiquidPool(player);
            }
            else
            {
                cachedPool = default(LiquidPoolInfo);
                lastPoolSampleX = int.MinValue;
                lastPoolSampleY = int.MinValue;
            }
            if (showNpcHappy)
            {
                RefreshNpcHappiness(player, anchorX, anchorY);
            }
            else
            {
                cachedNpcHappiness.Clear();
                focusedNpcIndex = -1;
            }
            if (showArenaBuffs)
            {
                RefreshArenaBuffs(player, playerTileX, playerTileY);
                RefreshArenaBannerSummary(player, anchorX, anchorY);
            }
            else
            {
                cachedArenaBuffs.Clear();
                cachedArenaBuffKeys.Clear();
                lastArenaBuffX = int.MinValue;
                lastArenaBuffY = int.MinValue;
                cachedArenaBannerSummary = null;
                lastArenaBannerScanTick = 0;
            }
            if (showTorchLuck)
            {
                RefreshTorchLuck(player, playerTileX, playerTileY);
            }
            else
            {
                cachedTorchMarkers.Clear();
                cachedGoodTorchCount = 0;
                cachedBadTorchCount = 0;
                lastTorchScanX = int.MinValue;
                lastTorchScanY = int.MinValue;
            }
            if (showHousing)
            {
                RefreshHousingDiag(player);
            }
            else
            {
                cachedHousing = default(HousingDiagInfo);
                cachedHousingInterior.Clear();
                lastHousingTileX = int.MinValue;
                lastHousingTileY = int.MinValue;
            }
            UpdateClentaminatorState(player, showClentaminator);
            UpdatePickupRangeState(player, showPickup);
            if (showTreeClear)
            {
                RefreshTreeClearance(player, playerTileX, playerTileY);
            }
            else
            {
                cachedSaplings.Clear();
                hasPreviewSapling = false;
                cachedSaplingOkCount = 0;
                cachedSaplingBadCount = 0;
                lastTreeScanX = int.MinValue;
                lastTreeScanY = int.MinValue;
            }
            UpdateBuildReachState(player, showBuildReach);
            UpdateStorageRangeState(player, playerTileX, playerTileY, showStorage);
            if (showWireDiag)
            {
                RefreshWireAndStatueDiag();
            }
            else
            {
                cachedWireTiles.Clear();
                cachedWireDevices.Clear();
                cachedStatueCap = default(StatueCapInfo);
                cachedWireActuatorCount = 0;
                lastWireHoverX = int.MinValue;
                lastWireHoverY = int.MinValue;
            }
            if (showHerbBloom)
            {
                RefreshHerbBloomOverlay();
            }
            else
            {
                cachedHerbs.Clear();
                cachedHerbBloomCount = 0;
                cachedHerbMatureCount = 0;
                cachedHerbImmatureCount = 0;
            }
            if (showSpawnSurface)
            {
                RefreshSpawnSurfaceLeaks(zoneBounds.OriginX, zoneBounds.OriginY, spawnTiles, safeTiles);
            }
            else
            {
                cachedSpawnLeaks.Clear();
                cachedSpawnLeakTotalTiles = 0;
                cachedSpawnLeakUpperTiles = 0;
                cachedSpawnLeakLowerTiles = 0;
                cachedSpawnLeakWaterTiles = 0;
                lastSpawnLeakAnchorX = int.MinValue;
                lastSpawnLeakAnchorY = int.MinValue;
                lastSpawnLeakSpawnRect = default(Rectangle);
                lastSpawnLeakSafeRect = default(Rectangle);
            }

            SpriteBatch batch = Main.spriteBatch;
            float gravity = player.gravDir == -1 ? -1f : 1f;

            // Compute exact Terraria 1.4.6.2 world pixel rectangles
            Rectangle safeWorld = TileRectToWorld(safeTiles.X, safeTiles.Y, safeTiles.Width, safeTiles.Height);
            Rectangle spawnWorld = TileRectToWorld(spawnTiles.X, spawnTiles.Y, spawnTiles.Width, spawnTiles.Height);
            Rectangle biomeTiles = GetNativeBiomeTileRect(anchorX, anchorY);
            Rectangle biomeWorld = TileRectToWorld(biomeTiles.X, biomeTiles.Y, biomeTiles.Width, biomeTiles.Height);

            // 1. Subtle spawn-band tint between safe zone and spawn zone
            if (showSpawn)
            {
                Color bandTint = SpawnColor * 0.06f;
                int leftBandW = Math.Max(0, safeWorld.X - spawnWorld.X);
                int rightBandW = Math.Max(0, spawnWorld.Right - safeWorld.Right);
                int topBandH = Math.Max(0, safeWorld.Y - spawnWorld.Y);
                int botBandH = Math.Max(0, spawnWorld.Bottom - safeWorld.Bottom);
                // Left strip
                if (leftBandW > 0) DrawWorldFilledRect(batch, pixel, new Rectangle(spawnWorld.X, spawnWorld.Y, leftBandW, spawnWorld.Height), bandTint, gravity);
                // Right strip
                if (rightBandW > 0) DrawWorldFilledRect(batch, pixel, new Rectangle(safeWorld.Right, spawnWorld.Y, rightBandW, spawnWorld.Height), bandTint, gravity);
                // Top middle strip
                if (topBandH > 0) DrawWorldFilledRect(batch, pixel, new Rectangle(safeWorld.X, spawnWorld.Y, safeWorld.Width, topBandH), bandTint, gravity);
                // Bottom middle strip
                if (botBandH > 0) DrawWorldFilledRect(batch, pixel, new Rectangle(safeWorld.X, safeWorld.Bottom, safeWorld.Width, botBandH), bandTint, gravity);
            }

            float zoomScale = GetCurrentZoomScale();
            int lineThick = Math.Max(2, Math.Min(6, (int)Math.Round(2.2f / zoomScale)));
            float labelScale = Math.Max(0.72f, Math.Min(1.35f, 0.72f / zoomScale));
            int dashLen = Math.Max(12, (int)Math.Round(16f / zoomScale));
            int gapLen = Math.Max(6, (int)Math.Round(8f / zoomScale));

            // 2. Active spawn zone outer boundary (1.4.6.2 default 168x104, anchored at player top-left tile)
            if (showSpawn)
            {
                DrawWorldSolidRect(batch, pixel, spawnWorld, SpawnColor * 0.92f, lineThick, gravity);
                if (font != null)
                {
                    string spawnLabel = FormatSpawnZoneEdgeLabel(zoneBounds);
                    DrawWorldEdgeLabels(batch, font, spawnWorld, spawnLabel, SpawnColor, gravity, 4f, labelScale);
                }
            }

            // 3. Biome detection boundary (169x124, drawn ON TOP in dashed violet so overlapping +84 right edge stays visible)
            if (showBiome)
            {
                DrawWorldDashedRect(batch, pixel, biomeWorld, BiomeColor * 0.95f, lineThick, dashLen, gapLen, gravity);
                if (font != null)
                {
                    string biomeLabel = "环境判定 " + biomeTiles.Width.ToString(CultureInfo.InvariantCulture) + "×" + biomeTiles.Height.ToString(CultureInfo.InvariantCulture);
                    DrawWorldEdgeLabels(batch, font, biomeWorld, biomeLabel, BiomeColor, gravity, 20f / zoomScale, labelScale);
                }
            }

            // 3b. Independent 2D Biome Contour overlay
            if (showContour)
            {
                DrawBiomeContour2D(batch, pixel, font, lineThick, dashLen, gapLen, gravity, labelScale);
            }

            // 4. Effective safe no-spawn zone boundary (union of safeArea + CheckNotSpawningOnScreen)
            if (showSafe)
            {
                DrawWorldSolidRect(batch, pixel, safeWorld, SafeColor * 0.94f, lineThick, gravity);
                if (font != null)
                {
                    string safeLabel = FormatSafeZoneEdgeLabel(zoneBounds);
                    DrawWorldEdgeLabels(batch, font, safeWorld, safeLabel, SafeColor, gravity, 4f, labelScale);
                }
            }

            // 5. Pinned AFK anchor crosshair (marks spawn top-left origin tile)
            if (anchorPinned)
            {
                Rectangle centerTile = TileRectToWorld(zoneBounds.OriginX, zoneBounds.OriginY, 1, 1);
                DrawWorldFilledRect(batch, pixel, centerTile, PinColor * 0.28f, gravity);
                DrawWorldSolidRect(batch, pixel, centerTile, PinColor, 2, gravity);

                Vector2 cScreen = WorldToScreen(zoneBounds.OriginX * TileSize + 8f, zoneBounds.OriginY * TileSize + 8f, gravity);
                batch.Draw(pixel, new Rectangle((int)(cScreen.X - 24f), (int)(cScreen.Y - 1f), 48, 2), new Rectangle(0, 0, 1, 1), PinColor * 0.9f);
                batch.Draw(pixel, new Rectangle((int)(cScreen.X - 1f), (int)(cScreen.Y - 24f), 2, 48), new Rectangle(0, 0, 1, 1), PinColor * 0.9f);
                if (font != null)
                {
                    DrawText(batch, font, "AFK左上格 (" + zoneBounds.OriginX.ToString(CultureInfo.InvariantCulture) + "," + zoneBounds.OriginY.ToString(CultureInfo.InvariantCulture) + ")", cScreen.X + 12f, cScreen.Y - 22f, PinColor, 0.72f);
                }
            }

            // 6. On-screen hostile mob highlight boxes (cave stuck-mob inspection)
            if (showMobs && cachedMobs.Count > 0)
            {
                for (int i = 0; i < cachedMobs.Count; i++)
                {
                    MobMarker m = cachedMobs[i];
                    Rectangle hb = m.WorldHitbox;
                    if (!IsWorldRectVisible(hb, 64)) continue;

                    Color boxColor = m.InSpawnRange ? StuckMobColor : FarMobColor;
                    DrawWorldSolidRect(batch, pixel, hb, boxColor * 0.90f, 2, gravity);
                    if (font != null)
                    {
                        Vector2 top = WorldToScreen(hb.X, hb.Y - 18f, gravity);
                        DrawText(batch, font, m.Name + " " + m.DistTiles.ToString(CultureInfo.InvariantCulture) + "格", top.X, top.Y, boxColor, 0.66f);
                    }
                }
            }

            // 7. Active fishing / hovered liquid pool surface highlight & live tile count badge
            if (showPool && cachedPool.Valid)
            {
                DrawLiquidPoolOverlay(batch, pixel, font, gravity);
            }

            // 8. Town NPC happiness overhead badges + 25-tile neighbor & 120-tile crowding circles
            if (showNpcHappy && cachedNpcHappiness.Count > 0)
            {
                DrawNpcHappinessOverlay(batch, pixel, font, lineThick, gravity, labelScale);
            }

            // 9. Arena Buff furniture coverage rectangles (169x124 SceneMetrics scan box)
            if (showArenaBuffs)
            {
                DrawArenaBuffOverlay(batch, pixel, font, player, lineThick, dashLen, gapLen, gravity, labelScale);
            }

            // 10. Torch Luck 40x40 scan rectangle + bad/good torch markers
            if (showTorchLuck)
            {
                DrawTorchLuckOverlay(batch, pixel, font, playerTileX, playerTileY, lineThick, dashLen, gapLen, gravity, labelScale);
            }

            // 11. Hovered housing tile-count & validity diagnostic overlay
            if (showHousing && cachedHousing.ValidSample)
            {
                DrawHousingDiagOverlay(batch, pixel, font, lineThick, gravity, labelScale);
            }

            // 12. Clentaminator (60 tiles) / Terraformer (95 tiles) purification range guides
            if (showClentaminator && activeClentaminatorRange > 0)
            {
                DrawClentaminatorOverlay(batch, pixel, font, player, lineThick, dashLen, gapLen, gravity, labelScale);
            }

            // 13. Item / Heart / Mana / Coin pickup magnet range squares
            if (showPickup && cachedPickup.Valid)
            {
                DrawPickupRangeOverlay(batch, pixel, font, player, lineThick, dashLen, gapLen, gravity, labelScale);
            }

            // 14. Gemcorn / Tree vertical clearance & spacing diagnostics
            if (showTreeClear)
            {
                DrawTreeClearanceOverlay(batch, pixel, font, lineThick, dashLen, gapLen, gravity, labelScale);
            }

            // 15. Building / Tool tile reach box
            if (showBuildReach && cachedBuildReach.Valid)
            {
                DrawBuildReachOverlay(batch, pixel, font, player, lineThick, dashLen, gapLen, gravity, labelScale);
            }

            // 16. Storage crafting / quick-stack 37.5-tile circle + 79x79 personal bank square + crafting station box
            if (showStorage && cachedStorage.Valid)
            {
                DrawStorageRangeOverlay(batch, pixel, font, player, lineThick, dashLen, gapLen, gravity, labelScale);
            }

            // 17. Spawnable surface leak highlights inside the 168x94 spawn band (excluding 124x70 safe zone)
            if (showSpawnSurface && cachedSpawnLeaks.Count > 0)
            {
                DrawSpawnSurfaceLeaksOverlay(batch, pixel, gravity);
            }

            // 18. Build ruler (2-point measurement + midpoint)
            if (showBuildRuler)
            {
                DrawBuildRulerAndSymmetryOverlay(batch, pixel, font, anchorX, anchorY, lineThick, dashLen, gapLen, gravity, labelScale);
            }

            // 19. Wire circuit trace & statue proximity cap circles
            if (showWireDiag)
            {
                DrawWireAndStatueOverlay(batch, pixel, font, lineThick, gravity, labelScale);
            }

            // 20. Herb bloom & seed-harvesting status overlay
            if (showHerbBloom && cachedHerbs.Count > 0)
            {
                DrawHerbBloomOverlay(batch, pixel, font, gravity, labelScale);
            }

            return true;
        }

        // Called in InterfaceScaleType.UI
        internal void DrawUi(SpriteBatch batch)
        {
            if (batch == null || host == null || !host.SpawnZoneEnabled ||
                Main.hideUI || Main.mapFullscreen || Main.gameMenu || Main.dedServ)
            {
                Visible = false;
                return;
            }

            Player player = Main.LocalPlayer;
            int anchorX;
            int anchorY;
            int playerTileX;
            int playerTileY;
            if (!TryGetAnchorTile(player, out anchorX, out anchorY, out playerTileX, out playerTileY))
            {
                Visible = false;
                return;
            }

            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            Texture2D skin = TextureAssets.InventoryBack != null ? TextureAssets.InventoryBack.Value : null;
            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            if (pixel == null || skin == null || font == null)
            {
                Visible = false;
                return;
            }

            Matrix uiMatrix = Main.UIScaleMatrix;
            if (uiMatrix.M11 <= 0f || uiMatrix.M22 <= 0f)
            {
                Visible = false;
                return;
            }

            Vector2 screen = ScreenSize();
            float uiW = screen.X / uiMatrix.M11;
            float uiH = screen.Y / uiMatrix.M22;

            WeaponStatsPreferences prefs = host.Preferences.Value;
            bool showSafe = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerSafe);
            bool showSpawn = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerSpawn);
            bool showSpawnSurface = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerSpawnSurface);
            bool showBiome = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerBiome);
            bool showContour = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerBiomeContour);
            bool showPool = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerLiquidPool);
            bool showArenaBuffs = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerArenaBuffs);
            bool showNpcHappy = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerNpcHappiness);
            bool showTorchLuck = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerTorchLuck);
            bool showHousing = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerHousing);
            bool showClentaminator = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerClentaminator);
            bool showPickup = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerPickupRange);
            bool showTreeClear = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerTreeClearance);
            bool showBuildReach = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerBuildReach);
            bool showBuildRuler = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerBuildRuler);
            bool showWireDiag = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerWireDiag);
            bool showHerbBloom = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerHerbBloom);
            bool showStorage = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerStorageRange);
            bool showMobs = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerStuckMobs);

            // 1. Off-screen cave stuck-mob directional badges on screen perimeter
            if (showMobs && cachedMobs.Count > 0)
            {
                DrawOffscreenMobIndicators(batch, pixel, font, uiW, uiH, uiMatrix, player.gravDir == -1 ? -1f : 1f);
            }

            // 2. Compact MiniHUD control panel (2 button rows: 4 + 3)
            int biomeLines = (!collapsed && showBiome) ? ComputeBiomeStatLines() : 0;
            int contourLines = (!collapsed && showContour) ? 1 : 0;
            int poolLines = (!collapsed && showPool && cachedPool.Valid) ? 1 : 0;
            int arenaBuffLines = (!collapsed && showArenaBuffs) ? 1 : 0;
            Color arenaBannerColor = ArenaBuffBtnColor;
            string arenaBannerLine = (!collapsed && showArenaBuffs)
                ? BannerCoverageObserver.FormatCompactMissingLine(cachedArenaBannerSummary, font, 0.58f, PanelWidth - PadX * 2f, out arenaBannerColor, true)
                : null;
            int arenaBannerLines = !string.IsNullOrEmpty(arenaBannerLine) ? 1 : 0;
            int torchLuckLines = (!collapsed && showTorchLuck) ? 1 : 0;
            int housingLines = (!collapsed && showHousing) ? 1 : 0;
            int clentLines = (!collapsed && showClentaminator && activeClentaminatorRange > 0) ? 1 : 0;
            int pickupLines = (!collapsed && showPickup && cachedPickup.Valid) ? 1 : 0;
            int treeLines = (!collapsed && showTreeClear) ? 1 : 0;
            int buildLines = (!collapsed && showBuildReach && cachedBuildReach.Valid) ? 1 : 0;
            int storageLines = (!collapsed && showStorage && cachedStorage.Valid) ? 1 : 0;
            int spawnSurfaceLines = (!collapsed && showSpawnSurface) ? 1 : 0;
            int buildRulerLines = (!collapsed && showBuildRuler) ? 1 : 0;
            int wireDiagLines = (!collapsed && showWireDiag) ? 1 : 0;
            int herbBloomLines = (!collapsed && showHerbBloom) ? 1 : 0;
            int extraLines = biomeLines + contourLines + poolLines + arenaBuffLines + arenaBannerLines + torchLuckLines + housingLines + clentLines + pickupLines + treeLines + buildLines + storageLines + spawnSurfaceLines + buildRulerLines + wireDiagLines + herbBloomLines;
            float panelH = collapsed ? 28f : (153f + (extraLines > 0 ? (6f + extraLines * 17f) : 0f));
            WindowPosition saved = host.CurrentSpawnZonePosition;
            float x = saved != null ? saved.X : (uiW - PanelWidth) * 0.5f;
            float y = saved != null ? saved.Y : 78f;
            x = Math.Max(ScreenMargin, Math.Min(Math.Max(ScreenMargin, uiW - PanelWidth - ScreenMargin), x));
            y = Math.Max(ScreenMargin, Math.Min(Math.Max(ScreenMargin, uiH - panelH - ScreenMargin), y));

            Bounds = new F5Rect(x, y, PanelWidth, panelH);
            Visible = true;

            UiSurface.Panel(batch, pixel, Bounds, skin, WindowTint, true);

            // Header bar
            titleBarRect = new F5Rect(x, y, PanelWidth, 24f);
            string title = (collapsed ? "[+] " : "[-] ") + "MiniHUD 视界";
            DrawText(batch, font, title, x + PadX, y + 5f, TitleColor, 0.72f);
            Vector2 titleSize = font.MeasureString(title) * 0.72f;
            DrawText(batch, font, "拖动: 中键/Alt+左键 · 点标题折叠", x + PadX + titleSize.X + 12f, y + 7f, HintColor * 0.90f, 0.56f);

            string mobStat = "敌怪 " + liveHostileCount.ToString(CultureInfo.InvariantCulture) + "只 (" + liveHostileSlots.ToString("0.0", CultureInfo.InvariantCulture) + "槽)";
            DrawRightText(batch, font, mobStat, x + PanelWidth - PadX, y + 6f, liveHostileCount > 0 ? new Color(255, 210, 120) : HintColor, 0.66f);

            if (collapsed)
            {
                safeBtnRect = default(F5Rect);
                spawnBtnRect = default(F5Rect);
                spawnSurfaceBtnRect = default(F5Rect);
                biomeBtnRect = default(F5Rect);
                contourBtnRect = default(F5Rect);
                poolBtnRect = default(F5Rect);
                arenaBuffBtnRect = default(F5Rect);
                npcHappyBtnRect = default(F5Rect);
                torchLuckBtnRect = default(F5Rect);
                housingBtnRect = default(F5Rect);
                clentaminatorBtnRect = default(F5Rect);
                pickupBtnRect = default(F5Rect);
                treeClearBtnRect = default(F5Rect);
                buildReachBtnRect = default(F5Rect);
                buildRulerBtnRect = default(F5Rect);
                wireDiagBtnRect = default(F5Rect);
                herbBloomBtnRect = default(F5Rect);
                storageBtnRect = default(F5Rect);
                mobBtnRect = default(F5Rect);
                pinBtnRect = default(F5Rect);
                return;
            }

            float curY = y + 25f;
            batch.Draw(pixel, new Rectangle((int)(x + PadX), (int)curY, (int)(PanelWidth - PadX * 2f), 1), DividerColor);
            curY += 5f;

            // 4 rows x 4 buttons (clean, symmetric 16-button grid)
            float innerW = PanelWidth - PadX * 2f;
            float gap = 5f;
            float btnH = 21f;

            // Row 1: Safe / Spawn / Spawn-Surface Leak Check / Biome Detection Box / Biome 2D Range (5 compact buttons)
            float row1BtnW = (innerW - gap * 4f) / 5f;
            safeBtnRect = new F5Rect(x + PadX, curY, row1BtnW, btnH);
            spawnBtnRect = new F5Rect(safeBtnRect.Right + gap, curY, row1BtnW, btnH);
            spawnSurfaceBtnRect = new F5Rect(spawnBtnRect.Right + gap, curY, row1BtnW, btnH);
            biomeBtnRect = new F5Rect(spawnSurfaceBtnRect.Right + gap, curY, row1BtnW, btnH);
            contourBtnRect = new F5Rect(biomeBtnRect.Right + gap, curY, row1BtnW, btnH);

            DrawToggleBtn(batch, pixel, font, safeBtnRect, "安全区", showSafe, SafeColor);
            DrawToggleBtn(batch, pixel, font, spawnBtnRect, "刷怪区", showSpawn, SpawnColor);
            DrawToggleBtn(batch, pixel, font, spawnSurfaceBtnRect, "漏封检查", showSpawnSurface, SpawnSurfaceBtnColor);
            DrawToggleBtn(batch, pixel, font, biomeBtnRect, "环境判定区", showBiome, BiomeColor);
            DrawToggleBtn(batch, pixel, font, contourBtnRect, "环境范围", showContour, TransitionColor);

            curY += btnH + 4f;

            // Row 2: Arena Buffs / Liquid Pool / Wire & Statue / NPC Happiness / Torch Luck (5 compact buttons)
            arenaBuffBtnRect = new F5Rect(x + PadX, curY, row1BtnW, btnH);
            poolBtnRect = new F5Rect(arenaBuffBtnRect.Right + gap, curY, row1BtnW, btnH);
            wireDiagBtnRect = new F5Rect(poolBtnRect.Right + gap, curY, row1BtnW, btnH);
            npcHappyBtnRect = new F5Rect(wireDiagBtnRect.Right + gap, curY, row1BtnW, btnH);
            torchLuckBtnRect = new F5Rect(npcHappyBtnRect.Right + gap, curY, row1BtnW, btnH);

            DrawToggleBtn(batch, pixel, font, arenaBuffBtnRect, "场地Buff", showArenaBuffs, ArenaBuffBtnColor);
            DrawToggleBtn(batch, pixel, font, poolBtnRect, "水体格数", showPool, WaterBtnColor);
            DrawToggleBtn(batch, pixel, font, wireDiagBtnRect, "电路雕像", showWireDiag, WireDiagBtnColor);
            DrawToggleBtn(batch, pixel, font, npcHappyBtnRect, "NPC快乐", showNpcHappy, NpcHappyBtnColor);
            DrawToggleBtn(batch, pixel, font, torchLuckBtnRect, "火把运气", showTorchLuck, TorchLuckBtnColor);

            curY += btnH + 4f;

            // Row 3: Housing Diag / Clentaminator / Tree Clearance / Herb Bloom / Storage Range (5 compact buttons)
            housingBtnRect = new F5Rect(x + PadX, curY, row1BtnW, btnH);
            clentaminatorBtnRect = new F5Rect(housingBtnRect.Right + gap, curY, row1BtnW, btnH);
            treeClearBtnRect = new F5Rect(clentaminatorBtnRect.Right + gap, curY, row1BtnW, btnH);
            herbBloomBtnRect = new F5Rect(treeClearBtnRect.Right + gap, curY, row1BtnW, btnH);
            storageBtnRect = new F5Rect(herbBloomBtnRect.Right + gap, curY, row1BtnW, btnH);

            DrawToggleBtn(batch, pixel, font, housingBtnRect, "房屋诊断", showHousing, HousingBtnColor);
            DrawToggleBtn(batch, pixel, font, clentaminatorBtnRect, "改造枪射程", showClentaminator, ClentaminatorBtnColor);
            DrawToggleBtn(batch, pixel, font, treeClearBtnRect, "树木净空", showTreeClear, TreeClearBtnColor);
            DrawToggleBtn(batch, pixel, font, herbBloomBtnRect, "药草开花", showHerbBloom, HerbBloomBtnColor);
            DrawToggleBtn(batch, pixel, font, storageBtnRect, "仓储范围", showStorage, StorageBtnColor);

            curY += btnH + 4f;

            // Row 4: Build Reach / Build Ruler & Symmetry / Pickup Range / Stuck Mobs / Pin Center (5 compact buttons)
            float row4BtnW = (innerW - gap * 4f) / 5f;
            buildReachBtnRect = new F5Rect(x + PadX, curY, row4BtnW, btnH);
            buildRulerBtnRect = new F5Rect(buildReachBtnRect.Right + gap, curY, row4BtnW, btnH);
            pickupBtnRect = new F5Rect(buildRulerBtnRect.Right + gap, curY, row4BtnW, btnH);
            mobBtnRect = new F5Rect(pickupBtnRect.Right + gap, curY, row4BtnW, btnH);
            pinBtnRect = new F5Rect(mobBtnRect.Right + gap, curY, row4BtnW, btnH);

            DrawToggleBtn(batch, pixel, font, buildReachBtnRect, "建筑触及", showBuildReach, BuildReachBtnColor);
            DrawToggleBtn(batch, pixel, font, buildRulerBtnRect, "测距标尺", showBuildRuler, BuildRulerBtnColor);
            DrawToggleBtn(batch, pixel, font, pickupBtnRect, "吸附范围", showPickup, PickupBtnColor);
            DrawToggleBtn(batch, pixel, font, mobBtnRect, "卡怪定位", showMobs, StuckMobColor);
            DrawToggleBtn(batch, pixel, font, pinBtnRect, anchorPinned ? "已锁中心" : "锁定中心", anchorPinned, PinColor);

            if (hoveringPinBtn)
            {
                string tip = "锁定中心: 左键固定/解除刷怪与环境框中心(方便飞出搭场)，右键重设到当前位置";
                Vector2 tsz = font.MeasureString(tip) * 0.60f;
                int tw = (int)Math.Ceiling(tsz.X) + 12;
                int th = (int)Math.Ceiling(tsz.Y) + 6;
                float tx = Math.Max(ScreenMargin, Math.Min(uiW - tw - ScreenMargin, x + (PanelWidth - tw) * 0.5f));
                float ty = y - th - 4f;
                if (ty < ScreenMargin) ty = y + panelH + 4f;
                batch.Draw(pixel, new Rectangle((int)tx, (int)ty, tw, th), new Color(16, 22, 42, 238));
                DrawText(batch, font, tip, tx + 6f, ty + 3f, PinColor, 0.60f);
            }

            curY += btnH + 5f;

            // Row 2: Live anchor / offset status line
            SpawnZoneTileBounds liveZoneBounds = ComputeLiveSpawnZoneBounds(player);
            Rectangle liveSafeTiles = new Rectangle(liveZoneBounds.SafeLeft, liveZoneBounds.SafeTop, liveZoneBounds.SafeWidth, liveZoneBounds.SafeHeight);
            Rectangle liveSpawnTiles = new Rectangle(liveZoneBounds.SpawnLeft, liveZoneBounds.SpawnTop, liveZoneBounds.SpawnWidth, liveZoneBounds.SpawnHeight);
            Rectangle nativeBiome = GetNativeBiomeTileRect(anchorX, anchorY);
            if (anchorPinned)
            {
                int dx = playerTileX - anchorX;
                int dy = playerTileY - anchorY;
                string zoneTag = DescribePlayerRelativeZone(playerTileX, playerTileY, liveSafeTiles, liveSpawnTiles, nativeBiome);
                string info = "已锁左上格(" + liveZoneBounds.OriginX.ToString(CultureInfo.InvariantCulture) + "," + liveZoneBounds.OriginY.ToString(CultureInfo.InvariantCulture) +
                    ") · 偏移X" + FormatSigned(dx) + " Y" + FormatSigned(dy) + " · " + zoneTag + " (右键重设)";
                DrawText(batch, font, info, x + PadX, curY, PinColor, 0.59f);
            }
            else
            {
                string extraTag = liveZoneBounds.Dimensions.IsScopeExpanded
                    ? (" (" + liveZoneBounds.Dimensions.ExpansionTag + ")")
                    : (liveZoneBounds.Dimensions.IsDualDungeonHalved ? " (双地牢)" : string.Empty);
                string info = "左上格(" + liveZoneBounds.OriginX.ToString(CultureInfo.InvariantCulture) + "," + liveZoneBounds.OriginY.ToString(CultureInfo.InvariantCulture) +
                    ") · 安全" + liveZoneBounds.SafeWidth.ToString(CultureInfo.InvariantCulture) + "×" + liveZoneBounds.SafeHeight.ToString(CultureInfo.InvariantCulture) +
                    " · 刷怪" + liveZoneBounds.SpawnWidth.ToString(CultureInfo.InvariantCulture) + "×" + liveZoneBounds.SpawnHeight.ToString(CultureInfo.InvariantCulture) +
                    " · 环境" + nativeBiome.Width.ToString(CultureInfo.InvariantCulture) + "×" + nativeBiome.Height.ToString(CultureInfo.InvariantCulture) +
                    extraTag;
                DrawText(batch, font, info, x + PadX, curY, HintColor, 0.59f);
            }

            if (extraLines > 0)
            {
                curY += 17f;
                batch.Draw(pixel, new Rectangle((int)(x + PadX), (int)curY, (int)(PanelWidth - PadX * 2f), 1), DividerColor);
                curY += 4f;
                if (arenaBuffLines > 0)
                {
                    DrawText(batch, font, FormatArenaBuffSummaryLine(), x + PadX, curY, ArenaBuffBtnColor, 0.57f);
                    curY += 17f;
                }
                if (arenaBannerLines > 0)
                {
                    DrawText(batch, font, arenaBannerLine, x + PadX, curY, arenaBannerColor, 0.58f);
                    curY += 17f;
                }
                if (torchLuckLines > 0)
                {
                    Color tlColor = (cachedTorchLuckEligible && cachedBadTorchCount > 0)
                        ? new Color(255, 118, 118)
                        : (cachedTorchLuckEligible ? TorchLuckBtnColor : HintColor);
                    DrawText(batch, font, FormatTorchLuckSummaryLine(), x + PadX, curY, tlColor, 0.61f);
                    curY += 17f;
                }
                if (housingLines > 0)
                {
                    Color hCol = !cachedHousing.ValidSample
                        ? HintColor
                        : (cachedHousing.IsValid ? HousingBtnColor : new Color(255, 128, 118));
                    string hText = cachedHousing.ValidSample ? cachedHousing.StatusText : "房屋诊断: 将鼠标移入房间查看格数与合法性";
                    DrawText(batch, font, hText, x + PadX, curY, hCol, 0.59f);
                    curY += 17f;
                }
                if (clentLines > 0)
                {
                    string cName = activeClentaminatorRange >= 95 ? "泰拉改造枪" : "环境改造枪";
                    int spacing = activeClentaminatorRange * 2 - 2;
                    string cText = cName + ": 射程" + activeClentaminatorRange.ToString(CultureInfo.InvariantCulture) +
                        "格(宽" + activeClentaminatorWidth.ToString(CultureInfo.InvariantCulture) +
                        "格) · 建议净化竖井间距 " + spacing.ToString(CultureInfo.InvariantCulture) + "格";
                    DrawText(batch, font, cText, x + PadX, curY, ClentaminatorBtnColor, 0.60f);
                    curY += 17f;
                }
                if (buildLines > 0)
                {
                    DrawText(batch, font, FormatBuildReachSummaryLine(), x + PadX, curY, BuildReachBtnColor, 0.60f);
                    curY += 17f;
                }
                if (pickupLines > 0)
                {
                    DrawText(batch, font, FormatPickupRangeSummaryLine(), x + PadX, curY, PickupBtnColor, 0.60f);
                    curY += 17f;
                }
                if (treeLines > 0)
                {
                    Color tCol = cachedSaplingBadCount > 0 ? new Color(255, 132, 118) : (cachedSaplingOkCount > 0 ? TreeClearBtnColor : HintColor);
                    DrawText(batch, font, FormatTreeClearanceSummaryLine(), x + PadX, curY, tCol, 0.60f);
                    curY += 17f;
                }
                if (storageLines > 0)
                {
                    DrawText(batch, font, FormatStorageRangeSummaryLine(), x + PadX, curY, StorageBtnColor, 0.59f);
                    curY += 17f;
                }
                if (spawnSurfaceLines > 0)
                {
                    Color ssCol = cachedSpawnLeakTotalTiles == 0
                        ? SafeColor
                        : (cachedSpawnLeakLowerTiles > 0 ? SpawnSurfaceBtnColor : SpawnColor);
                    DrawText(batch, font, FormatSpawnSurfaceSummaryLine(), x + PadX, curY, ssCol, 0.59f);
                    curY += 17f;
                }
                if (buildRulerLines > 0)
                {
                    DrawText(batch, font, FormatBuildRulerSummaryLine(anchorX, anchorY), x + PadX, curY, BuildRulerBtnColor, 0.59f);
                    curY += 17f;
                }
                if (wireDiagLines > 0)
                {
                    DrawText(batch, font, FormatWireDiagSummaryLine(), x + PadX, curY, WireDiagBtnColor, 0.59f);
                    curY += 17f;
                }
                if (herbBloomLines > 0)
                {
                    DrawText(batch, font, FormatHerbBloomSummaryLine(), x + PadX, curY, HerbBloomBtnColor, 0.59f);
                    curY += 17f;
                }
                if (poolLines > 0)
                {
                    DrawText(batch, font, cachedPool.SummaryText, x + PadX, curY, cachedPool.Color, 0.62f);
                    curY += 17f;
                }
                if (contourLines > 0)
                {
                    DrawText(batch, font, FormatBoundarySummaryLine(), x + PadX, curY, TransitionColor, 0.61f);
                    curY += 17f;
                }
                if (showBiome && biomeLines > 0)
                {
                    DrawBiomeStatRows(batch, font, x + PadX, curY, PanelWidth - PadX * 2f);
                }
            }
        }

        private static void EnsureSceneReaders()
        {
            if (sceneReadersInit) return;
            sceneReadersInit = true;
            Type t = typeof(SceneMetrics);
            BindingFlags instFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            BindingFlags statFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

            for (int i = 0; i < SceneReaders.Length; i++)
            {
                SceneMetricReader r = SceneReaders[i];
                for (int k = 0; k < r.CountNames.Length; k++)
                {
                    PropertyInfo pi = t.GetProperty(r.CountNames[k], instFlags);
                    if (pi != null && pi.PropertyType == typeof(int))
                    {
                        r.CountProp = pi;
                        break;
                    }
                    FieldInfo fi = t.GetField(r.CountNames[k], instFlags);
                    if (fi != null && fi.FieldType == typeof(int))
                    {
                        r.CountField = fi;
                        break;
                    }
                }
                for (int k = 0; k < r.ThresholdNames.Length; k++)
                {
                    PropertyInfo tp = t.GetProperty(r.ThresholdNames[k], statFlags);
                    if (tp != null && tp.PropertyType == typeof(int))
                    {
                        r.ThresholdProp = tp;
                        break;
                    }
                    FieldInfo tf = t.GetField(r.ThresholdNames[k], statFlags);
                    if (tf != null && tf.FieldType == typeof(int))
                    {
                        r.ThresholdField = tf;
                        break;
                    }
                }
            }
        }

        private static int ResolveLiveThreshold(SceneMetricReader r, bool isSkyblock)
        {
            int threshold = r.FallbackThreshold;
            try
            {
                if (r.ThresholdProp != null)
                {
                    int val = (int)r.ThresholdProp.GetValue(null, null);
                    if (val > 0) threshold = val;
                }
                else if (r.ThresholdField != null)
                {
                    int val = (int)r.ThresholdField.GetValue(null);
                    if (val > 0) threshold = val;
                }
            }
            catch
            {
            }

            // Terraria 1.4.5+ Skyblock special seed lowers Snow and Desert biome requirements from 1500 to 300.
            if (isSkyblock && r.SkyblockThreshold > 0 && threshold > r.SkyblockThreshold)
            {
                threshold = r.SkyblockThreshold;
            }
            return threshold;
        }

        private void RefreshBiomeTileCounts(Player player, int anchorX, int anchorY, bool showBiome)
        {
            if (!showBiome || player == null)
            {
                cachedBiomeStats.Clear();
                cachedBiomeDetails.Clear();
                return;
            }

            uint now = Main.GameUpdateCount;
            bool anchorMoved = anchorX != lastBiomeAnchorX || anchorY != lastBiomeAnchorY;
            if (!anchorMoved && (now - lastBiomeScanTick) < 15u && cachedBiomeDetails.Count > 0)
            {
                return;
            }

            EnsureSceneReaders();
            lastBiomeScanTick = now;
            lastBiomeAnchorX = anchorX;
            lastBiomeAnchorY = anchorY;

            SceneMetrics source = null;
            if (!anchorPinned && Main.SceneMetrics != null)
            {
                source = Main.SceneMetrics;
            }
            else
            {
                try
                {
                    anchorScene.Scan(new SceneMetricsScanSettings
                    {
                        BiomeScanCenterPositionInWorld = new Vector2((anchorX + 0.5f) * TileSize, (anchorY + 0.5f) * TileSize),
                        PerspectivePlayer = player,
                        ScanNPCPositions = true
                    });
                    source = anchorScene;
                }
                catch
                {
                    source = Main.SceneMetrics;
                }
            }

            bool isSkyblock = Main.skyblockWorld;
            cachedBiomeStats.Clear();
            cachedDungeonTiles = 0;
            cachedSandTiles = 0;
            cachedSandThreshold = isSkyblock ? 300 : 1500;

            if (source != null)
            {
                for (int i = 0; i < SceneReaders.Length; i++)
                {
                    SceneMetricReader r = SceneReaders[i];
                    int val = 0;
                    try
                    {
                        if (r.CountProp != null) val = (int)r.CountProp.GetValue(source, null);
                        else if (r.CountField != null) val = (int)r.CountField.GetValue(source);
                    }
                    catch
                    {
                        val = 0;
                    }

                    int threshold = ResolveLiveThreshold(r, isSkyblock);
                    if (r.Label == "地牢") cachedDungeonTiles = val;
                    else if (r.Label == "沙漠")
                    {
                        cachedSandTiles = val;
                        cachedSandThreshold = threshold;
                    }

                    if (val > 0)
                    {
                        cachedBiomeStats.Add(new BiomeTileStat
                        {
                            Label = r.Label,
                            Count = val,
                            Threshold = threshold,
                            Color = r.Color
                        });
                    }
                }
            }

            RefreshBiomeDetailLines(player, anchorX, anchorY, isSkyblock);
        }

        private void RefreshBiomeDetailLines(Player player, int anchorX, int anchorY, bool isSkyblock)
        {
            cachedBiomeDetails.Clear();

            string depthName = DescribeDepthLayer(anchorY);
            bool belowSurface = anchorY > Main.worldSurface;

            ushort wall = 0;
            if (Main.tile != null && anchorX >= 0 && anchorX < Main.maxTilesX && anchorY >= 0 && anchorY < Main.maxTilesY)
            {
                Tile tile = Main.tile[anchorX, anchorY];
                if (tile != null) wall = tile.wall;
            }

            bool isSafeWall = wall > 0 && Main.wallHouse != null && wall < Main.wallHouse.Length && Main.wallHouse[wall];
            bool isUnsafeWall = wall > 0 && !isSafeWall;
            bool isDungeonUnsafe = wall > 0 && Main.wallDungeon != null && wall < Main.wallDungeon.Length && Main.wallDungeon[wall];
            bool isSafeDungeonWall = isSafeWall && (wall == 17 || wall == 18 || wall == 19 || (wall >= 100 && wall <= 105));
            bool isLihzahrdUnsafe = wall == WallID.LihzahrdBrickUnsafe;
            bool isSpiderUnsafe = wall == 62;
            bool isGraniteUnsafe = wall == 180;
            bool isMarbleUnsafe = wall == 178;
            bool isHiveUnsafe = wall == 86;
            bool isDesertWallType = wall > 0 && (
                (WallID.Sets.Conversion.Sandstone != null && wall < WallID.Sets.Conversion.Sandstone.Length && WallID.Sets.Conversion.Sandstone[wall]) ||
                (WallID.Sets.Conversion.HardenedSand != null && wall < WallID.Sets.Conversion.HardenedSand.Length && WallID.Sets.Conversion.HardenedSand[wall]));
            bool isDesertUnsafe = isDesertWallType && isUnsafeWall;

            string wallDesc;
            Color wallLineColor;
            if (wall == 0)
            {
                wallDesc = "无墙(允许普通刷怪)";
                wallLineColor = HintColor;
            }
            else if (isSafeWall)
            {
                wallDesc = isSafeDungeonWall
                    ? "安全地牢墙(阻挡刷怪/不触发地牢)"
                    : "安全墙(阻挡刷怪/混沌精)";
                wallLineColor = SafeColor;
            }
            else if (isDungeonUnsafe)
            {
                wallDesc = "危险地牢" + DescribeDungeonWallVariant(wall) + "(触发地牢)";
                wallLineColor = new Color(255, 138, 102);
            }
            else if (isLihzahrdUnsafe)
            {
                wallDesc = "危险蜥蜴砖墙(触发神庙)";
                wallLineColor = new Color(255, 168, 92);
            }
            else if (isDesertUnsafe)
            {
                wallDesc = "危险沙漠墙(触发地下沙漠)";
                wallLineColor = new Color(255, 210, 120);
            }
            else if (isSpiderUnsafe)
            {
                wallDesc = "危险蜘蛛墙(触发蜘蛛窝)";
                wallLineColor = new Color(255, 132, 132);
            }
            else if (isGraniteUnsafe)
            {
                wallDesc = "危险花岗岩墙";
                wallLineColor = new Color(150, 185, 255);
            }
            else if (isMarbleUnsafe)
            {
                wallDesc = "危险大理石墙";
                wallLineColor = new Color(220, 225, 240);
            }
            else if (isHiveUnsafe)
            {
                wallDesc = "危险蜂巢墙";
                wallLineColor = new Color(255, 208, 96);
            }
            else
            {
                wallDesc = "危险自然墙(允许刷怪)";
                wallLineColor = new Color(255, 220, 125);
            }

            string seedTag = isSkyblock ? "[Skyblock·雪/沙300] · " : string.Empty;
            string line1 = seedTag + depthName + " · 背后: " + wallDesc;
            cachedBiomeDetails.Add(new BiomeDetailLine { Text = line1, Color = wallLineColor });

            // Detailed Dungeon check whenever dungeon tiles/walls or ZoneDungeon are relevant
            bool showDungeonCheck = cachedDungeonTiles > 0 || isDungeonUnsafe || isSafeDungeonWall || (!anchorPinned && player != null && player.ZoneDungeon);
            if (showDungeonCheck)
            {
                bool bricksOk = cachedDungeonTiles >= 250;
                bool activeDungeon = bricksOk && belowSurface && isDungeonUnsafe;
                string dText = "地牢判定: " + (activeDungeon ? "✓生效" : "✗未生效") +
                    " (砖" + cachedDungeonTiles.ToString(CultureInfo.InvariantCulture) + "/250" + (bricksOk ? "✓" : "✗") +
                    " · " + (belowSurface ? "地表下✓" : "需地表下✗") +
                    " · " + (isDungeonUnsafe ? "危险墙✓" : (isSafeDungeonWall ? "安全墙✗" : "缺危险墙✗")) + ")";
                cachedBiomeDetails.Add(new BiomeDetailLine
                {
                    Text = dText,
                    Color = activeDungeon ? new Color(165, 235, 185) : new Color(255, 162, 118)
                });
            }

            // Detailed Underground Desert / Temple / Spider checks when relevant
            bool showUndergroundDesert = (belowSurface && cachedSandTiles > 0) || isDesertUnsafe || (!anchorPinned && player != null && player.ZoneUndergroundDesert);
            if (showUndergroundDesert)
            {
                bool sandOk = cachedSandTiles >= cachedSandThreshold;
                bool activeUgDesert = sandOk && belowSurface && isDesertUnsafe;
                string ugText = "地下沙漠: " + (activeUgDesert ? "✓生效" : "✗未生效") +
                    " (沙" + cachedSandTiles.ToString(CultureInfo.InvariantCulture) + "/" + cachedSandThreshold.ToString(CultureInfo.InvariantCulture) + (sandOk ? "✓" : "✗") +
                    " · " + (belowSurface ? "地表下✓" : "需地表下✗") +
                    " · " + (isDesertUnsafe ? "危险沙漠墙✓" : "缺危险沙漠墙✗") + ")";
                cachedBiomeDetails.Add(new BiomeDetailLine
                {
                    Text = ugText,
                    Color = activeUgDesert ? new Color(255, 224, 130) : new Color(235, 175, 115)
                });
            }

            if (isLihzahrdUnsafe || (!anchorPinned && player != null && player.ZoneLihzhardTemple))
            {
                string tText = "神庙判定: " + (isLihzahrdUnsafe ? "✓危险蜥蜴墙生效" : "✗需站危险蜥蜴墙前");
                cachedBiomeDetails.Add(new BiomeDetailLine
                {
                    Text = tText,
                    Color = isLihzahrdUnsafe ? new Color(255, 188, 105) : new Color(255, 140, 115)
                });
            }

            // Town biome check (240x135 tile rectangle centered on anchor; >=3 town NPCs = Town, >=2 = Pylon usable)
            cachedTownNpcCount = CountTownNpcsAt(anchorX, anchorY);
            if (cachedTownNpcCount > 0)
            {
                string townText;
                Color townColor;
                if (cachedTownNpcCount >= 3)
                {
                    townText = "城镇判定: ✓生效 (" + cachedTownNpcCount.ToString(CultureInfo.InvariantCulture) + "/3 NPC · 压低刷怪/晶塔可用)";
                    townColor = new Color(135, 245, 185);
                }
                else if (cachedTownNpcCount == 2)
                {
                    townText = "城镇判定: ✗未达城镇 (2/3 NPC · 晶塔可用/微降刷怪)";
                    townColor = new Color(255, 224, 130);
                }
                else
                {
                    townText = "城镇判定: ✗未达城镇 (1/3 NPC · 略降刷怪)";
                    townColor = HintColor;
                }
                cachedBiomeDetails.Add(new BiomeDetailLine { Text = townText, Color = townColor });
            }


        }

        private static int CountTownNpcsAt(int tileX, int tileY)
        {
            if (Main.npc == null) return 0;
            float cx = (tileX + 0.5f) * TileSize;
            float cy = (tileY + 0.5f) * TileSize;
            int count = 0;
            for (int i = 0; i < Main.maxNPCs && i < Main.npc.Length; i++)
            {
                NPC npc = Main.npc[i];
                if (npc == null || !npc.active || npc.hide) continue;
                if (!npc.townNPC && !npc.isLikeATownNPC) continue;
                if (npc.type == NPCID.SkeletonMerchant) continue;
                float dx = Math.Abs(npc.Center.X - cx) / TileSize;
                float dy = Math.Abs(npc.Center.Y - cy) / TileSize;
                float townRangeX = SceneMetrics.TownNPCRectSize.X > 1f ? (SceneMetrics.TownNPCRectSize.X / 32f) : DefaultTownRangeX;
                float townRangeY = SceneMetrics.TownNPCRectSize.Y > 1f ? (SceneMetrics.TownNPCRectSize.Y / 32f) : DefaultTownRangeY;
                if (dx <= townRangeX && dy <= townRangeY)
                {
                    count++;
                }
            }
            return count;
        }

        private string FormatBoundarySummaryLine()
        {
            string l = FormatOneBoundary("左", boundaries[0], ContourHalfX);
            string r = FormatOneBoundary("右", boundaries[1], ContourHalfX);
            string u = FormatOneBoundary("上", boundaries[2], ContourHalfY);
            string d = FormatOneBoundary("下", boundaries[3], ContourHalfY);
            return "环境范围: " + l + " · " + r + " · " + u + " · " + d;
        }

        private static string FormatOneBoundary(string dirName, BiomeBoundaryInfo b, int maxDist)
        {
            if (!b.Computed) return dirName + "扫描中";
            if (!b.Found) return dirName + ">" + maxDist.ToString(CultureInfo.InvariantCulture);
            return dirName + b.DistTiles.ToString(CultureInfo.InvariantCulture) + "格(" + b.TransitionLabel + ")";
        }

        // Channel indices in 2D prefix sum (0..11)
        // 0=Holy, 1=Evil, 2=Blood, 3=Jungle, 4=Snow, 5=Sand, 6=Mushroom, 7=Dungeon, 8=Meteor, 9=Graveyard, 10=Shimmer, 11=Sunflower
        private static void EnsureTileBiomeMasks()
        {
            if (tileMaskInit) return;
            tileMaskInit = true;

            int count = Math.Max(700, (int)TileID.Count);
            ushort[] masks = new ushort[count];

            // Prefer Terraria's exact native TileID.Sets.*CountCollection when available; fall back to vanilla IDs only if absent
            if (!TryLoadTileSetList(masks, "HallowCountCollection", 1 << 0))
                AddMask(masks, 1 << 0, 109, 110, 113, 115, 116, 117, 164, 402, 403, 492);
            if (!TryLoadTileSetList(masks, "CorruptCountCollection", 1 << 1))
                AddMask(masks, 1 << 1, 23, 24, 25, 32, 112, 163, 398, 400, 636, 661);
            if (!TryLoadTileSetList(masks, "CrimsonCountCollection", 1 << 2))
                AddMask(masks, 1 << 2, 199, 200, 203, 234, 352, 399, 401, 662); // Crimson small plants/vines do not count
            if (!TryLoadTileSetList(masks, "JungleCountCollection", 1 << 3))
                AddMask(masks, 1 << 3, 60, 61, 62, 74, 225, 226);
            if (!TryLoadTileSetList(masks, "SnowCountCollection", 1 << 4))
                AddMask(masks, 1 << 4, 147, 148, 161, 162, 163, 164, 200);
            if (!TryLoadTileSetList(masks, "SandCountCollection", 1 << 5))
                AddMask(masks, 1 << 5, 53, 112, 116, 234, 396, 397, 398, 399, 400, 401, 402, 403);
            if (!TryLoadTileSetList(masks, "MushroomCountCollection", 1 << 6))
                AddMask(masks, 1 << 6, 70, 71, 72, 528);
            if (!TryLoadTileSetList(masks, "DungeonCountCollection", 1 << 7))
                AddMask(masks, 1 << 7, 41, 43, 44, 481, 482, 483);
            AddMask(masks, 1 << 8, 37); // Meteor

            tileBiomeMask = masks;
        }

        private static bool IsOceanTile(int tx, int ty)
        {
            if (!oceanFnInit)
            {
                oceanFnInit = true;
                try
                {
                    MethodInfo mi = typeof(WorldGen).GetMethod("oceanDepths", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(int), typeof(int) }, null);
                    if (mi != null && mi.ReturnType == typeof(bool))
                    {
                        nativeOceanDepths = (Func<int, int, bool>)Delegate.CreateDelegate(typeof(Func<int, int, bool>), mi);
                    }
                }
                catch
                {
                    nativeOceanDepths = null;
                }
            }
            if (nativeOceanDepths != null)
            {
                return nativeOceanDepths(tx, ty);
            }
            // Exact vanilla fallback: 380 tiles from absolute map edges (not 338, which subtracts the 42-tile border), above rock layer midpoint
            return (tx < 380 || tx > Main.maxTilesX - 380) && ty < (Main.worldSurface + Main.rockLayer) * 0.5;
        }

        private static void AddMask(ushort[] masks, int bit, params int[] ids)
        {
            for (int i = 0; i < ids.Length; i++)
            {
                int id = ids[i];
                if (id >= 0 && id < masks.Length) masks[id] |= (ushort)bit;
            }
        }

        private static bool TryLoadTileSetList(ushort[] masks, string fieldName, int bit)
        {
            try
            {
                FieldInfo fi = typeof(TileID.Sets).GetField(fieldName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (fi == null) return false;
                object obj = fi.GetValue(null);
                List<int> list = obj as List<int>;
                if (list != null && list.Count > 0)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        int id = list[i];
                        if (id >= 0 && id < masks.Length) masks[id] |= (ushort)bit;
                    }
                    return true;
                }
                int[] arr = obj as int[];
                if (arr != null && arr.Length > 0)
                {
                    for (int i = 0; i < arr.Length; i++)
                    {
                        int id = arr[i];
                        if (id >= 0 && id < masks.Length) masks[id] |= (ushort)bit;
                    }
                    return true;
                }
            }
            catch
            {
            }
            return false;
        }

        private static string DescribeBiomeTransition(int fromSig, int toSig)
        {
            int added = (toSig & ~fromSig) & 0x7FFF;
            int removed = (fromSig & ~toSig) & 0x7FFF;

            string addedName = FirstBiomeBitName(added);
            string remName = FirstBiomeBitName(removed);
            if (!string.IsNullOrEmpty(addedName) && !string.IsNullOrEmpty(remName))
            {
                return remName + "→" + addedName;
            }
            if (!string.IsNullOrEmpty(addedName)) return "+" + addedName;
            if (!string.IsNullOrEmpty(remName))
            {
                string nextMain = FirstBiomeBitName(toSig & 0x7FFF);
                return string.IsNullOrEmpty(nextMain) ? "→森林" : ("-" + remName);
            }

            int fromDepth = (fromSig >> 20) & 7;
            int toDepth = (toSig >> 20) & 7;
            if (fromDepth != toDepth)
            {
                switch (toDepth)
                {
                    case 0: return "→太空";
                    case 1: return "→地表";
                    case 2: return "→地下";
                    case 3: return "→洞穴";
                    default: return "→地狱";
                }
            }
            return "切群系";
        }

        private static string FirstBiomeBitName(int mask)
        {
            if ((mask & (1 << 0)) != 0) return "地牢";
            if ((mask & (1 << 1)) != 0) return "神庙";
            if ((mask & (1 << 2)) != 0) return "微光";
            if ((mask & (1 << 3)) != 0) return "陨石";
            if ((mask & (1 << 4)) != 0) return "墓地";
            if ((mask & (1 << 5)) != 0) return "蘑菇";
            if ((mask & (1 << 6)) != 0) return "腐化";
            if ((mask & (1 << 7)) != 0) return "猩红";
            if ((mask & (1 << 8)) != 0) return "神圣";
            if ((mask & (1 << 9)) != 0) return "丛林";
            if ((mask & (1 << 10)) != 0) return "雪原";
            if ((mask & (1 << 11)) != 0) return "地下沙漠";
            if ((mask & (1 << 12)) != 0) return "沙漠";
            if ((mask & (1 << 13)) != 0) return "城镇";
            if ((mask & (1 << 14)) != 0) return "海洋";
            return string.Empty;
        }

        private static Color PickTransitionColor(int sigA, int sigB)
        {
            int diff = (sigA ^ sigB) & 0x7FFF;
            if ((diff & (1 << 0)) != 0) return new Color(175, 195, 215);  // 地牢
            if ((diff & (1 << 1)) != 0) return new Color(255, 168, 92);   // 神庙
            if ((diff & (1 << 2)) != 0) return new Color(220, 175, 255);  // 微光
            if ((diff & (1 << 3)) != 0) return new Color(255, 150, 95);   // 陨石
            if ((diff & (1 << 4)) != 0) return new Color(195, 195, 205);  // 墓地
            if ((diff & (1 << 5)) != 0) return new Color(115, 165, 255);  // 蘑菇
            if ((diff & (1 << 6)) != 0) return new Color(175, 130, 255);  // 腐化
            if ((diff & (1 << 7)) != 0) return new Color(255, 110, 110);  // 猩红
            if ((diff & (1 << 8)) != 0) return new Color(255, 165, 240);  // 神圣
            if ((diff & (1 << 9)) != 0) return new Color(120, 235, 110);  // 丛林
            if ((diff & (1 << 10)) != 0) return new Color(165, 230, 255); // 雪原
            if ((diff & ((1 << 11) | (1 << 12))) != 0) return new Color(255, 215, 125); // 沙漠
            if ((diff & (1 << 13)) != 0) return new Color(135, 245, 185); // 城镇
            if ((diff & (1 << 14)) != 0) return new Color(95, 195, 255);  // 海洋
            return TransitionColor;                                        // 地层分界
        }

        private void StepBiomeContour2D(Player player, int anchorX, int anchorY, bool showBiome)
        {
            if (!showBiome || player == null || Main.tile == null)
            {
                contourBuildPhase = 13;
                return;
            }

            uint now = Main.GameUpdateCount;
            bool anchorMovedFar = !contourReady ||
                Math.Abs(anchorX - contourCenterX) >= 20 ||
                Math.Abs(anchorY - contourCenterY) >= 12;
            bool needPeriodicRefresh = contourBuildPhase >= 13 && (now - contourCompletedTick) >= 100u;

            if (contourBuildPhase >= 13 && (anchorMovedFar || needPeriodicRefresh))
            {
                BeginContourBuild(player, anchorX, anchorY);
            }

            if (contourBuildPhase < PrefixSliceCount)
            {
                BuildPrefixSlice();
            }
            else if (contourBuildPhase < PrefixSliceCount + EvalSliceCount)
            {
                EvaluateContourGridSlice(Main.skyblockWorld);
            }
            else if (contourBuildPhase == PrefixSliceCount + EvalSliceCount)
            {
                ExtractContourSegmentsAndBoundaries(anchorX, anchorY);
                contourReady = true;
                contourBuildPhase = 13;
                contourCompletedTick = now;
            }
            else if (contourReady && (anchorX != contourAnchorX || anchorY != contourAnchorY))
            {
                // Anchor moved within the already-computed 2D grid -> instant cardinal boundary refresh
                contourAnchorX = anchorX;
                contourAnchorY = anchorY;
                RecomputeCardinalBoundariesFromGrid(anchorX, anchorY);
                UpdateBoundarySummaryInDetails();
            }
        }

        private void BeginContourBuild(Player player, int anchorX, int anchorY)
        {
            EnsureTileBiomeMasks();
            EnsureSceneReaders();

            Rectangle sample = GetNativeBiomeTileRect(anchorX, anchorY);
            contourScanHalfL = anchorX - sample.X;
            contourScanHalfT = anchorY - sample.Y;
            contourScanW = sample.Width;
            contourScanH = sample.Height;

            contourCenterX = anchorX;
            contourCenterY = anchorY;
            contourAnchorX = anchorX;
            contourAnchorY = anchorY;

            contourGridMinX = Math.Max(1, anchorX - ContourHalfX);
            contourGridMinY = Math.Max(1, anchorY - ContourHalfY);
            int gridMaxX = Math.Min(Main.maxTilesX - 2, anchorX + ContourHalfX);
            int gridMaxY = Math.Min(Main.maxTilesY - 2, anchorY + ContourHalfY);
            contourGridW = Math.Max(1, gridMaxX - contourGridMinX + 1);
            contourGridH = Math.Max(1, gridMaxY - contourGridMinY + 1);

            contourBoxMinX = Math.Max(0, contourGridMinX - contourScanHalfL);
            contourBoxMinY = Math.Max(0, contourGridMinY - contourScanHalfT);
            int boxMaxX = Math.Min(Main.maxTilesX - 1, gridMaxX - contourScanHalfL + contourScanW - 1);
            int boxMaxY = Math.Min(Main.maxTilesY - 1, gridMaxY - contourScanHalfT + contourScanH - 1);
            contourBoxW = Math.Max(1, boxMaxX - contourBoxMinX + 1);
            contourBoxH = Math.Max(1, boxMaxY - contourBoxMinY + 1);

            contourPrefixStride = contourBoxW + 1;
            contourPrefixRows = contourBoxH + 1;
            int neededPrefix = ContourChannels * contourPrefixStride * contourPrefixRows;
            if (contourPrefix == null || contourPrefix.Length < neededPrefix)
            {
                contourPrefix = new int[neededPrefix];
            }
            else
            {
                // Zero first row of each channel
                int chanSize = contourPrefixStride * contourPrefixRows;
                for (int c = 0; c < ContourChannels; c++)
                {
                    Array.Clear(contourPrefix, c * chanSize, contourPrefixStride);
                }
            }

            int neededGrid = contourGridW * contourGridH;
            if (contourGridSig == null || contourGridSig.Length < neededGrid)
            {
                contourGridSig = new int[neededGrid];
            }

            // Snapshot active Town NPCs once for fast 2D town checks
            cachedTownNpcTiles.Clear();
            if (Main.npc != null)
            {
                for (int i = 0; i < Main.maxNPCs && i < Main.npc.Length; i++)
                {
                    NPC npc = Main.npc[i];
                    if (npc == null || !npc.active || npc.hide) continue;
                    if (!npc.townNPC && !npc.isLikeATownNPC) continue;
                    if (npc.type == NPCID.SkeletonMerchant) continue;
                    cachedTownNpcTiles.Add(new Vector2(npc.Center.X / TileSize, npc.Center.Y / TileSize));
                }
            }

            // Snapshot exact native SceneMetrics counts at (anchorX, anchorY) for zero-drift calibration
            contourHasNativeCenter = false;
            Array.Clear(contourCalibOffset, 0, contourCalibOffset.Length);
            SceneMetrics nat = (!anchorPinned && Main.SceneMetrics != null) ? Main.SceneMetrics : anchorScene;
            if (nat != null && player != null)
            {
                if (anchorPinned)
                {
                    try
                    {
                        anchorScene.Scan(new SceneMetricsScanSettings
                        {
                            BiomeScanCenterPositionInWorld = new Vector2((anchorX + 0.5f) * TileSize, (anchorY + 0.5f) * TileSize),
                            PerspectivePlayer = player,
                            ScanNPCPositions = false
                        });
                        nat = anchorScene;
                    }
                    catch
                    {
                        nat = Main.SceneMetrics;
                    }
                }
                if (nat != null)
                {
                    for (int i = 0; i < SceneReaders.Length && i < contourNativeCenterCounts.Length; i++)
                    {
                        SceneMetricReader r = SceneReaders[i];
                        int v = 0;
                        try
                        {
                            if (r.CountProp != null) v = (int)r.CountProp.GetValue(nat, null);
                            else if (r.CountField != null) v = (int)r.CountField.GetValue(nat);
                        }
                        catch
                        {
                            v = 0;
                        }
                        contourNativeCenterCounts[i] = v;
                    }
                    contourHasNativeCenter = true;
                }
            }

            contourNextRow = 0;
            contourNextEvalRow = 0;
            contourBuildPhase = 0;
        }

        private void BuildPrefixSlice()
        {
            int rowsPerSlice = (contourBoxH + PrefixSliceCount - 1) / PrefixSliceCount;
            int endRow = Math.Min(contourBoxH, contourNextRow + rowsPerSlice);
            int stride = contourPrefixStride;
            int chanSize = stride * contourPrefixRows;
            ushort[] masks = tileBiomeMask;
            int maskLen = masks.Length;
            int[] pref = contourPrefix;

            for (int r = contourNextRow; r < endRow; r++)
            {
                int wy = contourBoxMinY + r;
                int rowOff = (r + 1) * stride;
                int prevRowOff = r * stride;

                for (int c = 0; c < ContourChannels; c++)
                {
                    pref[c * chanSize + rowOff] = 0;
                }

                for (int col = 0; col < contourBoxW; col++)
                {
                    int wx = contourBoxMinX + col;
                    Tile t = Main.tile[wx, wy];
                    int hitMask = 0;

                    if (t != null)
                    {
                        if (t.active())
                        {
                            int type = t.type;
                            if (type < maskLen) hitMask = masks[type];
                            // Tombstones (85): 2x2 tile, count top-left cell only
                            if (type == 85 && (t.frameX % 36 == 0) && t.frameY == 0) hitMask |= (1 << 9);
                            // Sunflower (27): 2x4 tile, count top-left cell only
                            if (type == 27 && t.frameX == 0 && t.frameY == 0) hitMask |= (1 << 11);
                        }
                        if (t.liquid > 0 && t.liquidType() == 3) hitMask |= (1 << 10); // Shimmer
                    }

                    int idx = rowOff + col + 1;
                    int upIdx = prevRowOff + col + 1;
                    int leftIdx = rowOff + col;
                    int diagIdx = prevRowOff + col;

                    for (int ch = 0; ch < ContourChannels; ch++)
                    {
                        int baseOff = ch * chanSize;
                        int add = (hitMask & (1 << ch)) != 0 ? 1 : 0;
                        pref[baseOff + idx] = add + pref[baseOff + upIdx] + pref[baseOff + leftIdx] - pref[baseOff + diagIdx];
                    }
                }
            }

            contourNextRow = endRow;
            if (contourNextRow >= contourBoxH)
            {
                contourBuildPhase = PrefixSliceCount;
            }
            else
            {
                contourBuildPhase = Math.Min(PrefixSliceCount - 1, contourBuildPhase + 1);
            }
        }

        private void EvaluateContourGridSlice(bool isSkyblock)
        {
            int rowsPerSlice = (contourGridH + EvalSliceCount - 1) / EvalSliceCount;
            int endGy = Math.Min(contourGridH, contourNextEvalRow + rowsPerSlice);

            int stride = contourPrefixStride;
            int chanSize = stride * contourPrefixRows;
            int[] pref = contourPrefix;

            // Calibrate prefix-sum channels against exact native SceneMetrics counts at (contourCenterX, contourCenterY)
            if (contourNextEvalRow == 0 && contourHasNativeCenter)
            {
                int cr1 = Math.Max(0, contourCenterY - contourScanHalfT - contourBoxMinY);
                int cr2 = Math.Min(contourBoxH, cr1 + contourScanH);
                int cc1 = Math.Max(0, contourCenterX - contourScanHalfL - contourBoxMinX);
                int cc2 = Math.Min(contourBoxW, cc1 + contourScanW);
                int ca = cr1 * stride + cc1;
                int cb = cr1 * stride + cc2;
                int cc = cr2 * stride + cc1;
                int cd = cr2 * stride + cc2;

                int cHoly = pref[0 * chanSize + cd] - pref[0 * chanSize + cb] - pref[0 * chanSize + cc] + pref[0 * chanSize + ca];
                int cEvil = pref[1 * chanSize + cd] - pref[1 * chanSize + cb] - pref[1 * chanSize + cc] + pref[1 * chanSize + ca];
                int cBlood = pref[2 * chanSize + cd] - pref[2 * chanSize + cb] - pref[2 * chanSize + cc] + pref[2 * chanSize + ca];
                int cSun = pref[11 * chanSize + cd] - pref[11 * chanSize + cb] - pref[11 * chanSize + cc] + pref[11 * chanSize + ca];
                int cGraves = pref[9 * chanSize + cd] - pref[9 * chanSize + cb] - pref[9 * chanSize + cc] + pref[9 * chanSize + ca];

                int[] rawCenter = new int[11];
                rawCenter[0] = Math.Max(0, cHoly - cEvil - cBlood);
                rawCenter[1] = Math.Max(0, cEvil - cHoly - cSun * 80);
                rawCenter[2] = Math.Max(0, cBlood - cHoly - cSun * 80);
                for (int ch = 3; ch <= 8; ch++)
                {
                    rawCenter[ch] = pref[ch * chanSize + cd] - pref[ch * chanSize + cb] - pref[ch * chanSize + cc] + pref[ch * chanSize + ca];
                }
                rawCenter[9] = Math.Max(0, cGraves - cSun);
                rawCenter[10] = pref[10 * chanSize + cd] - pref[10 * chanSize + cb] - pref[10 * chanSize + cc] + pref[10 * chanSize + ca];

                for (int ch = 0; ch < 11; ch++)
                {
                    int diff = contourNativeCenterCounts[ch] - rawCenter[ch];
                    // Clamp calibration offset to avoid distorting if native count was stale
                    if (Math.Abs(diff) <= 80) contourCalibOffset[ch] = diff;
                    else contourCalibOffset[ch] = 0;
                }
            }
            int snowTh = isSkyblock ? 300 : 1500;
            int sandTh = isSkyblock ? 300 : 1500;
            bool checkTown = cachedTownNpcTiles.Count >= 3;
            double worldSurface = Main.worldSurface;
            double skyLimit = worldSurface * 0.35;
            double rockLayer = Main.rockLayer;
            int underworldY = Main.maxTilesY - 200;

            for (int gy = contourNextEvalRow; gy < endGy; gy++)
            {
                int ty = contourGridMinY + gy;
                bool belowSurface = ty > worldSurface;
                int depthIdx;
                if (ty < skyLimit) depthIdx = 0;
                else if (ty <= worldSurface) depthIdx = 1;
                else if (ty <= rockLayer) depthIdx = 2;
                else if (ty < underworldY) depthIdx = 3;
                else depthIdx = 4;

                int r1 = Math.Max(0, ty - contourScanHalfT - contourBoxMinY);
                int r2 = Math.Min(contourBoxH, r1 + contourScanH);
                int r1Off = r1 * stride;
                int r2Off = r2 * stride;
                int gridRowOff = gy * contourGridW;

                for (int gx = 0; gx < contourGridW; gx++)
                {
                    int tx = contourGridMinX + gx;
                    int c1 = Math.Max(0, tx - contourScanHalfL - contourBoxMinX);
                    int c2 = Math.Min(contourBoxW, c1 + contourScanW);

                    int a = r1Off + c1;
                    int b = r1Off + c2;
                    int c = r2Off + c1;
                    int d = r2Off + c2;

                    int holy = pref[0 * chanSize + d] - pref[0 * chanSize + b] - pref[0 * chanSize + c] + pref[0 * chanSize + a];
                    int evil = pref[1 * chanSize + d] - pref[1 * chanSize + b] - pref[1 * chanSize + c] + pref[1 * chanSize + a];
                    int blood = pref[2 * chanSize + d] - pref[2 * chanSize + b] - pref[2 * chanSize + c] + pref[2 * chanSize + a];
                    int jungle = pref[3 * chanSize + d] - pref[3 * chanSize + b] - pref[3 * chanSize + c] + pref[3 * chanSize + a];
                    int snow = pref[4 * chanSize + d] - pref[4 * chanSize + b] - pref[4 * chanSize + c] + pref[4 * chanSize + a];
                    int sand = pref[5 * chanSize + d] - pref[5 * chanSize + b] - pref[5 * chanSize + c] + pref[5 * chanSize + a];
                    int mushroom = pref[6 * chanSize + d] - pref[6 * chanSize + b] - pref[6 * chanSize + c] + pref[6 * chanSize + a];
                    int dungeon = pref[7 * chanSize + d] - pref[7 * chanSize + b] - pref[7 * chanSize + c] + pref[7 * chanSize + a];
                    int meteor = pref[8 * chanSize + d] - pref[8 * chanSize + b] - pref[8 * chanSize + c] + pref[8 * chanSize + a];
                    int graves = pref[9 * chanSize + d] - pref[9 * chanSize + b] - pref[9 * chanSize + c] + pref[9 * chanSize + a];
                    int shimmer = pref[10 * chanSize + d] - pref[10 * chanSize + b] - pref[10 * chanSize + c] + pref[10 * chanSize + a];
                    int sunflowers = pref[11 * chanSize + d] - pref[11 * chanSize + b] - pref[11 * chanSize + c] + pref[11 * chanSize + a];

                    int netHoly = (holy - evil - blood) + contourCalibOffset[0];
                    int netEvil = (evil - holy - sunflowers * 80) + contourCalibOffset[1];
                    int netBlood = (blood - holy - sunflowers * 80) + contourCalibOffset[2];
                    jungle += contourCalibOffset[3];
                    snow += contourCalibOffset[4];
                    sand += contourCalibOffset[5];
                    mushroom += contourCalibOffset[6];
                    dungeon += contourCalibOffset[7];
                    meteor += contourCalibOffset[8];
                    int netGraves = (graves - sunflowers) + contourCalibOffset[9];
                    shimmer += contourCalibOffset[10];

                    Tile tile = Main.tile[tx, ty];
                    ushort wall = tile != null ? tile.wall : (ushort)0;
                    bool isSafeWall = wall > 0 && Main.wallHouse != null && wall < Main.wallHouse.Length && Main.wallHouse[wall];
                    bool isDungeonUnsafe = wall > 0 && Main.wallDungeon != null && wall < Main.wallDungeon.Length && Main.wallDungeon[wall];
                    bool isLihzahrdUnsafe = wall == WallID.LihzahrdBrickUnsafe;
                    bool isDesertUnsafe = wall > 0 && !isSafeWall && (
                        (WallID.Sets.Conversion.Sandstone != null && wall < WallID.Sets.Conversion.Sandstone.Length && WallID.Sets.Conversion.Sandstone[wall]) ||
                        (WallID.Sets.Conversion.HardenedSand != null && wall < WallID.Sets.Conversion.HardenedSand.Length && WallID.Sets.Conversion.HardenedSand[wall]));

                    int sig = (depthIdx << 20);
                    if (dungeon >= 250 && belowSurface && isDungeonUnsafe) sig |= (1 << 0);
                    if (isLihzahrdUnsafe) sig |= (1 << 1);
                    if (shimmer >= 300) sig |= (1 << 2);
                    if (meteor >= 75) sig |= (1 << 3);
                    if (netGraves >= 7) sig |= (1 << 4);
                    if (mushroom >= 100) sig |= (1 << 5);
                    if (netEvil >= 300) sig |= (1 << 6);
                    if (netBlood >= 300) sig |= (1 << 7);
                    if (netHoly >= 125) sig |= (1 << 8);
                    if (jungle >= 140) sig |= (1 << 9);
                    if (snow >= snowTh) sig |= (1 << 10);
                    if (sand >= sandTh)
                    {
                        if (belowSurface && isDesertUnsafe) sig |= (1 << 11);
                        else sig |= (1 << 12);
                    }
                    if (checkTown)
                    {
                        float townRangeX = SceneMetrics.TownNPCRectSize.X > 1f ? (SceneMetrics.TownNPCRectSize.X / 32f) : DefaultTownRangeX;
                        float townRangeY = SceneMetrics.TownNPCRectSize.Y > 1f ? (SceneMetrics.TownNPCRectSize.Y / 32f) : DefaultTownRangeY;
                        int nearTown = 0;
                        for (int n = 0; n < cachedTownNpcTiles.Count; n++)
                        {
                            Vector2 np = cachedTownNpcTiles[n];
                            if (Math.Abs(np.X - (tx + 0.5f)) <= townRangeX && Math.Abs(np.Y - (ty + 0.5f)) <= townRangeY)
                            {
                                nearTown++;
                                if (nearTown >= 3)
                                {
                                    sig |= (1 << 13);
                                    break;
                                }
                            }
                        }
                    }
                    if (IsOceanTile(tx, ty)) sig |= (1 << 14);

                    contourGridSig[gridRowOff + gx] = sig;
                }
            }

            contourNextEvalRow = endGy;
            if (contourNextEvalRow >= contourGridH)
            {
                contourBuildPhase = PrefixSliceCount + EvalSliceCount;
            }
            else
            {
                contourBuildPhase = Math.Min(PrefixSliceCount + EvalSliceCount - 1, contourBuildPhase + 1);
            }
        }

        private void ExtractContourSegmentsAndBoundaries(int anchorX, int anchorY)
        {
            contourSegments.Clear();
            int ax = Math.Max(0, Math.Min(contourGridW - 1, anchorX - contourGridMinX));
            int ay = Math.Max(0, Math.Min(contourGridH - 1, anchorY - contourGridMinY));
            int anchorSig = contourGridSig[ay * contourGridW + ax];

            // 1. Merge horizontal boundary edges (between row gy and gy+1)
            for (int gy = 0; gy < contourGridH - 1; gy++)
            {
                int rowA = gy * contourGridW;
                int rowB = (gy + 1) * contourGridW;
                int gx = 0;
                while (gx < contourGridW)
                {
                    int sigA = contourGridSig[rowA + gx];
                    int sigB = contourGridSig[rowB + gx];
                    if (sigA == sigB)
                    {
                        gx++;
                        continue;
                    }
                    int startGx = gx;
                    gx++;
                    while (gx < contourGridW && contourGridSig[rowA + gx] == sigA && contourGridSig[rowB + gx] == sigB)
                    {
                        gx++;
                    }
                    bool touchesAnchor = (sigA == anchorSig || sigB == anchorSig);
                    float wy = (contourGridMinY + gy + 1) * TileSize;
                    string lbl = BuildContourEdgeLabel(sigA, sigB, anchorSig);
                    contourSegments.Add(new ContourSegment
                    {
                        X1 = (contourGridMinX + startGx) * TileSize,
                        Y1 = wy,
                        X2 = (contourGridMinX + gx) * TileSize,
                        Y2 = wy,
                        Color = PickTransitionColor(sigA, sigB),
                        TouchesAnchorBiome = touchesAnchor,
                        Label = lbl,
                        IsHorizontal = true
                    });
                }
            }

            // 2. Merge vertical boundary edges (between col gx and gx+1)
            for (int gx = 0; gx < contourGridW - 1; gx++)
            {
                int gy = 0;
                while (gy < contourGridH)
                {
                    int sigA = contourGridSig[gy * contourGridW + gx];
                    int sigB = contourGridSig[gy * contourGridW + gx + 1];
                    if (sigA == sigB)
                    {
                        gy++;
                        continue;
                    }
                    int startGy = gy;
                    gy++;
                    while (gy < contourGridH && contourGridSig[gy * contourGridW + gx] == sigA && contourGridSig[gy * contourGridW + gx + 1] == sigB)
                    {
                        gy++;
                    }
                    bool touchesAnchor = (sigA == anchorSig || sigB == anchorSig);
                    float wx = (contourGridMinX + gx + 1) * TileSize;
                    string lbl = BuildContourEdgeLabel(sigA, sigB, anchorSig);
                    contourSegments.Add(new ContourSegment
                    {
                        X1 = wx,
                        Y1 = (contourGridMinY + startGy) * TileSize,
                        X2 = wx,
                        Y2 = (contourGridMinY + gy) * TileSize,
                        Color = PickTransitionColor(sigA, sigB),
                        TouchesAnchorBiome = touchesAnchor,
                        Label = lbl,
                        IsHorizontal = false
                    });
                }
            }

            RecomputeCardinalBoundariesFromGrid(anchorX, anchorY);
            UpdateBoundarySummaryInDetails();
        }

        private static string BuildContourEdgeLabel(int sigA, int sigB, int anchorSig)
        {
            if (sigA == anchorSig) return DescribeBiomeTransition(sigA, sigB);
            if (sigB == anchorSig) return DescribeBiomeTransition(sigB, sigA);
            string nameA = FirstBiomeBitName(sigA & 0x7FFF);
            string nameB = FirstBiomeBitName(sigB & 0x7FFF);
            if (string.IsNullOrEmpty(nameA)) nameA = "森林";
            if (string.IsNullOrEmpty(nameB)) nameB = "森林";
            if (nameA == nameB) return DescribeBiomeTransition(sigA, sigB);
            return nameA + "|" + nameB;
        }

        private void RecomputeCardinalBoundariesFromGrid(int anchorX, int anchorY)
        {
            if (contourGridSig == null || contourGridW <= 0 || contourGridH <= 0) return;
            int ax = anchorX - contourGridMinX;
            int ay = anchorY - contourGridMinY;
            if (ax < 0 || ax >= contourGridW || ay < 0 || ay >= contourGridH) return;

            int baseSig = contourGridSig[ay * contourGridW + ax];
            int[] dxs = { -1, 1, 0, 0 };
            int[] dys = { 0, 0, -1, 1 };

            for (int dir = 0; dir < 4; dir++)
            {
                int dx = dxs[dir];
                int dy = dys[dir];
                int cx = ax + dx;
                int cy = ay + dy;
                int dist = 1;
                bool found = false;
                int hitSig = baseSig;

                while (cx >= 0 && cx < contourGridW && cy >= 0 && cy < contourGridH)
                {
                    int s = contourGridSig[cy * contourGridW + cx];
                    if (s != baseSig)
                    {
                        found = true;
                        hitSig = s;
                        break;
                    }
                    cx += dx;
                    cy += dy;
                    dist++;
                }

                boundaries[dir] = new BiomeBoundaryInfo
                {
                    Computed = true,
                    Found = found,
                    DistTiles = dist,
                    BoundaryTile = (dx != 0 ? anchorX : anchorY) + (dx + dy) * dist,
                    TransitionLabel = found ? DescribeBiomeTransition(baseSig, hitSig) : string.Empty
                };
            }
        }

        private void UpdateBoundarySummaryInDetails()
        {
            if (cachedBiomeDetails.Count > 0)
            {
                BiomeDetailLine last = cachedBiomeDetails[cachedBiomeDetails.Count - 1];
                if (last.Text != null && (last.Text.StartsWith("2D切群系:", StringComparison.Ordinal) || last.Text.StartsWith("切群系:", StringComparison.Ordinal)))
                {
                    last.Text = FormatBoundarySummaryLine();
                    cachedBiomeDetails[cachedBiomeDetails.Count - 1] = last;
                }
            }
        }

        private void DrawBiomeContour2D(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            int lineThick,
            int dashLen,
            int gapLen,
            float gravity,
            float labelScale)
        {
            if (!contourReady || contourSegments.Count == 0) return;

            int viewL;
            int viewT;
            int viewR;
            int viewB;
            GetVisibleWorldBounds(96, out viewL, out viewT, out viewR, out viewB);

            drawnLabelSpots.Clear();
            float minSpacingSq = 340f * 340f; // ~21 tiles minimum spacing so diagonal staircases get clean periodic labels without overlap

            for (int i = 0; i < contourSegments.Count; i++)
            {
                ContourSegment seg = contourSegments[i];
                float minX = Math.Min(seg.X1, seg.X2);
                float maxX = Math.Max(seg.X1, seg.X2);
                float minY = Math.Min(seg.Y1, seg.Y2);
                float maxY = Math.Max(seg.Y1, seg.Y2);
                if (maxX < viewL || minX > viewR || maxY < viewT || minY > viewB) continue;

                // Anchor's own 2D biome contour is drawn bright & bold; neighboring contours slightly softer
                float alpha = seg.TouchesAnchorBiome ? 0.94f : 0.48f;
                int thick = seg.TouchesAnchorBiome ? Math.Max(2, lineThick) : Math.Max(1, lineThick - 1);
                Color c = seg.Color * alpha;

                if (seg.TouchesAnchorBiome)
                {
                    DrawWorldDashedLine(batch, pixel, seg.X1, seg.Y1, seg.X2, seg.Y2, c, thick, dashLen, gapLen, gravity);
                }
                else
                {
                    int rx = (int)Math.Round(minX);
                    int ry = (int)Math.Round(minY);
                    int rw = seg.IsHorizontal ? Math.Max(thick, (int)Math.Round(maxX - minX)) : thick;
                    int rh = seg.IsHorizontal ? thick : Math.Max(thick, (int)Math.Round(maxY - minY));
                    DrawWorldFilledRect(batch, pixel, new Rectangle(rx, ry, rw, rh), c, gravity);
                }

                if (font != null && !string.IsNullOrEmpty(seg.Label) && drawnLabelSpots.Count < 20 && (seg.TouchesAnchorBiome || drawnLabelSpots.Count < 12))
                {
                    float mx = Math.Max(viewL + 24f, Math.Min(viewR - 90f, (seg.X1 + seg.X2) * 0.5f));
                    float my = Math.Max(viewT + 20f, Math.Min(viewB - 24f, (seg.Y1 + seg.Y2) * 0.5f));
                    bool tooClose = false;
                    for (int s = 0; s < drawnLabelSpots.Count; s++)
                    {
                        float ddx = mx - drawnLabelSpots[s].X;
                        float ddy = my - drawnLabelSpots[s].Y;
                        if (ddx * ddx + ddy * ddy < minSpacingSq)
                        {
                            tooClose = true;
                            break;
                        }
                    }
                    if (!tooClose)
                    {
                        drawnLabelSpots.Add(new Vector2(mx, my));
                        Vector2 sp = WorldToScreen(mx + 6f, my - (seg.IsHorizontal ? 16f : 10f), gravity);
                        DrawText(batch, font, seg.Label, sp.X, sp.Y, seg.Color * (seg.TouchesAnchorBiome ? 1f : 0.78f), labelScale * 0.92f);
                    }
                }
            }
        }

        private static bool IsValidPoolLiquidTile(int x, int y, int liquidType)
        {
            if (Main.tile == null || x < 1 || x >= Main.maxTilesX - 1 || y < 1 || y >= Main.maxTilesY - 1) return false;
            Tile t = Main.tile[x, y];
            if (t == null || t.liquid == 0 || t.liquidType() != liquidType) return false;
            if (t.active() && !t.inActive() && Main.tileSolid[t.type] && !Main.tileSolidTop[t.type]) return false;
            return true;
        }

        private void RefreshLiquidPool(Player player)
        {
            if (player == null || Main.tile == null)
            {
                cachedPool = default(LiquidPoolInfo);
                return;
            }

            // Priority 1: Player's active fishing bobber in liquid
            int sampleX = -1;
            int sampleY = -1;
            int liquidType = -1;
            bool fromBobber = false;
            Vector2 anchorWorld = Vector2.Zero;

            if (Main.projectile != null)
            {
                for (int i = 0; i < Main.maxProjectiles && i < Main.projectile.Length; i++)
                {
                    Projectile proj = Main.projectile[i];
                    if (proj == null || !proj.active || !proj.bobber || proj.owner != Main.myPlayer) continue;
                    int bx = (int)(proj.Center.X / TileSize);
                    int by = (int)(proj.Center.Y / TileSize);
                    // Check bobber center and 1 tile below (bobber floats right on the water surface)
                    for (int dy = 0; dy <= 1; dy++)
                    {
                        int ty = by + dy;
                        if (bx >= 1 && bx < Main.maxTilesX - 1 && ty >= 1 && ty < Main.maxTilesY - 1)
                        {
                            Tile bt = Main.tile[bx, ty];
                            if (bt != null && bt.liquid > 0)
                            {
                                sampleX = bx;
                                sampleY = ty;
                                liquidType = bt.liquidType();
                                fromBobber = true;
                                anchorWorld = proj.Center;
                                break;
                            }
                        }
                    }
                    if (fromBobber) break;
                }
            }

            // Priority 2: Liquid tile under the mouse cursor (when not hovering our own HUD panel)
            if (!fromBobber && !OwnsPointer)
            {
                Vector2 mw = Main.MouseWorld;
                int mx = (int)(mw.X / TileSize);
                int my = (int)(mw.Y / TileSize);
                if (mx >= 1 && mx < Main.maxTilesX - 1 && my >= 1 && my < Main.maxTilesY - 1)
                {
                    Tile mt = Main.tile[mx, my];
                    if (mt != null && mt.liquid > 0)
                    {
                        sampleX = mx;
                        sampleY = my;
                        liquidType = mt.liquidType();
                        anchorWorld = mw;
                    }
                }
            }

            if (liquidType < 0)
            {
                cachedPool = default(LiquidPoolInfo);
                lastPoolSampleX = int.MinValue;
                lastPoolSampleY = int.MinValue;
                return;
            }

            uint now = Main.GameUpdateCount;
            if (sampleX == lastPoolSampleX && sampleY == lastPoolSampleY && cachedPool.Valid && cachedPool.LiquidType == liquidType && (now - lastPoolScanTick) < 8u)
            {
                cachedPool.AnchorWorld = anchorWorld;
                return;
            }

            lastPoolSampleX = sampleX;
            lastPoolSampleY = sampleY;
            lastPoolScanTick = now;

            // Vanilla Projectile.GetFishingPondState algorithm:
            // 1. Climb to the surface row of this liquid column
            int topY = sampleY;
            while (topY > 1 && IsValidPoolLiquidTile(sampleX, topY - 1, liquidType))
            {
                topY--;
            }

            // 2. Scan left & right along the connected liquid surface (up to +/-220 tiles)
            const int MaxHorizSpan = 220;
            const int MaxCountCap = 1200;

            int leftX = sampleX;
            while (leftX > 1 && (sampleX - leftX) < MaxHorizSpan && IsValidPoolLiquidTile(leftX - 1, topY, liquidType))
            {
                leftX--;
            }

            int rightX = sampleX;
            while (rightX < Main.maxTilesX - 2 && (rightX - sampleX) < MaxHorizSpan && IsValidPoolLiquidTile(rightX + 1, topY, liquidType))
            {
                rightX++;
            }

            // 3. For each connected surface column, count liquid tiles straight down until solid block or non-liquid
            int count = 0;
            bool capped = false;
            for (int x = leftX; x <= rightX && !capped; x++)
            {
                for (int y = topY; y < Main.maxTilesY - 2; y++)
                {
                    if (!IsValidPoolLiquidTile(x, y, liquidType)) break;
                    count++;
                    if (count >= MaxCountCap)
                    {
                        capped = true;
                        break;
                    }
                }
            }

            bool isOcean = liquidType == 0 && IsOceanTile(sampleX, topY);
            string summary;
            Color col;
            string countStr = capped ? (MaxCountCap.ToString(CultureInfo.InvariantCulture) + "+") : count.ToString(CultureInfo.InvariantCulture);

            if (liquidType == 3)
            {
                bool ok = count >= 300;
                summary = "微光水体: " + countStr + "/300格" + (ok ? " ✓ (可触发微光环境)" : " (不足300格)");
                col = ok ? new Color(220, 175, 255) : new Color(195, 165, 225);
            }
            else if (liquidType == 2)
            {
                // Honey counts 1.5x in vanilla fishing: 50 min, 200 full (equivalent to 300 water)
                if (count >= 200)
                {
                    summary = "蜂蜜池: " + countStr + "/200格 ✓ (满渔力无惩罚)";
                    col = new Color(255, 212, 96);
                }
                else if (count >= 50)
                {
                    int pen = (int)Math.Round((1.0 - count / 200.0) * 100.0);
                    summary = "蜂蜜池: " + countStr + "/200格 (渔力惩罚 -" + pen.ToString(CultureInfo.InvariantCulture) + "%)";
                    col = new Color(255, 185, 88);
                }
                else
                {
                    summary = "蜂蜜池: " + countStr + "/50格 ✗ (不足50格无法钓鱼)";
                    col = new Color(255, 118, 112);
                }
            }
            else if (liquidType == 1)
            {
                if (count >= 300)
                {
                    summary = "岩浆池: " + countStr + "/300格 ✓ (满渔力无惩罚)";
                    col = new Color(255, 145, 88);
                }
                else if (count >= 75)
                {
                    int pen = (int)Math.Round((1.0 - count / 300.0) * 100.0);
                    summary = "岩浆池: " + countStr + "/300格 (渔力惩罚 -" + pen.ToString(CultureInfo.InvariantCulture) + "%)";
                    col = new Color(255, 165, 95);
                }
                else
                {
                    summary = "岩浆池: " + countStr + "/75格 ✗ (不足75格无法钓鱼)";
                    col = new Color(255, 110, 110);
                }
            }
            else
            {
                int fullReq = isOcean ? 1000 : 300;
                string prefix = isOcean ? "海洋水体: " : "水体: ";
                if (count >= fullReq)
                {
                    summary = prefix + countStr + "/" + fullReq.ToString(CultureInfo.InvariantCulture) + "格 ✓ (" + (isOcean ? "海洋满渔力" : "满渔力无惩罚") + ")";
                    col = new Color(96, 225, 255);
                }
                else if (count >= 75)
                {
                    int pen = (int)Math.Round((1.0 - Math.Min(1.0, count / 300.0)) * 100.0);
                    string extra = isOcean && count >= 300
                        ? " (海洋钓鱼需1000格)"
                        : (" (渔力惩罚 -" + pen.ToString(CultureInfo.InvariantCulture) + "%)");
                    summary = prefix + countStr + "/" + fullReq.ToString(CultureInfo.InvariantCulture) + "格" + extra;
                    col = new Color(135, 205, 255);
                }
                else
                {
                    summary = prefix + countStr + "/75格 ✗ (不足75格无法钓鱼)";
                    col = new Color(255, 125, 118);
                }
            }

            cachedPool = new LiquidPoolInfo
            {
                Valid = true,
                FromBobber = fromBobber,
                LiquidType = liquidType,
                TileCount = count,
                Capped = capped,
                IsOcean = isOcean,
                SurfaceLeftX = leftX,
                SurfaceRightX = rightX,
                SurfaceY = topY,
                AnchorWorld = anchorWorld,
                SummaryText = summary,
                Color = col
            };
        }

        private void DrawLiquidPoolOverlay(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, float gravity)
        {
            // Draw crisp highlight bar along the valid counted water surface span
            int wx = cachedPool.SurfaceLeftX * 16;
            int wy = cachedPool.SurfaceY * 16;
            int ww = (cachedPool.SurfaceRightX - cachedPool.SurfaceLeftX + 1) * 16;
            DrawWorldFilledRect(batch, pixel, new Rectangle(wx, wy, ww, 3), cachedPool.Color * 0.92f, gravity);

            if (font == null) return;
            Vector2 sp = WorldToScreen(cachedPool.AnchorWorld.X + 14f, cachedPool.AnchorWorld.Y - 26f, gravity);
            float scale = 0.72f;
            Vector2 sz = font.MeasureString(cachedPool.SummaryText) * scale;
            Rectangle bg = new Rectangle((int)(sp.X - 5f), (int)(sp.Y - 3f), (int)(sz.X + 10f), (int)(sz.Y + 6f));
            batch.Draw(pixel, bg, new Color(14, 22, 42, 215));
            batch.Draw(pixel, new Rectangle(bg.X, bg.Y, bg.Width, 1), cachedPool.Color * 0.85f);
            batch.Draw(pixel, new Rectangle(bg.X, bg.Bottom - 1, bg.Width, 1), cachedPool.Color * 0.85f);
            batch.Draw(pixel, new Rectangle(bg.X, bg.Y, 1, bg.Height), cachedPool.Color * 0.85f);
            batch.Draw(pixel, new Rectangle(bg.Right - 1, bg.Y, 1, bg.Height), cachedPool.Color * 0.85f);
            DrawText(batch, font, cachedPool.SummaryText, sp.X, sp.Y, cachedPool.Color, scale);
        }

        private static bool IsHappinessTrackedTownNpc(NPC npc)
        {
            if (npc == null || !npc.active || npc.hide) return false;
            if (!npc.townNPC && !npc.isLikeATownNPC) return false;
            if (npc.type == NPCID.OldMan || npc.type == NPCID.TravellingMerchant || npc.type == NPCID.SkeletonMerchant) return false;
            return true;
        }

        private void RefreshNpcHappiness(Player player, int anchorX, int anchorY)
        {
            if (player == null || Main.npc == null)
            {
                cachedNpcHappiness.Clear();
                focusedNpcIndex = -1;
                return;
            }

            uint now = Main.GameUpdateCount;
            if ((now - lastNpcHappyTick) >= 20u || cachedNpcHappiness.Count == 0)
            {
                lastNpcHappyTick = now;
                cachedNpcHappiness.Clear();

                for (int i = 0; i < Main.maxNPCs && i < Main.npc.Length; i++)
                {
                    NPC npc = Main.npc[i];
                    if (!IsHappinessTrackedTownNpc(npc)) continue;

                    bool isPet = npc.type >= 0 && npc.type < NPCID.Sets.IsTownPet.Length && NPCID.Sets.IsTownPet[npc.type];
                    bool hasHome = !npc.homeless && npc.homeTileX > 0 && npc.homeTileY > 0;
                    Vector2 homeWorld = hasHome
                        ? new Vector2((npc.homeTileX + 0.5f) * TileSize, (npc.homeTileY - 0.5f) * TileSize)
                        : npc.Center;

                    int pricePct = 100;
                    if (!isPet)
                    {
                        try
                        {
                            ShoppingSettings ss = npcShopHelper.GetShoppingSettings(player, npc);
                            pricePct = (int)Math.Round(ss.PriceAdjustment * 100.0);
                        }
                        catch
                        {
                            pricePct = 100;
                        }
                    }

                    cachedNpcHappiness.Add(new NpcHappinessInfo
                    {
                        WhoAmI = i,
                        Name = string.IsNullOrEmpty(npc.GivenOrTypeName) ? "NPC" : npc.GivenOrTypeName,
                        BodyTopWorld = new Vector2(npc.Center.X, npc.position.Y),
                        HomeWorld = homeWorld,
                        HasHome = hasHome,
                        IsPet = isPet,
                        PricePercent = pricePct
                    });
                }

                // Compute 25-tile neighbor count & 120-tile crowding count between non-pet NPC housing anchors
                for (int a = 0; a < cachedNpcHappiness.Count; a++)
                {
                    NpcHappinessInfo na = cachedNpcHappiness[a];
                    if (na.IsPet) continue;
                    int near25 = 0;
                    int far120 = 0;
                    for (int b = 0; b < cachedNpcHappiness.Count; b++)
                    {
                        if (a == b) continue;
                        NpcHappinessInfo nb = cachedNpcHappiness[b];
                        if (nb.IsPet) continue;
                        float distTiles = Vector2.Distance(na.HomeWorld, nb.HomeWorld) / TileSize;
                        if (distTiles <= NpcNeighborRadiusTiles) near25++;
                        else if (distTiles <= NpcCrowdingRadiusTiles) far120++;
                    }
                    na.Neighbors25 = near25;
                    na.FarNeighbors120 = far120;
                    na.Overcrowded = near25 > 2;
                    na.CanSellPylon = na.PricePercent <= 85;
                    cachedNpcHappiness[a] = na;
                }
            }
            else
            {
                // Keep live head positions smooth every frame
                for (int i = 0; i < cachedNpcHappiness.Count; i++)
                {
                    NpcHappinessInfo info = cachedNpcHappiness[i];
                    if (info.WhoAmI >= 0 && info.WhoAmI < Main.npc.Length)
                    {
                        NPC npc = Main.npc[info.WhoAmI];
                        if (npc != null && npc.active)
                        {
                            info.BodyTopWorld = new Vector2(npc.Center.X, npc.position.Y);
                            if (!info.HasHome) info.HomeWorld = npc.Center;
                            cachedNpcHappiness[i] = info;
                        }
                    }
                }
            }

            // Pick focused NPC for full 25 + 120 circles:
            // Priority 1: NPC (or their housing flag) hovered by mouse cursor (within 3.5 tiles)
            // Priority 2: Closest non-pet town NPC to anchor/player (within 65 tiles)
            focusedNpcIndex = -1;
            Vector2 mouseWorld = Main.MouseWorld;
            float bestHoverDist = 56f;
            if (!OwnsPointer)
            {
                for (int i = 0; i < cachedNpcHappiness.Count; i++)
                {
                    NpcHappinessInfo info = cachedNpcHappiness[i];
                    if (info.IsPet) continue;
                    float dBody = Vector2.Distance(mouseWorld, info.BodyTopWorld + new Vector2(0f, 20f));
                    float dHome = Vector2.Distance(mouseWorld, info.HomeWorld);
                    float d = Math.Min(dBody, dHome);
                    if (d < bestHoverDist)
                    {
                        bestHoverDist = d;
                        focusedNpcIndex = i;
                    }
                }
            }

            if (focusedNpcIndex < 0)
            {
                Vector2 anchorWorld = new Vector2((anchorX + 0.5f) * TileSize, (anchorY + 0.5f) * TileSize);
                float bestDist = 65f * TileSize;
                for (int i = 0; i < cachedNpcHappiness.Count; i++)
                {
                    NpcHappinessInfo info = cachedNpcHappiness[i];
                    if (info.IsPet) continue;
                    float d = Vector2.Distance(anchorWorld, info.BodyTopWorld);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        focusedNpcIndex = i;
                    }
                }
            }
        }

        private void DrawNpcHappinessOverlay(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            int lineThick,
            float gravity,
            float labelScale)
        {
            int viewL;
            int viewT;
            int viewR;
            int viewB;
            GetVisibleWorldBounds(120, out viewL, out viewT, out viewR, out viewB);

            // 1. Subtle 25-tile neighbor circles for other visible non-pet NPCs
            for (int i = 0; i < cachedNpcHappiness.Count; i++)
            {
                if (i == focusedNpcIndex) continue;
                NpcHappinessInfo info = cachedNpcHappiness[i];
                if (info.IsPet) continue;
                float r25 = NpcNeighborRadiusTiles * TileSize;
                if (info.HomeWorld.X + r25 < viewL || info.HomeWorld.X - r25 > viewR ||
                    info.HomeWorld.Y + r25 < viewT || info.HomeWorld.Y - r25 > viewB) continue;

                Color ringCol = info.Overcrowded ? new Color(255, 110, 95) * 0.32f : new Color(110, 235, 165) * 0.28f;
                DrawWorldDashedCircle(batch, pixel, info.HomeWorld, r25, ringCol, Math.Max(1, lineThick - 1), 48, gravity);
            }

            // 2. Focused NPC: crisp 25-tile Neighbor Circle + 120-tile Crowding Circle + anchor marker
            if (focusedNpcIndex >= 0 && focusedNpcIndex < cachedNpcHappiness.Count)
            {
                NpcHappinessInfo f = cachedNpcHappiness[focusedNpcIndex];
                float r25 = NpcNeighborRadiusTiles * TileSize;
                float r120 = NpcCrowdingRadiusTiles * TileSize;

                Color nearCol = f.Overcrowded ? new Color(255, 98, 92) : new Color(96, 240, 168);
                Color crowdCol = (f.Neighbors25 + f.FarNeighbors120) > 3 ? new Color(255, 165, 92) : new Color(185, 150, 255);

                DrawWorldDashedCircle(batch, pixel, f.HomeWorld, r25, nearCol * 0.92f, Math.Max(2, lineThick), 64, gravity);
                DrawWorldDashedCircle(batch, pixel, f.HomeWorld, r120, crowdCol * 0.80f, Math.Max(2, lineThick), 128, gravity);

                // Small crosshair at housing anchor
                Vector2 hc = WorldToScreen(f.HomeWorld.X, f.HomeWorld.Y, gravity);
                batch.Draw(pixel, new Rectangle((int)(hc.X - 6f), (int)(hc.Y - 1f), 12, 2), nearCol);
                batch.Draw(pixel, new Rectangle((int)(hc.X - 1f), (int)(hc.Y - 6f), 2, 12), nearCol);

                if (font != null)
                {
                    string nearLbl = f.Name + " 邻居圈25格 (邻" + f.Neighbors25.ToString(CultureInfo.InvariantCulture) + "/2" + (f.Overcrowded ? " 拥挤!" : "") + ")";
                    Vector2 p25 = WorldToScreen(f.HomeWorld.X - 70f, f.HomeWorld.Y - r25 - 18f, gravity);
                    DrawText(batch, font, nearLbl, p25.X, p25.Y, nearCol, labelScale * 0.95f);

                    string farLbl = f.Name + " 拥挤圈120格 (远邻" + f.FarNeighbors120.ToString(CultureInfo.InvariantCulture) + "/3)";
                    // Place 120-tile label clamped onto visible part of circle perimeter (top or right/left)
                    float ly = Math.Max(viewT + 22f, Math.Min(viewB - 24f, f.HomeWorld.Y - r120 - 18f));
                    float lx = Math.Max(viewL + 24f, Math.Min(viewR - 200f, f.HomeWorld.X - 75f));
                    Vector2 p120 = WorldToScreen(lx, ly, gravity);
                    DrawText(batch, font, farLbl, p120.X, p120.Y, crowdCol, labelScale * 0.95f);
                }
            }

            // 3. Overhead happiness badge above EVERY visible non-pet town NPC
            if (font == null) return;
            for (int i = 0; i < cachedNpcHappiness.Count; i++)
            {
                NpcHappinessInfo info = cachedNpcHappiness[i];
                if (info.IsPet) continue;
                if (info.BodyTopWorld.X < viewL || info.BodyTopWorld.X > viewR ||
                    info.BodyTopWorld.Y < viewT || info.BodyTopWorld.Y > viewB) continue;

                string tag;
                Color col;
                if (info.PricePercent <= 85)
                {
                    tag = info.PricePercent.ToString(CultureInfo.InvariantCulture) + "% ★晶塔";
                    col = new Color(255, 226, 98);
                }
                else if (info.PricePercent < 99)
                {
                    tag = info.PricePercent.ToString(CultureInfo.InvariantCulture) + "% 开心";
                    col = new Color(115, 240, 160);
                }
                else if (info.PricePercent <= 101)
                {
                    tag = "100% 普通";
                    col = new Color(215, 225, 240);
                }
                else
                {
                    tag = info.PricePercent.ToString(CultureInfo.InvariantCulture) + "% " + (info.Overcrowded ? "拥挤" : "不满");
                    col = new Color(255, 118, 108);
                }

                string full = tag + " (" + info.Neighbors25.ToString(CultureInfo.InvariantCulture) + "/" + info.FarNeighbors120.ToString(CultureInfo.InvariantCulture) + ")";
                float sc = Math.Max(0.64f, Math.Min(0.88f, labelScale * 0.92f));
                Vector2 sz = font.MeasureString(full) * sc;
                Vector2 pos = WorldToScreen(info.BodyTopWorld.X, info.BodyTopWorld.Y - 22f, gravity);
                float tx = pos.X - sz.X * 0.5f;
                float ty = pos.Y - sz.Y;

                batch.Draw(pixel, new Rectangle((int)(tx - 4f), (int)(ty - 2f), (int)(sz.X + 8f), (int)(sz.Y + 4f)), new Color(14, 20, 38, 195));
                DrawText(batch, font, full, tx, ty, col, sc);
            }
        }

        private static void DrawWorldDashedCircle(
            SpriteBatch batch,
            Texture2D pixel,
            Vector2 worldCenter,
            float radiusPx,
            Color color,
            int thickness,
            int segments,
            float gravity)
        {
            int viewL;
            int viewT;
            int viewR;
            int viewB;
            GetVisibleWorldBounds(96, out viewL, out viewT, out viewR, out viewB);

            double step = (Math.PI * 2.0) / segments;
            for (int i = 0; i < segments; i += 2)
            {
                double a1 = i * step;
                double a2 = (i + 1.15) * step;
                float wx1 = worldCenter.X + (float)(Math.Cos(a1) * radiusPx);
                float wy1 = worldCenter.Y + (float)(Math.Sin(a1) * radiusPx);
                float wx2 = worldCenter.X + (float)(Math.Cos(a2) * radiusPx);
                float wy2 = worldCenter.Y + (float)(Math.Sin(a2) * radiusPx);

                if (Math.Max(wx1, wx2) < viewL || Math.Min(wx1, wx2) > viewR ||
                    Math.Max(wy1, wy2) < viewT || Math.Min(wy1, wy2) > viewB) continue;

                Vector2 p1 = WorldToScreen(wx1, wy1, gravity);
                Vector2 p2 = WorldToScreen(wx2, wy2, gravity);
                Vector2 diff = p2 - p1;
                float len = diff.Length();
                if (len < 0.5f) continue;
                float rot = (float)Math.Atan2(diff.Y, diff.X);
                batch.Draw(pixel, p1, new Rectangle(0, 0, 1, 1), color, rot, new Vector2(0f, 0.5f), new Vector2(len, thickness), SpriteEffects.None, 0f);
            }
        }

        private static string DescribeDepthLayer(int tileY)
        {
            if (tileY < Main.worldSurface * 0.35) return "太空层";
            if (tileY <= Main.worldSurface) return "地表层";
            if (tileY <= Main.rockLayer) return "地下层";
            if (tileY < Main.maxTilesY - 200) return "洞穴层";
            return "地狱层";
        }

        private static string DescribeDungeonWallVariant(ushort wall)
        {
            if (wall == 7 || wall == 8 || wall == 9) return "砖墙";
            if (wall == 94 || wall == 96 || wall == 98) return "板墙";
            if (wall == 95 || wall == 97 || wall == 99) return "瓷砖墙";
            return "墙";
        }

        private int ComputeBiomeStatLines()
        {
            int tileRows = cachedBiomeStats.Count == 0 ? 1 : (cachedBiomeStats.Count + 2) / 3;
            return cachedBiomeDetails.Count + tileRows;
        }

        private static void EnsureArenaBuffStyles()
        {
            if (resolvedHeartLanternStyle >= 0 && resolvedStarBottleStyle >= 0) return;
            try
            {
                Item tmp = new Item();
                tmp.SetDefaults(ItemID.HeartLantern);
                resolvedHeartLanternStyle = tmp.placeStyle;
                tmp.SetDefaults(ItemID.StarinaBottle);
                resolvedStarBottleStyle = tmp.placeStyle;
            }
            catch
            {
                resolvedHeartLanternStyle = 9;
                resolvedStarBottleStyle = 7;
            }
        }

        private static string GetArenaBuffName(int kind)
        {
            switch (kind)
            {
                case 0: return "篝火";
                case 1: return "红心灯";
                case 2: return "瓶中星";
                case 3: return "巴斯特";
                case 4: return "向日葵";
                case 5: return "水蜡烛";
                case 6: return "和平蜡";
                case 7: return "暗影蜡";
                case 8: return "侏儒";
                default: return "场地Buff";
            }
        }

        private static Color GetArenaBuffColor(int kind)
        {
            switch (kind)
            {
                case 0: return new Color(255, 152, 76);
                case 1: return new Color(255, 102, 154);
                case 2: return new Color(110, 200, 255);
                case 3: return new Color(242, 208, 108);
                case 4: return new Color(154, 240, 108);
                case 5: return new Color(96, 178, 255);
                case 6: return new Color(255, 168, 224);
                case 7: return new Color(188, 134, 255);
                case 8: return new Color(128, 236, 182);
                default: return ArenaBuffBtnColor;
            }
        }

        private static int GetHeldArenaBuffKind(Player player)
        {
            if (player == null) return -1;
            Item held = player.HeldItem;
            if (held == null || held.IsAir) return -1;
            if (held.type == ItemID.HeartLantern) return 1;
            if (held.type == ItemID.StarinaBottle) return 2;
            int ct = held.createTile;
            if (ct == TileID.Campfire) return 0;
            if (ct == TileID.CatBast) return 3;
            if (ct == TileID.Sunflower) return 4;
            if (ct == TileID.WaterCandle) return 5;
            if (ct == TileID.PeaceCandle) return 6;
            if (ct == 646) return 7; // TileID.ShadowCandle
            if (ct == TileID.GardenGnome) return 8;
            return -1;
        }

        private Rectangle GetArenaBuffCoverageWorldRect(int tileX, int tileY)
        {
            // SceneMetrics scans [px - halfL .. px + (W - 1 - halfL)] x [py - halfT .. py + (H - 1 - halfT)]
            // So a buff tile at (tileX, tileY) covers players in [tileX - (W - 1 - halfL) .. tileX + halfL]
            Rectangle sample = GetNativeBiomeTileRect(tileX, tileY);
            int halfL = tileX - sample.X;
            int halfT = tileY - sample.Y;
            int halfR = sample.Width - 1 - halfL;
            int halfB = sample.Height - 1 - halfT;
            return TileRectToWorld(tileX - halfR, tileY - halfB, sample.Width, sample.Height);
        }

        private static bool TryClassifyArenaBuffTile(Tile tile, out int kind, out float cxOff, out float cyOff)
        {
            kind = -1;
            cxOff = 0.5f;
            cyOff = 0.5f;
            if (tile == null || !tile.active()) return false;

            ushort type = tile.type;
            if (type == TileID.Campfire)
            {
                if (tile.frameY == 0 && (tile.frameX % 54) == 0)
                {
                    kind = 0;
                    cxOff = 1.5f;
                    cyOff = 1.0f;
                    return true;
                }
            }
            else if (type == TileID.HangingLanterns)
            {
                if ((tile.frameY % 36) == 0)
                {
                    int style = tile.frameY / 36;
                    if (style == resolvedHeartLanternStyle)
                    {
                        kind = 1;
                        cxOff = 0.5f;
                        cyOff = 1.0f;
                        return true;
                    }
                    if (style == resolvedStarBottleStyle)
                    {
                        kind = 2;
                        cxOff = 0.5f;
                        cyOff = 1.0f;
                        return true;
                    }
                }
            }
            else if (type == TileID.CatBast)
            {
                if (tile.frameY == 0 && (tile.frameX % 36) == 0)
                {
                    kind = 3;
                    cxOff = 1.0f;
                    cyOff = 1.5f;
                    return true;
                }
            }
            else if (type == TileID.Sunflower)
            {
                if (tile.frameY == 0 && (tile.frameX % 36) == 0)
                {
                    kind = 4;
                    cxOff = 1.0f;
                    cyOff = 2.0f;
                    return true;
                }
            }
            else if (type == TileID.WaterCandle)
            {
                if (tile.frameX == 0) { kind = 5; return true; }
            }
            else if (type == TileID.PeaceCandle)
            {
                if (tile.frameX == 0) { kind = 6; return true; }
            }
            else if (type == 646) // ShadowCandle
            {
                if (tile.frameX == 0) { kind = 7; return true; }
            }
            else if (type == TileID.GardenGnome)
            {
                if (tile.frameY == 0 && (tile.frameX % 36) == 0)
                {
                    kind = 8;
                    cxOff = 1.0f;
                    cyOff = 1.0f;
                    return true;
                }
            }
            return false;
        }

        private void RefreshArenaBuffs(Player player, int playerTileX, int playerTileY)
        {
            EnsureArenaBuffStyles();
            if (cachedArenaBuffWorldId != Main.worldID)
            {
                cachedArenaBuffWorldId = Main.worldID;
                cachedArenaBuffs.Clear();
                cachedArenaBuffKeys.Clear();
                lastArenaBuffX = int.MinValue;
                lastArenaBuffY = int.MinValue;
            }

            uint now = Main.GameUpdateCount;
            if (now - lastArenaBuffTick < 12 &&
                Math.Abs(playerTileX - lastArenaBuffX) < 3 &&
                Math.Abs(playerTileY - lastArenaBuffY) < 3)
            {
                return;
            }

            lastArenaBuffTick = now;
            lastArenaBuffX = playerTileX;
            lastArenaBuffY = playerTileY;

            // 1. Validate previously discovered tiles (remove any broken/mined tiles; keep intact ones even far away)
            for (int i = cachedArenaBuffs.Count - 1; i >= 0; i--)
            {
                ArenaBuffTile ab = cachedArenaBuffs[i];
                if (ab.TileX < 5 || ab.TileX >= Main.maxTilesX - 5 || ab.TileY < 5 || ab.TileY >= Main.maxTilesY - 5)
                {
                    cachedArenaBuffKeys.Remove(((long)ab.TileX << 20) | (uint)ab.TileY);
                    cachedArenaBuffs.RemoveAt(i);
                    continue;
                }
                int chkKind;
                float dummyX;
                float dummyY;
                if (!TryClassifyArenaBuffTile(Main.tile[ab.TileX, ab.TileY], out chkKind, out dummyX, out dummyY) || chkKind != ab.Kind)
                {
                    cachedArenaBuffKeys.Remove(((long)ab.TileX << 20) | (uint)ab.TileY);
                    cachedArenaBuffs.RemoveAt(i);
                }
            }

            // 2. Scan wide neighborhood (+/-180 x +/-120) and persistently merge newly discovered buff furniture
            int minX = Math.Max(5, playerTileX - 180);
            int maxX = Math.Min(Main.maxTilesX - 6, playerTileX + 180);
            int minY = Math.Max(5, playerTileY - 120);
            int maxY = Math.Min(Main.maxTilesY - 6, playerTileY + 120);

            for (int tx = minX; tx <= maxX; tx++)
            {
                for (int ty = minY; ty <= maxY; ty++)
                {
                    int kind;
                    float cxOff;
                    float cyOff;
                    if (!TryClassifyArenaBuffTile(Main.tile[tx, ty], out kind, out cxOff, out cyOff)) continue;

                    long key = ((long)tx << 20) | (uint)ty;
                    if (cachedArenaBuffKeys.Contains(key)) continue;
                    if (cachedArenaBuffs.Count >= 512) continue;

                    cachedArenaBuffKeys.Add(key);
                    cachedArenaBuffs.Add(new ArenaBuffTile
                    {
                        Kind = kind,
                        TileX = tx,
                        TileY = ty,
                        CenterWorld = new Vector2((tx + cxOff) * TileSize, (ty + cyOff) * TileSize)
                    });
                }
            }

            // 3. Recompute active buff status at current player tile
            for (int k = 0; k < arenaBuffActiveAtPlayer.Length; k++) arenaBuffActiveAtPlayer[k] = false;
            Rectangle playerScan = GetNativeBiomeTileRect(playerTileX, playerTileY);
            for (int i = 0; i < cachedArenaBuffs.Count; i++)
            {
                ArenaBuffTile ab = cachedArenaBuffs[i];
                if (playerScan.Contains(ab.TileX, ab.TileY))
                {
                    arenaBuffActiveAtPlayer[ab.Kind] = true;
                }
            }
        }

        private void RefreshArenaBannerSummary(Player player, int anchorTileX, int anchorTileY)
        {
            uint now = Main.GameUpdateCount;
            if (cachedArenaBannerSummary != null && now - lastArenaBannerScanTick < 15u)
            {
                return;
            }
            lastArenaBannerScanTick = now;
            BannerCoverageObserver.SampleRollingRecentKills();
            cachedArenaBannerSummary = BannerCoverageObserver.EvaluateRecentKillMissingBanners(
                player,
                null,
                arenaOwnedBannerItems,
                arenaRawMissingBanners);
        }

        private string FormatArenaBuffSummaryLine()
        {
            string s = "场地Buff: " +
                "篝火" + (arenaBuffActiveAtPlayer[0] ? "✓" : "✗") + " " +
                "红心灯" + (arenaBuffActiveAtPlayer[1] ? "✓" : "✗") + " " +
                "瓶中星" + (arenaBuffActiveAtPlayer[2] ? "✓" : "✗") + " " +
                "巴斯特" + (arenaBuffActiveAtPlayer[3] ? "✓" : "✗") + " " +
                "向日葵" + (arenaBuffActiveAtPlayer[4] ? "✓" : "✗") + " " +
                "侏儒" + (arenaBuffActiveAtPlayer[8] ? "✓" : "✗");
            if (arenaBuffActiveAtPlayer[5]) s += " 水蜡✓";
            if (arenaBuffActiveAtPlayer[6]) s += " 和平✓";
            if (arenaBuffActiveAtPlayer[7]) s += " 暗影✓";
            return s;
        }

        private struct Span1D
        {
            public int A;
            public int B;
            public Span1D(int a, int b) { A = a; B = b; }
        }

        private static void SubtractInterval(List<Span1D> spans, int cutA, int cutB)
        {
            if (cutB <= cutA || spans.Count == 0) return;
            for (int i = spans.Count - 1; i >= 0; i--)
            {
                Span1D s = spans[i];
                if (cutB <= s.A || cutA >= s.B) continue;
                spans.RemoveAt(i);
                if (cutA > s.A) spans.Add(new Span1D(s.A, cutA));
                if (cutB < s.B) spans.Add(new Span1D(cutB, s.B));
            }
        }

        private static void DrawNonOverlappingEdgeLabel(
            SpriteBatch batch,
            DynamicSpriteFont font,
            string label,
            Vector2 screenPos,
            Color color,
            float scale,
            List<Rectangle> occupied,
            bool shiftUp)
        {
            if (font == null || string.IsNullOrEmpty(label)) return;
            Vector2 sz = font.MeasureString(label) * scale;
            int w = (int)Math.Ceiling(sz.X) + 4;
            int h = (int)Math.Ceiling(sz.Y) + 2;
            Rectangle rect = new Rectangle((int)screenPos.X, (int)screenPos.Y, w, h);
            int step = h + 2;
            for (int tries = 0; tries < 10; tries++)
            {
                bool hit = false;
                for (int i = 0; i < occupied.Count; i++)
                {
                    if (rect.Intersects(occupied[i]))
                    {
                        hit = true;
                        break;
                    }
                }
                if (!hit) break;
                rect.Y += shiftUp ? -step : step;
            }
            occupied.Add(rect);
            DrawText(batch, font, label, rect.X, rect.Y, color, scale);
        }

        private static void DrawUnionBoundaryContour(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            List<Rectangle> rects,
            string label,
            Color lineColor,
            Color labelColor,
            int thickness,
            int dashLen,
            int gapLen,
            float gravity,
            float labelScale,
            List<Rectangle> edgeLabelRects)
        {
            if (rects == null || rects.Count == 0) return;

            float viewLeft = Main.screenPosition.X;
            float viewTop = Main.screenPosition.Y;
            float viewRight = viewLeft + Main.screenWidth;
            float viewBottom = viewTop + Main.screenHeight;
            float viewMidX = (viewLeft + viewRight) * 0.5f;
            float viewMidY = (viewTop + viewBottom) * 0.5f;
            float margin = 64f;

            var spans = new List<Span1D>(16);

            for (int i = 0; i < rects.Count; i++)
            {
                Rectangle r = rects[i];
                // Skip rectangles completely outside screen bounds
                if (r.Right < viewLeft - margin || r.Left > viewRight + margin ||
                    r.Bottom < viewTop - margin || r.Top > viewBottom + margin)
                {
                    continue;
                }

                // 1. Top edge (y = r.Top)
                if (r.Top >= viewTop - margin && r.Top <= viewBottom + margin)
                {
                    spans.Clear();
                    spans.Add(new Span1D(r.Left, r.Right));
                    for (int j = 0; j < rects.Count; j++)
                    {
                        if (j == i) continue;
                        Rectangle o = rects[j];
                        if ((o.Top < r.Top && o.Bottom >= r.Top) || (o.Top == r.Top && j < i))
                        {
                            SubtractInterval(spans, o.Left, o.Right);
                            if (spans.Count == 0) break;
                        }
                    }
                    for (int s = 0; s < spans.Count; s++)
                    {
                        int a = spans[s].A;
                        int b = spans[s].B;
                        if (b < viewLeft - margin || a > viewRight + margin) continue;
                        DrawWorldDashedLine(batch, pixel, a, r.Top, b, r.Top, lineColor, thickness, dashLen, gapLen, gravity);
                        if (font != null)
                        {
                            float visA = Math.Max(a, viewLeft + 40f);
                            float visB = Math.Min(b, viewRight - 40f);
                            if (visB - visA >= 48f)
                            {
                                float lx = Math.Max(visA, Math.Min(visB, viewMidX));
                                Vector2 pos = WorldToScreen(lx, r.Top + 4f, gravity);
                                DrawNonOverlappingEdgeLabel(batch, font, label, pos, labelColor, labelScale, edgeLabelRects, false);
                            }
                        }
                    }
                }

                // 2. Bottom edge (y = r.Bottom)
                if (r.Bottom >= viewTop - margin && r.Bottom <= viewBottom + margin)
                {
                    spans.Clear();
                    spans.Add(new Span1D(r.Left, r.Right));
                    for (int j = 0; j < rects.Count; j++)
                    {
                        if (j == i) continue;
                        Rectangle o = rects[j];
                        if ((o.Top <= r.Bottom && o.Bottom > r.Bottom) || (o.Bottom == r.Bottom && j < i))
                        {
                            SubtractInterval(spans, o.Left, o.Right);
                            if (spans.Count == 0) break;
                        }
                    }
                    for (int s = 0; s < spans.Count; s++)
                    {
                        int a = spans[s].A;
                        int b = spans[s].B;
                        if (b < viewLeft - margin || a > viewRight + margin) continue;
                        DrawWorldDashedLine(batch, pixel, a, r.Bottom, b, r.Bottom, lineColor, thickness, dashLen, gapLen, gravity);
                        if (font != null)
                        {
                            float visA = Math.Max(a, viewLeft + 40f);
                            float visB = Math.Min(b, viewRight - 40f);
                            if (visB - visA >= 48f)
                            {
                                float lx = Math.Max(visA, Math.Min(visB, viewMidX));
                                Vector2 pos = WorldToScreen(lx, r.Bottom - 18f, gravity);
                                DrawNonOverlappingEdgeLabel(batch, font, label, pos, labelColor, labelScale, edgeLabelRects, true);
                            }
                        }
                    }
                }

                // 3. Left edge (x = r.Left)
                if (r.Left >= viewLeft - margin && r.Left <= viewRight + margin)
                {
                    spans.Clear();
                    spans.Add(new Span1D(r.Top, r.Bottom));
                    for (int j = 0; j < rects.Count; j++)
                    {
                        if (j == i) continue;
                        Rectangle o = rects[j];
                        if ((o.Left < r.Left && o.Right >= r.Left) || (o.Left == r.Left && j < i))
                        {
                            SubtractInterval(spans, o.Top, o.Bottom);
                            if (spans.Count == 0) break;
                        }
                    }
                    for (int s = 0; s < spans.Count; s++)
                    {
                        int a = spans[s].A;
                        int b = spans[s].B;
                        if (b < viewTop - margin || a > viewBottom + margin) continue;
                        DrawWorldDashedLine(batch, pixel, r.Left, a, r.Left, b, lineColor, thickness, dashLen, gapLen, gravity);
                        if (font != null)
                        {
                            float visA = Math.Max(a, viewTop + 36f);
                            float visB = Math.Min(b, viewBottom - 36f);
                            if (visB - visA >= 48f)
                            {
                                float ly = Math.Max(visA, Math.Min(visB, viewMidY));
                                Vector2 pos = WorldToScreen(r.Left + 6f, ly, gravity);
                                DrawNonOverlappingEdgeLabel(batch, font, label, pos, labelColor, labelScale, edgeLabelRects, false);
                            }
                        }
                    }
                }

                // 4. Right edge (x = r.Right)
                if (r.Right >= viewLeft - margin && r.Right <= viewRight + margin)
                {
                    spans.Clear();
                    spans.Add(new Span1D(r.Top, r.Bottom));
                    for (int j = 0; j < rects.Count; j++)
                    {
                        if (j == i) continue;
                        Rectangle o = rects[j];
                        if ((o.Left <= r.Right && o.Right > r.Right) || (o.Right == r.Right && j < i))
                        {
                            SubtractInterval(spans, o.Top, o.Bottom);
                            if (spans.Count == 0) break;
                        }
                    }
                    for (int s = 0; s < spans.Count; s++)
                    {
                        int a = spans[s].A;
                        int b = spans[s].B;
                        if (b < viewTop - margin || a > viewBottom + margin) continue;
                        DrawWorldDashedLine(batch, pixel, r.Right, a, r.Right, b, lineColor, thickness, dashLen, gapLen, gravity);
                        if (font != null)
                        {
                            float visA = Math.Max(a, viewTop + 36f);
                            float visB = Math.Min(b, viewBottom - 36f);
                            if (visB - visA >= 48f)
                            {
                                float ly = Math.Max(visA, Math.Min(visB, viewMidY));
                                Vector2 pos = WorldToScreen(r.Right + 6f, ly, gravity);
                                DrawNonOverlappingEdgeLabel(batch, font, label, pos, labelColor, labelScale, edgeLabelRects, false);
                            }
                        }
                    }
                }
            }
        }

        private void DrawArenaBuffOverlay(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            Player player,
            int lineThick,
            int dashLen,
            int gapLen,
            float gravity,
            float labelScale)
        {
            int heldKind = GetHeldArenaBuffKind(player);
            Vector2 mouseWorld = Main.MouseWorld;
            int mouseTileX = (int)(mouseWorld.X / TileSize);
            int mouseTileY = (int)(mouseWorld.Y / TileSize);

            // Tighten hover focus to 2 tiles (32px)
            int hoveredIdx = -1;
            int hoveredKind = -1;
            float bestHoverDist = 32f * 32f;
            for (int i = 0; i < cachedArenaBuffs.Count; i++)
            {
                Vector2 d = cachedArenaBuffs[i].CenterWorld - mouseWorld;
                float d2 = d.X * d.X + d.Y * d.Y;
                if (d2 < bestHoverDist)
                {
                    bestHoverDist = d2;
                    hoveredIdx = i;
                    hoveredKind = cachedArenaBuffs[i].Kind;
                }
            }

            // Track nearest placed instance per kind (for clean non-spammy furniture labels)
            int[] nearestByKind = new int[9];
            float[] bestDistByKind = new float[9];
            for (int k = 0; k < 9; k++)
            {
                nearestByKind[k] = -1;
                bestDistByKind[k] = float.MaxValue;
            }
            for (int i = 0; i < cachedArenaBuffs.Count; i++)
            {
                int k = cachedArenaBuffs[i].Kind;
                Vector2 d = cachedArenaBuffs[i].CenterWorld - player.Center;
                float d2 = d.X * d.X + d.Y * d.Y;
                if (d2 < bestDistByKind[k])
                {
                    bestDistByKind[k] = d2;
                    nearestByKind[k] = i;
                }
            }

            var kindRects = new List<Rectangle>(32);
            var edgeLabelRects = new List<Rectangle>(32);

            // 1. Draw seamless UNION outer boundary per buff kind (overlapping/touching zones merge into one!)
            for (int k = 0; k < 9; k++)
            {
                if (heldKind >= 0 && k != heldKind) continue;

                kindRects.Clear();
                for (int i = 0; i < cachedArenaBuffs.Count; i++)
                {
                    if (cachedArenaBuffs[i].Kind == k)
                    {
                        kindRects.Add(GetArenaBuffCoverageWorldRect(cachedArenaBuffs[i].TileX, cachedArenaBuffs[i].TileY));
                    }
                }
                if (kindRects.Count == 0) continue;

                Color col = GetArenaBuffColor(k);
                float alpha = 0.56f;
                int thick = Math.Max(1, lineThick - 1);
                if (heldKind == k)
                {
                    alpha = 0.90f;
                    thick = lineThick;
                }
                else if (hoveredKind >= 0)
                {
                    if (hoveredKind == k)
                    {
                        alpha = 0.94f;
                        thick = Math.Max(2, lineThick);
                    }
                    else
                    {
                        alpha = 0.24f;
                    }
                }

                string lbl = GetArenaBuffName(k) + " 生效区";
                DrawUnionBoundaryContour(
                    batch, pixel, font, kindRects, lbl,
                    col * alpha, col * Math.Min(1f, alpha + 0.20f),
                    thick, dashLen, gapLen, gravity, labelScale * 0.88f, edgeLabelRects);
            }

            // 2. Draw de-duplicated furniture badges on screen
            var placedTagRects = new List<Rectangle>(16);
            for (int i = 0; i < cachedArenaBuffs.Count; i++)
            {
                ArenaBuffTile ab = cachedArenaBuffs[i];
                Rectangle markerRect = new Rectangle(ab.TileX * 16, ab.TileY * 16, 16, 16);
                if (!IsWorldRectVisible(markerRect, 32)) continue;

                bool isPrimary = (i == hoveredIdx) || (nearestByKind[ab.Kind] == i) || (heldKind >= 0 && ab.Kind == heldKind);
                Color col = GetArenaBuffColor(ab.Kind);
                if (!isPrimary)
                {
                    DrawWorldSolidRect(batch, pixel, markerRect, col * 0.38f, 1, gravity);
                    continue;
                }

                if (font != null)
                {
                    Vector2 pos = WorldToScreen(ab.CenterWorld.X, ab.CenterWorld.Y - 14f, gravity);
                    string tag = GetArenaBuffName(ab.Kind);
                    float sc = Math.Max(0.56f, Math.Min(0.68f, labelScale * 0.92f));
                    Vector2 sz = font.MeasureString(tag) * sc;
                    int bw = (int)(sz.X + 6f);
                    int bh = (int)(sz.Y + 2f);
                    int bx = (int)(pos.X - sz.X * 0.5f - 3f);
                    int by = (int)(pos.Y - sz.Y - 1f);

                    Rectangle tagRect = new Rectangle(bx, by, bw, bh);
                    for (int tries = 0; tries < 5; tries++)
                    {
                        bool overlaps = false;
                        for (int p = 0; p < placedTagRects.Count; p++)
                        {
                            if (tagRect.Intersects(placedTagRects[p]))
                            {
                                overlaps = true;
                                break;
                            }
                        }
                        if (!overlaps) break;
                        tagRect.Y -= (bh + 2);
                    }
                    placedTagRects.Add(tagRect);

                    batch.Draw(pixel, tagRect, new Color(14, 20, 36, 205));
                    DrawText(batch, font, tag, tagRect.X + 3f, tagRect.Y + 1f, col, sc);
                }
            }

            // 3. Live cursor preview when holding an arena buff furniture item or enemy banner
            if (mouseTileX >= 5 && mouseTileX < Main.maxTilesX - 5 && mouseTileY >= 5 && mouseTileY < Main.maxTilesY - 5)
            {
                string heldBannerName;
                if (heldKind >= 0)
                {
                    Color col = GetArenaBuffColor(heldKind);
                    Rectangle previewCov = GetArenaBuffCoverageWorldRect(mouseTileX, mouseTileY);
                    DrawWorldDashedRect(batch, pixel, previewCov, col * 0.96f, Math.Max(2, lineThick), Math.Max(6, dashLen - 2), gapLen, gravity);
                    if (font != null)
                    {
                        string lbl = "预览:" + GetArenaBuffName(heldKind) + " 169×124";
                        DrawWorldEdgeLabels(batch, font, previewCov, lbl, col, gravity, 4f, labelScale);
                    }
                }
                else if (BannerCoverageObserver.TryGetHeldEnemyBannerName(player, out heldBannerName))
                {
                    Color col = new Color(255, 214, 102);
                    Rectangle previewCov = GetArenaBuffCoverageWorldRect(mouseTileX, mouseTileY);
                    DrawWorldDashedRect(batch, pixel, previewCov, col * 0.96f, Math.Max(2, lineThick), Math.Max(6, dashLen - 2), gapLen, gravity);
                    if (font != null)
                    {
                        string lbl = "预览:" + heldBannerName + " 169×124";
                        DrawWorldEdgeLabels(batch, font, previewCov, lbl, col, gravity, 4f, labelScale);
                    }
                }
            }
        }

        private static void EnsureLuckReflection()
        {
            if (luckReflectInit) return;
            luckReflectInit = true;
            Type pt = typeof(Player);
            BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            playerTorchLuckField = pt.GetField("torchLuck", flags);
            playerTorchLuckProp = pt.GetProperty("torchLuck", flags);
            playerLuckField = pt.GetField("luck", flags);
            playerLuckProp = pt.GetProperty("luck", flags);
        }

        private static float ReadPlayerFloat(Player player, FieldInfo fi, PropertyInfo pi)
        {
            if (player == null) return 0f;
            try
            {
                if (fi != null)
                {
                    object v = fi.GetValue(player);
                    if (v is float) return (float)v;
                }
                if (pi != null)
                {
                    object v = pi.GetValue(player, null);
                    if (v is float) return (float)v;
                }
            }
            catch
            {
            }
            return 0f;
        }

        private int EvaluateTorchVerdict(Player player, int tx, int ty, int style, bool inWater)
        {
            // Vanilla Torch Luck rules (underground & below, excluding Dungeon/Temple):
            // Regular (0): penalty in Snow (-0.3) and Desert/Jungle/Corrupt/Crimson/Hallow (-0.1)
            // Ice (9), Desert (16), Jungle (21), Corrupt (18), Crimson (19), Hallowed (20): +0.2 in matching biome, -0.1 elsewhere
            // Coral (17): +0.2 in Ocean, -0.2 outside Ocean when not in water
            // Bone (13): +0.1 in biomes without dedicated biome torch + Ocean
            // Cursed (8): +0.1 in Corrupt, -0.1 in Hallow
            // Ichor (11): +0.1 in Crimson, -0.1 in Hallow
            bool snow = player.ZoneSnow;
            bool desert = player.ZoneDesert || player.ZoneUndergroundDesert;
            bool jungle = player.ZoneJungle;
            bool corrupt = player.ZoneCorrupt;
            bool crimson = player.ZoneCrimson;
            bool hallow = player.ZoneHallow;
            bool ocean = player.ZoneBeach || IsOceanTile(tx, ty);
            bool hasDedicatedBiome = snow || desert || jungle || corrupt || crimson || hallow;

            switch (style)
            {
                case 0: // Regular Torch
                    return hasDedicatedBiome ? -1 : 0;
                case 9: // Ice Torch
                    return snow ? 1 : -1;
                case 16: // Desert Torch
                    return desert ? 1 : -1;
                case 21: // Jungle Torch
                    return jungle ? 1 : -1;
                case 18: // Corrupt Torch
                    return corrupt ? 1 : -1;
                case 19: // Crimson Torch
                    return crimson ? 1 : -1;
                case 20: // Hallowed Torch
                    return hallow ? 1 : -1;
                case 17: // Coral Torch
                    if (ocean) return 1;
                    return inWater ? 0 : -1;
                case 13: // Bone Torch
                    return (!hasDedicatedBiome || ocean) ? 1 : 0;
                case 8: // Cursed Torch
                    if (corrupt) return 1;
                    if (hallow) return -1;
                    return 0;
                case 11: // Ichor Torch
                    if (crimson) return 1;
                    if (hallow) return -1;
                    return 0;
                default:
                    return 0;
            }
        }

        private void RefreshTorchLuck(Player player, int playerTileX, int playerTileY)
        {
            EnsureLuckReflection();
            float rawTorchLuck = ReadPlayerFloat(player, playerTorchLuckField, playerTorchLuckProp);
            cachedNativeTorchLuck = rawTorchLuck > 0f ? Math.Min(1f, rawTorchLuck) * 0.2f : 0f;
            cachedNativeTotalLuck = ReadPlayerFloat(player, playerLuckField, playerLuckProp);

            uint now = Main.GameUpdateCount;
            if (now - lastTorchScanTick < 10 &&
                playerTileX == lastTorchScanX &&
                playerTileY == lastTorchScanY)
            {
                return;
            }

            lastTorchScanTick = now;
            lastTorchScanX = playerTileX;
            lastTorchScanY = playerTileY;
            cachedTorchMarkers.Clear();
            cachedGoodTorchCount = 0;
            cachedBadTorchCount = 0;

            bool belowSurface = playerTileY > (int)Main.worldSurface;
            cachedTorchBlockedBiome = player.ZoneDungeon || player.ZoneLihzhardTemple;
            cachedTorchLuckEligible = belowSurface && !cachedTorchBlockedBiome;

            int minX = Math.Max(5, playerTileX - TorchLuckHalfRange);
            int maxX = Math.Min(Main.maxTilesX - 6, playerTileX + TorchLuckHalfRange);
            int minY = Math.Max(5, playerTileY - TorchLuckHalfRange);
            int maxY = Math.Min(Main.maxTilesY - 6, playerTileY + TorchLuckHalfRange);

            for (int tx = minX; tx <= maxX; tx++)
            {
                for (int ty = minY; ty <= maxY; ty++)
                {
                    Tile tile = Main.tile[tx, ty];
                    if (tile == null || !tile.active() || tile.type != TileID.Torches) continue;

                    int style = tile.frameY / 22;
                    bool inWater = tile.liquid >= 128 && tile.liquidType() == 0;
                    int verdict = EvaluateTorchVerdict(player, tx, ty, style, inWater);
                    if (verdict > 0) cachedGoodTorchCount++;
                    else if (verdict < 0) cachedBadTorchCount++;

                    if (verdict != 0 && cachedTorchMarkers.Count < 96)
                    {
                        cachedTorchMarkers.Add(new TorchScanMarker
                        {
                            TileX = tx,
                            TileY = ty,
                            Style = style,
                            Verdict = verdict
                        });
                    }
                }
            }
        }

        private string FormatTorchLuckSummaryLine()
        {
            string totalStr = (cachedNativeTotalLuck >= 0f ? "+" : "") + cachedNativeTotalLuck.ToString("0.00", CultureInfo.InvariantCulture);
            if (cachedTorchBlockedBiome)
            {
                return "火把运气: 地牢/神庙不生效 · 总运气 " + totalStr;
            }
            if (!cachedTorchLuckEligible)
            {
                return "火把运气: 地表/太空放置不生效(仅手持) · 总运气 " + totalStr;
            }

            string tlStr = (cachedNativeTorchLuck >= 0f ? "+" : "") + cachedNativeTorchLuck.ToString("0.00", CultureInfo.InvariantCulture);
            if (cachedBadTorchCount > 0)
            {
                return "火把运气 " + tlStr + " (总运气 " + totalStr + ") · 好" +
                    cachedGoodTorchCount.ToString(CultureInfo.InvariantCulture) + " · 发现 " +
                    cachedBadTorchCount.ToString(CultureInfo.InvariantCulture) + " 根错误火把!";
            }
            return "火把运气 " + tlStr + " (总运气 " + totalStr + ") · 好火把" +
                cachedGoodTorchCount.ToString(CultureInfo.InvariantCulture) + " · 错火把0 ✓";
        }

        private void DrawTorchLuckOverlay(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            int playerTileX,
            int playerTileY,
            int lineThick,
            int dashLen,
            int gapLen,
            float gravity,
            float labelScale)
        {
            Rectangle scanWorld = TileRectToWorld(
                playerTileX - TorchLuckHalfRange,
                playerTileY - TorchLuckHalfRange,
                TorchLuckHalfRange * 2 + 1,
                TorchLuckHalfRange * 2 + 1);

            Color boxCol = !cachedTorchLuckEligible
                ? new Color(185, 190, 210) * 0.55f
                : (cachedBadTorchCount > 0 ? new Color(255, 108, 108) * 0.92f : TorchLuckBtnColor * 0.85f);

            DrawWorldDashedRect(batch, pixel, scanWorld, boxCol, lineThick, dashLen, gapLen, gravity);
            if (font != null)
            {
                string lbl = cachedTorchLuckEligible
                    ? (cachedBadTorchCount > 0 ? "火把运气 40×40 (错火把:" + cachedBadTorchCount.ToString(CultureInfo.InvariantCulture) + ")" : "火把运气 40×40 ✓")
                    : "火把运气 40×40 (当前层不生效)";
                DrawWorldEdgeLabels(batch, font, scanWorld, lbl, boxCol, gravity, 4f, labelScale * 0.94f);
            }

            if (cachedTorchMarkers.Count == 0) return;

            float alphaMul = cachedTorchLuckEligible ? 1f : 0.45f;
            var torchTagRects = new List<Rectangle>(16);
            for (int i = 0; i < cachedTorchMarkers.Count; i++)
            {
                TorchScanMarker m = cachedTorchMarkers[i];
                Rectangle tileWorld = new Rectangle(m.TileX * 16, m.TileY * 16, 16, 16);
                if (!IsWorldRectVisible(tileWorld, 24)) continue;

                if (m.Verdict < 0)
                {
                    Color badCol = new Color(255, 76, 76) * alphaMul;
                    DrawWorldSolidRect(batch, pixel, tileWorld, badCol, 2, gravity);
                    if (font != null)
                    {
                        Vector2 top = WorldToScreen(tileWorld.X + 8f, tileWorld.Y - 2f, gravity);
                        float sc = Math.Max(0.54f, Math.Min(0.66f, labelScale * 0.90f));
                        string tag = "×错";
                        Vector2 sz = font.MeasureString(tag) * sc;
                        Rectangle tr = new Rectangle((int)(top.X - sz.X * 0.5f - 2f), (int)(top.Y - sz.Y - 1f), (int)(sz.X + 4f), (int)(sz.Y + 1f));
                        bool overlaps = false;
                        for (int p = 0; p < torchTagRects.Count; p++)
                        {
                            if (tr.Intersects(torchTagRects[p])) { overlaps = true; break; }
                        }
                        if (!overlaps)
                        {
                            torchTagRects.Add(tr);
                            batch.Draw(pixel, tr, new Color(40, 10, 14, (int)(210 * alphaMul)));
                            DrawText(batch, font, tag, tr.X + 2f, tr.Y + 1f, badCol, sc);
                        }
                    }
                }
                else
                {
                    Color goodCol = new Color(98, 240, 146) * (0.78f * alphaMul);
                    DrawWorldSolidRect(batch, pixel, tileWorld, goodCol, 1, gravity);
                }
            }
        }

        private readonly List<Point> cachedHousingInterior = new List<Point>(256);
        private static bool roomNeedsInit;
        private static readonly HashSet<int> roomLightTiles = new HashSet<int>();
        private static readonly HashSet<int> roomTableTiles = new HashSet<int>();
        private static readonly HashSet<int> roomChairTiles = new HashSet<int>();
        private static readonly HashSet<int> roomDoorTiles = new HashSet<int>();

        private static void PopulateRoomNeedsSet(Type roomNeedsType, string fieldName, HashSet<int> target)
        {
            if (roomNeedsType == null) return;
            try
            {
                FieldInfo fi = roomNeedsType.GetField(fieldName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (fi == null) return;
                object val = fi.GetValue(null);
                int[] arr = val as int[];
                if (arr != null)
                {
                    for (int i = 0; i < arr.Length; i++) target.Add(arr[i]);
                    return;
                }
                bool[] barr = val as bool[];
                if (barr != null)
                {
                    for (int i = 0; i < barr.Length; i++)
                    {
                        if (barr[i]) target.Add(i);
                    }
                }
            }
            catch
            {
            }
        }

        private static void EnsureRoomNeedsSets()
        {
            if (roomNeedsInit) return;
            roomNeedsInit = true;
            Type rn = typeof(TileID.Sets).GetNestedType("RoomNeeds", BindingFlags.Public | BindingFlags.NonPublic);
            PopulateRoomNeedsSet(rn, "CountsAsTorch", roomLightTiles);
            PopulateRoomNeedsSet(rn, "CountsAsTable", roomTableTiles);
            PopulateRoomNeedsSet(rn, "CountsAsChair", roomChairTiles);
            PopulateRoomNeedsSet(rn, "CountsAsDoor", roomDoorTiles);

            if (roomLightTiles.Count == 0)
            {
                roomLightTiles.Add(TileID.Torches);
                roomLightTiles.Add(TileID.Candles);
                roomLightTiles.Add(TileID.Chandeliers);
                roomLightTiles.Add(TileID.HangingLanterns);
                roomLightTiles.Add(TileID.Lamps);
                roomLightTiles.Add(TileID.Candelabras);
                roomLightTiles.Add(TileID.Fireplace);
                roomLightTiles.Add(TileID.Campfire);
            }
            if (roomTableTiles.Count == 0)
            {
                roomTableTiles.Add(TileID.Tables);
                roomTableTiles.Add(TileID.Tables2);
                roomTableTiles.Add(TileID.WorkBenches);
                roomTableTiles.Add(TileID.Dressers);
                roomTableTiles.Add(TileID.Bookcases);
                roomTableTiles.Add(TileID.Pianos);
                roomTableTiles.Add(TileID.Bathtubs);
                roomTableTiles.Add(TileID.AlchemyTable);
                roomTableTiles.Add(TileID.BewitchingTable);
            }
            if (roomChairTiles.Count == 0)
            {
                roomChairTiles.Add(TileID.Chairs);
                roomChairTiles.Add(TileID.Beds);
                roomChairTiles.Add(TileID.Benches);
                roomChairTiles.Add(TileID.Thrones);
                roomChairTiles.Add(TileID.Toilets);
            }
            if (roomDoorTiles.Count == 0)
            {
                roomDoorTiles.Add(TileID.ClosedDoor);
                roomDoorTiles.Add(TileID.OpenDoor);
                roomDoorTiles.Add(TileID.TallGateClosed);
                roomDoorTiles.Add(TileID.TallGateOpen);
                roomDoorTiles.Add(TileID.TrapdoorClosed);
                roomDoorTiles.Add(TileID.TrapdoorOpen);
                roomDoorTiles.Add(TileID.Platforms);
            }
        }

        private static bool IsHousingBoundaryTile(Tile tile)
        {
            if (tile == null || !tile.active() || tile.inActive()) return false;
            ushort t = tile.type;
            // Closed doors / gates / trapdoors always act as room boundaries
            if (t == TileID.ClosedDoor || t == TileID.TallGateClosed || t == TileID.TrapdoorClosed)
            {
                return true;
            }
            // Flat horizontal platforms/planter boxes divide stacked rooms,
            // while sloped staircase platforms (slope != 0) are passable so stairs never split a room!
            if (t == TileID.Platforms || t == TileID.PlanterBox)
            {
                return tile.slope() == 0;
            }
            if (Main.tileSolid[t] && !Main.tileSolidTop[t])
            {
                return true;
            }
            return false;
        }

        private void RefreshHousingDiag(Player player)
        {
            EnsureRoomNeedsSets();
            if (player == null || Main.LocalPlayer == null || Main.LocalPlayer.mouseInterface)
            {
                return;
            }

            Vector2 mw = Main.MouseWorld;
            int sx = (int)(mw.X / TileSize);
            int sy = (int)(mw.Y / TileSize);
            if (sx < 6 || sx >= Main.maxTilesX - 6 || sy < 6 || sy >= Main.maxTilesY - 6)
            {
                cachedHousing = default(HousingDiagInfo);
                cachedHousingInterior.Clear();
                return;
            }

            uint now = Main.GameUpdateCount;
            if (sx == lastHousingTileX && sy == lastHousingTileY && now - lastHousingTick < 12)
            {
                return;
            }
            lastHousingTileX = sx;
            lastHousingTileY = sy;
            lastHousingTick = now;

            Tile startTile = Main.tile[sx, sy];
            if (startTile == null || IsHousingBoundaryTile(startTile))
            {
                cachedHousing = default(HousingDiagInfo);
                cachedHousingInterior.Clear();
                return;
            }

            const int MaxRadius = 55;
            const int MaxInterior = 755;
            var visited = new HashSet<long>();
            var frameSet = new HashSet<long>();
            var queue = new Queue<Point>(256);
            cachedHousingInterior.Clear();

            long skey = ((long)sx << 20) | (uint)sy;
            visited.Add(skey);
            queue.Enqueue(new Point(sx, sy));

            int minX = sx;
            int maxX = sx;
            int minY = sy;
            int maxY = sy;
            bool escaped = false;
            bool hasLight = false;
            bool hasTable = false;
            bool hasChair = false;
            bool hasDoor = false;

            int[] dx4 = { 1, -1, 0, 0 };
            int[] dy4 = { 0, 0, 1, -1 };

            while (queue.Count > 0)
            {
                Point p = queue.Dequeue();
                cachedHousingInterior.Add(p);
                if (p.X < minX) minX = p.X;
                if (p.X > maxX) maxX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.Y > maxY) maxY = p.Y;

                if (cachedHousingInterior.Count > MaxInterior)
                {
                    escaped = true;
                    break;
                }

                Tile cur = Main.tile[p.X, p.Y];
                if (cur != null && cur.active())
                {
                    int ct = cur.type;
                    if (roomLightTiles.Contains(ct)) hasLight = true;
                    if (roomTableTiles.Contains(ct)) hasTable = true;
                    if (roomChairTiles.Contains(ct)) hasChair = true;
                    if (roomDoorTiles.Contains(ct)) hasDoor = true;
                }

                for (int d = 0; d < 4; d++)
                {
                    int nx = p.X + dx4[d];
                    int ny = p.Y + dy4[d];
                    if (nx < 5 || nx >= Main.maxTilesX - 5 || ny < 5 || ny >= Main.maxTilesY - 5 ||
                        Math.Abs(nx - sx) > MaxRadius || Math.Abs(ny - sy) > MaxRadius)
                    {
                        escaped = true;
                        break;
                    }

                    long nkey = ((long)nx << 20) | (uint)ny;
                    Tile nt = Main.tile[nx, ny];
                    if (IsHousingBoundaryTile(nt))
                    {
                        if (frameSet.Add(nkey) && nt != null && nt.active())
                        {
                            int ft = nt.type;
                            if (roomDoorTiles.Contains(ft)) hasDoor = true;
                            if (roomLightTiles.Contains(ft)) hasLight = true;
                        }
                        continue;
                    }

                    if (visited.Add(nkey))
                    {
                        queue.Enqueue(new Point(nx, ny));
                    }
                }
                if (escaped) break;
            }

            if (escaped)
            {
                cachedHousing = default(HousingDiagInfo);
                cachedHousingInterior.Clear();
                return;
            }

            // Include diagonal corner frame tiles (matching Terraria's enclosed frame count)
            for (int i = 0; i < cachedHousingInterior.Count; i++)
            {
                Point p = cachedHousingInterior[i];
                for (int ox = -1; ox <= 1; ox += 2)
                {
                    for (int oy = -1; oy <= 1; oy += 2)
                    {
                        int cx = p.X + ox;
                        int cy = p.Y + oy;
                        long ckey = ((long)cx << 20) | (uint)cy;
                        if (visited.Contains(ckey)) continue;
                        Tile ct = Main.tile[cx, cy];
                        if (IsHousingBoundaryTile(ct))
                        {
                            frameSet.Add(ckey);
                        }
                    }
                }
            }

            int totalTiles = cachedHousingInterior.Count + frameSet.Count;

            // Check wall gaps > 4x4 (any 5x5 block of interior tiles with missing/unsafe walls)
            bool hasWallGap = false;
            int wSpan = maxX - minX + 1;
            int hSpan = maxY - minY + 1;
            if (wSpan >= 5 && hSpan >= 5)
            {
                int[,] badPrefix = new int[wSpan + 1, hSpan + 1];
                for (int tx = minX; tx <= maxX; tx++)
                {
                    for (int ty = minY; ty <= maxY; ty++)
                    {
                        int isBad = 0;
                        long k = ((long)tx << 20) | (uint)ty;
                        if (visited.Contains(k))
                        {
                            Tile t = Main.tile[tx, ty];
                            if (t == null || t.wall == 0 || !Main.wallHouse[t.wall])
                            {
                                isBad = 1;
                            }
                        }
                        int gx = tx - minX + 1;
                        int gy = ty - minY + 1;
                        badPrefix[gx, gy] = isBad + badPrefix[gx - 1, gy] + badPrefix[gx, gy - 1] - badPrefix[gx - 1, gy - 1];
                        if (gx >= 5 && gy >= 5)
                        {
                            int sum5 = badPrefix[gx, gy] - badPrefix[gx - 5, gy] - badPrefix[gx, gy - 5] + badPrefix[gx - 5, gy - 5];
                            if (sum5 >= 25)
                            {
                                hasWallGap = true;
                            }
                        }
                    }
                }
            }
            else
            {
                int missingWalls = 0;
                for (int i = 0; i < cachedHousingInterior.Count; i++)
                {
                    Point p = cachedHousingInterior[i];
                    Tile t = Main.tile[p.X, p.Y];
                    if (t == null || t.wall == 0 || !Main.wallHouse[t.wall]) missingWalls++;
                }
                if (missingWalls > 16) hasWallGap = true;
            }

            // Check evil score in [-45..+45] around room bounds
            int evilScore = 0;
            int eMinX = Math.Max(5, minX - 45);
            int eMaxX = Math.Min(Main.maxTilesX - 6, maxX + 45);
            int eMinY = Math.Max(5, minY - 45);
            int eMaxY = Math.Min(Main.maxTilesY - 6, maxY + 45);
            for (int tx = eMinX; tx <= eMaxX; tx++)
            {
                for (int ty = eMinY; ty <= eMaxY; ty++)
                {
                    Tile t = Main.tile[tx, ty];
                    if (t == null || !t.active()) continue;
                    ushort tp = t.type;
                    if (TileID.Sets.Corrupt[tp] || TileID.Sets.Crimson[tp]) evilScore++;
                    else if (TileID.Sets.Hallow[tp]) evilScore--;
                    else if (tp == TileID.Sunflower && t.frameY == 0 && (t.frameX % 36) == 0) evilScore -= 40;
                }
            }
            if (evilScore < 0) evilScore = 0;

            bool sizeOk = totalTiles >= 60 && totalTiles < 750;
            bool evilOk = evilScore < 300;
            bool isValid = sizeOk && !hasWallGap && hasLight && hasTable && hasChair && hasDoor && evilOk;

            string status;
            if (isValid)
            {
                status = "房屋诊断: ✓ 合法 · " + totalTiles.ToString(CultureInfo.InvariantCulture) +
                    "格(60~749) · 光✓ 桌✓ 椅✓ 门✓ 墙✓ · 邪恶" + evilScore.ToString(CultureInfo.InvariantCulture) + "/300";
            }
            else
            {
                var missing = new List<string>(6);
                if (totalTiles < 60) missing.Add("过小(<60)");
                else if (totalTiles >= 750) missing.Add("过大(≥750)");
                if (hasWallGap) missing.Add("缺安全墙");
                if (!hasLight) missing.Add("缺光源");
                if (!hasTable) missing.Add("缺桌");
                if (!hasChair) missing.Add("缺椅");
                if (!hasDoor) missing.Add("缺门/平台");
                if (!evilOk) missing.Add("邪恶" + evilScore.ToString(CultureInfo.InvariantCulture) + "≥300");
                status = "房屋诊断: ✗ " + totalTiles.ToString(CultureInfo.InvariantCulture) + "格 · " + string.Join(" ", missing.ToArray());
            }

            cachedHousing = new HousingDiagInfo
            {
                ValidSample = true,
                Enclosed = true,
                IsValid = isValid,
                TotalTiles = totalTiles,
                InteriorTiles = cachedHousingInterior.Count,
                MinX = minX - 1,
                MaxX = maxX + 1,
                MinY = minY - 1,
                MaxY = maxY + 1,
                HasLight = hasLight,
                HasTable = hasTable,
                HasChair = hasChair,
                HasDoor = hasDoor,
                HasWallGap = hasWallGap,
                EvilScore = evilScore,
                StatusText = status
            };
        }

        private void DrawHousingDiagOverlay(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            int lineThick,
            float gravity,
            float labelScale)
        {
            Color col = cachedHousing.IsValid ? HousingBtnColor : new Color(255, 112, 102);

            for (int i = 0; i < cachedHousingInterior.Count; i++)
            {
                Point p = cachedHousingInterior[i];
                Rectangle tr = new Rectangle(p.X * 16, p.Y * 16, 16, 16);
                DrawWorldFilledRect(batch, pixel, tr, col * 0.14f, gravity);
            }

            Rectangle boundsWorld = TileRectToWorld(
                cachedHousing.MinX,
                cachedHousing.MinY,
                cachedHousing.MaxX - cachedHousing.MinX + 1,
                cachedHousing.MaxY - cachedHousing.MinY + 1);
            DrawWorldSolidRect(batch, pixel, boundsWorld, col * 0.90f, Math.Max(2, lineThick), gravity);

            if (font != null)
            {
                string tag = cachedHousing.IsValid
                    ? ("✓ 合法房屋 " + cachedHousing.TotalTiles.ToString(CultureInfo.InvariantCulture) + "格")
                    : cachedHousing.StatusText.Replace("房屋诊断: ", "");
                float sc = Math.Max(0.62f, Math.Min(0.76f, labelScale * 1.05f));
                Vector2 sz = font.MeasureString(tag) * sc;
                Vector2 top = WorldToScreen((boundsWorld.Left + boundsWorld.Right) * 0.5f, boundsWorld.Top - 6f, gravity);
                int bw = (int)Math.Ceiling(sz.X) + 10;
                int bh = (int)Math.Ceiling(sz.Y) + 4;
                int bx = (int)(top.X - bw * 0.5f);
                int by = (int)(top.Y - bh);
                batch.Draw(pixel, new Rectangle(bx, by, bw, bh), new Rectangle(0, 0, 1, 1), new Color(16, 22, 38, 220));
                DrawText(batch, font, tag, bx + 5f, by + 2f, col, sc);
            }
        }

        private void UpdateClentaminatorState(Player player, bool enabled)
        {
            activeClentaminatorRange = 0;
            activeClentaminatorWidth = 0;
            if (!enabled || player == null) return;
            Item held = player.HeldItem;
            if (held == null || held.IsAir) return;

            if (held.type == ItemID.Clentaminator)
            {
                activeClentaminatorRange = 60;
                activeClentaminatorWidth = 5;
            }
            else if (held.type == 5134) // Terraformer (Clentaminator2)
            {
                activeClentaminatorRange = 95;
                activeClentaminatorWidth = 7;
            }
        }

        private void DrawClentaminatorOverlay(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            Player player,
            int lineThick,
            int dashLen,
            int gapLen,
            float gravity,
            float labelScale)
        {
            float rangePx = activeClentaminatorRange * TileSize;
            float halfWidthPx = activeClentaminatorWidth * 0.5f * TileSize;
            Vector2 origin = player.Center;
            Vector2 dir = Main.MouseWorld - origin;
            float len = dir.Length();
            if (len < 1f)
            {
                dir = new Vector2(player.direction, 0f);
            }
            else
            {
                dir /= len;
            }
            Vector2 perp = new Vector2(-dir.Y, dir.X);
            Vector2 tip = origin + dir * rangePx;

            Color mainCol = ClentaminatorBtnColor * 0.92f;
            Color edgeCol = ClentaminatorBtnColor * 0.52f;
            Color guideCol = ClentaminatorBtnColor * 0.65f;

            // 1. Aimed spray centerline + spray width bounds (5 or 7 tiles wide)
            DrawWorldDashedLine(batch, pixel, origin.X, origin.Y, tip.X, tip.Y, mainCol, Math.Max(2, lineThick), dashLen, gapLen, gravity);
            Vector2 oL = origin + perp * halfWidthPx;
            Vector2 tL = tip + perp * halfWidthPx;
            Vector2 oR = origin - perp * halfWidthPx;
            Vector2 tR = tip - perp * halfWidthPx;
            DrawWorldDashedLine(batch, pixel, oL.X, oL.Y, tL.X, tL.Y, edgeCol, 1, dashLen, gapLen, gravity);
            DrawWorldDashedLine(batch, pixel, oR.X, oR.Y, tR.X, tR.Y, edgeCol, 1, dashLen, gapLen, gravity);
            DrawWorldDashedLine(batch, pixel, tL.X, tL.Y, tR.X, tR.Y, mainCol, Math.Max(2, lineThick), 4, 3, gravity);

            // 2. Left & right full-reach vertical guides for digging hellevator purification shafts
            float viewTop = Main.screenPosition.Y - 32f;
            float viewBottom = Main.screenPosition.Y + Main.screenHeight + 32f;
            float leftX = origin.X - rangePx;
            float rightX = origin.X + rangePx;
            DrawWorldDashedLine(batch, pixel, leftX, viewTop, leftX, viewBottom, guideCol, lineThick, dashLen, gapLen, gravity);
            DrawWorldDashedLine(batch, pixel, rightX, viewTop, rightX, viewBottom, guideCol, lineThick, dashLen, gapLen, gravity);

            if (font != null)
            {
                string gunName = activeClentaminatorRange >= 95 ? "泰拉改造枪" : "环境改造枪";
                string rangeTag = gunName + " " + activeClentaminatorRange.ToString(CultureInfo.InvariantCulture) + "格";
                float sc = Math.Max(0.60f, Math.Min(0.74f, labelScale));

                Vector2 tipScr = WorldToScreen(tip.X, tip.Y - 14f, gravity);
                DrawText(batch, font, rangeTag, tipScr.X + 6f, tipScr.Y, ClentaminatorBtnColor, sc);

                float midY = Main.screenPosition.Y + Main.screenHeight * 0.42f;
                Vector2 lScr = WorldToScreen(leftX + 6f, midY, gravity);
                DrawText(batch, font, "← " + activeClentaminatorRange.ToString(CultureInfo.InvariantCulture) + "格", lScr.X, lScr.Y, guideCol, sc);
                Vector2 rScr = WorldToScreen(rightX + 6f, midY, gravity);
                DrawText(batch, font, activeClentaminatorRange.ToString(CultureInfo.InvariantCulture) + "格 →", rScr.X, rScr.Y, guideCol, sc);
            }
        }

        private static void EnsureGrabProbes()
        {
            if (probeGrabNormal == null)
            {
                probeGrabNormal = new Item();
                probeGrabNormal.SetDefaults(ItemID.DirtBlock);
            }
            if (probeGrabHeart == null)
            {
                probeGrabHeart = new Item();
                probeGrabHeart.SetDefaults(ItemID.Heart);
            }
            if (probeGrabMana == null)
            {
                probeGrabMana = new Item();
                probeGrabMana.SetDefaults(ItemID.Star);
            }
            if (probeGrabCoin == null)
            {
                probeGrabCoin = new Item();
                probeGrabCoin.SetDefaults(ItemID.CopperCoin);
            }
        }

        private void UpdatePickupRangeState(Player player, bool enabled)
        {
            if (!enabled || player == null || !player.active)
            {
                cachedPickup = default(PickupRangeState);
                return;
            }

            EnsureGrabProbes();

            // Query vanilla Player.GetItemGrabRange directly so Treasure Magnet, Hand of Creation,
            // Heartreach, Celestial Magnet, Gold/Coin/Greedy Ring, and Journey FarPlacementRangePower
            // are all reflected with 100% engine accuracy.
            int itemPx = player.GetItemGrabRange(probeGrabNormal);
            int heartPx = player.GetItemGrabRange(probeGrabHeart);
            int manaPx = player.GetItemGrabRange(probeGrabMana);
            int coinPx = player.GetItemGrabRange(probeGrabCoin);

            cachedPickup = new PickupRangeState
            {
                Valid = true,
                ItemPx = itemPx,
                HeartPx = heartPx > itemPx ? heartPx : 0,
                ManaPx = manaPx > itemPx ? manaPx : 0,
                CoinPx = coinPx > itemPx ? coinPx : 0,
                HasTreasureMagnet = itemPx > Player.defaultItemGrabRange
            };
        }

        private string FormatPickupRangeSummaryLine()
        {
            var parts = new List<string>(4);
            float itemTiles = cachedPickup.ItemPx / TileSize;
            parts.Add("物品+" + itemTiles.ToString("0.0", CultureInfo.InvariantCulture) + "格" + (cachedPickup.HasTreasureMagnet ? "(已加成)" : "(基础)"));
            if (cachedPickup.HeartPx > 0)
            {
                parts.Add("红心+" + (cachedPickup.HeartPx / TileSize).ToString("0.0", CultureInfo.InvariantCulture) + "格");
            }
            if (cachedPickup.ManaPx > 0)
            {
                parts.Add("魔力星+" + (cachedPickup.ManaPx / TileSize).ToString("0.0", CultureInfo.InvariantCulture) + "格");
            }
            if (cachedPickup.CoinPx > 0)
            {
                parts.Add("钱币+" + (cachedPickup.CoinPx / TileSize).ToString("0.0", CultureInfo.InvariantCulture) + "格");
            }
            return "吸附范围(人物碰撞箱外扩): " + string.Join(" · ", parts.ToArray());
        }

        private void DrawPickupRangeOverlay(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            Player player,
            int lineThick,
            int dashLen,
            int gapLen,
            float gravity,
            float labelScale)
        {
            float sc = Math.Max(0.58f, Math.Min(0.74f, labelScale * 0.95f));

            // 1. All-item grab box (player Hitbox inflated by GetItemGrabRange)
            Color itemCol = cachedPickup.HasTreasureMagnet ? new Color(255, 196, 122) : new Color(175, 206, 238);
            DrawPickupBox(batch, pixel, font, player, cachedPickup.ItemPx,
                "物品吸附 +" + (cachedPickup.ItemPx / TileSize).ToString("0.0", CultureInfo.InvariantCulture) + "格",
                itemCol, lineThick, dashLen, gapLen, gravity, sc);

            // 2. Heartreach box
            if (cachedPickup.HeartPx > 0)
            {
                DrawPickupBox(batch, pixel, font, player, cachedPickup.HeartPx,
                    "红心吸附 +" + (cachedPickup.HeartPx / TileSize).ToString("0.0", CultureInfo.InvariantCulture) + "格",
                    new Color(255, 96, 132), lineThick, dashLen, gapLen, gravity, sc);
            }

            // 3. Celestial Magnet box
            if (cachedPickup.ManaPx > 0)
            {
                DrawPickupBox(batch, pixel, font, player, cachedPickup.ManaPx,
                    "魔力星吸附 +" + (cachedPickup.ManaPx / TileSize).ToString("0.0", CultureInfo.InvariantCulture) + "格",
                    new Color(108, 178, 255), lineThick, dashLen, gapLen, gravity, sc);
            }

            // 4. Gold / Coin / Greedy Ring box
            if (cachedPickup.CoinPx > 0)
            {
                DrawPickupBox(batch, pixel, font, player, cachedPickup.CoinPx,
                    "钱币吸附 +" + (cachedPickup.CoinPx / TileSize).ToString("0.0", CultureInfo.InvariantCulture) + "格",
                    new Color(255, 224, 92), lineThick, dashLen, gapLen, gravity, sc);
            }
        }

        private static void DrawPickupBox(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            Player player,
            int rangePx,
            string label,
            Color color,
            int lineThick,
            int dashLen,
            int gapLen,
            float gravity,
            float labelScale)
        {
            Rectangle rect = new Rectangle((int)player.position.X, (int)player.position.Y, player.width, player.height);
            rect.Inflate(rangePx, rangePx);
            DrawWorldDashedRect(batch, pixel, rect, color * 0.90f, lineThick, dashLen, gapLen, gravity);
            if (font != null)
            {
                Vector2 sz = font.MeasureString(label) * labelScale;
                Vector2 top = WorldToScreen((rect.Left + rect.Right) * 0.5f - sz.X * 0.5f, rect.Top - sz.Y - 3f, gravity);
                DrawText(batch, font, label, top.X, top.Y, color, labelScale);
            }
        }

        private static bool IsSaplingTile(ushort type)
        {
            return type == TileID.Saplings || type == 590 || type == 595 || type == 615;
        }

        private static bool IsTreeTrunkTile(ushort type)
        {
            if (type == TileID.Trees || type == TileID.PalmTree) return true;
            if (type >= 583 && type <= 589) return true; // Gem trees
            return type == 596 || type == 616; // Sakura / Yellow Willow trees
        }

        private static bool IsSandGroundTile(ushort type)
        {
            return type == TileID.Sand || type == TileID.Ebonsand || type == TileID.Pearlsand || type == TileID.Crimsand;
        }

        private static bool IsStoneGroundTile(ushort type)
        {
            return type == TileID.Stone || type == TileID.Ebonstone || type == TileID.Crimstone || type == TileID.Pearlstone ||
                (type >= 179 && type <= 183) || type == 381 || type == 534 || type == 536 || type == 539 || type == 625 || type == 626 || type == 627 || type == 628;
        }

        private static bool IsFenceWall(ushort wall)
        {
            return wall == 21 || wall == 106 || wall == 107 ||
                (wall >= 145 && wall <= 150) ||
                wall == 245 || wall == 249 || wall == 340;
        }

        private static bool IsGemcornItem(int itemType)
        {
            return itemType >= 4851 && itemType <= 4857;
        }

        private TreeSaplingCheck EvaluateSaplingAt(int tx, int ty, bool isGem, bool previewMode)
        {
            Tile ground = (ty + 1 < Main.maxTilesY) ? Main.tile[tx, ty + 1] : null;
            ushort gType = (ground != null && ground.active()) ? ground.type : (ushort)0;
            bool isPalm = !isGem && IsSandGroundTile(gType);
            int reqH = isGem ? 16 : (isPalm ? 30 : (gType == TileID.JungleGrass ? 24 : 16));

            bool depthOk = !isGem || ty >= (int)Main.worldSurface;

            bool wallOk = true;
            for (int wy = ty - 1; wy <= ty; wy++)
            {
                if (wy < 1 || wy >= Main.maxTilesY) continue;
                Tile wt = Main.tile[tx, wy];
                if (wt != null && wt.wall > 0 && wt.wall < Main.wallHouse.Length && Main.wallHouse[wt.wall] && !IsFenceWall(wt.wall))
                {
                    wallOk = false;
                    break;
                }
            }

            bool groundOk = true;
            if (isGem)
            {
                bool centerStone = ground != null && ground.active() && IsStoneGroundTile(gType);
                bool leftStone = tx - 1 >= 1 && Main.tile[tx - 1, ty + 1] != null && Main.tile[tx - 1, ty + 1].active() && IsStoneGroundTile(Main.tile[tx - 1, ty + 1].type);
                bool rightStone = tx + 1 < Main.maxTilesX && Main.tile[tx + 1, ty + 1] != null && Main.tile[tx + 1, ty + 1].active() && IsStoneGroundTile(Main.tile[tx + 1, ty + 1].type);
                groundOk = centerStone && (leftStone || rightStone);
            }
            else if (!isPalm)
            {
                bool centerSolid = ground != null && ground.active() && Main.tileSolid[gType];
                bool leftSolid = tx - 1 >= 1 && Main.tile[tx - 1, ty + 1] != null && Main.tile[tx - 1, ty + 1].active() && Main.tileSolid[Main.tile[tx - 1, ty + 1].type];
                bool rightSolid = tx + 1 < Main.maxTilesX && Main.tile[tx + 1, ty + 1] != null && Main.tile[tx + 1, ty + 1].active() && Main.tileSolid[Main.tile[tx + 1, ty + 1].type];
                groundOk = centerSolid && (leftSolid || rightSolid);
            }
            else
            {
                groundOk = ground != null && ground.active() && IsSandGroundTile(gType);
            }

            int clearH = reqH;
            int blockX = -1;
            int blockY = -1;
            for (int h = 0; h < reqH; h++)
            {
                int cy = ty - h;
                if (cy < 2)
                {
                    clearH = h;
                    blockX = tx;
                    blockY = cy;
                    break;
                }
                bool blocked = false;
                for (int dx = -1; dx <= 1; dx++)
                {
                    int cx = tx + dx;
                    if (cx < 1 || cx >= Main.maxTilesX - 1) continue;
                    if (dx == 0 && (h == 0 || h == 1)) continue; // Sapling's own 1x2 space
                    Tile ct = Main.tile[cx, cy];
                    if (ct != null && ct.active())
                    {
                        if (previewMode && IsSaplingTile(ct.type) && dx == 0) continue;
                        if (Main.tileCut != null && ct.type < Main.tileCut.Length && Main.tileCut[ct.type]) continue;
                        blocked = true;
                        blockX = cx;
                        blockY = cy;
                        break;
                    }
                }
                if (blocked)
                {
                    clearH = h;
                    break;
                }
            }

            bool spacingOk = true;
            int minGap = isPalm ? 1 : 3;
            for (int dx = -minGap; dx <= minGap && spacingOk; dx++)
            {
                if (dx == 0) continue;
                int sx = tx + dx;
                if (sx < 1 || sx >= Main.maxTilesX - 1) continue;
                for (int dy = -1; dy <= 1; dy++)
                {
                    int sy = ty + dy;
                    if (sy < 1 || sy >= Main.maxTilesY - 1) continue;
                    Tile st = Main.tile[sx, sy];
                    if (st != null && st.active() && (IsSaplingTile(st.type) || IsTreeTrunkTile(st.type)))
                    {
                        spacingOk = false;
                        break;
                    }
                }
            }

            bool canGrow = depthOk && wallOk && groundOk && clearH >= reqH && spacingOk;
            string reason = string.Empty;
            if (!canGrow)
            {
                var probs = new List<string>(3);
                if (!depthOk) probs.Add("需地下层");
                if (clearH < reqH) probs.Add("净空" + clearH.ToString(CultureInfo.InvariantCulture) + "/" + reqH.ToString(CultureInfo.InvariantCulture));
                if (!wallOk) probs.Add("有背景墙");
                if (!spacingOk) probs.Add("间距<" + minGap.ToString(CultureInfo.InvariantCulture));
                if (!groundOk) probs.Add(isGem ? "缺相邻石块" : "缺相邻地面");
                reason = string.Join(" ", probs.ToArray());
            }

            return new TreeSaplingCheck
            {
                TileX = tx,
                TileY = ty,
                ReqHeight = reqH,
                BlockX = blockX,
                BlockY = blockY,
                CanGrow = canGrow,
                Reason = reason
            };
        }

        private void RefreshTreeClearance(Player player, int playerTileX, int playerTileY)
        {
            // Live cursor preview when holding Acorn or Gemcorn
            hasPreviewSapling = false;
            Item held = player != null ? player.HeldItem : null;
            if (held != null && !held.IsAir && (held.type == ItemID.Acorn || IsGemcornItem(held.type)))
            {
                int mx = Player.tileTargetX;
                int my = Player.tileTargetY;
                if (mx >= 5 && mx < Main.maxTilesX - 5 && my >= 10 && my < Main.maxTilesY - 5)
                {
                    // Snap down up to 3 tiles if hovering right above a floor block
                    int baseY = my;
                    for (int drop = 0; drop <= 3 && baseY + 1 < Main.maxTilesY - 2; drop++)
                    {
                        Tile cur = Main.tile[mx, baseY];
                        Tile below = Main.tile[mx, baseY + 1];
                        if ((cur == null || !cur.active() || !Main.tileSolid[cur.type]) &&
                            below != null && below.active() && Main.tileSolid[below.type])
                        {
                            cachedPreviewSapling = EvaluateSaplingAt(mx, baseY, IsGemcornItem(held.type), true);
                            hasPreviewSapling = true;
                            break;
                        }
                        baseY++;
                    }
                }
            }

            uint now = Main.GameUpdateCount;
            if (lastTreeScanX != int.MinValue &&
                Math.Abs(playerTileX - lastTreeScanX) < 3 &&
                Math.Abs(playerTileY - lastTreeScanY) < 3 &&
                unchecked(now - lastTreeScanTick) < 12u)
            {
                return;
            }

            lastTreeScanX = playerTileX;
            lastTreeScanY = playerTileY;
            lastTreeScanTick = now;
            cachedSaplings.Clear();
            cachedSaplingOkCount = 0;
            cachedSaplingBadCount = 0;

            int minX = Math.Max(4, playerTileX - 52);
            int maxX = Math.Min(Main.maxTilesX - 5, playerTileX + 52);
            int minY = Math.Max(4, playerTileY - 34);
            int maxY = Math.Min(Main.maxTilesY - 5, playerTileY + 34);

            for (int tx = minX; tx <= maxX && cachedSaplings.Count < 96; tx++)
            {
                for (int ty = minY; ty <= maxY && cachedSaplings.Count < 96; ty++)
                {
                    Tile t = Main.tile[tx, ty];
                    if (t == null || !t.active() || !IsSaplingTile(t.type)) continue;
                    // Anchor only on the bottom tile of the 1x2 sapling (frameY >= 18)
                    if (t.frameY < 18) continue;

                    TreeSaplingCheck chk = EvaluateSaplingAt(tx, ty, t.type == 590, false);
                    cachedSaplings.Add(chk);
                    if (chk.CanGrow) cachedSaplingOkCount++;
                    else cachedSaplingBadCount++;
                }
            }
        }

        private string FormatTreeClearanceSummaryLine()
        {
            if (cachedSaplings.Count == 0)
            {
                if (hasPreviewSapling)
                {
                    return cachedPreviewSapling.CanGrow
                        ? ("树木净空(预览): ✓ 可生长 (需" + cachedPreviewSapling.ReqHeight.ToString(CultureInfo.InvariantCulture) + "格)")
                        : ("树木净空(预览): ✗ " + cachedPreviewSapling.Reason);
                }
                return "树木净空: 附近无树苗 · 手持橡果/宝石果可预览种植净空";
            }
            return "树木净空: 附近" + cachedSaplings.Count.ToString(CultureInfo.InvariantCulture) +
                "棵树苗 (✓" + cachedSaplingOkCount.ToString(CultureInfo.InvariantCulture) +
                " 可生长 · ✗" + cachedSaplingBadCount.ToString(CultureInfo.InvariantCulture) + " 受阻)";
        }

        private void DrawTreeClearanceOverlay(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            int lineThick,
            int dashLen,
            int gapLen,
            float gravity,
            float labelScale)
        {
            float sc = Math.Max(0.56f, Math.Min(0.70f, labelScale * 0.90f));
            for (int i = 0; i < cachedSaplings.Count; i++)
            {
                DrawSingleSaplingClearance(batch, pixel, font, cachedSaplings[i], false, lineThick, dashLen, gapLen, gravity, sc);
            }
            if (hasPreviewSapling)
            {
                DrawSingleSaplingClearance(batch, pixel, font, cachedPreviewSapling, true, lineThick, dashLen, gapLen, gravity, sc);
            }
        }

        private static void DrawSingleSaplingClearance(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            TreeSaplingCheck s,
            bool isPreview,
            int lineThick,
            int dashLen,
            int gapLen,
            float gravity,
            float labelScale)
        {
            Rectangle colRect = TileRectToWorld(s.TileX - 1, s.TileY - s.ReqHeight + 1, 3, s.ReqHeight);
            if (!IsWorldRectVisible(colRect, 64)) return;

            Color col = s.CanGrow
                ? (isPreview ? new Color(110, 245, 195) : TreeClearBtnColor)
                : new Color(255, 102, 96);

            if (s.CanGrow)
            {
                DrawWorldFilledRect(batch, pixel, colRect, col * (isPreview ? 0.14f : 0.08f), gravity);
                DrawWorldDashedRect(batch, pixel, colRect, col * (isPreview ? 0.85f : 0.55f), Math.Max(1, lineThick - 1), dashLen, gapLen, gravity);
            }
            else
            {
                DrawWorldFilledRect(batch, pixel, colRect, col * 0.14f, gravity);
                DrawWorldSolidRect(batch, pixel, colRect, col * 0.88f, Math.Max(1, lineThick), gravity);
                if (s.BlockX >= 0 && s.BlockY >= 0)
                {
                    Rectangle blk = TileRectToWorld(s.BlockX, s.BlockY, 1, 1);
                    DrawWorldFilledRect(batch, pixel, blk, new Color(255, 72, 72, 140), gravity);
                    DrawWorldSolidRect(batch, pixel, blk, new Color(255, 220, 90), 2, gravity);
                }
            }

            if (font != null && (!s.CanGrow || isPreview))
            {
                string tag = s.CanGrow
                    ? ("✓ 净空" + s.ReqHeight.ToString(CultureInfo.InvariantCulture) + "格")
                    : ("✗ " + s.Reason);
                Vector2 sz = font.MeasureString(tag) * labelScale;
                Vector2 pos = WorldToScreen((s.TileX + 0.5f) * TileSize - sz.X * 0.5f, (s.TileY - 2) * TileSize - sz.Y - 2f, gravity);
                int bw = (int)Math.Ceiling(sz.X) + 8;
                int bh = (int)Math.Ceiling(sz.Y) + 3;
                batch.Draw(pixel, new Rectangle((int)pos.X - 4, (int)pos.Y - 1, bw, bh), new Color(16, 20, 34, 215));
                DrawText(batch, font, tag, pos.X, pos.Y, col, labelScale);
            }
        }

        private void UpdateBuildReachState(Player player, bool enabled)
        {
            if (!enabled || player == null || !player.active)
            {
                cachedBuildReach = default(BuildReachState);
                return;
            }

            Item held = player.HeldItem;
            int boost = 0;
            string mode = "交互";
            bool isToolOrBlock = false;

            if (held != null && !held.IsAir)
            {
                if (held.createTile >= 0 || held.createWall > 0)
                {
                    boost = held.tileBoost + player.blockRange;
                    mode = "放置";
                    isToolOrBlock = true;
                }
                else if (held.pick > 0 || held.axe > 0 || held.hammer > 0)
                {
                    boost = held.tileBoost;
                    mode = "工具";
                    isToolOrBlock = true;
                }
            }

            int rx;
            int ry;
            TileReachCheckSettings.Simple.GetRanges(out rx, out ry);

            int minX;
            int minY;
            int maxX;
            int maxY;
            TileReachCheckSettings.Simple.GetTileRegion(player, out minX, out minY, out maxX, out maxY, boost);
            if (maxX < minX) maxX = minX;
            if (maxY < minY) maxY = minY;

            cachedBuildReach = new BuildReachState
            {
                Valid = true,
                MinX = minX,
                MaxX = maxX,
                MinY = minY,
                MaxY = maxY,
                RangeX = rx + boost,
                RangeY = ry + boost,
                Boost = boost,
                ModeLabel = mode,
                IsToolOrBlock = isToolOrBlock
            };
        }

        private string FormatBuildReachSummaryLine()
        {
            int w = cachedBuildReach.MaxX - cachedBuildReach.MinX + 1;
            int h = cachedBuildReach.MaxY - cachedBuildReach.MinY + 1;
            string boostTag = cachedBuildReach.Boost != 0
                ? (" · 物品/放置加成" + FormatSigned(cachedBuildReach.Boost))
                : string.Empty;
            return "建筑触及(" + cachedBuildReach.ModeLabel + "): " +
                w.ToString(CultureInfo.InvariantCulture) + "×" + h.ToString(CultureInfo.InvariantCulture) +
                "格 (X±" + cachedBuildReach.RangeX.ToString(CultureInfo.InvariantCulture) +
                " Y±" + cachedBuildReach.RangeY.ToString(CultureInfo.InvariantCulture) + boostTag + ")";
        }

        private void DrawBuildReachOverlay(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            Player player,
            int lineThick,
            int dashLen,
            int gapLen,
            float gravity,
            float labelScale)
        {
            int w = cachedBuildReach.MaxX - cachedBuildReach.MinX + 1;
            int h = cachedBuildReach.MaxY - cachedBuildReach.MinY + 1;
            Rectangle worldRect = TileRectToWorld(cachedBuildReach.MinX, cachedBuildReach.MinY, w, h);

            Color col = cachedBuildReach.IsToolOrBlock ? BuildReachBtnColor : (BuildReachBtnColor * 0.72f);
            DrawWorldDashedRect(batch, pixel, worldRect, col * 0.90f, lineThick, dashLen, gapLen, gravity);

            if (cachedBuildReach.IsToolOrBlock && player != null)
            {
                int tx = Player.tileTargetX;
                int ty = Player.tileTargetY;
                bool inRange = player.IsInTileInteractionRange(tx, ty, TileReachCheckSettings.Simple, cachedBuildReach.Boost);
                Rectangle targetRect = TileRectToWorld(tx, ty, 1, 1);
                Color tCol = inRange ? new Color(112, 240, 152, 210) : new Color(255, 108, 102, 210);
                DrawWorldSolidRect(batch, pixel, targetRect, tCol, 2, gravity);
            }

            if (font != null)
            {
                string label = cachedBuildReach.ModeLabel + "触及 " +
                    w.ToString(CultureInfo.InvariantCulture) + "×" + h.ToString(CultureInfo.InvariantCulture);
                float sc = Math.Max(0.58f, Math.Min(0.74f, labelScale * 0.95f));
                Vector2 sz = font.MeasureString(label) * sc;
                Vector2 top = WorldToScreen((worldRect.Left + worldRect.Right) * 0.5f - sz.X * 0.5f, worldRect.Top - sz.Y - 3f, gravity);
                DrawText(batch, font, label, top.X, top.Y, col, sc);
            }
        }

        private void UpdateStorageRangeState(Player player, int playerTileX, int playerTileY, bool enabled)
        {
            if (!enabled || player == null || !player.active)
            {
                cachedStorage = default(StorageRangeState);
                cachedChestsInRange.Clear();
                lastStorageScanX = int.MinValue;
                lastStorageScanY = int.MinValue;
                return;
            }

            int cMinX;
            int cMinY;
            int cMaxX;
            int cMaxY;
            int craftBoost = player.ateArtisanBread ? 4 : 0;
            TileReachCheckSettings.Simple.GetTileRegion(player, out cMinX, out cMinY, out cMaxX, out cMaxY, craftBoost);
            if (cMaxX < cMinX) cMaxX = cMinX;
            if (cMaxY < cMinY) cMaxY = cMinY;

            uint now = Main.GameUpdateCount;
            if (lastStorageScanX == int.MinValue ||
                Math.Abs(playerTileX - lastStorageScanX) >= 1 ||
                Math.Abs(playerTileY - lastStorageScanY) >= 1 ||
                unchecked(now - lastStorageScanTick) >= 15u)
            {
                lastStorageScanX = playerTileX;
                lastStorageScanY = playerTileY;
                lastStorageScanTick = now;
                cachedChestsInRange.Clear();

                if (Main.chest != null)
                {
                    Vector2 origin = player.position;
                    const float radiusSq = 600f * 600f; // 37.5 tiles
                    for (int i = 0; i < Main.chest.Length; i++)
                    {
                        Chest ch = Main.chest[i];
                        if (ch == null || ch.x <= 0 || ch.y <= 0) continue;
                        Vector2 chestCenter = new Vector2((ch.x + 1f) * TileSize, (ch.y + 1f) * TileSize);
                        if (Vector2.DistanceSquared(origin, chestCenter) <= radiusSq)
                        {
                            cachedChestsInRange.Add(new Point(ch.x, ch.y));
                        }
                    }
                }
            }

            cachedStorage = new StorageRangeState
            {
                Valid = true,
                ChestsInRange = cachedChestsInRange.Count,
                CraftMinX = cMinX,
                CraftMinY = cMinY,
                CraftMaxX = cMaxX,
                CraftMaxY = cMaxY,
                AteArtisanBread = player.ateArtisanBread
            };
        }

        private void RefreshSpawnSurfaceLeaks(int anchorX, int anchorY, Rectangle spawnTiles, Rectangle safeTiles)
        {
            uint nowTick = Main.GameUpdateCount;
            if (anchorX == lastSpawnLeakAnchorX && anchorY == lastSpawnLeakAnchorY &&
                spawnTiles == lastSpawnLeakSpawnRect && safeTiles == lastSpawnLeakSafeRect &&
                nowTick >= lastSpawnLeakTick && (nowTick - lastSpawnLeakTick) < 15u)
            {
                return;
            }
            lastSpawnLeakAnchorX = anchorX;
            lastSpawnLeakAnchorY = anchorY;
            lastSpawnLeakSpawnRect = spawnTiles;
            lastSpawnLeakSafeRect = safeTiles;
            lastSpawnLeakTick = nowTick;

            cachedSpawnLeaks.Clear();
            cachedSpawnLeakTotalTiles = 0;
            cachedSpawnLeakUpperTiles = 0;
            cachedSpawnLeakLowerTiles = 0;
            cachedSpawnLeakWaterTiles = 0;

            if (Main.tile == null) return;

            // Vanilla Spawner.FindSpawnTile + CheckNotSpawningOnScreen evaluate the SOLID FLOOR tile
            // (floorY = ty + 1) against spawnTiles and effective safeTiles, while highlighting air tile ty.
            int minX = Math.Max(2, spawnTiles.Left);
            int maxX = Math.Min(Main.maxTilesX - 3, spawnTiles.Right - 1);
            int minY = Math.Max(3, spawnTiles.Top - 1);
            int maxY = Math.Min(Main.maxTilesY - 3, spawnTiles.Bottom - 2);

            int safeMinX = safeTiles.Left;
            int safeMaxX = safeTiles.Right - 1;
            int safeMinY = safeTiles.Top;
            int safeMaxY = safeTiles.Bottom - 1;

            for (int ty = minY; ty <= maxY; ty++)
            {
                int floorY = ty + 1;
                bool inSafeY = floorY >= safeMinY && floorY <= safeMaxY;
                bool belowCenter = floorY > anchorY + 3;

                bool openRun = false;
                int runStartX = 0;
                bool runInWater = false;

                for (int tx = minX; tx <= maxX; tx++)
                {
                    bool spawnable = false;
                    bool inWater = false;
                    if (!(inSafeY && tx >= safeMinX && tx <= safeMaxX))
                    {
                        spawnable = IsSpawnableSurfaceTile(tx, ty, out inWater);
                    }

                    if (spawnable)
                    {
                        cachedSpawnLeakTotalTiles++;
                        if (belowCenter) cachedSpawnLeakLowerTiles++;
                        else cachedSpawnLeakUpperTiles++;
                        if (inWater) cachedSpawnLeakWaterTiles++;

                        if (!openRun)
                        {
                            openRun = true;
                            runStartX = tx;
                            runInWater = inWater;
                        }
                        else if (runInWater != inWater)
                        {
                            cachedSpawnLeaks.Add(new SpawnSurfaceSpan
                            {
                                Y = ty,
                                X0 = runStartX,
                                X1 = tx - 1,
                                InWater = runInWater,
                                BelowCenter = belowCenter
                            });
                            runStartX = tx;
                            runInWater = inWater;
                        }
                    }
                    else if (openRun)
                    {
                        cachedSpawnLeaks.Add(new SpawnSurfaceSpan
                        {
                            Y = ty,
                            X0 = runStartX,
                            X1 = tx - 1,
                            InWater = runInWater,
                            BelowCenter = belowCenter
                        });
                        openRun = false;
                    }
                }

                if (openRun)
                {
                    cachedSpawnLeaks.Add(new SpawnSurfaceSpan
                    {
                        Y = ty,
                        X0 = runStartX,
                        X1 = maxX,
                        InWater = runInWater,
                        BelowCenter = belowCenter
                    });
                }
            }
        }

        private static bool IsSpawnableSurfaceTile(int tx, int ty, out bool inWater)
        {
            inWater = false;
            Tile floor = Main.tile[tx, ty + 1];
            if (floor == null || !floor.active() || floor.inActive() || !Main.tileSolid[floor.type])
            {
                return false;
            }

            Tile air = Main.tile[tx, ty];
            if (air == null) return false;
            if (air.active() && !air.inActive() && Main.tileSolid[air.type] && !Main.tileSolidTop[air.type])
            {
                return false;
            }

            // Player-placed safe background walls prevent enemy spawning
            if (air.wall > 0 && air.wall < Main.wallHouse.Length && Main.wallHouse[air.wall])
            {
                return false;
            }

            // Lava on the floor tile prevents enemy spawning
            if (air.liquid > 0 && air.liquidType() == 1)
            {
                return false;
            }

            // Require at least 2 tiles of vertical clearance above the floor
            Tile head = Main.tile[tx, ty - 1];
            if (head == null) return false;
            if (head.active() && !head.inActive() && Main.tileSolid[head.type] && !Main.tileSolidTop[head.type])
            {
                return false;
            }

            inWater = air.liquid > 0 && air.liquidType() == 0;
            return true;
        }

        private string FormatSpawnSurfaceSummaryLine()
        {
            if (cachedSpawnLeakTotalTiles <= 0)
            {
                return "漏封检查: 刷怪带已完全封死 (0格可刷怪 · 安全)";
            }

            string waterSuffix = cachedSpawnLeakWaterTiles > 0
                ? (" · 水下" + cachedSpawnLeakWaterTiles.ToString(CultureInfo.InvariantCulture) + "格")
                : string.Empty;

            if (cachedSpawnLeakLowerTiles <= 0)
            {
                return "漏封检查: 下层已全封 · 上/平层可刷怪 " +
                    cachedSpawnLeakUpperTiles.ToString(CultureInfo.InvariantCulture) + "格 (" +
                    cachedSpawnLeaks.Count.ToString(CultureInfo.InvariantCulture) + "段" + waterSuffix + ")";
            }

            return "漏封检查: 可刷怪 " + cachedSpawnLeakTotalTiles.ToString(CultureInfo.InvariantCulture) + "格 (上/平" +
                cachedSpawnLeakUpperTiles.ToString(CultureInfo.InvariantCulture) + " · 下层漏封" +
                cachedSpawnLeakLowerTiles.ToString(CultureInfo.InvariantCulture) + " · " +
                cachedSpawnLeaks.Count.ToString(CultureInfo.InvariantCulture) + "段" + waterSuffix + ")";
        }

        private void DrawSpawnSurfaceLeaksOverlay(SpriteBatch batch, Texture2D pixel, float gravity)
        {
            Color lowerCol = new Color(255, 68, 68);
            Color upperCol = new Color(255, 158, 66);
            Color waterCol = new Color(235, 108, 255);

            for (int i = 0; i < cachedSpawnLeaks.Count; i++)
            {
                SpawnSurfaceSpan span = cachedSpawnLeaks[i];
                int spanTiles = span.X1 - span.X0 + 1;
                Rectangle airWorld = TileRectToWorld(span.X0, span.Y, spanTiles, 1);
                if (!IsWorldRectVisible(airWorld, 32)) continue;

                Color baseCol = span.InWater ? waterCol : (span.BelowCenter ? lowerCol : upperCol);
                // Soft translucent tint in the spawn air tile right above the surface
                DrawWorldFilledRect(batch, pixel, airWorld, baseCol * 0.26f, gravity);
                // Crisp 4px highlight bar along the spawnable floor top edge
                Rectangle strip = new Rectangle(airWorld.X, airWorld.Bottom - 4, airWorld.Width, 4);
                DrawWorldFilledRect(batch, pixel, strip, baseCol * 0.95f, gravity);
            }
        }

        private static string FormatDirectionOffset(int dx, int dy)
        {
            if (dx == 0 && dy == 0) return "0格";
            if (dy == 0) return (dx > 0 ? "右" : "左") + Math.Abs(dx).ToString(CultureInfo.InvariantCulture) + "格";
            if (dx == 0) return (dy > 0 ? "下" : "上") + Math.Abs(dy).ToString(CultureInfo.InvariantCulture) + "格";
            return (dx > 0 ? "右" : "左") + Math.Abs(dx).ToString(CultureInfo.InvariantCulture) + " " +
                (dy > 0 ? "下" : "上") + Math.Abs(dy).ToString(CultureInfo.InvariantCulture);
        }

        private string FormatBuildRulerSummaryLine(int anchorX, int anchorY)
        {
            int htx = Player.tileTargetX;
            int hty = Player.tileTargetY;
            if (rulerStage == 1 || rulerStage == 2)
            {
                int bx = rulerStage == 1 ? htx : rulerBx;
                int by = rulerStage == 1 ? hty : rulerBy;
                int w = Math.Abs(bx - rulerAx) + 1;
                int h = Math.Abs(by - rulerAy) + 1;
                string stateTag = rulerStage == 1 ? "实时" : "已锁";
                string hintTag = rulerStage == 1 ? "Alt+右键锁定" : "中键/Alt+左键拖动 · Alt+右键清除";
                return "测距标尺(" + stateTag + "): 宽" + w.ToString(CultureInfo.InvariantCulture) +
                    " × 高" + h.ToString(CultureInfo.InvariantCulture) + " · " + hintTag;
            }

            int dx = htx - anchorX;
            int dy = hty - anchorY;
            string refTag = anchorPinned ? "距锁定中心" : "距人物";
            return "测距标尺(" + refTag + "): " + FormatDirectionOffset(dx, dy) +
                " · Alt+右键定起点";
        }

        private void DrawBuildRulerAndSymmetryOverlay(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            int anchorX,
            int anchorY,
            int lineThick,
            int dashLen,
            int gapLen,
            float gravity,
            float labelScale)
        {
            Color rulerCol = new Color(110, 232, 245);
            Color cursorCol = new Color(236, 246, 255);
            Color midCol = new Color(255, 214, 96);

            int htx = Player.tileTargetX;
            int hty = Player.tileTargetY;
            bool validHover = htx >= 0 && htx < Main.maxTilesX && hty >= 0 && hty < Main.maxTilesY;

            // Always show a high-contrast origin marker at the anchor tile (player center or pinned center)
            Rectangle originRect = TileRectToWorld(anchorX, anchorY, 1, 1);
            if (IsWorldRectVisible(originRect, 48))
            {
                DrawWorldSolidRect(batch, pixel, originRect, Color.Black * 0.70f, 2, gravity);
                DrawWorldSolidRect(batch, pixel, originRect, midCol * 0.95f, 1, gravity);
                Vector2 origCenter = WorldToScreen(originRect.X + TileSize * 0.5f, originRect.Y + TileSize * 0.5f, gravity);
                batch.Draw(pixel, new Rectangle((int)(origCenter.X - 4f), (int)(origCenter.Y - 4f), 9, 9), Color.Black * 0.85f);
                batch.Draw(pixel, new Rectangle((int)(origCenter.X - 3f), (int)(origCenter.Y - 3f), 7, 7), new Color(255, 86, 110));
                batch.Draw(pixel, new Rectangle((int)(origCenter.X - 1f), (int)(origCenter.Y - 1f), 3, 3), Color.White);

            }

            // 1. Clean 2-point measurement ruler (Alt + Right Click: start -> lock -> clear)
            if (rulerStage == 1 || rulerStage == 2)
            {
                int bx = rulerStage == 1 ? htx : rulerBx;
                int by = rulerStage == 1 ? hty : rulerBy;
                if (bx >= 0 && bx < Main.maxTilesX && by >= 0 && by < Main.maxTilesY)
                {
                    int minX = Math.Min(rulerAx, bx);
                    int maxX = Math.Max(rulerAx, bx);
                    int minY = Math.Min(rulerAy, by);
                    int maxY = Math.Max(rulerAy, by);
                    int wTiles = maxX - minX + 1;
                    int hTiles = maxY - minY + 1;

                    Rectangle boxWorld = TileRectToWorld(minX, minY, wTiles, hTiles);
                    DrawWorldFilledRect(batch, pixel, boxWorld, rulerCol * 0.08f, gravity);

                    // Light-blue 1x1 tile grid lines inside the ruler box (clipped to screen viewport)
                    int camMinX = Math.Max(minX + 1, (int)(Main.screenPosition.X / TileSize) - 2);
                    int camMaxX = Math.Min(maxX, (int)((Main.screenPosition.X + Main.screenWidth) / TileSize) + 2);
                    int camMinY = Math.Max(minY + 1, (int)(Main.screenPosition.Y / TileSize) - 2);
                    int camMaxY = Math.Min(maxY, (int)((Main.screenPosition.Y + Main.screenHeight) / TileSize) + 2);
                    Color gridMinor = rulerCol * 0.26f;
                    Color gridMajor = rulerCol * 0.48f;
                    int startEdgeX = bx >= rulerAx ? rulerAx : (rulerAx + 1);
                    int startEdgeY = by >= rulerAy ? rulerAy : (rulerAy + 1);
                    for (int gx = camMinX; gx <= camMaxX; gx++)
                    {
                        bool isMajor = ((Math.Abs(gx - startEdgeX) % 5) == 0);
                        DrawWorldFilledRect(batch, pixel, new Rectangle(gx * 16, boxWorld.Y, 1, boxWorld.Height), isMajor ? gridMajor : gridMinor, gravity);
                    }
                    for (int gy = camMinY; gy <= camMaxY; gy++)
                    {
                        bool isMajor = ((Math.Abs(gy - startEdgeY) % 5) == 0);
                        DrawWorldFilledRect(batch, pixel, new Rectangle(boxWorld.X, gy * 16, boxWorld.Width, 1), isMajor ? gridMajor : gridMinor, gravity);
                    }

                    DrawWorldSolidRect(batch, pixel, boxWorld, rulerCol * 0.85f, Math.Max(1, lineThick - 1), gravity);

                    // Small unobtrusive midpoint cross only when span is wide/tall enough
                    if (wTiles >= 5 || hTiles >= 5)
                    {
                        float midWorldX = (minX + maxX + 1) * 0.5f * TileSize;
                        float midWorldY = (minY + maxY + 1) * 0.5f * TileSize;
                        Vector2 midScr = WorldToScreen(midWorldX, midWorldY, gravity);
                        batch.Draw(pixel, new Rectangle((int)(midScr.X - 5f), (int)(midScr.Y - 1f), 11, 2), midCol * 0.90f);
                        batch.Draw(pixel, new Rectangle((int)(midScr.X - 1f), (int)(midScr.Y - 5f), 2, 11), midCol * 0.90f);
                    }

                    // Number each tile along the pulled line/edges starting from 1 at point A
                    if (font != null)
                    {
                        float zoom = GetCurrentZoomScale();
                        int step = zoom < 0.55f ? 5 : (zoom < 0.78f ? 2 : 1);
                        int dirX = bx >= rulerAx ? 1 : -1;
                        int dirY = by >= rulerAy ? 1 : -1;

                        // Horizontal edge numbers (1..wTiles along rulerAy from rulerAx -> bx)
                        for (int k = 0; k < wTiles; k++)
                        {
                            int num = k + 1;
                            if (step > 1 && num != 1 && num != wTiles && (num % step) != 0) continue;
                            int tx = rulerAx + k * dirX;
                            Rectangle cellWorld = TileRectToWorld(tx, rulerAy, 1, 1);
                            if (!IsWorldRectVisible(cellWorld, 16)) continue;
                            string nTxt = num.ToString(CultureInfo.InvariantCulture);
                            float nScale = num >= 100 ? 0.34f : (num >= 10 ? 0.42f : 0.48f);
                            Vector2 nSz = font.MeasureString(nTxt) * nScale;
                            Vector2 cScr = WorldToScreen(cellWorld.X + TileSize * 0.5f, cellWorld.Y + TileSize * 0.5f, gravity);
                            Color nCol = (num == 1 || (num % 5) == 0) ? midCol : new Color(220, 245, 255);
                            DrawText(batch, font, nTxt, cScr.X - nSz.X * 0.5f, cScr.Y - nSz.Y * 0.5f + 1f, nCol, nScale);
                        }

                        // Vertical edge numbers (2..hTiles along rulerAx from rulerAy -> by)
                        if (hTiles > 1)
                        {
                            for (int k = 1; k < hTiles; k++)
                            {
                                int num = k + 1;
                                if (step > 1 && num != hTiles && (num % step) != 0) continue;
                                int ty = rulerAy + k * dirY;
                                Rectangle cellWorld = TileRectToWorld(rulerAx, ty, 1, 1);
                                if (!IsWorldRectVisible(cellWorld, 16)) continue;
                                string nTxt = num.ToString(CultureInfo.InvariantCulture);
                                float nScale = num >= 100 ? 0.34f : (num >= 10 ? 0.42f : 0.48f);
                                Vector2 nSz = font.MeasureString(nTxt) * nScale;
                                Vector2 cScr = WorldToScreen(cellWorld.X + TileSize * 0.5f, cellWorld.Y + TileSize * 0.5f, gravity);
                                Color nCol = (num % 5) == 0 ? midCol : new Color(220, 245, 255);
                                DrawText(batch, font, nTxt, cScr.X - nSz.X * 0.5f, cScr.Y - nSz.Y * 0.5f + 1f, nCol, nScale);
                            }
                        }
                    }

                    // Single clean W x H dimension label near endpoint B (no diagonal distance)
                    if (font != null)
                    {
                        string dimText;
                        if (hTiles == 1)
                        {
                            dimText = wTiles.ToString(CultureInfo.InvariantCulture) + "格";
                        }
                        else if (wTiles == 1)
                        {
                            dimText = hTiles.ToString(CultureInfo.InvariantCulture) + "格";
                        }
                        else
                        {
                            dimText = wTiles.ToString(CultureInfo.InvariantCulture) + "×" + hTiles.ToString(CultureInfo.InvariantCulture);
                        }

                        float dimScale = Math.Min(0.74f, labelScale * 0.90f);
                        Vector2 dimSz = font.MeasureString(dimText) * dimScale;
                        Vector2 topCenter = WorldToScreen(boxWorld.X + boxWorld.Width * 0.5f, boxWorld.Y - 4f, gravity);
                        DrawText(batch, font, dimText, topCenter.X - dimSz.X * 0.5f, topCenter.Y - dimSz.Y, rulerCol, dimScale);
                    }
                }
                return;
            }

            // 2. Idle mode: live horizontal/vertical offset beside mouse cursor

            if (validHover && font != null)
            {
                Rectangle hoverRect = TileRectToWorld(htx, hty, 1, 1);
                DrawWorldSolidRect(batch, pixel, hoverRect, rulerCol * 0.55f, 1, gravity);

                int dx = htx - anchorX;
                int dy = hty - anchorY;
                string distText = FormatDirectionOffset(dx, dy);

                Vector2 tipPos = WorldToScreen(hoverRect.Right + 10f, hoverRect.Bottom + 4f, gravity);
                DrawText(batch, font, distText, tipPos.X, tipPos.Y, cursorCol, Math.Min(0.70f, labelScale * 0.86f));
            }
        }

        private void RefreshWireAndStatueDiag()
        {
            int htx = Player.tileTargetX;
            int hty = Player.tileTargetY;
            uint nowTick = Main.GameUpdateCount;
            if (htx == lastWireHoverX && hty == lastWireHoverY &&
                nowTick >= lastWireScanTick && (nowTick - lastWireScanTick) < 8u)
            {
                return;
            }
            lastWireHoverX = htx;
            lastWireHoverY = hty;
            lastWireScanTick = nowTick;

            cachedWireTiles.Clear();
            cachedWireDevices.Clear();
            cachedStatueCap = default(StatueCapInfo);
            cachedWireActuatorCount = 0;

            if (Main.tile == null || htx < 2 || htx >= Main.maxTilesX - 2 || hty < 2 || hty >= Main.maxTilesY - 2)
            {
                return;
            }

            // Detect hovered statue directly (even if not wired)
            Tile hoverTile = Main.tile[htx, hty];
            if (hoverTile != null && hoverTile.active() && hoverTile.type == 105)
            {
                cachedStatueCap = EvaluateStatueCap(htx, hty, hoverTile);
            }

            // Find starting wire tile at hover or within 3x3 around a hovered mechanism
            int seedX = htx;
            int seedY = hty;
            byte seedMask = ReadWireMask(hoverTile);
            if (seedMask == 0 && hoverTile != null && hoverTile.active() && IsWireMechanismTile(hoverTile.type))
            {
                for (int dy = -1; dy <= 1 && seedMask == 0; dy++)
                {
                    for (int dx = -1; dx <= 1 && seedMask == 0; dx++)
                    {
                        int nx = htx + dx;
                        int ny = hty + dy;
                        if (nx < 2 || nx >= Main.maxTilesX - 2 || ny < 2 || ny >= Main.maxTilesY - 2) continue;
                        byte m = ReadWireMask(Main.tile[nx, ny]);
                        if (m != 0)
                        {
                            seedX = nx;
                            seedY = ny;
                            seedMask = m;
                        }
                    }
                }
            }

            if (seedMask == 0) return;

            // BFS trace connected wire tiles per wire color (capped at 2048 tiles)
            var visited = new Dictionary<long, byte>(512);
            var queue = new Queue<long>(256);
            var deviceSeen = new HashSet<long>();
            long startKey = ((long)seedX << 20) | (uint)seedY;
            visited[startKey] = seedMask;
            queue.Enqueue(startKey);

            int[] dxs = { 1, -1, 0, 0 };
            int[] dys = { 0, 0, 1, -1 };

            while (queue.Count > 0 && cachedWireTiles.Count < 2048)
            {
                long key = queue.Dequeue();
                int cx = (int)(key >> 20);
                int cy = (int)(key & 0xFFFFF);
                byte activeColors = visited[key];

                Tile ct = Main.tile[cx, cy];
                bool hasAct = ct != null && ct.actuator();
                if (hasAct) cachedWireActuatorCount++;
                cachedWireTiles.Add(new WireTileNode { X = cx, Y = cy, ColorMask = activeColors, HasActuator = hasAct });

                if (ct != null && ct.active())
                {
                    TryCollectWireDevice(cx, cy, ct, deviceSeen);
                }

                for (int d = 0; d < 4; d++)
                {
                    int nx = cx + dxs[d];
                    int ny = cy + dys[d];
                    if (nx < 2 || nx >= Main.maxTilesX - 2 || ny < 2 || ny >= Main.maxTilesY - 2) continue;
                    Tile nt = Main.tile[nx, ny];
                    byte nMask = ReadWireMask(nt);
                    byte shared = (byte)(nMask & activeColors);
                    if (shared == 0) continue;

                    long nKey = ((long)nx << 20) | (uint)ny;
                    byte prevVisited;
                    if (visited.TryGetValue(nKey, out prevVisited))
                    {
                        byte newlyAdded = (byte)(shared & ~prevVisited);
                        if (newlyAdded == 0) continue;
                        visited[nKey] = (byte)(prevVisited | newlyAdded);
                        queue.Enqueue(nKey);
                    }
                    else
                    {
                        visited[nKey] = shared;
                        queue.Enqueue(nKey);
                    }
                }
            }
        }

        private static byte ReadWireMask(Tile t)
        {
            if (t == null) return 0;
            int m = 0;
            if (t.wire()) m |= 1;
            if (t.wire2()) m |= 2;
            if (t.wire3()) m |= 4;
            if (t.wire4()) m |= 8;
            return (byte)m;
        }

        private static bool IsWireMechanismTile(ushort type)
        {
            return type == 105 || // Statues
                type == TileID.Teleporter ||
                type == TileID.Traps ||
                type == TileID.Switches ||
                type == TileID.Lever ||
                type == 144 || // Timers
                type == 135 || // PressurePlates
                type == 428 || // WeightedPressurePlate
                type == 442 || // ProjectilePressurePad
                type == 142 || // InletPump
                type == 143 || // OutletPump
                type == 423 || // LogicSensor
                type == 420 || // LogicGate
                type == 443;   // GeyserTrap
        }

        private void TryCollectWireDevice(int tx, int ty, Tile t, HashSet<long> deviceSeen)
        {
            if (cachedWireDevices.Count >= 48) return;
            ushort tp = t.type;
            string label = null;
            Color col = WireDiagBtnColor;
            int anchorX = tx;
            int anchorY = ty;

            if (tp == TileID.Teleporter)
            {
                anchorX = tx - (t.frameX % 54) / 18;
                label = "传送机";
                col = new Color(110, 238, 255);
            }
            else if (tp == 105)
            {
                anchorX = tx - (t.frameX % 36) / 18;
                anchorY = ty - (t.frameY % 54) / 18;
                label = DescribeStatueName(t);
                col = new Color(255, 196, 102);
                if (!cachedStatueCap.Valid)
                {
                    cachedStatueCap = EvaluateStatueCap(anchorX, anchorY, t);
                }
            }
            else if (tp == TileID.Traps || tp == 443)
            {
                label = "陷阱";
                col = new Color(255, 102, 102);
            }
            else if (tp == 144)
            {
                label = "计时器";
                col = new Color(255, 224, 108);
            }
            else if (tp == TileID.Switches || tp == TileID.Lever || tp == 135 || tp == 428 || tp == 442)
            {
                label = "触发器";
                col = new Color(138, 238, 168);
            }
            else if (tp == 142 || tp == 143)
            {
                label = tp == 142 ? "入水泵" : "出水泵";
                col = new Color(102, 198, 255);
            }
            else if (tp == 420 || tp == 423)
            {
                label = "逻辑门";
                col = new Color(214, 152, 255);
            }
            else
            {
                return;
            }

            long dKey = ((long)anchorX << 20) | (uint)anchorY;
            if (!deviceSeen.Add(dKey)) return;
            cachedWireDevices.Add(new WireDeviceMarker { X = anchorX, Y = anchorY, Label = label, Color = col });
        }

        private static string DescribeStatueName(Tile t)
        {
            if (t == null) return "雕像";
            int style = t.frameX / 36;
            if (t.frameY < 54)
            {
                if (style == 44) return "心形雕像";
                if (style == 42) return "星星雕像";
                if (style == 41) return "国王雕像";
                if (style == 40) return "王后雕像";
            }
            return "雕像";
        }

        private static StatueCapInfo EvaluateStatueCap(int tx, int ty, Tile t)
        {
            int topX = tx - (t.frameX % 36) / 18;
            int topY = ty - (t.frameY % 54) / 18;
            string name = DescribeStatueName(t);
            bool isHeart = name == "心形雕像";
            bool isStar = name == "星星雕像";
            Vector2 center = new Vector2((topX + 1f) * TileSize, (topY + 1.5f) * TileSize);

            int c300 = 0;
            int c800 = 0;
            int cWorld = 0;

            if (isHeart || isStar)
            {
                int targetItem = isHeart ? ItemID.Heart : ItemID.Star;
                if (Main.item != null)
                {
                    int lim = Math.Min(Main.maxItems, Main.item.Length);
                    for (int i = 0; i < lim; i++)
                    {
                        WorldItem wi = Main.item[i];
                        if (wi == null || !wi.active || wi.inner == null || wi.inner.type != targetItem) continue;
                        cWorld++;
                        float d = Vector2.Distance(center, wi.Center);
                        if (d <= 800f) c800++;
                        if (d <= 300f) c300++;
                    }
                }
            }
            else if (Main.npc != null)
            {
                int lim = Math.Min(Main.maxNPCs, Main.npc.Length);
                for (int i = 0; i < lim; i++)
                {
                    NPC n = Main.npc[i];
                    if (n == null || !n.active || n.friendly || n.townNPC) continue;
                    cWorld++;
                    float d = Vector2.Distance(center, n.Center);
                    if (d <= 800f) c800++;
                    if (d <= 300f) c300++;
                }
            }

            return new StatueCapInfo
            {
                Valid = true,
                TileX = topX,
                TileY = topY,
                Name = name,
                CooldownText = (isHeart || isStar) ? "冷却10秒" : "冷却0.5秒",
                Count300 = c300,
                Count800 = c800,
                CountWorld = cWorld
            };
        }

        private string FormatWireDiagSummaryLine()
        {
            if (cachedStatueCap.Valid)
            {
                string wirePart = cachedWireTiles.Count > 0
                    ? (" · 连通" + cachedWireTiles.Count.ToString(CultureInfo.InvariantCulture) + "格电线")
                    : string.Empty;
                return "电路雕像: " + cachedStatueCap.Name + "(" + cachedStatueCap.CooldownText + ") · 19格内 " +
                    cachedStatueCap.Count300.ToString(CultureInfo.InvariantCulture) + "/3 · 50格内 " +
                    cachedStatueCap.Count800.ToString(CultureInfo.InvariantCulture) + "/6 · 全图 " +
                    cachedStatueCap.CountWorld.ToString(CultureInfo.InvariantCulture) + "/10" + wirePart;
            }
            if (cachedWireTiles.Count > 0)
            {
                string actPart = cachedWireActuatorCount > 0
                    ? (" · 促动器" + cachedWireActuatorCount.ToString(CultureInfo.InvariantCulture) + "格")
                    : string.Empty;
                return "电路雕像: 连通 " + cachedWireTiles.Count.ToString(CultureInfo.InvariantCulture) +
                    "格电线 · 关联机关 " + cachedWireDevices.Count.ToString(CultureInfo.InvariantCulture) + "处" + actPart;
            }
            return "电路雕像: 悬停电线、开关、计时器或雕像查看连通路径与雕像上限圈";
        }

        private void DrawWireAndStatueOverlay(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            int lineThick,
            float gravity,
            float labelScale)
        {
            // 1. Highlight traced connected wire tiles by color
            for (int i = 0; i < cachedWireTiles.Count; i++)
            {
                WireTileNode node = cachedWireTiles[i];
                Rectangle r = TileRectToWorld(node.X, node.Y, 1, 1);
                if (!IsWorldRectVisible(r, 16)) continue;

                Color wCol;
                if ((node.ColorMask & 1) != 0) wCol = new Color(255, 78, 78);
                else if ((node.ColorMask & 2) != 0) wCol = new Color(86, 178, 255);
                else if ((node.ColorMask & 4) != 0) wCol = new Color(88, 236, 132);
                else wCol = new Color(255, 224, 86);

                DrawWorldFilledRect(batch, pixel, r, wCol * 0.34f, gravity);
                if (node.HasActuator)
                {
                    DrawWorldSolidRect(batch, pixel, r, new Color(210, 230, 255) * 0.80f, 1, gravity);
                }
            }

            // 2. Highlight connected devices along the circuit
            for (int i = 0; i < cachedWireDevices.Count; i++)
            {
                WireDeviceMarker dev = cachedWireDevices[i];
                Rectangle r = TileRectToWorld(dev.X, dev.Y, 1, 1);
                if (!IsWorldRectVisible(r, 48)) continue;
                DrawWorldSolidRect(batch, pixel, r, dev.Color, 2, gravity);
                if (font != null)
                {
                    Vector2 p = WorldToScreen(r.X, r.Y - 14f, gravity);
                    DrawText(batch, font, dev.Label, p.X, p.Y, dev.Color, Math.Min(0.62f, labelScale * 0.78f));
                }
            }

            // 3. Draw statue proximity cap circles (18.75 tiles = 300px cap 3, 50 tiles = 800px cap 6)
            if (cachedStatueCap.Valid)
            {
                Vector2 centerWorld = new Vector2((cachedStatueCap.TileX + 1f) * TileSize, (cachedStatueCap.TileY + 1.5f) * TileSize);
                Color innerCol = cachedStatueCap.Count300 >= 3 ? new Color(255, 84, 84) : new Color(255, 210, 96);
                Color outerCol = cachedStatueCap.Count800 >= 6 ? new Color(255, 118, 96) : new Color(110, 224, 255);
                DrawWorldDashedCircle(batch, pixel, centerWorld, 300f, innerCol * 0.90f, lineThick, 64, gravity);
                DrawWorldDashedCircle(batch, pixel, centerWorld, 800f, outerCol * 0.65f, Math.Max(1, lineThick - 1), 96, gravity);

                if (font != null)
                {
                    Vector2 top = WorldToScreen(centerWorld.X, cachedStatueCap.TileY * TileSize - 20f, gravity);
                    string capTxt = cachedStatueCap.Name + " " + cachedStatueCap.Count300.ToString(CultureInfo.InvariantCulture) +
                        "/3 · " + cachedStatueCap.Count800.ToString(CultureInfo.InvariantCulture) + "/6 · 全图" +
                        cachedStatueCap.CountWorld.ToString(CultureInfo.InvariantCulture) + "/10";
                    float s = Math.Min(0.68f, labelScale * 0.84f);
                    Vector2 sz = font.MeasureString(capTxt) * s;
                    DrawText(batch, font, capTxt, top.X - sz.X * 0.5f, top.Y, innerCol, s);
                }
            }
        }

        private void RefreshHerbBloomOverlay()
        {
            uint nowTick = Main.GameUpdateCount;
            if (nowTick >= lastHerbScanTick && (nowTick - lastHerbScanTick) < 15u)
            {
                return;
            }
            lastHerbScanTick = nowTick;

            cachedHerbs.Clear();
            cachedHerbBloomCount = 0;
            cachedHerbMatureCount = 0;
            cachedHerbImmatureCount = 0;
            if (Main.tile == null) return;

            int minX = Math.Max(2, (int)(Main.screenPosition.X / TileSize) - 4);
            int maxX = Math.Min(Main.maxTilesX - 3, (int)((Main.screenPosition.X + Main.screenWidth) / TileSize) + 4);
            int minY = Math.Max(2, (int)(Main.screenPosition.Y / TileSize) - 4);
            int maxY = Math.Min(Main.maxTilesY - 3, (int)((Main.screenPosition.Y + Main.screenHeight) / TileSize) + 4);

            for (int ty = minY; ty <= maxY; ty++)
            {
                for (int tx = minX; tx <= maxX; tx++)
                {
                    Tile t = Main.tile[tx, ty];
                    if (t == null || !t.active()) continue;
                    ushort tp = t.type;
                    if (tp != 82 && tp != 83 && tp != 84) continue;

                    byte stage = (byte)(tp - 82);
                    byte species = (byte)Math.Max(0, Math.Min(6, t.frameX / 18));
                    if (stage == 2) cachedHerbBloomCount++;
                    else if (stage == 1) cachedHerbMatureCount++;
                    else cachedHerbImmatureCount++;

                    if (cachedHerbs.Count < 400)
                    {
                        cachedHerbs.Add(new HerbTileMarker { X = tx, Y = ty, Stage = stage, Species = species });
                    }
                }
            }
        }

        private static string DescribeActiveHerbConditions()
        {
            var active = new List<string>(5);
            // Daybloom: daytime & not raining
            if (Main.dayTime && !Main.raining) active.Add("太阳花");
            // Moonglow: nighttime
            if (!Main.dayTime) active.Add("月光草");
            // Deathweed: Blood Moon or Full Moon at night
            if (!Main.dayTime && (Main.bloodMoon || Main.moonPhase == 0)) active.Add("死亡草");
            // Waterleaf: raining (day or night)
            if (Main.raining) active.Add("幌菊");
            // Fireblossom: sunset (15:45 - 19:30) & not raining
            if (Main.dayTime && !Main.raining && Main.time >= 40500.0) active.Add("火焰花");
            return active.Count > 0 ? string.Join("/", active.ToArray()) : "无固定时段草药";
        }

        private static string ShortHerbName(byte species)
        {
            switch (species)
            {
                case 0: return "太阳";
                case 1: return "月光";
                case 2: return "闪耀";
                case 3: return "死亡";
                case 4: return "幌菊";
                case 5: return "火焰";
                case 6: return "寒颤";
                default: return "草";
            }
        }

        private string FormatHerbBloomSummaryLine()
        {
            return "药草: 金可采" + cachedHerbBloomCount.ToString(CultureInfo.InvariantCulture) +
                " · 蓝待开" + cachedHerbMatureCount.ToString(CultureInfo.InvariantCulture) +
                " · 红未熟" + cachedHerbImmatureCount.ToString(CultureInfo.InvariantCulture) +
                " | 现可开: " + DescribeActiveHerbConditions() + " (寒颤棘常开·闪耀根随机)";
        }

        private void DrawHerbBloomOverlay(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, float gravity, float labelScale)
        {
            Color bloomCol = new Color(255, 224, 72);   // Gold: blooming (harvest seeds)
            Color matureCol = new Color(80, 215, 255);  // Cyan-Blue: mature, waiting to bloom
            Color immatureCol = new Color(255, 108, 124); // Coral-Red: immature
            bool showNames = GetCurrentZoomScale() >= 0.85f && font != null;

            for (int i = 0; i < cachedHerbs.Count; i++)
            {
                HerbTileMarker h = cachedHerbs[i];
                Rectangle r = TileRectToWorld(h.X, h.Y, 1, 1);
                if (!IsWorldRectVisible(r, 16)) continue;

                if (h.Stage == 2)
                {
                    DrawWorldFilledRect(batch, pixel, r, bloomCol * 0.28f, gravity);
                    DrawWorldSolidRect(batch, pixel, r, bloomCol * 0.96f, 1, gravity);
                    if (showNames)
                    {
                        Vector2 p = WorldToScreen(r.X + 1f, r.Y - 12f, gravity);
                        DrawText(batch, font, ShortHerbName(h.Species), p.X, p.Y, bloomCol, Math.Min(0.52f, labelScale * 0.65f));
                    }
                }
                else if (h.Stage == 1)
                {
                    DrawWorldFilledRect(batch, pixel, r, matureCol * 0.14f, gravity);
                    DrawWorldSolidRect(batch, pixel, r, matureCol * 0.88f, 1, gravity);
                    Rectangle bar = new Rectangle(r.X + 2, r.Bottom - 3, r.Width - 4, 3);
                    DrawWorldFilledRect(batch, pixel, bar, matureCol * 0.95f, gravity);
                }
                else
                {
                    DrawWorldSolidRect(batch, pixel, r, immatureCol * 0.55f, 1, gravity);
                    Rectangle bar = new Rectangle(r.X + 3, r.Bottom - 3, r.Width - 6, 3);
                    DrawWorldFilledRect(batch, pixel, bar, immatureCol * 0.90f, gravity);
                }
            }
        }

        private string FormatStorageRangeSummaryLine()
        {
            int cw = cachedStorage.CraftMaxX - cachedStorage.CraftMinX + 1;
            int ch = cachedStorage.CraftMaxY - cachedStorage.CraftMinY + 1;
            return "仓储范围: 箱子合成/堆叠 37.5格圆(" + cachedStorage.ChestsInRange.ToString(CultureInfo.InvariantCulture) +
                "箱) · 猪猪/虚空 79×79 · 制作站" + cw.ToString(CultureInfo.InvariantCulture) + "×" + ch.ToString(CultureInfo.InvariantCulture) +
                (cachedStorage.AteArtisanBread ? "(含面包)" : string.Empty);
        }

        private void DrawStorageRangeOverlay(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            Player player,
            int lineThick,
            int dashLen,
            int gapLen,
            float gravity,
            float labelScale)
        {
            float sc = Math.Max(0.58f, Math.Min(0.74f, labelScale * 0.95f));

            // 1. 37.5-tile (600px) Crafting-from-Chest & Quick-Stack circle centered on player.position
            const float chestRadiusPx = 600f;
            DrawWorldDashedCircle(batch, pixel, player.position, chestRadiusPx, StorageBtnColor * 0.92f, Math.Max(2, lineThick), 120, gravity);
            if (font != null)
            {
                string tag = "箱子合成/堆叠 37.5格圆 (" + cachedStorage.ChestsInRange.ToString(CultureInfo.InvariantCulture) + "箱)";
                Vector2 sz = font.MeasureString(tag) * sc;
                Vector2 top = WorldToScreen(player.position.X - sz.X * 0.5f, player.position.Y - chestRadiusPx - sz.Y - 4f, gravity);
                DrawText(batch, font, tag, top.X, top.Y, StorageBtnColor, sc);
            }

            // Subtle highlight on chests within the 37.5-tile circle
            for (int i = 0; i < cachedChestsInRange.Count; i++)
            {
                Point cp = cachedChestsInRange[i];
                Rectangle chestRect = TileRectToWorld(cp.X, cp.Y, 2, 2);
                if (!IsWorldRectVisible(chestRect, 32)) continue;
                DrawWorldFilledRect(batch, pixel, chestRect, StorageBtnColor * 0.16f, gravity);
                DrawWorldSolidRect(batch, pixel, chestRect, StorageBtnColor * 0.78f, 1, gravity);
            }

            // 2. 79x79 tiles (1264x1264px) Piggy Bank / Safe / Defender's Forge / Void Vault square
            Color bankCol = new Color(214, 152, 255);
            int halfBankPx = (int)Math.Round(39.5f * TileSize); // 632px
            Rectangle bankRect = new Rectangle(
                (int)Math.Round(player.Center.X - halfBankPx),
                (int)Math.Round(player.Center.Y - halfBankPx),
                halfBankPx * 2,
                halfBankPx * 2);
            DrawWorldDashedRect(batch, pixel, bankRect, bankCol * 0.80f, Math.Max(1, lineThick), dashLen, gapLen, gravity);
            if (font != null)
            {
                DrawWorldEdgeLabels(batch, font, bankRect, "猪猪/虚空袋 79×79", bankCol, gravity, 4f, sc);
            }

            // 3. Crafting Station reach rectangle (native TileReach + Artisan Loaf)
            int cw = cachedStorage.CraftMaxX - cachedStorage.CraftMinX + 1;
            int ch = cachedStorage.CraftMaxY - cachedStorage.CraftMinY + 1;
            Rectangle craftRect = TileRectToWorld(cachedStorage.CraftMinX, cachedStorage.CraftMinY, cw, ch);
            Color craftCol = new Color(118, 228, 255);
            DrawWorldDashedRect(batch, pixel, craftRect, craftCol * 0.85f, Math.Max(1, lineThick), Math.Max(8, dashLen / 2), Math.Max(4, gapLen / 2), gravity);
            if (font != null)
            {
                string cTag = "制作站 " + cw.ToString(CultureInfo.InvariantCulture) + "×" + ch.ToString(CultureInfo.InvariantCulture);
                Vector2 csz = font.MeasureString(cTag) * sc;
                Vector2 cTop = WorldToScreen((craftRect.Left + craftRect.Right) * 0.5f - csz.X * 0.5f, craftRect.Top - csz.Y - 2f, gravity);
                DrawText(batch, font, cTag, cTop.X, cTop.Y, craftCol, sc);
            }
        }

        private void DrawPlayerMicroBars(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, Player player)
        {
            if (player.dead || player.ghost) return;

            float gravity = player.gravDir == -1 ? -1f : 1f;
            float baseWorldX = player.Center.X;
            float baseWorldY = gravity == -1f ? (player.position.Y - 10f) : (player.position.Y + player.height + 8f);
            Vector2 anchor = WorldToScreen(baseWorldX, baseWorldY, gravity);

            const int barW = 54;
            const int barH = 5;
            const int rowGap = 3;
            float curY = anchor.Y;
            float barX = anchor.X - barW * 0.5f;

            // 1. Wing flight time bar (when airborne or wingTime depleted)
            bool airborne = Math.Abs(player.velocity.Y) > 0.05f;
            if (player.wingsLogic > 0 && (player.wingTime < player.wingTimeMax || (player.empressBrooch && airborne)))
            {
                if (player.empressBrooch)
                {
                    DrawMicroBarRow(batch, pixel, font, barX, curY, barW, barH, 1f, new Color(255, 224, 112), "∞");
                    curY += barH + rowGap;
                }
                else if (player.wingTimeMax > 0)
                {
                    float ratio = Math.Max(0f, Math.Min(1f, player.wingTime / (float)player.wingTimeMax));
                    Color wCol = ratio < 0.25f ? new Color(255, 112, 92) : new Color(96, 224, 255);
                    string wTxt = (player.wingTime / 60f).ToString("0.0", CultureInfo.InvariantCulture) + "s";
                    DrawMicroBarRow(batch, pixel, font, barX, curY, barW, barH, ratio, wCol, wTxt);
                    curY += barH + rowGap;
                }
            }

            // 2. Potion Sickness cooldown
            if (player.potionDelay > 0)
            {
                if (player.potionDelay > peakPotionDelay) peakPotionDelay = player.potionDelay;
                int denom = Math.Max(60, peakPotionDelay);
                float ratio = Math.Max(0f, Math.Min(1f, player.potionDelay / (float)denom));
                string pTxt = "药" + ((int)Math.Ceiling(player.potionDelay / 60.0)).ToString(CultureInfo.InvariantCulture) + "s";
                DrawMicroBarRow(batch, pixel, font, barX, curY, barW, barH, ratio, new Color(255, 92, 108), pTxt);
                curY += barH + rowGap;
            }
            else
            {
                peakPotionDelay = 2700;
            }

            // 3. Chaos State & Mana Sickness buffs
            int chaosTicks = 0;
            int manaSickTicks = 0;
            if (player.buffType != null && player.buffTime != null)
            {
                int len = Math.Min(player.buffType.Length, player.buffTime.Length);
                for (int i = 0; i < len; i++)
                {
                    int bt = player.buffType[i];
                    int tm = player.buffTime[i];
                    if (tm <= 0) continue;
                    if (bt == BuffID.ChaosState) chaosTicks = tm;
                    else if (bt == BuffID.ManaSickness) manaSickTicks = tm;
                }
            }

            if (chaosTicks > 0)
            {
                float ratio = Math.Max(0f, Math.Min(1f, chaosTicks / 360f));
                string cTxt = "混" + (chaosTicks / 60f).ToString("0.0", CultureInfo.InvariantCulture) + "s";
                DrawMicroBarRow(batch, pixel, font, barX, curY, barW, barH, ratio, new Color(224, 112, 255), cTxt);
                curY += barH + rowGap;
            }

            if (manaSickTicks > 0)
            {
                float ratio = Math.Max(0f, Math.Min(1f, manaSickTicks / 600f));
                string mTxt = "魔" + (manaSickTicks / 60f).ToString("0.0", CultureInfo.InvariantCulture) + "s";
                DrawMicroBarRow(batch, pixel, font, barX, curY, barW, barH, ratio, new Color(102, 168, 255), mTxt);
                curY += barH + rowGap;
            }

            // 4. Minion / Sentry compact counter (Terraria 1.4.6 uses int for slotsMinions/minionSlots, 1.4.5.8 uses float)
            float usedMinions = 0f;
            if (PlayerSlotsMinionsField != null)
            {
                object val = PlayerSlotsMinionsField.GetValue(player);
                if (val is float) usedMinions = (float)val;
                else if (val is int) usedMinions = (int)val;
            }

            int usedSentries = 0;
            float projMinionSum = 0f;
            if (Main.projectile != null)
            {
                for (int i = 0; i < Main.maxProjectiles && i < Main.projectile.Length; i++)
                {
                    Projectile proj = Main.projectile[i];
                    if (proj == null || !proj.active || proj.owner != player.whoAmI) continue;
                    if (proj.sentry)
                    {
                        usedSentries++;
                    }
                    else if (proj.minion && ProjMinionSlotsField != null)
                    {
                        object sv = ProjMinionSlotsField.GetValue(proj);
                        if (sv is float) projMinionSum += (float)sv;
                        else if (sv is int) projMinionSum += (int)sv;
                    }
                }
            }
            if (projMinionSum > usedMinions)
            {
                usedMinions = projMinionSum;
            }

            Item held = player.HeldItem;
            bool holdingSummon = held != null && !held.IsAir && (held.summon || held.sentry);
            if (font != null && (usedMinions > 0.01f || usedSentries > 0 || holdingSummon))
            {
                string minStr = Math.Abs(usedMinions - Math.Round(usedMinions)) < 0.05f
                    ? ((int)Math.Round(usedMinions)).ToString(CultureInfo.InvariantCulture)
                    : usedMinions.ToString("0.0", CultureInfo.InvariantCulture);
                string tag = "仆" + minStr + "/" + player.maxMinions.ToString(CultureInfo.InvariantCulture);
                if (usedSentries > 0 || (held != null && held.sentry) || player.maxTurrets > 1)
                {
                    tag += " 哨" + usedSentries.ToString(CultureInfo.InvariantCulture) + "/" + player.maxTurrets.ToString(CultureInfo.InvariantCulture);
                }
                bool fullMinions = usedMinions + 0.01f >= player.maxMinions;
                Color sCol = fullMinions ? new Color(132, 240, 178) : new Color(255, 204, 102);
                const float sc = 0.56f;
                Vector2 sz = font.MeasureString(tag) * sc;
                DrawText(batch, font, tag, anchor.X - sz.X * 0.5f, curY - 1f, sCol, sc);
            }
        }

        private static void DrawMicroBarRow(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            float x,
            float y,
            int w,
            int h,
            float ratio,
            Color fillColor,
            string label)
        {
            int ix = (int)Math.Round(x);
            int iy = (int)Math.Round(y);
            Rectangle bg = new Rectangle(ix - 1, iy - 1, w + 2, h + 2);
            batch.Draw(pixel, bg, new Color(12, 16, 28, 210));
            DrawBorderRect(batch, pixel, bg, new Color(75, 95, 130, 180), 1);
            int fillW = (int)Math.Round(w * ratio);
            if (fillW > 0)
            {
                batch.Draw(pixel, new Rectangle(ix, iy, fillW, h), fillColor);
            }
            if (font != null && !string.IsNullOrEmpty(label))
            {
                DrawText(batch, font, label, ix + w + 4f, iy - 4f, fillColor, 0.54f);
            }
        }

        private void DrawBiomeStatRows(SpriteBatch batch, DynamicSpriteFont font, float x, float y, float width)
        {
            float curY = y;
            for (int i = 0; i < cachedBiomeDetails.Count; i++)
            {
                BiomeDetailLine dl = cachedBiomeDetails[i];
                DrawText(batch, font, dl.Text, x, curY, dl.Color, 0.61f);
                curY += 17f;
            }

            if (cachedBiomeStats.Count == 0)
            {
                DrawText(batch, font, "环境砖块: 纯净森林 (无特殊环境方块)", x, curY, HintColor, 0.62f);
                return;
            }

            float colW = width / 3f;
            for (int i = 0; i < cachedBiomeStats.Count; i++)
            {
                BiomeTileStat st = cachedBiomeStats[i];
                int row = i / 3;
                int col = i % 3;
                bool reached = st.Count >= st.Threshold;
                string txt = st.Label + " " + st.Count.ToString(CultureInfo.InvariantCulture) + "/" + st.Threshold.ToString(CultureInfo.InvariantCulture) + (reached ? " ✓" : string.Empty);
                Color c = reached ? st.Color : Color.Lerp(HintColor, st.Color, 0.55f);
                DrawText(batch, font, txt, x + col * colW, curY + row * 17f, c, 0.63f);
            }
        }

        private void DrawOffscreenMobIndicators(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            float uiW,
            float uiH,
            Matrix uiMatrix,
            float gravity)
        {
            Matrix zoom = Main.GameViewMatrix != null ? Main.GameViewMatrix.ZoomMatrix : Matrix.Identity;
            float invUiX = 1f / uiMatrix.M11;
            float invUiY = 1f / uiMatrix.M22;
            float cx = uiW * 0.5f;
            float cy = uiH * 0.5f;
            float padX = 56f;
            float padY = 44f;

            int drawn = 0;
            for (int i = 0; i < cachedMobs.Count && drawn < MaxOffscreenIndicators; i++)
            {
                MobMarker m = cachedMobs[i];
                Vector2 rawScreen = WorldToScreen(m.WorldCenter.X, m.WorldCenter.Y, gravity);
                Vector2 zoomed = Vector2.Transform(rawScreen, zoom);
                float ux = zoomed.X * invUiX;
                float uy = zoomed.Y * invUiY;

                // Skip mobs already clearly on screen
                if (ux >= 24f && ux <= uiW - 24f && uy >= 24f && uy <= uiH - 24f) continue;

                float dx = ux - cx;
                float dy = uy - cy;
                if (Math.Abs(dx) < 0.001f && Math.Abs(dy) < 0.001f) continue;

                float halfW = Math.Max(40f, cx - padX);
                float halfH = Math.Max(40f, cy - padY);
                float scaleX = Math.Abs(dx) > 0.001f ? halfW / Math.Abs(dx) : float.MaxValue;
                float scaleY = Math.Abs(dy) > 0.001f ? halfH / Math.Abs(dy) : float.MaxValue;
                float t = Math.Min(scaleX, scaleY);

                float px = cx + dx * t;
                float py = cy + dy * t;
                string arrow = ResolveDirectionArrow(dx, dy);
                string label = arrow + " " + TrimName(m.Name, 6) + " " + m.DistTiles.ToString(CultureInfo.InvariantCulture) + "格";
                Color col = m.InSpawnRange ? StuckMobColor : FarMobColor;

                Vector2 sz = font.MeasureString(label) * 0.64f;
                float bw = sz.X + 10f;
                float bh = sz.Y + 4f;
                float bx = Math.Max(8f, Math.Min(uiW - bw - 8f, px - bw * 0.5f));
                float by = Math.Max(8f, Math.Min(uiH - bh - 8f, py - bh * 0.5f));

                batch.Draw(pixel, new Rectangle((int)bx, (int)by, (int)bw, (int)bh), new Color(18, 22, 34, 210));
                DrawBorderRect(batch, pixel, new Rectangle((int)bx, (int)by, (int)bw, (int)bh), col * 0.85f, 1);
                DrawText(batch, font, label, bx + 5f, by + 2f, col, 0.64f);
                drawn++;
            }
        }

        private static string ResolveDirectionArrow(float dx, float dy)
        {
            double angle = Math.Atan2(dy, dx) * (180.0 / Math.PI);
            if (angle >= -22.5 && angle < 22.5) return "→";
            if (angle >= 22.5 && angle < 67.5) return "↘";
            if (angle >= 67.5 && angle < 112.5) return "↓";
            if (angle >= 112.5 && angle < 157.5) return "↙";
            if (angle >= -67.5 && angle < -22.5) return "↗";
            if (angle >= -112.5 && angle < -67.5) return "↑";
            if (angle >= -157.5 && angle < -112.5) return "↖";
            return "←";
        }

        private SpawnZoneTileBounds ComputeLiveSpawnZoneBounds(Player player)
        {
            int sWidth = NPC.sWidth > 0 ? NPC.sWidth : 1920;
            int sHeight = NPC.sHeight > 0 ? NPC.sHeight : 1200;
            if (player == null)
            {
                return WeaponStatsCalculator.ComputeVanillaSpawnZoneBounds(0f, 0f, 10f, 21f, sWidth, sHeight, false, false, false, false, false);
            }

            Vector2 pos = anchorPinned ? pinnedPlayerPosition : player.position;
            Vector2 center = anchorPinned ? pinnedPlayerCenter : player.Center;

            int heldType = 0;
            if (player.inventory != null && player.selectedItem >= 0 && player.selectedItem < player.inventory.Length)
            {
                Item held = player.inventory[player.selectedItem];
                if (held != null && !held.IsAir) heldType = held.type;
            }

            bool holdingSniper = heldType == ItemID.SniperRifle;
            bool holdingBinoculars = heldType == ItemID.Binoculars;
            bool hasScope = player.scope;
            bool isDualDungeonUnderground = Main.dualDungeonsSeed && !player.ZoneOverworldHeight && !player.ZoneSkyHeight;
            bool skipOnScreenCheck = Main.dualDungeonsSeed && player.insideUnbreakableWalls;

            return WeaponStatsCalculator.ComputeVanillaSpawnZoneBounds(
                pos.X,
                pos.Y,
                center.X,
                center.Y,
                sWidth,
                sHeight,
                holdingSniper,
                holdingBinoculars,
                hasScope,
                isDualDungeonUnderground,
                skipOnScreenCheck);
        }

        private static string FormatSpawnZoneEdgeLabel(SpawnZoneTileBounds bounds)
        {
            int leftDist = bounds.OriginX - bounds.SpawnLeft;
            int rightDist = (bounds.SpawnLeft + bounds.SpawnWidth - 1) - bounds.OriginX;
            int upDist = bounds.OriginY - bounds.SpawnTop;
            int downDist = (bounds.SpawnTop + bounds.SpawnHeight - 1) - bounds.OriginY;
            string suffix = bounds.Dimensions.IsScopeExpanded ? (" · " + bounds.Dimensions.ExpansionTag) : string.Empty;
            return "刷怪区 " + bounds.SpawnWidth.ToString(CultureInfo.InvariantCulture) + "×" +
                bounds.SpawnHeight.ToString(CultureInfo.InvariantCulture) +
                " (左" + leftDist.ToString(CultureInfo.InvariantCulture) +
                " 右" + rightDist.ToString(CultureInfo.InvariantCulture) +
                " 上" + upDist.ToString(CultureInfo.InvariantCulture) +
                " 下" + downDist.ToString(CultureInfo.InvariantCulture) + suffix + ")";
        }

        private static string FormatSafeZoneEdgeLabel(SpawnZoneTileBounds bounds)
        {
            int leftDist = bounds.OriginX - bounds.SafeLeft;
            int rightDist = (bounds.SafeLeft + bounds.SafeWidth - 1) - bounds.OriginX;
            int upDist = bounds.OriginY - bounds.SafeTop;
            int downDist = (bounds.SafeTop + bounds.SafeHeight - 1) - bounds.OriginY;
            string extra = bounds.Dimensions.IsScopeExpanded ? (" · " + bounds.Dimensions.ExpansionTag) : string.Empty;
            if (bounds.Dimensions.IsDualDungeonHalved)
            {
                extra = " · 双地牢" + extra;
            }
            return "安全区 " + bounds.SafeWidth.ToString(CultureInfo.InvariantCulture) + "×" +
                bounds.SafeHeight.ToString(CultureInfo.InvariantCulture) +
                " (左" + leftDist.ToString(CultureInfo.InvariantCulture) +
                " 右" + rightDist.ToString(CultureInfo.InvariantCulture) +
                " 上" + upDist.ToString(CultureInfo.InvariantCulture) +
                " 下" + downDist.ToString(CultureInfo.InvariantCulture) + extra + ")";
        }

        private static Rectangle GetNativeBiomeTileRect(int anchorX, int anchorY)
        {
            return Utils.CenteredRectangle(new Point(anchorX, anchorY), SceneMetrics.ZoneScanSize);
        }

        private static string DescribePlayerRelativeZone(int playerTileX, int playerTileY, Rectangle safeTiles, Rectangle spawnTiles, Rectangle biomeTiles)
        {
            if (safeTiles.Contains(playerTileX, playerTileY)) return "位于安全区内";
            if (spawnTiles.Contains(playerTileX, playerTileY)) return "位于刷怪带";
            if (biomeTiles.Contains(playerTileX, playerTileY)) return "位于环境判定内";
            return "位于判定范围外";
        }

        private static string FormatSigned(int value)
        {
            return value >= 0 ? ("+" + value.ToString(CultureInfo.InvariantCulture)) : value.ToString(CultureInfo.InvariantCulture);
        }

        private static string TrimName(string text, int maxLen)
        {
            if (string.IsNullOrEmpty(text)) return "敌怪";
            return text.Length > maxLen ? text.Substring(0, maxLen) + ".." : text;
        }

        private static Rectangle TileRectToWorld(int tileX, int tileY, int tileW, int tileH)
        {
            return new Rectangle(tileX * 16, tileY * 16, tileW * 16, tileH * 16);
        }

        private static Vector2 WorldToScreen(float wx, float wy, float gravity)
        {
            float sx = wx - Main.screenPosition.X;
            float sy = gravity == -1f ? Main.screenHeight - (wy - Main.screenPosition.Y) : (wy - Main.screenPosition.Y);
            return new Vector2(sx, sy);
        }

        private static float GetCurrentZoomScale()
        {
            if (Main.GameViewMatrix == null) return 1f;
            float zx = Main.GameViewMatrix.Zoom.X;
            float zy = Main.GameViewMatrix.Zoom.Y;
            float z = Math.Min(zx > 0.05f ? zx : 1f, zy > 0.05f ? zy : 1f);
            return z < 0.1f ? 0.1f : z;
        }

        private static void GetVisibleWorldBounds(int margin, out int viewL, out int viewT, out int viewR, out int viewB)
        {
            float zx = Main.GameViewMatrix != null && Main.GameViewMatrix.Zoom.X > 0.05f ? Main.GameViewMatrix.Zoom.X : 1f;
            float zy = Main.GameViewMatrix != null && Main.GameViewMatrix.Zoom.Y > 0.05f ? Main.GameViewMatrix.Zoom.Y : 1f;
            float centerX = Main.screenPosition.X + Main.screenWidth * 0.5f;
            float centerY = Main.screenPosition.Y + Main.screenHeight * 0.5f;
            float halfW = (Main.screenWidth * 0.5f) / zx + margin;
            float halfH = (Main.screenHeight * 0.5f) / zy + margin;
            viewL = (int)(centerX - halfW);
            viewT = (int)(centerY - halfH);
            viewR = (int)(centerX + halfW);
            viewB = (int)(centerY + halfH);
        }

        private static bool IsWorldRectVisible(Rectangle worldRect, int margin)
        {
            int viewL;
            int viewT;
            int viewR;
            int viewB;
            GetVisibleWorldBounds(margin, out viewL, out viewT, out viewR, out viewB);
            return worldRect.Right >= viewL && worldRect.Left <= viewR && worldRect.Bottom >= viewT && worldRect.Top <= viewB;
        }

        private static void DrawWorldFilledRect(SpriteBatch batch, Texture2D pixel, Rectangle worldRect, Color color, float gravity)
        {
            if (worldRect.Width <= 0 || worldRect.Height <= 0) return;
            int viewL;
            int viewT;
            int viewR;
            int viewB;
            GetVisibleWorldBounds(128, out viewL, out viewT, out viewR, out viewB);

            int cl = Math.Max(worldRect.Left, viewL);
            int ct = Math.Max(worldRect.Top, viewT);
            int cr = Math.Min(worldRect.Right, viewR);
            int cb = Math.Min(worldRect.Bottom, viewB);
            if (cr <= cl || cb <= ct) return;

            Vector2 tl = WorldToScreen(cl, ct, gravity);
            Vector2 br = WorldToScreen(cr, cb, gravity);
            int x = (int)Math.Min(tl.X, br.X);
            int y = (int)Math.Min(tl.Y, br.Y);
            int w = (int)Math.Abs(br.X - tl.X);
            int h = (int)Math.Abs(br.Y - tl.Y);
            if (w > 0 && h > 0)
            {
                batch.Draw(pixel, new Rectangle(x, y, w, h), color);
            }
        }

        private static void DrawWorldSolidRect(SpriteBatch batch, Texture2D pixel, Rectangle worldRect, Color color, int thickness, float gravity)
        {
            DrawWorldFilledRect(batch, pixel, new Rectangle(worldRect.Left, worldRect.Top, worldRect.Width, thickness), color, gravity);
            DrawWorldFilledRect(batch, pixel, new Rectangle(worldRect.Left, worldRect.Bottom - thickness, worldRect.Width, thickness), color, gravity);
            DrawWorldFilledRect(batch, pixel, new Rectangle(worldRect.Left, worldRect.Top, thickness, worldRect.Height), color, gravity);
            DrawWorldFilledRect(batch, pixel, new Rectangle(worldRect.Right - thickness, worldRect.Top, thickness, worldRect.Height), color, gravity);
        }

        private static void DrawWorldDashedLine(
            SpriteBatch batch,
            Texture2D pixel,
            float x1,
            float y1,
            float x2,
            float y2,
            Color color,
            int thickness,
            int dashLen,
            int gapLen,
            float gravity)
        {
            int step = Math.Max(4, dashLen + gapLen);
            int viewL;
            int viewT;
            int viewR;
            int viewB;
            GetVisibleWorldBounds(128, out viewL, out viewT, out viewR, out viewB);

            if (Math.Abs(y1 - y2) < 0.5f)
            {
                int iy = (int)Math.Round(y1);
                if (iy < viewT - thickness || iy > viewB + thickness) return;
                int start = Math.Max((int)Math.Round(Math.Min(x1, x2)), viewL - step);
                int end = Math.Min((int)Math.Round(Math.Max(x1, x2)), viewR + step);
                int aligned = start - ((start % step + step) % step);
                for (int wx = aligned; wx < end; wx += step)
                {
                    int segStart = Math.Max(wx, start);
                    int segEnd = Math.Min(wx + dashLen, end);
                    if (segEnd > segStart)
                    {
                        DrawWorldFilledRect(batch, pixel, new Rectangle(segStart, iy, segEnd - segStart, thickness), color, gravity);
                    }
                }
            }
            else if (Math.Abs(x1 - x2) < 0.5f)
            {
                int ix = (int)Math.Round(x1);
                if (ix < viewL - thickness || ix > viewR + thickness) return;
                int start = Math.Max((int)Math.Round(Math.Min(y1, y2)), viewT - step);
                int end = Math.Min((int)Math.Round(Math.Max(y1, y2)), viewB + step);
                int aligned = start - ((start % step + step) % step);
                for (int wy = aligned; wy < end; wy += step)
                {
                    int segStart = Math.Max(wy, start);
                    int segEnd = Math.Min(wy + dashLen, end);
                    if (segEnd > segStart)
                    {
                        DrawWorldFilledRect(batch, pixel, new Rectangle(ix, segStart, thickness, segEnd - segStart), color, gravity);
                    }
                }
            }
            else
            {
                float dx = x2 - x1;
                float dy = y2 - y1;
                float totalLen = (float)Math.Sqrt(dx * dx + dy * dy);
                if (totalLen < 1f) return;
                float ux = dx / totalLen;
                float uy = dy / totalLen;
                for (float d = 0f; d < totalLen; d += step)
                {
                    float dEnd = Math.Min(d + dashLen, totalLen);
                    Vector2 p1 = WorldToScreen(x1 + ux * d, y1 + uy * d, gravity);
                    Vector2 p2 = WorldToScreen(x1 + ux * dEnd, y1 + uy * dEnd, gravity);
                    Vector2 seg = p2 - p1;
                    float segLen = seg.Length();
                    if (segLen < 0.5f) continue;
                    float angle = (float)Math.Atan2(seg.Y, seg.X);
                    batch.Draw(pixel, p1, new Rectangle(0, 0, 1, 1), color, angle, new Vector2(0f, 0.5f), new Vector2(segLen, thickness), SpriteEffects.None, 0f);
                }
            }
        }

        private static void DrawWorldDashedRect(SpriteBatch batch, Texture2D pixel, Rectangle worldRect, Color color, int thickness, int dashLen, int gapLen, float gravity)
        {
            int step = dashLen + gapLen;
            int viewL;
            int viewT;
            int viewR;
            int viewB;
            GetVisibleWorldBounds(128, out viewL, out viewT, out viewR, out viewB);

            int hxStart = Math.Max(worldRect.Left, viewL - step);
            int hxEnd = Math.Min(worldRect.Right, viewR + step);
            if (hxEnd > hxStart)
            {
                int first = worldRect.Left + ((hxStart - worldRect.Left) / step) * step;
                if (first < worldRect.Left) first = worldRect.Left;
                bool topVis = worldRect.Top >= viewT && worldRect.Top <= viewB;
                bool botVis = worldRect.Bottom >= viewT && worldRect.Bottom <= viewB;
                if (topVis || botVis)
                {
                    for (int x = first; x < hxEnd; x += step)
                    {
                        int len = Math.Min(dashLen, worldRect.Right - x);
                        if (len <= 0) break;
                        if (topVis) DrawWorldFilledRect(batch, pixel, new Rectangle(x, worldRect.Top, len, thickness), color, gravity);
                        if (botVis) DrawWorldFilledRect(batch, pixel, new Rectangle(x, worldRect.Bottom - thickness, len, thickness), color, gravity);
                    }
                }
            }

            int vyStart = Math.Max(worldRect.Top, viewT - step);
            int vyEnd = Math.Min(worldRect.Bottom, viewB + step);
            if (vyEnd > vyStart)
            {
                int first = worldRect.Top + ((vyStart - worldRect.Top) / step) * step;
                if (first < worldRect.Top) first = worldRect.Top;
                bool leftVis = worldRect.Left >= viewL && worldRect.Left <= viewR;
                bool rightVis = worldRect.Right >= viewL && worldRect.Right <= viewR;
                if (leftVis || rightVis)
                {
                    for (int y = first; y < vyEnd; y += step)
                    {
                        int len = Math.Min(dashLen, worldRect.Bottom - y);
                        if (len <= 0) break;
                        if (leftVis) DrawWorldFilledRect(batch, pixel, new Rectangle(worldRect.Left, y, thickness, len), color, gravity);
                        if (rightVis) DrawWorldFilledRect(batch, pixel, new Rectangle(worldRect.Right - thickness, y, thickness, len), color, gravity);
                    }
                }
            }
        }

        private static void DrawWorldEdgeLabels(SpriteBatch batch, DynamicSpriteFont font, Rectangle worldRect, string label, Color color, float gravity, float yOffset, float scale)
        {
            int viewL;
            int viewT;
            int viewR;
            int viewB;
            GetVisibleWorldBounds(64, out viewL, out viewT, out viewR, out viewB);

            Vector2 sz = font.MeasureString(label) * scale;
            float clampedX = Math.Max(worldRect.Left + 8f, Math.Min(worldRect.Right - sz.X - 8f, (viewL + viewR) * 0.5f - sz.X * 0.5f));
            float clampedY = Math.Max(worldRect.Top + 8f, Math.Min(worldRect.Bottom - sz.Y - 8f, (viewT + viewB) * 0.5f));

            if (worldRect.Top >= viewT && worldRect.Top <= viewB && worldRect.Right >= viewL && worldRect.Left <= viewR)
            {
                Vector2 p = WorldToScreen(clampedX, worldRect.Top + yOffset, gravity);
                DrawText(batch, font, label, p.X, p.Y, color, scale);
            }
            if (worldRect.Bottom >= viewT && worldRect.Bottom <= viewB && worldRect.Right >= viewL && worldRect.Left <= viewR)
            {
                Vector2 p = WorldToScreen(clampedX, worldRect.Bottom - sz.Y - 4f - yOffset, gravity);
                DrawText(batch, font, label, p.X, p.Y, color, scale);
            }
            if (worldRect.Left >= viewL && worldRect.Left <= viewR && worldRect.Bottom >= viewT && worldRect.Top <= viewB)
            {
                Vector2 p = WorldToScreen(worldRect.Left + 8f, clampedY + yOffset, gravity);
                DrawText(batch, font, label, p.X, p.Y, color, scale);
            }
            if (worldRect.Right >= viewL && worldRect.Right <= viewR && worldRect.Bottom >= viewT && worldRect.Top <= viewB)
            {
                Vector2 p = WorldToScreen(worldRect.Right - sz.X - 8f, clampedY + yOffset, gravity);
                DrawText(batch, font, label, p.X, p.Y, color, scale);
            }
        }

        private static void DrawToggleBtn(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, F5Rect rect, string text, bool active, Color activeColor)
        {
            Color bg = active ? UiTheme.Premul((int)(activeColor.R * 0.24f), (int)(activeColor.G * 0.24f), (int)(activeColor.B * 0.24f), 236) : BtnIdleBg;
            Color border = active ? activeColor * 0.92f : BtnIdleBorder;
            Color txt = active ? activeColor : BtnIdleText;
            UiTheme.DrawGlassPanel(batch, pixel, rect, bg, border, topAccent: false, chamfered: true);
            if (active)
            {
                UiTheme.Fill(batch, pixel, rect.X + 1f, rect.Y + 3f, 2f, Math.Max(4f, rect.Height - 6f), activeColor);
            }
            Vector2 sz = font.MeasureString(text) * 0.64f;
            DrawText(batch, font, text, rect.X + (rect.Width - sz.X) * 0.5f, rect.Y + (rect.Height - sz.Y) * 0.5f + 1f, txt, 0.64f);
        }

        private static void DrawBorderRect(SpriteBatch batch, Texture2D pixel, Rectangle r, Color color, int t)
        {
            batch.Draw(pixel, new Rectangle(r.X, r.Y, r.Width, t), color);
            batch.Draw(pixel, new Rectangle(r.X, r.Bottom - t, r.Width, t), color);
            batch.Draw(pixel, new Rectangle(r.X, r.Y, t, r.Height), color);
            batch.Draw(pixel, new Rectangle(r.Right - t, r.Y, t, r.Height), color);
        }

        private static void DrawText(SpriteBatch batch, DynamicSpriteFont font, string text, float x, float y, Color color, float scale)
        {
            if (string.IsNullOrEmpty(text)) return;
            Utils.DrawBorderStringFourWay(batch, font, text, x, y, color, Color.Black, Vector2.Zero, scale);
        }

        private static void DrawRightText(SpriteBatch batch, DynamicSpriteFont font, string text, float rightX, float y, Color color, float scale)
        {
            if (string.IsNullOrEmpty(text)) return;
            Vector2 sz = font.MeasureString(text) * scale;
            Utils.DrawBorderStringFourWay(batch, font, text, rightX - sz.X, y, color, Color.Black, Vector2.Zero, scale);
        }

        private static Vector2 ScreenSize()
        {
            if (Main.graphics != null && Main.graphics.GraphicsDevice != null)
            {
                Viewport vp = Main.graphics.GraphicsDevice.Viewport;
                if (vp.Width > 0 && vp.Height > 0) return new Vector2(vp.Width, vp.Height);
            }
            return new Vector2(Main.screenWidth, Main.screenHeight);
        }
    }

    // Compact floating Mob Farm Efficiency & Dropped-Item Cap Warning HUD
    internal sealed class FarmStatsHud
    {
        private const float PanelWidth = 356f;
        private const float PadX = 10f;
        private const float ScreenMargin = 8f;

        private static readonly Color WindowTint = new Color(18, 26, 48, 218);
        private static readonly Color TitleColor = new Color(130, 232, 255);
        private static readonly Color HintColor = new Color(165, 182, 210);
        private static readonly Color DividerColor = new Color(95, 130, 185, 140);
        private static readonly Color KillColor = new Color(136, 238, 170);
        private static readonly Color CoinColor = new Color(255, 220, 102);
        private static readonly Color RareColor = new Color(255, 152, 236);
        private static readonly Color WarnAmber = new Color(255, 198, 88);
        private static readonly Color WarnRed = new Color(255, 92, 92);

        private const float RareDropRateThreshold = 0.05f;

        private struct RareDropRecord
        {
            public string Name;
            public float DropRate;
            public DateTime TimeUtc;
        }

        // Lazy, time-sliced cache built from Terraria's native Main.ItemDropsDB
        private static int dropCacheNpcCursor = -66;
        private static bool dropCacheReady;
        private static readonly Dictionary<int, float> itemMaxDropRate = new Dictionary<int, float>(512);
        private static readonly Dictionary<int, float> itemMinDropRate = new Dictionary<int, float>(512);

        private readonly HostWeaponStats host;
        private readonly bool[] prevNpcActive = new bool[Main.maxNPCs];
        private readonly bool[] prevNpcHostile = new bool[Main.maxNPCs];
        private readonly int[] prevNpcLife = new int[Main.maxNPCs];
        private readonly string[] prevNpcName = new string[Main.maxNPCs];
        private readonly int[] prevNpcBannerId = new int[Main.maxNPCs];
        private readonly Dictionary<string, int> killsByMob = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> mobBannerIds = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<int, int> sessionKillsByBanner = new Dictionary<int, int>(32);
        private int[] sessionBannerKillBaseline;
        private readonly List<KeyValuePair<string, int>> sortedMobKills = new List<KeyValuePair<string, int>>(32);
        private readonly HashSet<int> ownedBannerItems = new HashSet<int>();
        private readonly List<MissingBannerEntry> rawMissingBanners = new List<MissingBannerEntry>(16);
        private MissingBannerSummary cachedBannerSummary;
        private uint lastBannerScanTick;
        private bool showMobBreakdown = true;
        private readonly Queue<DateTime> recentKillTimes = new Queue<DateTime>(128);
        private readonly List<RareDropRecord> recentRareDrops = new List<RareDropRecord>(8);
        private readonly int[] seenItemTypes = new int[Main.maxItems];
        private readonly int[] seenItemSpawnTicks = new int[Main.maxItems];
        private readonly bool[] seenItemWasRare = new bool[Main.maxItems];
        private readonly Dictionary<int, int> prevOwnedCounts = new Dictionary<int, int>(64);
        private readonly Dictionary<int, int> curOwnedCounts = new Dictionary<int, int>(64);
        private readonly Dictionary<int, int> pendingGroundRarePickups = new Dictionary<int, int>(16);
        private readonly Dictionary<int, DateTime> pendingGroundRareTimeUtc = new Dictionary<int, DateTime>(16);

        private bool trackingInitialized;
        private int trackedWorldId = int.MinValue;
        private DateTime sessionStartUtc = DateTime.UtcNow;
        private int sessionKills;
        private long sessionCoinsCopper;
        private long prevInventoryCoinsCopper = -1;
        private int sessionRareCount;
        private int liveActiveItems;
        private long liveGroundCoinsCopper;
        private uint lastSampleTick;

        private bool collapsed;
        private bool dragging;
        private Vector2 dragOffset;
        private bool leftTail;
        private bool prevLeftDown;
        private bool prevMiddleDown;

        private F5Rect titleBarRect;
        private F5Rect resetBtnRect;
        private F5Rect detailBtnRect;

        internal bool Visible { get; private set; }
        internal bool IsDragging { get { return dragging; } }
        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }
        internal F5Rect Bounds { get; private set; }

        internal FarmStatsHud(HostWeaponStats host)
        {
            this.host = host;
        }

        internal void Clear()
        {
            Visible = false;
            OwnsPointer = false;
            ConsumeLeft = false;
            dragging = false;
            leftTail = false;
            prevLeftDown = false;
            Bounds = default(F5Rect);
            trackingInitialized = false;
            prevInventoryCoinsCopper = -1;
            cachedBannerSummary = null;
            lastBannerScanTick = 0;
        }

        private void ResetSession()
        {
            sessionStartUtc = DateTime.UtcNow;
            sessionKills = 0;
            sessionCoinsCopper = 0;
            sessionRareCount = 0;
            recentKillTimes.Clear();
            recentRareDrops.Clear();
            killsByMob.Clear();
            mobBannerIds.Clear();
            sessionKillsByBanner.Clear();
            BannerCoverageObserver.CaptureKillCountBaseline(ref sessionBannerKillBaseline);
            sortedMobKills.Clear();
            cachedBannerSummary = null;
            lastBannerScanTick = 0;
            Array.Clear(prevNpcBannerId, 0, prevNpcBannerId.Length);
            pendingGroundRarePickups.Clear();
            pendingGroundRareTimeUtc.Clear();
            Array.Clear(seenItemWasRare, 0, seenItemWasRare.Length);
            Player player = Main.LocalPlayer;
            prevInventoryCoinsCopper = (player != null && player.active) ? ComputeInventoryCoinsCopper(player) : -1;
            prevOwnedCounts.Clear();
            if (player != null && player.active)
            {
                CollectOwnedItemCounts(player, prevOwnedCounts);
            }
        }

        internal void UpdateInteraction(bool allowInput)
        {
            if (!Visible || !allowInput || Main.hideUI || Main.mapFullscreen || Main.gameMenu || Main.dedServ)
            {
                dragging = false;
                leftTail = false;
                OwnsPointer = false;
                ConsumeLeft = false;
                prevLeftDown = false;
                prevMiddleDown = Mouse.GetState().MiddleButton == ButtonState.Pressed;
                return;
            }

            Matrix uiMatrix = Main.UIScaleMatrix;
            if (uiMatrix.M11 <= 0f || uiMatrix.M22 <= 0f)
            {
                OwnsPointer = false;
                ConsumeLeft = false;
                return;
            }

            MouseState ms = Mouse.GetState();
            KeyboardState ks = Keyboard.GetState();
            float mx = ms.X / uiMatrix.M11;
            float my = ms.Y / uiMatrix.M22;
            bool leftDown = ms.LeftButton == ButtonState.Pressed;
            bool leftPressed = leftDown && !prevLeftDown;
            bool middleDown = ms.MiddleButton == ButtonState.Pressed;
            bool middleJustPressed = middleDown && !prevMiddleDown;
            prevMiddleDown = middleDown;
            bool altDown = ks.IsKeyDown(Keys.LeftAlt) || ks.IsKeyDown(Keys.RightAlt);
            bool dragHold = middleDown || (altDown && leftDown);
            bool dragStart = middleJustPressed || (altDown && leftPressed);
            bool inside = Bounds.Contains(mx, my);

            Vector2 screen = GetScreenSize();
            float uiW = screen.X / uiMatrix.M11;
            float uiH = screen.Y / uiMatrix.M22;

            bool clickedControl = false;
            if (!dragging)
            {
                if (inside && dragStart)
                {
                    dragging = true;
                    dragOffset = new Vector2(mx - Bounds.X, my - Bounds.Y);
                }
                else if (inside && !altDown && leftPressed)
                {
                    if (!collapsed && resetBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        ResetSession();
                    }
                    else if (!collapsed && detailBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        showMobBreakdown = !showMobBreakdown;
                    }
                    else if (titleBarRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        collapsed = !collapsed;
                    }
                }
            }
            else
            {
                if (!dragHold)
                {
                    dragging = false;
                    host.SaveFarmStatsPosition(new WindowPosition((int)Math.Round(Bounds.X), (int)Math.Round(Bounds.Y)));
                }
                else
                {
                    float nx = Math.Max(ScreenMargin, Math.Min(uiW - Bounds.Width - ScreenMargin, mx - dragOffset.X));
                    float ny = Math.Max(ScreenMargin, Math.Min(uiH - Bounds.Height - ScreenMargin, my - dragOffset.Y));
                    host.SetDraftFarmStatsPosition(new WindowPosition((int)Math.Round(nx), (int)Math.Round(ny)));
                }
            }

            if (!leftDown) leftTail = false;
            else if (clickedControl || dragging) leftTail = true;

            bool overInteractive = inside && !altDown && (titleBarRect.Contains(mx, my) || (!collapsed && (resetBtnRect.Contains(mx, my) || detailBtnRect.Contains(mx, my))));
            ConsumeLeft = leftTail || clickedControl || (dragging && leftDown) || (overInteractive && leftDown && !altDown);
            OwnsPointer = dragging || leftTail || clickedControl || overInteractive;
            prevLeftDown = leftDown;
        }

        private void SampleFarmMetrics(Player player)
        {
            uint nowTick = Main.GameUpdateCount;
            if (nowTick == lastSampleTick) return;
            lastSampleTick = nowTick;

            if (trackedWorldId != Main.worldID)
            {
                trackedWorldId = Main.worldID;
                trackingInitialized = false;
                ResetSession();
            }

            DateTime nowUtc = DateTime.UtcNow;
            StepDropRateCache();

            // 1. Track hostile NPC kills (active -> inactive with life <= 0)
            bool killRecordedThisTick = false;
            if (Main.npc != null)
            {
                int limit = Math.Min(Main.maxNPCs, Main.npc.Length);
                for (int i = 0; i < limit; i++)
                {
                    NPC npc = Main.npc[i];
                    bool act = npc != null && npc.active;
                    bool hostile = act && !npc.friendly && !npc.townNPC && !npc.CountsAsACritter &&
                        npc.type != NPCID.TargetDummy && npc.type != NPCID.WindyBalloon &&
                        npc.npcSlots > 0f && !(npc.dontTakeDamage && npc.immortal);
                    int life = npc != null ? npc.life : 0;

                    if (trackingInitialized && prevNpcActive[i] && prevNpcHostile[i])
                    {
                        if (!act && (life <= 0 || prevNpcLife[i] <= 0))
                        {
                            sessionKills++;
                            killRecordedThisTick = true;
                            recentKillTimes.Enqueue(nowUtc);
                            string killedName = string.IsNullOrEmpty(prevNpcName[i]) ? "未知敌怪" : prevNpcName[i];
                            int prevCnt;
                            killsByMob.TryGetValue(killedName, out prevCnt);
                            killsByMob[killedName] = prevCnt + 1;
                            if (prevNpcBannerId[i] > 0 && !mobBannerIds.ContainsKey(killedName))
                            {
                                mobBannerIds[killedName] = prevNpcBannerId[i];
                            }
                        }
                    }

                    prevNpcActive[i] = act;
                    prevNpcHostile[i] = hostile;
                    prevNpcLife[i] = life;
                    prevNpcName[i] = hostile ? (string.IsNullOrEmpty(npc.GivenOrTypeName) ? "敌怪" : npc.GivenOrTypeName) : null;
                    int liveBannerId;
                    prevNpcBannerId[i] = (hostile && BannerCoverageObserver.TryResolveBannerId(npc, out liveBannerId)) ? liveBannerId : 0;
                }
            }

            while (recentKillTimes.Count > 0 && (nowUtc - recentKillTimes.Peek()).TotalSeconds > 60.0)
            {
                recentKillTimes.Dequeue();
            }

            // 2. Track positive coin income in player inventory
            long curInvCoins = ComputeInventoryCoinsCopper(player);
            if (prevInventoryCoinsCopper >= 0 && curInvCoins > prevInventoryCoinsCopper)
            {
                long delta = curInvCoins - prevInventoryCoinsCopper;
                // Ignore massive single-tick chest withdrawals (> 50 platinum)
                if (delta <= 50000000L)
                {
                    sessionCoinsCopper += delta;
                }
            }
            prevInventoryCoinsCopper = curInvCoins;

            // 3. Scan active dropped items on ground (cap = Main.maxItems = 400) + ground coins + ground rare drops
            int activeCount = 0;
            long groundCoins = 0;
            if (Main.item != null)
            {
                int limit = Math.Min(Main.maxItems, Main.item.Length);
                for (int i = 0; i < limit; i++)
                {
                    WorldItem drop = Main.item[i];
                    if (drop == null || !drop.active || drop.inner == null || drop.inner.IsAir || drop.inner.stack <= 0)
                    {
                        if (seenItemWasRare[i] && seenItemTypes[i] > 0)
                        {
                            int prevTp = seenItemTypes[i];
                            int pend;
                            pendingGroundRarePickups.TryGetValue(prevTp, out pend);
                            pendingGroundRarePickups[prevTp] = pend + 1;
                            pendingGroundRareTimeUtc[prevTp] = nowUtc;
                        }
                        seenItemTypes[i] = 0;
                        seenItemSpawnTicks[i] = -1;
                        seenItemWasRare[i] = false;
                        continue;
                    }

                    activeCount++;
                    Item inner = drop.inner;
                    int tp = inner.type;
                    if (tp == ItemID.CopperCoin) groundCoins += inner.stack;
                    else if (tp == ItemID.SilverCoin) groundCoins += inner.stack * 100L;
                    else if (tp == ItemID.GoldCoin) groundCoins += inner.stack * 10000L;
                    else if (tp == ItemID.PlatinumCoin) groundCoins += inner.stack * 1000000L;
                    else if (trackingInitialized)
                    {
                        bool isNewSlot = seenItemTypes[i] != tp || drop.timeSinceItemSpawned < seenItemSpawnTicks[i];
                        if (isNewSlot)
                        {
                            if (seenItemWasRare[i] && seenItemTypes[i] > 0)
                            {
                                int prevTp = seenItemTypes[i];
                                int pend;
                                pendingGroundRarePickups.TryGetValue(prevTp, out pend);
                                pendingGroundRarePickups[prevTp] = pend + 1;
                                pendingGroundRareTimeUtc[prevTp] = nowUtc;
                            }
                            seenItemWasRare[i] = false;

                            float dropRate;
                            if (drop.timeSinceItemSpawned <= 15 && TryGetLowDropRateById(tp, out dropRate))
                            {
                                seenItemWasRare[i] = true;
                                string nm = string.IsNullOrEmpty(inner.Name) ? Lang.GetItemNameValue(tp) : inner.Name;
                                RecordRareDrop(tp, nm, dropRate, 1, nowUtc);
                            }
                        }
                    }

                    seenItemTypes[i] = tp;
                    seenItemSpawnTicks[i] = drop.timeSinceItemSpawned;
                }
            }

            // 4. Also catch instant-pickup rare drops via inventory + Void Bag + cursor delta
            // (In AFK farms, items often get picked up on the same tick before DrawUi sees them on Main.item[])
            curOwnedCounts.Clear();
            CollectOwnedItemCounts(player, curOwnedCounts);
            if (trackingInitialized && player.chest == -1)
            {
                foreach (KeyValuePair<int, int> kv in curOwnedCounts)
                {
                    int tp = kv.Key;
                    int prevCnt;
                    prevOwnedCounts.TryGetValue(tp, out prevCnt);
                    int added = kv.Value - prevCnt;
                    if (added <= 0) continue;

                    // Deduplicate items already recorded while sitting on the ground
                    int pend;
                    if (pendingGroundRarePickups.TryGetValue(tp, out pend) && pend > 0)
                    {
                        DateTime pendTime;
                        bool fresh = pendingGroundRareTimeUtc.TryGetValue(tp, out pendTime) && (nowUtc - pendTime).TotalSeconds <= 3.0;
                        if (fresh)
                        {
                            int consume = Math.Min(added, pend);
                            added -= consume;
                            pend -= consume;
                            if (pend <= 0)
                            {
                                pendingGroundRarePickups.Remove(tp);
                                pendingGroundRareTimeUtc.Remove(tp);
                            }
                            else
                            {
                                pendingGroundRarePickups[tp] = pend;
                            }
                        }
                        else
                        {
                            pendingGroundRarePickups.Remove(tp);
                            pendingGroundRareTimeUtc.Remove(tp);
                        }
                    }

                    if (added <= 0) continue;

                    float dropRate;
                    if (TryGetLowDropRateById(tp, out dropRate))
                    {
                        string nm = Lang.GetItemNameValue(tp);
                        RecordRareDrop(tp, nm, dropRate, added, nowUtc);
                    }
                }
            }

            prevOwnedCounts.Clear();
            foreach (KeyValuePair<int, int> kv in curOwnedCounts)
            {
                prevOwnedCounts[kv.Key] = kv.Value;
            }

            liveActiveItems = activeCount;
            liveGroundCoinsCopper = groundCoins;
            trackingInitialized = true;

            BannerCoverageObserver.AccumulateKillDeltas(ref sessionBannerKillBaseline, sessionKillsByBanner);
            BannerCoverageObserver.SampleRollingRecentKills();

            if (cachedBannerSummary == null || killRecordedThisTick || nowTick - lastBannerScanTick >= 15u)
            {
                lastBannerScanTick = nowTick;
                cachedBannerSummary = BannerCoverageObserver.EvaluateRecentKillMissingBanners(
                    player,
                    sessionKillsByBanner,
                    ownedBannerItems,
                    rawMissingBanners);
            }
        }

        internal void DrawUi(SpriteBatch batch)
        {
            if (batch == null || host == null || !host.FarmStatsEnabled ||
                Main.hideUI || Main.mapFullscreen || Main.gameMenu || Main.dedServ)
            {
                Visible = false;
                return;
            }

            Player player = Main.LocalPlayer;
            if (player == null || !player.active)
            {
                Visible = false;
                return;
            }

            SampleFarmMetrics(player);

            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            Texture2D skin = TextureAssets.InventoryBack != null ? TextureAssets.InventoryBack.Value : null;
            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            if (pixel == null || skin == null || font == null)
            {
                Visible = false;
                return;
            }

            Matrix uiMatrix = Main.UIScaleMatrix;
            if (uiMatrix.M11 <= 0f || uiMatrix.M22 <= 0f)
            {
                Visible = false;
                return;
            }

            Vector2 screen = GetScreenSize();
            float uiW = screen.X / uiMatrix.M11;
            float uiH = screen.Y / uiMatrix.M22;

            sortedMobKills.Clear();
            if (!collapsed && showMobBreakdown && killsByMob.Count > 0)
            {
                foreach (KeyValuePair<string, int> kv in killsByMob)
                {
                    sortedMobKills.Add(kv);
                }
                sortedMobKills.Sort((a, b) =>
                {
                    int cmp = b.Value.CompareTo(a.Value);
                    return cmp != 0 ? cmp : string.CompareOrdinal(a.Key, b.Key);
                });
            }
            int displayMobCount = Math.Min(sortedMobKills.Count, 10);
            int breakdownRows = displayMobCount > 0 ? ((displayMobCount + 1) / 2) : 0;
            bool hasOverflowMobs = sortedMobKills.Count > displayMobCount;
            Color bannerLineColor = WarnAmber;
            string missingBannerLine = !collapsed
                ? BannerCoverageObserver.FormatCompactMissingLine(cachedBannerSummary, font, 0.58f, PanelWidth - PadX * 2f, out bannerLineColor, sessionKills > 0, showIdleWhenEmpty: true)
                : null;
            float bannerExtraH = !string.IsNullOrEmpty(missingBannerLine) ? 17f : 0f;
            float breakdownExtraH = breakdownRows > 0 ? (8f + breakdownRows * 16f + (hasOverflowMobs ? 15f : 0f)) : 0f;
            float panelH = collapsed ? 26f : (132f + bannerExtraH + breakdownExtraH);
            WindowPosition saved = host.CurrentFarmStatsPosition;
            float x = saved != null ? saved.X : (uiW - PanelWidth - 20f);
            float y = saved != null ? saved.Y : 240f;
            x = Math.Max(ScreenMargin, Math.Min(Math.Max(ScreenMargin, uiW - PanelWidth - ScreenMargin), x));
            y = Math.Max(ScreenMargin, Math.Min(Math.Max(ScreenMargin, uiH - panelH - ScreenMargin), y));

            Bounds = new F5Rect(x, y, PanelWidth, panelH);
            Visible = true;

            UiSurface.Panel(batch, pixel, Bounds, skin, WindowTint, true);

            TimeSpan elapsed = DateTime.UtcNow - sessionStartUtc;
            double elapsedSec = Math.Max(1.0, elapsed.TotalSeconds);
            string timerText = ((int)elapsed.TotalHours).ToString("00", CultureInfo.InvariantCulture) + ":" +
                elapsed.Minutes.ToString("00", CultureInfo.InvariantCulture) + ":" +
                elapsed.Seconds.ToString("00", CultureInfo.InvariantCulture);

            // Header bar
            titleBarRect = new F5Rect(x, y, PanelWidth, 24f);
            string title = (collapsed ? "[+] " : "[-] ") + "刷怪场效率";
            Utils.DrawBorderStringFourWay(batch, font, title, x + PadX, y + 5f, TitleColor, Color.Black, Vector2.Zero, 0.70f);

            if (!collapsed)
            {
                resetBtnRect = new F5Rect(x + PanelWidth - PadX - 42f, y + 4f, 42f, 17f);
                Rectangle rr = new Rectangle((int)resetBtnRect.X, (int)resetBtnRect.Y, (int)resetBtnRect.Width, (int)resetBtnRect.Height);
                batch.Draw(pixel, rr, new Color(46, 60, 96, 220));
                DrawBorder(batch, pixel, rr, new Color(115, 148, 200, 190), 1);
                Vector2 rsz = font.MeasureString("重置") * 0.56f;
                Utils.DrawBorderStringFourWay(batch, font, "重置", rr.X + (rr.Width - rsz.X) * 0.5f, rr.Y + (rr.Height - rsz.Y) * 0.5f + 1f, new Color(210, 226, 250), Color.Black, Vector2.Zero, 0.56f);

                detailBtnRect = new F5Rect(resetBtnRect.X - 46f, y + 4f, 42f, 17f);
                Rectangle dr = new Rectangle((int)detailBtnRect.X, (int)detailBtnRect.Y, (int)detailBtnRect.Width, (int)detailBtnRect.Height);
                Color dBg = showMobBreakdown ? new Color(36, 78, 66, 225) : new Color(46, 60, 96, 220);
                Color dBd = showMobBreakdown ? KillColor : new Color(115, 148, 200, 190);
                Color dTx = showMobBreakdown ? KillColor : new Color(210, 226, 250);
                batch.Draw(pixel, dr, dBg);
                DrawBorder(batch, pixel, dr, dBd, 1);
                Vector2 dsz = font.MeasureString("明细") * 0.56f;
                Utils.DrawBorderStringFourWay(batch, font, "明细", dr.X + (dr.Width - dsz.X) * 0.5f, dr.Y + (dr.Height - dsz.Y) * 0.5f + 1f, dTx, Color.Black, Vector2.Zero, 0.56f);

                Vector2 tsz = font.MeasureString(timerText) * 0.62f;
                Utils.DrawBorderStringFourWay(batch, font, timerText, detailBtnRect.X - tsz.X - 8f, y + 6f, HintColor, Color.Black, Vector2.Zero, 0.62f);
            }
            else
            {
                resetBtnRect = default(F5Rect);
                detailBtnRect = default(F5Rect);
                string mini = "掉落 " + liveActiveItems.ToString(CultureInfo.InvariantCulture) + "/" + Main.maxItems.ToString(CultureInfo.InvariantCulture);
                Color mc = liveActiveItems >= 350 ? WarnRed : (liveActiveItems >= 280 ? WarnAmber : HintColor);
                Vector2 msz = font.MeasureString(mini) * 0.62f;
                Utils.DrawBorderStringFourWay(batch, font, mini, x + PanelWidth - PadX - msz.X, y + 6f, mc, Color.Black, Vector2.Zero, 0.62f);
                return;
            }

            float curY = y + 25f;
            batch.Draw(pixel, new Rectangle((int)(x + PadX), (int)curY, (int)(PanelWidth - PadX * 2f), 1), DividerColor);
            curY += 5f;

            // Row 1: Kills & Rate
            int killsPerMinNow = recentKillTimes.Count;
            int killsPerHourAvg = (int)Math.Round(sessionKills * 3600.0 / elapsedSec);
            string killLine = "击杀: " + sessionKills.ToString(CultureInfo.InvariantCulture) + "只 · 近1分 " +
                killsPerMinNow.ToString(CultureInfo.InvariantCulture) + "/分 · 均 " +
                killsPerHourAvg.ToString(CultureInfo.InvariantCulture) + "/时";
            Utils.DrawBorderStringFourWay(batch, font, killLine, x + PadX, curY, KillColor, Color.Black, Vector2.Zero, 0.62f);
            curY += 18f;

            // Row 1b: Live Vanilla Spawn Rate & Max Spawns Diagnostics
            Color srColor;
            string spawnDiagLine = BuildSpawnRateDiagLine(player, out srColor);
            Utils.DrawBorderStringFourWay(batch, font, spawnDiagLine, x + PadX, curY, srColor, Color.Black, Vector2.Zero, 0.58f);
            curY += 18f;

            // Row 2: Coins Earned & Rate
            long coinsPerHour = (long)Math.Round(sessionCoinsCopper * 3600.0 / elapsedSec);
            string coinLine = "收益: " + FormatCoins(sessionCoinsCopper) + " (均 " + FormatCoins(coinsPerHour) + "/时)";
            Utils.DrawBorderStringFourWay(batch, font, coinLine, x + PadX, curY, CoinColor, Color.Black, Vector2.Zero, 0.62f);
            curY += 18f;

            // Row 3: Active Dropped Items Cap Warning + Ground Coins
            string capTag;
            Color capColor;
            if (liveActiveItems >= 350)
            {
                bool pulse = ((Main.GameUpdateCount / 15u) & 1u) == 0u;
                capTag = "⚠ 快满上限!";
                capColor = pulse ? WarnRed : new Color(255, 195, 110);
            }
            else if (liveActiveItems >= 280)
            {
                capTag = "偏高";
                capColor = WarnAmber;
            }
            else
            {
                capTag = "正常";
                capColor = new Color(138, 224, 245);
            }
            string dropLine = "地面掉落: " + liveActiveItems.ToString(CultureInfo.InvariantCulture) + "/" +
                Main.maxItems.ToString(CultureInfo.InvariantCulture) + " (" + capTag + ") · 地上钱 " + FormatCoins(liveGroundCoinsCopper);
            Utils.DrawBorderStringFourWay(batch, font, dropLine, x + PadX, curY, capColor, Color.Black, Vector2.Zero, 0.61f);
            curY += 18f;

            // Row 4: Rare Drops (based on native Main.ItemDropsDB drop rate <= 5%)
            string rareLine;
            Color rc;
            if (recentRareDrops.Count > 0)
            {
                float maxTextW = PanelWidth - PadX * 2f;
                string prefix = "稀有(" + sessionRareCount.ToString(CultureInfo.InvariantCulture) + "): ";
                DateTime nowUtc = DateTime.UtcNow;
                string built = prefix;
                for (int i = 0; i < recentRareDrops.Count; i++)
                {
                    int mins = (int)Math.Floor((nowUtc - recentRareDrops[i].TimeUtc).TotalMinutes);
                    string ago = mins <= 0 ? "刚刚" : (mins.ToString(CultureInfo.InvariantCulture) + "分前");
                    string entry = recentRareDrops[i].Name + "(" + FormatDropRate(recentRareDrops[i].DropRate) + "·" + ago + ")";
                    string candidate = i == 0 ? (built + entry) : (built + " · " + entry);
                    if (i > 0 && font.MeasureString(candidate).X * 0.58f > maxTextW)
                    {
                        break;
                    }
                    built = candidate;
                }
                rareLine = built;
                rc = RareColor;
            }
            else
            {
                rareLine = dropCacheReady
                    ? "稀有掉落: 暂无 (原版掉落率≤5%自动记录)"
                    : "稀有掉落: 正在读取原版掉落率表...";
                rc = HintColor;
            }
            Utils.DrawBorderStringFourWay(batch, font, rareLine, x + PadX, curY, rc, Color.Black, Vector2.Zero, 0.58f);
            curY += 16f;

            // Row 5: Missing Banner Coverage Alert (only shown when uncovered mobs exist or farm has active coverage)
            if (!string.IsNullOrEmpty(missingBannerLine))
            {
                Utils.DrawBorderStringFourWay(batch, font, missingBannerLine, x + PadX, curY, bannerLineColor, Color.Black, Vector2.Zero, 0.58f);
                curY += 17f;
            }

            // Optional per-enemy kill breakdown (2 columns, sorted by kill count descending)
            if (breakdownRows > 0)
            {
                curY += 2f;
                batch.Draw(pixel, new Rectangle((int)(x + PadX), (int)curY, (int)(PanelWidth - PadX * 2f), 1), new Rectangle(0, 0, 1, 1), DividerColor);
                curY += 5f;
                float colW = (PanelWidth - PadX * 2f) * 0.5f;
                for (int i = 0; i < displayMobCount; i++)
                {
                    KeyValuePair<string, int> kv = sortedMobKills[i];
                    int row = i / 2;
                    int col = i % 2;
                    int pct = sessionKills > 0 ? (int)Math.Round(kv.Value * 100.0 / sessionKills) : 0;

                    int mobBannerId;
                    string bannerTag = string.Empty;
                    Color rowCol = new Color(214, 232, 248);
                    if (mobBannerIds.TryGetValue(kv.Key, out mobBannerId) && mobBannerId > 0)
                    {
                        int bannerKills;
                        sessionKillsByBanner.TryGetValue(mobBannerId, out bannerKills);
                        int effectiveKills = Math.Max(bannerKills, kv.Value);
                        int needed = BannerCoverageObserver.GetKillsNeededForBanner(mobBannerId);
                        if (WeaponStatsCalculator.ShouldAlertMissingBanner(effectiveKills, needed, BannerCoverageObserver.IsBannerCovered(player, mobBannerId)))
                        {
                            MissingBannerAvailability avail = BannerCoverageObserver.GetBannerAvailability(mobBannerId, ownedBannerItems);
                            if (avail == MissingBannerAvailability.InBag)
                            {
                                bannerTag = "[包]";
                                rowCol = new Color(255, 224, 112);
                            }
                            else if (avail == MissingBannerAvailability.Claimable)
                            {
                                bannerTag = "[领]";
                                rowCol = new Color(255, 224, 112);
                            }
                            else
                            {
                                bannerTag = "[漏旗]";
                                rowCol = WarnAmber;
                            }
                        }
                    }

                    string statsSuffix = " ×" + kv.Value.ToString(CultureInfo.InvariantCulture) + " (" + pct.ToString(CultureInfo.InvariantCulture) + "%)" + bannerTag;
                    int maxNameLen = bannerTag.Length > 0 ? 5 : 7;
                    string shortName = kv.Key.Length > maxNameLen ? (kv.Key.Substring(0, maxNameLen) + "..") : kv.Key;
                    string itemTxt = shortName + statsSuffix;
                    while (shortName.Length > 2 && font.MeasureString(itemTxt).X * 0.56f > colW - 6f)
                    {
                        shortName = shortName.Substring(0, shortName.Length - 1);
                        itemTxt = shortName + ".." + statsSuffix;
                    }
                    Utils.DrawBorderStringFourWay(batch, font, itemTxt, x + PadX + col * colW, curY + row * 16f, rowCol, Color.Black, Vector2.Zero, 0.56f);
                }
                curY += breakdownRows * 16f;
                if (hasOverflowMobs)
                {
                    int otherTypes = sortedMobKills.Count - displayMobCount;
                    int otherKills = 0;
                    for (int i = displayMobCount; i < sortedMobKills.Count; i++) otherKills += sortedMobKills[i].Value;
                    string moreTxt = "... 其余" + otherTypes.ToString(CultureInfo.InvariantCulture) + "种敌怪共 " + otherKills.ToString(CultureInfo.InvariantCulture) + "只";
                    Utils.DrawBorderStringFourWay(batch, font, moreTxt, x + PadX, curY, HintColor, Color.Black, Vector2.Zero, 0.54f);
                    curY += 15f;
                }
            }

            // Subtle drag hint
            Utils.DrawBorderStringFourWay(batch, font, "拖动: 中键/Alt+左键 · 点标题折叠", x + PadX, curY, HintColor * 0.85f, Color.Black, Vector2.Zero, 0.54f);
        }

        internal static void EnsureDropRateCacheStep()
        {
            if (!dropCacheReady)
            {
                StepDropRateCache();
            }
        }

        internal static bool TryGetLowestDropRate(int itemId, out float minRate)
        {
            return itemMinDropRate.TryGetValue(itemId, out minRate);
        }

        private static void StepDropRateCache()
        {
            if (dropCacheReady) return;
            try
            {
                if (Main.ItemDropsDB == null) return;
                int budget = 128;
                var reports = new List<DropRateInfo>(16);
                while (budget-- > 0 && dropCacheNpcCursor < NPCID.Count)
                {
                    bool global = dropCacheNpcCursor == -66;
                    List<IItemDropRule> rules = Main.ItemDropsDB.GetRulesForNPCID(global ? int.MinValue : dropCacheNpcCursor, global);
                    if (rules != null)
                    {
                        for (int r = 0; r < rules.Count; r++)
                        {
                            IItemDropRule rule = rules[r];
                            if (rule == null) continue;
                            reports.Clear();
                            rule.ReportDroprates(reports, new DropRateInfoChainFeed(1f));
                            for (int k = 0; k < reports.Count; k++)
                            {
                                DropRateInfo info = reports[k];
                                int itemId = info.itemId;
                                float rate = info.dropRate;
                                if (itemId <= 0 || itemId >= ItemID.Count || rate <= 0f || rate > 1f) continue;

                                float prevMax;
                                if (!itemMaxDropRate.TryGetValue(itemId, out prevMax) || rate > prevMax)
                                {
                                    itemMaxDropRate[itemId] = rate;
                                }

                                float prevMin;
                                if (!itemMinDropRate.TryGetValue(itemId, out prevMin) || rate < prevMin)
                                {
                                    itemMinDropRate[itemId] = rate;
                                }
                            }
                        }
                    }
                    dropCacheNpcCursor++;
                }
                if (dropCacheNpcCursor >= NPCID.Count)
                {
                    dropCacheReady = true;
                }
            }
            catch
            {
                dropCacheReady = true;
            }
        }

        private void RecordRareDrop(int itemType, string itemName, float dropRate, int count, DateTime nowUtc)
        {
            if (count <= 0) count = 1;
            sessionRareCount += count;
            string nm = string.IsNullOrEmpty(itemName) ? ("物品#" + itemType.ToString(CultureInfo.InvariantCulture)) : itemName;
            recentRareDrops.Insert(0, new RareDropRecord { Name = nm, DropRate = dropRate, TimeUtc = nowUtc });
            if (recentRareDrops.Count > 3) recentRareDrops.RemoveAt(recentRareDrops.Count - 1);
        }

        private static void CollectOwnedItemCounts(Player player, Dictionary<int, int> target)
        {
            if (player == null) return;
            if (player.inventory != null)
            {
                int lim = Math.Min(58, player.inventory.Length);
                for (int i = 0; i < lim; i++)
                {
                    Item it = player.inventory[i];
                    if (it == null || it.IsAir || it.stack <= 0 || it.type <= 0) continue;
                    int prev;
                    target.TryGetValue(it.type, out prev);
                    target[it.type] = prev + it.stack;
                }
            }
            if (player.bank4 != null && player.bank4.item != null)
            {
                int lim = Math.Min(40, player.bank4.item.Length);
                for (int i = 0; i < lim; i++)
                {
                    Item it = player.bank4.item[i];
                    if (it == null || it.IsAir || it.stack <= 0 || it.type <= 0) continue;
                    int prev;
                    target.TryGetValue(it.type, out prev);
                    target[it.type] = prev + it.stack;
                }
            }
            Item mouse = Main.mouseItem;
            if (mouse != null && !mouse.IsAir && mouse.stack > 0 && mouse.type > 0)
            {
                int prev;
                target.TryGetValue(mouse.type, out prev);
                target[mouse.type] = prev + mouse.stack;
            }
        }

        private static bool TryGetLowDropRateById(int tp, out float displayRate)
        {
            displayRate = 0f;
            if (tp <= 0 || tp >= ItemID.Count) return false;
            // Exclude coins, hearts, mana stars, and enemy banners
            if (ItemID.Sets.CommonCoin[tp]) return false;
            if (tp == ItemID.Heart || tp == ItemID.CandyApple || tp == ItemID.CandyCane ||
                tp == ItemID.Star || tp == ItemID.SoulCake || tp == ItemID.SugarPlum)
            {
                return false;
            }
            if (ContentSamples.ItemsByType != null)
            {
                Item sample;
                if (ContentSamples.ItemsByType.TryGetValue(tp, out sample) && sample != null && sample.createTile == TileID.Banners)
                {
                    return false;
                }
            }

            float maxRate;
            if (!itemMaxDropRate.TryGetValue(tp, out maxRate)) return false;
            if (maxRate <= 0f || maxRate > RareDropRateThreshold) return false;

            float minRate;
            displayRate = itemMinDropRate.TryGetValue(tp, out minRate) ? minRate : maxRate;
            return true;
        }

        private static string FormatDropRate(float rate)
        {
            float pct = rate * 100f;
            if (pct < 0.1f) return pct.ToString("0.00", CultureInfo.InvariantCulture) + "%";
            if (pct < 1f) return pct.ToString("0.##", CultureInfo.InvariantCulture) + "%";
            return pct.ToString("0.#", CultureInfo.InvariantCulture) + "%";
        }

        private static long ComputeInventoryCoinsCopper(Player player)
        {
            if (player == null) return 0;
            long total = 0;
            if (player.inventory != null)
            {
                int limit = Math.Min(54, player.inventory.Length);
                for (int i = 0; i < limit; i++)
                {
                    Item it = player.inventory[i];
                    if (it == null || it.IsAir || it.stack <= 0) continue;
                    if (it.type == ItemID.CopperCoin) total += it.stack;
                    else if (it.type == ItemID.SilverCoin) total += it.stack * 100L;
                    else if (it.type == ItemID.GoldCoin) total += it.stack * 10000L;
                    else if (it.type == ItemID.PlatinumCoin) total += it.stack * 1000000L;
                }
            }
            if (player.bank4 != null && player.bank4.item != null)
            {
                int limit = Math.Min(40, player.bank4.item.Length);
                for (int i = 0; i < limit; i++)
                {
                    Item it = player.bank4.item[i];
                    if (it == null || it.IsAir || it.stack <= 0) continue;
                    if (it.type == ItemID.CopperCoin) total += it.stack;
                    else if (it.type == ItemID.SilverCoin) total += it.stack * 100L;
                    else if (it.type == ItemID.GoldCoin) total += it.stack * 10000L;
                    else if (it.type == ItemID.PlatinumCoin) total += it.stack * 1000000L;
                }
            }
            return total;
        }

        private static string BuildSpawnRateDiagLine(Player player, out Color lineColor)
        {
            lineColor = new Color(138, 224, 245);
            if (player == null) return "刷怪率: --";

            double rate = 600.0;
            double maxSpawns = 5.0;
            var tags = new List<string>(6);

            bool underground = player.Center.Y > Main.worldSurface * 16.0;
            bool cavern = player.Center.Y > Main.rockLayer * 16.0;
            bool underworld = player.Center.Y > (Main.maxTilesY - 200) * 16.0;

            if (underworld)
            {
                rate = 180.0;
                maxSpawns = 10.0;
                tags.Add("地狱");
            }
            else if (player.ZoneLihzhardTemple)
            {
                rate = 150.0;
                maxSpawns = 11.0;
                tags.Add("神庙");
            }
            else if (player.ZoneDungeon)
            {
                rate = 180.0;
                maxSpawns = 11.0;
                tags.Add("地牢");
            }
            else if (player.ZoneUndergroundDesert)
            {
                rate = 180.0;
                maxSpawns = 11.0;
                tags.Add("地下沙漠");
            }
            else if (cavern)
            {
                rate = Main.hardMode ? 200.0 : 270.0;
                maxSpawns = Main.hardMode ? 10.0 : 9.0;
            }
            else if (underground)
            {
                rate = Main.hardMode ? 260.0 : 350.0;
                maxSpawns = 8.0;
            }
            else if (!Main.dayTime)
            {
                rate = 300.0;
                maxSpawns = 7.0;
            }

            if (player.ZoneJungle)
            {
                rate *= 0.55;
                maxSpawns *= 1.5;
                tags.Add("+丛林");
            }
            if (Main.bloodMoon && !Main.dayTime)
            {
                rate *= 0.48;
                maxSpawns *= 1.8;
                tags.Add("+血月");
            }

            bool hasWaterCandle = player.FindBuffIndex(86) >= 0;
            bool hasBattle = player.FindBuffIndex(13) >= 0;
            bool hasShadowCandle = player.FindBuffIndex(350) >= 0;
            bool hasPeaceCandle = player.FindBuffIndex(157) >= 0;
            bool hasCalm = player.FindBuffIndex(106) >= 0;
            bool hasSunflower = player.FindBuffIndex(146) >= 0;

            if (hasWaterCandle)
            {
                rate *= 0.75;
                maxSpawns *= 1.5;
                tags.Add("+水蜡烛");
            }
            if (hasBattle)
            {
                rate *= 0.50;
                maxSpawns *= 2.0;
                tags.Add("+战争");
            }

            if (hasShadowCandle)
            {
                tags.Add("+暗影蜡烛");
            }
            else
            {
                if (hasPeaceCandle)
                {
                    rate *= 1.30;
                    maxSpawns *= 0.70;
                    tags.Add("-和平");
                    lineColor = WarnAmber;
                }
                if (hasCalm)
                {
                    rate *= 1.30;
                    maxSpawns *= 0.70;
                    tags.Add("-镇静");
                    lineColor = WarnAmber;
                }
                if (hasSunflower)
                {
                    rate *= 1.20;
                    maxSpawns *= 0.85;
                    tags.Add("-向日葵");
                }
            }

            bool townSuppressed = false;
            if (!hasShadowCandle && player.townNPCs >= 3f)
            {
                maxSpawns = 0.0;
                townSuppressed = true;
                lineColor = WarnRed;
            }
            else if (!hasShadowCandle && player.townNPCs >= 1f)
            {
                int npcs = (int)Math.Floor((double)player.townNPCs);
                rate *= (1.0 + npcs * 0.5);
                maxSpawns = Math.Max(1.0, maxSpawns * (1.0 - npcs * 0.25));
                tags.Add("-NPC×" + npcs.ToString(CultureInfo.InvariantCulture));
                lineColor = WarnAmber;
            }

            if (townSuppressed)
            {
                return "刷怪率: 上限0槽 · ⚠城镇压刷怪(附近3+NPC, 放暗影蜡烛可破)";
            }

            int finalRate = Math.Max(15, (int)Math.Round(rate));
            int finalMax = Math.Max(1, (int)Math.Round(maxSpawns));
            float secPerTry = finalRate / 60f;
            string tagStr = tags.Count > 0 ? (" (" + string.Join(" ", tags.ToArray()) + ")") : string.Empty;
            if (tagStr.Length > 26) tagStr = tagStr.Substring(0, 25) + ")";
            return "刷怪率: 上限" + finalMax.ToString(CultureInfo.InvariantCulture) + "槽 · " +
                secPerTry.ToString("0.1", CultureInfo.InvariantCulture) + "秒/次" + tagStr;
        }

        private static string FormatCoins(long copperTotal)
        {
            if (copperTotal <= 0) return "0银";
            long plat = copperTotal / 1000000L;
            long gold = (copperTotal / 10000L) % 100L;
            long silver = (copperTotal / 100L) % 100L;
            long copper = copperTotal % 100L;
            if (plat > 0) return plat.ToString(CultureInfo.InvariantCulture) + "铂" + gold.ToString(CultureInfo.InvariantCulture) + "金";
            if (gold > 0) return gold.ToString(CultureInfo.InvariantCulture) + "金" + silver.ToString(CultureInfo.InvariantCulture) + "银";
            if (silver > 0) return silver.ToString(CultureInfo.InvariantCulture) + "银";
            return copper.ToString(CultureInfo.InvariantCulture) + "铜";
        }

        private static void DrawBorder(SpriteBatch batch, Texture2D pixel, Rectangle r, Color color, int t)
        {
            batch.Draw(pixel, new Rectangle(r.X, r.Y, r.Width, t), color);
            batch.Draw(pixel, new Rectangle(r.X, r.Bottom - t, r.Width, t), color);
            batch.Draw(pixel, new Rectangle(r.X, r.Y, t, r.Height), color);
            batch.Draw(pixel, new Rectangle(r.Right - t, r.Y, t, r.Height), color);
        }

        private static Vector2 GetScreenSize()
        {
            if (Main.graphics != null && Main.graphics.GraphicsDevice != null)
            {
                Viewport vp = Main.graphics.GraphicsDevice.Viewport;
                if (vp.Width > 0 && vp.Height > 0) return new Vector2(vp.Width, vp.Height);
            }
            return new Vector2(Main.screenWidth, Main.screenHeight);
        }
    }
}
