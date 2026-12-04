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
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.ID;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // MiniHUD-style world-space overlay + compact floating control bar for:
    //   1. Vanilla Safe Zone (No-Spawn): 124 x 70 tiles (+/-62 X, +/-35 Y)
    //   2. Vanilla Active Spawn Zone:    168 x 94 tiles (+/-84 X, +/-47 Y)
    //   3. Vanilla Biome Detection Area: 169 x 124 tiles (-85..+84 X, -61..+62 Y)
    //   4. Stuck / Off-screen Hostile Mob locator + live mob/slot counter
    //   5. Pin/Lock center tile (AFK spot anchor) so players can fly out and build boundaries
    internal sealed class SpawnZoneOverlayHud
    {
        private const int SafeRangeX = 62;
        private const int SafeRangeY = 35;
        private const int SpawnRangeX = 84;
        private const int SpawnRangeY = 47;
        // Vanilla NPC.SpawnNPC active-slot count range (1920x1080 * 1.2 -> ~115 x 65 half-extents)
        private const int ActiveRangeX = 115;
        private const int ActiveRangeY = 65;
        // Vanilla Town biome checks town NPCs within a 240x135 tile rectangle (+/-120 X, +/-67.5 Y)
        private const float TownRangeX = 120f;
        private const float TownRangeY = 67.5f;
        // 2D biome contour map: +/-120 x +/-72 tiles (241x145 exact grid via time-sliced 2D prefix sums)
        private const int ContourHalfX = 120;
        private const int ContourHalfY = 72;
        private const int ContourChannels = 12;
        private const int PrefixSliceCount = 8;
        private const int EvalSliceCount = 4;

        private const float TileSize = 16f;
        private const float PanelWidth = 472f;
        private const float PadX = 10f;
        private const float PadY = 7f;
        private const float ScreenMargin = 8f;
        private const int MaxOffscreenIndicators = 12;

        private static readonly Color WindowTint = new Color(18, 26, 48, 218);
        private static readonly Color TitleColor = new Color(130, 232, 255);
        private static readonly Color HintColor = new Color(165, 182, 210);
        private static readonly Color DividerColor = new Color(95, 130, 185, 140);
        private static readonly Color BtnIdleBg = new Color(36, 48, 78, 220);
        private static readonly Color BtnIdleBorder = new Color(105, 130, 175, 180);
        private static readonly Color BtnIdleText = new Color(175, 190, 212);

        private static readonly Color SafeColor = new Color(70, 230, 160);
        private static readonly Color SpawnColor = new Color(255, 155, 56);
        private static readonly Color BiomeColor = new Color(194, 130, 255);
        private static readonly Color TransitionColor = new Color(88, 245, 220);
        private static readonly Color WaterBtnColor = new Color(96, 215, 255);
        private static readonly Color NpcHappyBtnColor = new Color(255, 198, 112);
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

        private bool dragging;
        private Vector2 dragOffset;
        private bool leftTail;
        private bool prevLeftDown;
        private bool prevRightDown;
        private bool collapsed;

        private bool anchorPinned;
        private int pinnedTileX;
        private int pinnedTileY;

        private int liveHostileCount;
        private float liveHostileSlots;

        private F5Rect titleBarRect;
        private F5Rect safeBtnRect;
        private F5Rect spawnBtnRect;
        private F5Rect biomeBtnRect;
        private F5Rect contourBtnRect;
        private F5Rect poolBtnRect;
        private F5Rect npcHappyBtnRect;
        private F5Rect mobBtnRect;
        private F5Rect pinBtnRect;

        internal bool Visible { get; private set; }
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

        private void RefreshMobSnapshot(Player player, int anchorX, int anchorY)
        {
            cachedMobs.Clear();
            liveHostileCount = 0;
            liveHostileSlots = 0f;
            if (Main.npc == null || player == null) return;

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

                // Vanilla NPC.SpawnNPC counts activeNPCs slots within activeRange around the player
                if (Math.Abs(dxTiles) > ActiveRangeX || Math.Abs(dyTiles) > ActiveRangeY) continue;

                liveHostileCount++;
                liveHostileSlots += npc.npcSlots;

                if (npc.boss) continue;

                int distTiles = (int)Math.Round(Math.Sqrt(dxTiles * dxTiles + dyTiles * dyTiles));
                bool inSpawn = Math.Abs(dxTiles) <= SpawnRangeX && Math.Abs(dyTiles) <= SpawnRangeY;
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
                OwnsPointer = false;
                ConsumeLeft = false;
                leftTail = false;
                prevLeftDown = false;
                prevRightDown = false;
                return;
            }

            Matrix uiMatrix = Main.UIScaleMatrix;
            if (uiMatrix.M11 <= 0f || uiMatrix.M22 <= 0f) return;

            MouseState mouse = PlayerInput.MouseInfo;
            float mx = mouse.X / uiMatrix.M11;
            float my = mouse.Y / uiMatrix.M22;

            bool middleDown = mouse.MiddleButton == ButtonState.Pressed;
            bool leftDown = mouse.LeftButton == ButtonState.Pressed;
            bool rightDown = mouse.RightButton == ButtonState.Pressed;
            bool altDown = Main.keyState.IsKeyDown(Keys.LeftAlt) || Main.keyState.IsKeyDown(Keys.RightAlt);
            bool dragTrigger = middleDown || (altDown && leftDown);

            Vector2 screenNow = ScreenSize();
            float curUiW = screenNow.X / uiMatrix.M11;
            float curUiH = screenNow.Y / uiMatrix.M22;
            bool inside = Bounds.Contains(mx, my);
            bool clickedControl = false;

            if (!dragging)
            {
                if (inside && dragTrigger)
                {
                    dragging = true;
                    dragOffset = new Vector2(mx - Bounds.X, my - Bounds.Y);
                }
                else if (inside && !altDown && leftDown && !prevLeftDown)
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
                    else if (!collapsed && npcHappyBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.ToggleSpawnZoneLayer(WeaponStatsPreferences.SpawnLayerNpcHappiness);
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
            }
            else
            {
                if (!dragTrigger)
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
            else if (clickedControl || dragging)
            {
                leftTail = true;
            }

            bool overInteractive = inside && !altDown && (
                titleBarRect.Contains(mx, my) ||
                (!collapsed && (
                    safeBtnRect.Contains(mx, my) ||
                    spawnBtnRect.Contains(mx, my) ||
                    biomeBtnRect.Contains(mx, my) ||
                    contourBtnRect.Contains(mx, my) ||
                    poolBtnRect.Contains(mx, my) ||
                    npcHappyBtnRect.Contains(mx, my) ||
                    mobBtnRect.Contains(mx, my) ||
                    pinBtnRect.Contains(mx, my))));

            ConsumeLeft = leftTail || clickedControl || (dragging && leftDown) || (overInteractive && leftDown && !altDown);
            OwnsPointer = dragging || leftTail || clickedControl || overInteractive;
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
            anchorPinned = true;
        }

        // Called in InterfaceScaleType.Game (world-space transform already active)
        internal bool DrawWorld()
        {
            if (!host.SpawnZoneEnabled || !WorldPresentation.CanDraw || Main.spriteBatch == null) return true;
            Player player = Main.LocalPlayer;
            int anchorX;
            int anchorY;
            int playerTileX;
            int playerTileY;
            if (!TryGetAnchorTile(player, out anchorX, out anchorY, out playerTileX, out playerTileY)) return true;

            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            if (pixel == null) return true;

            WeaponStatsPreferences prefs = host.Preferences.Value;
            bool showSafe = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerSafe);
            bool showSpawn = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerSpawn);
            bool showBiome = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerBiome);
            bool showContour = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerBiomeContour);
            bool showPool = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerLiquidPool);
            bool showNpcHappy = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerNpcHappiness);
            bool showMobs = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerStuckMobs);

            RefreshMobSnapshot(player, anchorX, anchorY);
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

            SpriteBatch batch = Main.spriteBatch;
            float gravity = player.gravDir == -1 ? -1f : 1f;

            // Compute exact world pixel rectangles
            Rectangle safeWorld = TileRectToWorld(anchorX - SafeRangeX, anchorY - SafeRangeY, SafeRangeX * 2, SafeRangeY * 2);
            Rectangle spawnWorld = TileRectToWorld(anchorX - SpawnRangeX, anchorY - SpawnRangeY, SpawnRangeX * 2, SpawnRangeY * 2);
            Rectangle biomeTiles = GetNativeBiomeTileRect(anchorX, anchorY);
            Rectangle biomeWorld = TileRectToWorld(biomeTiles.X, biomeTiles.Y, biomeTiles.Width, biomeTiles.Height);

            // 1. Subtle spawn-band tint between safe zone and spawn zone
            if (showSpawn)
            {
                Color bandTint = SpawnColor * 0.06f;
                int leftBandW = safeWorld.X - spawnWorld.X;
                int rightBandW = spawnWorld.Right - safeWorld.Right;
                int topBandH = safeWorld.Y - spawnWorld.Y;
                int botBandH = spawnWorld.Bottom - safeWorld.Bottom;
                // Left strip
                DrawWorldFilledRect(batch, pixel, new Rectangle(spawnWorld.X, spawnWorld.Y, leftBandW, spawnWorld.Height), bandTint, gravity);
                // Right strip
                DrawWorldFilledRect(batch, pixel, new Rectangle(safeWorld.Right, spawnWorld.Y, rightBandW, spawnWorld.Height), bandTint, gravity);
                // Top middle strip
                DrawWorldFilledRect(batch, pixel, new Rectangle(safeWorld.X, spawnWorld.Y, safeWorld.Width, topBandH), bandTint, gravity);
                // Bottom middle strip
                DrawWorldFilledRect(batch, pixel, new Rectangle(safeWorld.X, safeWorld.Bottom, safeWorld.Width, botBandH), bandTint, gravity);
            }

            float zoomScale = GetCurrentZoomScale();
            int lineThick = Math.Max(2, Math.Min(6, (int)Math.Round(2.2f / zoomScale)));
            float labelScale = Math.Max(0.72f, Math.Min(1.35f, 0.72f / zoomScale));
            int dashLen = Math.Max(12, (int)Math.Round(16f / zoomScale));
            int gapLen = Math.Max(6, (int)Math.Round(8f / zoomScale));

            // 2. Active spawn zone outer boundary (168x94)
            if (showSpawn)
            {
                DrawWorldSolidRect(batch, pixel, spawnWorld, SpawnColor * 0.92f, lineThick, gravity);
                if (font != null)
                {
                    DrawWorldEdgeLabels(batch, font, spawnWorld, "刷怪区边界 168×94 (±84, ±47)", SpawnColor, gravity, 4f, labelScale);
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

            // 4. Safe no-spawn zone boundary (124x70)
            if (showSafe)
            {
                DrawWorldSolidRect(batch, pixel, safeWorld, SafeColor * 0.94f, lineThick, gravity);
                if (font != null)
                {
                    DrawWorldEdgeLabels(batch, font, safeWorld, "安全区 124×70 (±62, ±35)", SafeColor, gravity, 4f, labelScale);
                }
            }

            // 5. Pinned AFK anchor crosshair
            if (anchorPinned)
            {
                Rectangle centerTile = TileRectToWorld(anchorX, anchorY, 1, 1);
                DrawWorldFilledRect(batch, pixel, centerTile, PinColor * 0.28f, gravity);
                DrawWorldSolidRect(batch, pixel, centerTile, PinColor, 2, gravity);

                Vector2 cScreen = WorldToScreen(anchorX * TileSize + 8f, anchorY * TileSize + 8f, gravity);
                batch.Draw(pixel, new Rectangle((int)(cScreen.X - 24f), (int)(cScreen.Y - 1f), 48, 2), PinColor * 0.9f);
                batch.Draw(pixel, new Rectangle((int)(cScreen.X - 1f), (int)(cScreen.Y - 24f), 2, 48), PinColor * 0.9f);
                if (font != null)
                {
                    DrawText(batch, font, "AFK中心 (" + anchorX.ToString(CultureInfo.InvariantCulture) + "," + anchorY.ToString(CultureInfo.InvariantCulture) + ")", cScreen.X + 12f, cScreen.Y - 22f, PinColor, 0.72f);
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
            bool showBiome = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerBiome);
            bool showContour = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerBiomeContour);
            bool showPool = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerLiquidPool);
            bool showNpcHappy = prefs.IsSpawnZoneLayerEnabled(WeaponStatsPreferences.SpawnLayerNpcHappiness);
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
            int extraLines = biomeLines + contourLines + poolLines;
            float panelH = collapsed ? 28f : (103f + (extraLines > 0 ? (6f + extraLines * 17f) : 0f));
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
            string title = (collapsed ? "[+] " : "[-] ") + "刷怪区 / 环境判定";
            DrawText(batch, font, title, x + PadX, y + 5f, TitleColor, 0.72f);

            string mobStat = "敌怪 " + liveHostileCount.ToString(CultureInfo.InvariantCulture) + "只 (" + liveHostileSlots.ToString("0.0", CultureInfo.InvariantCulture) + "槽)";
            DrawRightText(batch, font, mobStat, x + PanelWidth - PadX, y + 6f, liveHostileCount > 0 ? new Color(255, 210, 120) : HintColor, 0.66f);

            if (collapsed)
            {
                safeBtnRect = default(F5Rect);
                spawnBtnRect = default(F5Rect);
                biomeBtnRect = default(F5Rect);
                contourBtnRect = default(F5Rect);
                poolBtnRect = default(F5Rect);
                npcHappyBtnRect = default(F5Rect);
                mobBtnRect = default(F5Rect);
                pinBtnRect = default(F5Rect);
                return;
            }

            float curY = y + 25f;
            batch.Draw(pixel, new Rectangle((int)(x + PadX), (int)curY, (int)(PanelWidth - PadX * 2f), 1), DividerColor);
            curY += 5f;

            // Row 1 (4 buttons): Safe / Spawn / Biome Detection Box / Biome 2D Range
            float innerW = PanelWidth - PadX * 2f;
            float gap = 5f;
            float btnH = 21f;
            float btnW = (innerW - gap * 3f) / 4f;

            safeBtnRect = new F5Rect(x + PadX, curY, btnW, btnH);
            spawnBtnRect = new F5Rect(safeBtnRect.Right + gap, curY, btnW, btnH);
            biomeBtnRect = new F5Rect(spawnBtnRect.Right + gap, curY, btnW, btnH);
            contourBtnRect = new F5Rect(biomeBtnRect.Right + gap, curY, btnW, btnH);

            DrawToggleBtn(batch, pixel, font, safeBtnRect, "安全区", showSafe, SafeColor);
            DrawToggleBtn(batch, pixel, font, spawnBtnRect, "刷怪区", showSpawn, SpawnColor);
            DrawToggleBtn(batch, pixel, font, biomeBtnRect, "环境判定区", showBiome, BiomeColor);
            DrawToggleBtn(batch, pixel, font, contourBtnRect, "环境范围", showContour, TransitionColor);

            curY += btnH + 4f;

            // Row 2 (4 buttons): Liquid Pool / NPC Happiness / Stuck Mobs / Pin Center
            poolBtnRect = new F5Rect(x + PadX, curY, btnW, btnH);
            npcHappyBtnRect = new F5Rect(poolBtnRect.Right + gap, curY, btnW, btnH);
            mobBtnRect = new F5Rect(npcHappyBtnRect.Right + gap, curY, btnW, btnH);
            pinBtnRect = new F5Rect(mobBtnRect.Right + gap, curY, btnW, btnH);

            DrawToggleBtn(batch, pixel, font, poolBtnRect, "水体格数", showPool, WaterBtnColor);
            DrawToggleBtn(batch, pixel, font, npcHappyBtnRect, "NPC快乐", showNpcHappy, NpcHappyBtnColor);
            DrawToggleBtn(batch, pixel, font, mobBtnRect, "卡怪定位", showMobs, StuckMobColor);
            DrawToggleBtn(batch, pixel, font, pinBtnRect, anchorPinned ? "已锁定" : "锁定中心", anchorPinned, PinColor);

            curY += btnH + 5f;

            // Row 2: Live anchor / offset status line
            Rectangle nativeBiome = GetNativeBiomeTileRect(anchorX, anchorY);
            if (anchorPinned)
            {
                int dx = playerTileX - anchorX;
                int dy = playerTileY - anchorY;
                string zoneTag = DescribePlayerRelativeZone(playerTileX, playerTileY, anchorX, anchorY, nativeBiome);
                string info = "中心(" + anchorX.ToString(CultureInfo.InvariantCulture) + "," + anchorY.ToString(CultureInfo.InvariantCulture) +
                    ") · 距中心 X" + FormatSigned(dx) + " Y" + FormatSigned(dy) + "格 · " + zoneTag;
                DrawText(batch, font, info, x + PadX, curY, PinColor, 0.62f);
            }
            else
            {
                string info = "跟随(" + playerTileX.ToString(CultureInfo.InvariantCulture) + "," + playerTileY.ToString(CultureInfo.InvariantCulture) +
                    ") · 安全124×70 · 刷怪168×94 · 环境" +
                    nativeBiome.Width.ToString(CultureInfo.InvariantCulture) + "×" + nativeBiome.Height.ToString(CultureInfo.InvariantCulture);
                DrawText(batch, font, info, x + PadX, curY, HintColor, 0.62f);
            }

            if (extraLines > 0)
            {
                curY += 17f;
                batch.Draw(pixel, new Rectangle((int)(x + PadX), (int)curY, (int)(PanelWidth - PadX * 2f), 1), DividerColor);
                curY += 4f;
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
                if (dx <= TownRangeX && dy <= TownRangeY)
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
                        int nearTown = 0;
                        for (int n = 0; n < cachedTownNpcTiles.Count; n++)
                        {
                            Vector2 np = cachedTownNpcTiles[n];
                            if (Math.Abs(np.X - (tx + 0.5f)) <= TownRangeX && Math.Abs(np.Y - (ty + 0.5f)) <= TownRangeY)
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

        private static Rectangle GetNativeBiomeTileRect(int anchorX, int anchorY)
        {
            return Utils.CenteredRectangle(new Point(anchorX, anchorY), SceneMetrics.ZoneScanSize);
        }

        private static string DescribePlayerRelativeZone(int playerTileX, int playerTileY, int anchorX, int anchorY, Rectangle biomeTiles)
        {
            int ax = Math.Abs(playerTileX - anchorX);
            int ay = Math.Abs(playerTileY - anchorY);
            if (ax < SafeRangeX && ay < SafeRangeY) return "位于安全区内";
            if (ax < SpawnRangeX && ay < SpawnRangeY) return "位于刷怪带";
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
            else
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
            Rectangle r = new Rectangle((int)rect.X, (int)rect.Y, (int)rect.Width, (int)rect.Height);
            Color bg = active ? new Color((int)(activeColor.R * 0.25f), (int)(activeColor.G * 0.25f), (int)(activeColor.B * 0.25f), 232) : BtnIdleBg;
            Color border = active ? activeColor : BtnIdleBorder;
            Color txt = active ? activeColor : BtnIdleText;
            batch.Draw(pixel, r, bg);
            DrawBorderRect(batch, pixel, r, border, 1);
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
}
