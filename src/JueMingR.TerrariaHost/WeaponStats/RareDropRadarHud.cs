using System;
using System.Collections.Generic;
using System.Globalization;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Anti-miss Radar for high-value ground drops:
    //   - Scans Main.item[0..399] at ~6Hz when enabled (zero overhead when off).
    //   - Highlights items matching: Pinned Craft Checklist needs, curated ultra-rare drop IDs,
    //     native ItemDropsDB drop rate <= 2%, Expert/Master bags, or Rare >= 5 unstackable gear.
    //   - Draws vertical luminous beam + pulsing border + nameplate on-screen, and compact
    //     directional compass arrows circling the player for off-screen / distant Top-3 drops.
    internal sealed class RareDropRadarHud
    {
        private const float TileSize = 16f;
        private const int MaxTrackedDrops = 8;

        private struct TrackedGroundDrop
        {
            internal int ItemIndex;
            internal int ItemType;
            internal int Stack;
            internal string Name;
            internal string ReasonTag;
            internal Color Accent;
            internal Vector2 WorldCenter;
            internal float DistanceTiles;
        }

        private struct TrackedBestiaryNpc
        {
            internal int NpcIndex;
            internal int NetId;
            internal string Name;
            internal Vector2 WorldCenter;
            internal float DistanceTiles;
        }

        // High-value curated rare drop IDs (vanilla Terraria 1.4.6.2)
        private static readonly HashSet<int> CuratedRareIds = new HashSet<int>
        {
            1326, // Rod of Discord
            1533, 1534, 1535, 1536, 1537, 4714, // Biome Keys
            1323, // Obsidian Rose
            3260, // Blessed Apple
            1309, // Slime Staff
            905,  // Coin Gun
            855,  // Lucky Coin
            854,  // Discount Card
            3034, // Gold Ring
            3213, // Money Trough
            2673, // Truffle Worm
            1265, // Uzi
            5005, // Terraprisma
            4923, // Empress Wings
            4952, // Stellar Tune
            4914, // Eventide
            4913, // Nightglow
            4912, // Kaleidoscope
            4922, // Starlight
            // Ankh Shield rare drop components
            885, 886, 887, 888, 889, 890, 891, 892, 893, 3781,
            // Mechanical boss summons & rare farm mounts/accessories
            544, 556, 557, 1321, 1322, 1324, 1612, 3110, 4444, 4823, 5066,
            // Gold critters
            2889, 2890, 2891, 2892, 2893, 2894, 2895, 3563, 4419, 4466, 4831
        };

        private readonly HostWeaponStats host;
        private readonly List<TrackedGroundDrop> activeDrops = new List<TrackedGroundDrop>(MaxTrackedDrops);
        private readonly HashSet<int> pinnedBestiaryNpcIds = new HashSet<int>();
        private readonly List<TrackedBestiaryNpc> activeBestiaryNpcs = new List<TrackedBestiaryNpc>(MaxTrackedDrops);
        private uint lastSampleTick;

        internal bool HasActiveDrops { get { return activeDrops.Count > 0 || activeBestiaryNpcs.Count > 0; } }
        internal int PinnedBestiaryNpcCount { get { return pinnedBestiaryNpcIds.Count; } }

        internal bool IsBestiaryNpcPinned(int npcNetId)
        {
            return npcNetId != 0 && pinnedBestiaryNpcIds.Contains(npcNetId);
        }

        internal bool ToggleBestiaryNpcPin(int npcNetId)
        {
            if (npcNetId == 0) return false;
            bool pinned;
            if (pinnedBestiaryNpcIds.Contains(npcNetId))
            {
                pinnedBestiaryNpcIds.Remove(npcNetId);
                pinned = false;
            }
            else
            {
                pinnedBestiaryNpcIds.Add(npcNetId);
                pinned = true;
                if (host != null && !host.RareDropRadarEnabled)
                {
                    host.SetRareDropRadarEnabled(true);
                }
            }
            lastSampleTick = 0;
            return pinned;
        }

        internal void ClearBestiaryNpcPins()
        {
            pinnedBestiaryNpcIds.Clear();
            activeBestiaryNpcs.Clear();
            lastSampleTick = 0;
        }

        internal RareDropRadarHud(HostWeaponStats host)
        {
            this.host = host;
        }

        internal void Clear()
        {
            activeDrops.Clear();
            activeBestiaryNpcs.Clear();
            pinnedBestiaryNpcIds.Clear();
            lastSampleTick = 0;
        }

        internal void SampleTick(Player player)
        {
            if (host == null || !host.RareDropRadarEnabled || player == null || !player.active)
            {
                if (activeDrops.Count > 0) activeDrops.Clear();
                if (activeBestiaryNpcs.Count > 0) activeBestiaryNpcs.Clear();
                return;
            }

            uint now = Main.GameUpdateCount;
            if (now - lastSampleTick < 10u) return;
            lastSampleTick = now;

            FarmStatsHud.EnsureDropRateCacheStep();
            activeDrops.Clear();
            activeBestiaryNpcs.Clear();

            Vector2 pCenter = player.Center;

            if (pinnedBestiaryNpcIds.Count > 0 && Main.npc != null)
            {
                int npcLimit = Math.Min(Main.npc.Length, Main.maxNPCs);
                for (int i = 0; i < npcLimit; i++)
                {
                    NPC npc = Main.npc[i];
                    if (npc == null || !npc.active) continue;
                    if (!pinnedBestiaryNpcIds.Contains(npc.netID)) continue;
                    Vector2 nCenter = npc.Center;
                    float dist = Vector2.Distance(pCenter, nCenter) / TileSize;
                    string nName = Lang.GetNPCNameValue(npc.netID);
                    if (string.IsNullOrEmpty(nName)) nName = npc.FullName;
                    activeBestiaryNpcs.Add(new TrackedBestiaryNpc
                    {
                        NpcIndex = i,
                        NetId = npc.netID,
                        Name = string.IsNullOrEmpty(nName) ? ("NPC #" + npc.netID.ToString(CultureInfo.InvariantCulture)) : nName,
                        WorldCenter = nCenter,
                        DistanceTiles = dist
                    });
                }
                if (activeBestiaryNpcs.Count > 1)
                {
                    activeBestiaryNpcs.Sort((a, b) => a.DistanceTiles.CompareTo(b.DistanceTiles));
                }
                if (activeBestiaryNpcs.Count > MaxTrackedDrops)
                {
                    activeBestiaryNpcs.RemoveRange(MaxTrackedDrops, activeBestiaryNpcs.Count - MaxTrackedDrops);
                }
            }

            if (Main.item == null) return;
            int limit = Math.Min(Main.item.Length, 400);

            for (int i = 0; i < limit; i++)
            {
                WorldItem drop = Main.item[i];
                if (drop == null || !drop.active || drop.inner == null || drop.inner.IsAir || drop.inner.stack <= 0 || drop.inner.type <= 0) continue;

                Item item = drop.inner;
                string reason;
                Color accent;
                if (!ShouldHighlight(item, out reason, out accent)) continue;

                Vector2 center = drop.Center;
                float distTiles = Vector2.Distance(pCenter, center) / TileSize;
                activeDrops.Add(new TrackedGroundDrop
                {
                    ItemIndex = i,
                    ItemType = item.type,
                    Stack = item.stack,
                    Name = CraftTreeSharedData.GetItemName(item.type),
                    ReasonTag = reason,
                    Accent = accent,
                    WorldCenter = center,
                    DistanceTiles = distTiles
                });
            }

            if (activeDrops.Count > 1)
            {
                activeDrops.Sort((a, b) => a.DistanceTiles.CompareTo(b.DistanceTiles));
            }
            if (activeDrops.Count > MaxTrackedDrops)
            {
                activeDrops.RemoveRange(MaxTrackedDrops, activeDrops.Count - MaxTrackedDrops);
            }
        }

        private bool ShouldHighlight(Item item, out string reasonTag, out Color accentColor)
        {
            reasonTag = string.Empty;
            accentColor = UiTheme.Gold;
            int type = item.type;

            // Always exclude coins, hearts, mana stars, nebula boosters
            if ((type >= 71 && type <= 74) ||
                type == ItemID.Heart || type == ItemID.CandyApple || type == ItemID.CandyCane ||
                type == ItemID.Star || type == ItemID.SoulCake || type == ItemID.SugarPlum ||
                type == ItemID.NebulaPickup1 || type == ItemID.NebulaPickup2 || type == ItemID.NebulaPickup3)
            {
                return false;
            }

            // 1. Pinned Craft Checklist needs (highest priority)
            if (host.CraftTreeHud != null && host.CraftTreeHud.IsItemNeededByPinnedCraft(type))
            {
                reasonTag = "清单所需";
                accentColor = UiTheme.TopAccent;
                return true;
            }

            // 2. Curated ultra-rare drops & summons
            if (CuratedRareIds.Contains(type))
            {
                reasonTag = "稀有掉落";
                accentColor = UiTheme.Gold;
                return true;
            }

            // 2.5. Fishing Crates & Lock Boxes on ground (never miss dropped crates/lockboxes!)
            if ((ItemID.Sets.IsFishingCrate != null && type < ItemID.Sets.IsFishingCrate.Length && ItemID.Sets.IsFishingCrate[type]) ||
                type == ItemID.LockBox || type == ItemID.ObsidianLockbox)
            {
                reasonTag = "宝匣/锁盒";
                accentColor = UiTheme.TopAccent;
                return true;
            }

            // Exclude common placeable blocks, walls, and standard ammo unless flagged above
            if (item.createTile >= 0 || item.createWall >= 0 || item.ammo > 0)
            {
                return false;
            }

            // 3. Native ItemDropsDB drop rate <= 2%
            float minRate;
            if (FarmStatsHud.TryGetLowestDropRate(type, out minRate) && minRate > 0f && minRate <= 0.02f)
            {
                reasonTag = (minRate * 100f).ToString("0.##", CultureInfo.InvariantCulture) + "%";
                accentColor = UiTheme.Gold;
                return true;
            }

            // 4. Expert / Master treasure bags & Boss drops, or rare >= 5 non-vanity unstackables
            bool isMaster = item.rare == -13;
            if (item.expert || isMaster || (item.rare >= 5 && item.maxStack == 1 && !item.vanity))
            {
                reasonTag = isMaster ? "大师战利品" : (item.expert ? "专家宝袋" : "珍贵掉落");
                accentColor = new Color(255, 152, 232);
                return true;
            }

            return false;
        }

        internal void DrawWorld()
        {
            if (host == null || !host.RareDropRadarEnabled || (activeDrops.Count == 0 && activeBestiaryNpcs.Count == 0)) return;
            if (!WorldPresentation.CanDraw || Main.spriteBatch == null) return;

            Player player = Main.LocalPlayer;
            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            if (player == null || !player.active || pixel == null) return;

            SpriteBatch batch = Main.spriteBatch;
            float gravity = player.gravDir == -1 ? -1f : 1f;
            float zoom = GetCurrentZoomScale();
            float pulse = 0.65f + 0.35f * (float)Math.Sin(Main.GameUpdateCount * 0.16);
            Vector2 pScreen = WorldToScreen(player.Center.X, player.Center.Y, gravity);

            int arrowCount = 0;
            for (int i = 0; i < activeDrops.Count; i++)
            {
                TrackedGroundDrop drop = activeDrops[i];
                Vector2 sPos = WorldToScreen(drop.WorldCenter.X, drop.WorldCenter.Y, gravity);
                bool onScreen = sPos.X >= -36f && sPos.X <= Main.screenWidth + 36f &&
                                sPos.Y >= -48f && sPos.Y <= Main.screenHeight + 48f;

                if (onScreen)
                {
                    int cx = (int)Math.Round(sPos.X);
                    int cy = (int)Math.Round(sPos.Y);

                    // Segmented luminous vertical beam fading upwards above the drop
                    for (int seg = 0; seg < 6; seg++)
                    {
                        float alpha = (0.34f - seg * 0.052f) * pulse;
                        if (alpha <= 0.02f) break;
                        int segY = cy - 14 - (seg + 1) * 20;
                        int w = seg < 2 ? 8 : (seg < 4 ? 6 : 4);
                        batch.Draw(pixel, new Rectangle(cx - w / 2, segY, w, 20), new Rectangle(0, 0, 1, 1), drop.Accent * alpha);
                    }

                    // Crisp 26x26 highlight frame around the dropped item
                    int box = 26;
                    int bx = cx - box / 2;
                    int by = cy - box / 2;
                    Color bd = drop.Accent * (0.78f + 0.22f * pulse);
                    batch.Draw(pixel, new Rectangle(bx - 1, by - 1, box + 2, 2), new Rectangle(0, 0, 1, 1), bd);
                    batch.Draw(pixel, new Rectangle(bx - 1, by + box - 1, box + 2, 2), new Rectangle(0, 0, 1, 1), bd);
                    batch.Draw(pixel, new Rectangle(bx - 1, by - 1, 2, box + 2), new Rectangle(0, 0, 1, 1), bd);
                    batch.Draw(pixel, new Rectangle(bx + box - 1, by - 1, 2, box + 2), new Rectangle(0, 0, 1, 1), bd);

                    if (font != null)
                    {
                        string countSuffix = drop.Stack > 1 ? ("×" + drop.Stack.ToString(CultureInfo.InvariantCulture) + " ") : " ";
                        string tag = drop.Name + countSuffix + "[" + drop.ReasonTag + "]";
                        float sc = Math.Max(0.54f, Math.Min(0.76f, 0.62f / zoom));
                        Vector2 sz = font.MeasureString(tag) * sc;
                        float pw = sz.X + 12f;
                        float ph = 18f;
                        float px = cx - pw * 0.5f;
                        float py = by - ph - 6f;
                        UiTheme.DrawGlassPanel(batch, pixel, new F5Rect(px, py, pw, ph), UiTheme.TooltipBg, bd, false, true);
                        Utils.DrawBorderStringFourWay(batch, font, tag, px + 6f, py + 2f, drop.Accent, Color.Black, Vector2.Zero, sc);
                    }
                }

                // Draw directional compass arrow around player for distant or off-screen drops (Top 3)
                if ((!onScreen || drop.DistanceTiles > 12f) && arrowCount < 3)
                {
                    arrowCount++;
                    Vector2 delta = sPos - pScreen;
                    float len = delta.Length();
                    if (len > 4f)
                    {
                        Vector2 dir = delta / len;
                        float baseRad = 80f / Math.Max(0.5f, zoom) + (arrowCount - 1) * 8f;
                        float radius = Math.Min(len - 24f, baseRad);
                        if (radius > 26f)
                        {
                            Vector2 tip = pScreen + dir * radius;
                            Vector2 perp = new Vector2(-dir.Y, dir.X);
                            Color arrowCol = drop.Accent * (0.78f + 0.22f * pulse);
                            Vector2 backL = tip - dir * 9f + perp * 5.5f;
                            Vector2 backR = tip - dir * 9f - perp * 5.5f;
                            DrawLine(batch, pixel, tip, backL, arrowCol, 2.5f);
                            DrawLine(batch, pixel, tip, backR, arrowCol, 2.5f);
                            DrawLine(batch, pixel, tip - dir * 13f, tip - dir * 3f, arrowCol * 0.85f, 2f);

                            if (font != null)
                            {
                                string shortName = drop.Name.Length > 5 ? drop.Name.Substring(0, 5) : drop.Name;
                                string lbl = shortName + " " + ((int)Math.Round(drop.DistanceTiles)).ToString(CultureInfo.InvariantCulture) + "格";
                                float sc = Math.Max(0.50f, Math.Min(0.70f, 0.56f / zoom));
                                Vector2 lSz = font.MeasureString(lbl) * sc;
                                Vector2 lPos = tip + dir * 12f - lSz * 0.5f;
                                Utils.DrawBorderStringFourWay(batch, font, lbl, lPos.X, lPos.Y, drop.Accent, Color.Black, Vector2.Zero, sc);
                            }
                        }
                    }
                }
            }

            // Draw pinned Bestiary NPC radar highlights and directional arrows
            int npcArrowCount = 0;
            Color npcAccent = UiTheme.TopAccent;
            for (int i = 0; i < activeBestiaryNpcs.Count; i++)
            {
                TrackedBestiaryNpc target = activeBestiaryNpcs[i];
                Vector2 sPos = WorldToScreen(target.WorldCenter.X, target.WorldCenter.Y, gravity);
                bool onScreen = sPos.X >= -36f && sPos.X <= Main.screenWidth + 36f &&
                                sPos.Y >= -48f && sPos.Y <= Main.screenHeight + 48f;

                if (onScreen)
                {
                    int cx = (int)Math.Round(sPos.X);
                    int cy = (int)Math.Round(sPos.Y);
                    int box = 36;
                    int bx = cx - box / 2;
                    int by = cy - box / 2;
                    Color bd = npcAccent * (0.78f + 0.22f * pulse);
                    batch.Draw(pixel, new Rectangle(bx - 1, by - 1, box + 2, 2), new Rectangle(0, 0, 1, 1), bd);
                    batch.Draw(pixel, new Rectangle(bx - 1, by + box - 1, box + 2, 2), new Rectangle(0, 0, 1, 1), bd);
                    batch.Draw(pixel, new Rectangle(bx - 1, by - 1, 2, box + 2), new Rectangle(0, 0, 1, 1), bd);
                    batch.Draw(pixel, new Rectangle(bx + box - 1, by - 1, 2, box + 2), new Rectangle(0, 0, 1, 1), bd);

                    if (font != null)
                    {
                        string tag = "[图鉴追踪] " + target.Name;
                        float sc = Math.Max(0.54f, Math.Min(0.76f, 0.62f / zoom));
                        Vector2 sz = font.MeasureString(tag) * sc;
                        float pw = sz.X + 12f;
                        float ph = 18f;
                        float px = cx - pw * 0.5f;
                        float py = by - ph - 6f;
                        UiTheme.DrawGlassPanel(batch, pixel, new F5Rect(px, py, pw, ph), UiTheme.TooltipBg, bd, false, true);
                        Utils.DrawBorderStringFourWay(batch, font, tag, px + 6f, py + 2f, npcAccent, Color.Black, Vector2.Zero, sc);
                    }
                }

                if ((!onScreen || target.DistanceTiles > 12f) && npcArrowCount < 3)
                {
                    npcArrowCount++;
                    Vector2 delta = sPos - pScreen;
                    float len = delta.Length();
                    if (len > 4f)
                    {
                        Vector2 dir = delta / len;
                        float baseRad = 104f / Math.Max(0.5f, zoom) + (npcArrowCount - 1) * 8f;
                        float radius = Math.Min(len - 24f, baseRad);
                        if (radius > 28f)
                        {
                            Vector2 tip = pScreen + dir * radius;
                            Vector2 perp = new Vector2(-dir.Y, dir.X);
                            Color arrowCol = npcAccent * (0.78f + 0.22f * pulse);
                            Vector2 backL = tip - dir * 9f + perp * 5.5f;
                            Vector2 backR = tip - dir * 9f - perp * 5.5f;
                            DrawLine(batch, pixel, tip, backL, arrowCol, 2.5f);
                            DrawLine(batch, pixel, tip, backR, arrowCol, 2.5f);
                            DrawLine(batch, pixel, tip - dir * 13f, tip - dir * 3f, arrowCol * 0.85f, 2f);

                            if (font != null)
                            {
                                string shortName = target.Name.Length > 5 ? target.Name.Substring(0, 5) : target.Name;
                                string lbl = "图鉴·" + shortName + " " + ((int)Math.Round(target.DistanceTiles)).ToString(CultureInfo.InvariantCulture) + "格";
                                float sc = Math.Max(0.50f, Math.Min(0.70f, 0.56f / zoom));
                                Vector2 lSz = font.MeasureString(lbl) * sc;
                                Vector2 lPos = tip + dir * 12f - lSz * 0.5f;
                                Utils.DrawBorderStringFourWay(batch, font, lbl, lPos.X, lPos.Y, npcAccent, Color.Black, Vector2.Zero, sc);
                            }
                        }
                    }
                }
            }
        }

        private static void DrawLine(SpriteBatch batch, Texture2D pixel, Vector2 a, Vector2 b, Color color, float thickness)
        {
            Vector2 d = b - a;
            float len = d.Length();
            if (len < 0.5f) return;
            float rot = (float)Math.Atan2(d.Y, d.X);
            batch.Draw(pixel, a, new Rectangle(0, 0, 1, 1), color, rot, new Vector2(0f, 0.5f), new Vector2(len, thickness), SpriteEffects.None, 0f);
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
    }
}
