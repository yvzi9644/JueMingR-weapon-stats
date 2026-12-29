using System;
using System.Collections.Generic;
using System.Reflection;
using JueMingR.Features.Announcements;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.GameInput;
using Terraria.Map;

namespace JueMingR.TerrariaHost.ItemBrowser
{
    internal enum TargetIssue { None, EmptySlot, Unreceived, Unconfirmed, Unknown, Overlap, NotVisible }
    internal sealed class TargetValue
    {
        internal int ItemType, Quantity;
        internal bool EmptyAir, UiSlot, Literal, JoinItems;
        // Actor identity is distinct from dropped-item/location lifetime. Only
        // the gesture owner may release its pointer lock after proving UI origin.
        internal bool ActorIdentity;
        // Formatting (including confirmed air's Literal) is independent of
        // delivery eligibility. One uncertain primary invalidates the whole
        // announcement, even when reliable liquid/wire facts also exist.
        internal TargetIssue Issue;
        internal string LocalMessage;
        internal void Reject(TargetIssue issue, string message) { Issue = issue; LocalMessage = message; }
        internal NativeDisplayContents Display;
        internal Tile Placement;
        internal bool WallPlacement;
        internal int PlacementX, PlacementY, PlacementEntry;
        internal readonly List<string> Entries = new List<string>();
        internal readonly List<Func<bool>> Identity = new List<Func<bool>>();
        internal Vector2 WorldPoint;
        internal bool LocationBound;
        internal Rectangle WorldBounds;
        internal bool StillMatches()
        {
            if (LocationBound && !NativeTargetObservation.InView(Display?.VisibleBounds ?? WorldBounds)) return false;
            foreach (var check in Identity) if (!check()) return false;
            return Display == null || Display.StillMatches();
        }
    }
    internal static class NativeTargetObservation
    {
        private static readonly string[] airPhrases = {
            "这里毛都没有", "这里只有空气", "这里空空如也", "这里什么都没有", "这里啥也没有", "这里只有寂寞", "这里空得很彻底",
            "这里一片安静", "这里没有目标", "这里看起来很干净", "这里什么也没发现", "这里只有风经过", "这里空无一物", "这里没有东西",
            "这里连影子都没有", "这里值得路过", "这里确认是空气", "？！滚木！？", "一位慈祥的老奶奶"
        };
        private static readonly MethodInfo dangerous = typeof(Terraria.GameContent.Drawing.TileDrawing).GetMethod("IsTileDangerous", BindingFlags.NonPublic | BindingFlags.Static,
            null, new[] { typeof(Player), typeof(int), typeof(int), typeof(Tile), typeof(ushort) }, null);
        internal static string Name(string value) { return SafeChatText.CleanName(value, 80); }
        internal static string ItemName(int type)
        {
            if (type <= 0 || type >= ItemID.Count) return "";
            // Only native IDs create markup; localized/external names still pass
            // the same sanitizer. Quantity stays in text, not a clamped tag stack.
            return Name(Lang.GetItemNameValue(type)) + " [i:" + type.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]";
        }
        internal static TargetValue UiItem(int type, int quantity)
        {
            var value = new TargetValue { UiSlot = true, ItemType = type > 0 && type < ItemID.Count && quantity > 0 ? type : 0, Quantity = Math.Max(0, quantity) };
            if (value.ItemType > 0) value.Entries.Add(quantity + " 个 " + ItemName(type));
            else value.Reject(type == 0 || quantity == 0 ? TargetIssue.EmptySlot : TargetIssue.Unknown,
                type == 0 || quantity == 0 ? "这里是空槽，未发送宣告" : "物品资料无法确认，未发送宣告");
            return value;
        }
        internal static TargetValue World(Vector2 point, NativeItemCatalog catalog, bool announcement)
        {
            catalog.ObserveContext();
            var value = new TargetValue { LocationBound = true, WorldPoint = point,
                WorldBounds = new Rectangle((int)Math.Floor(point.X / 16) * 16, (int)Math.Floor(point.Y / 16) * 16, 16, 16) };
            if (Main.mapFullscreen) { value.Reject(TargetIssue.Unconfirmed, "大地图已打开，无法确定世界目标"); return value; }
            Point position = point.ToPoint();
            for (int i = 0; announcement && i < Main.player.Length && value.Entries.Count < 12; i++)
            {
                Player player = Main.player[i]; if (player == null || !player.active || player.dead || player.ghost || !player.Hitbox.Contains(position)) continue;
                int slot = i;
                value.Identity.Add(() => ReferenceEquals(Main.player[slot], player) && player.active && !player.dead && !player.ghost && InView(player.Hitbox));
                value.Entries.Add(Name(player.name) + " 生命 " + player.statLife + "/" + player.statLifeMax2 +
                    (i == Main.myPlayer ? "，魔力 " + player.statMana + "/" + player.statManaMax2 : ""));
            }
            for (int i = 0; announcement && i < Main.npc.Length && value.Entries.Count < 12; i++)
            {
                NPC npc = Main.npc[i]; if (npc == null || !npc.active || npc.hide || npc.life <= 0 || !npc.Hitbox.Contains(position)) continue;
                int slot = i, generation = npc.generation, type = npc.type, netId = npc.netID;
                value.Identity.Add(() => ReferenceEquals(Main.npc[slot], npc) && npc.generation == generation && npc.type == type && npc.netID == netId && npc.active && !npc.hide && npc.life > 0 && InView(npc.Hitbox));
                value.Entries.Add(Name(npc.FullName) + " 生命 " + npc.life + "/" + npc.lifeMax);
            }
            if (value.Entries.Count != 0) { value.LocationBound = false; value.ActorIdentity = true; if (value.Entries.Count >= 12) value.Entries.Add("目标较多，仅列出前 12 个"); return value; }
            if (DroppedItems(value, position, announcement)) return value;
            int x = (int)Math.Floor(point.X / 16), y = (int)Math.Floor(point.Y / 16);
            if (Main.tile == null || x < 0 || y < 0 || x >= Main.maxTilesX || y >= Main.maxTilesY || Main.netMode == 1 && (Main.sectionManager == null || !Main.sectionManager.TileLoaded(x, y)))
            { value.Reject(TargetIssue.Unreceived, "这里的世界资料尚未接收"); return value; }
            Tile tile = Main.tile[x, y]; if (tile == null) { value.Reject(TargetIssue.Unconfirmed, "这里暂时无法确认"); return value; }
            FreezeTileIdentity(value, tile, x, y);
            // Wires are an explicit product exception, never proof that another
            // dark/echo layer is visible. Keep their result independent below.
            var wires = new List<string>();
            if (tile.wire()) wires.Add("红线"); if (tile.wire2()) wires.Add("蓝线"); if (tile.wire3()) wires.Add("绿线"); if (tile.wire4()) wires.Add("黄线");
            bool lit = false; try { Color color = Lighting.GetColor(x, y); lit = color.R > 0 || color.G > 0 || color.B > 0; } catch { }
            bool echo = Main.ShouldShowInvisibleBlocksAndWalls();
            Tile targetTile = tile; int targetX = x, targetY = y; bool ambiguousJar = false;
            if (tile.active() && tile.type == 698)
            {
                // Native jar drawing uses only its upper tile. Coating/lighting
                // on the lower occupied cell does not control that sprite; freeze
                // the draw anchor too so coating it during cold capture cancels.
                targetY -= tile.frameY / 18 % 2;
                targetTile = NativeDisplayContents.Loaded(x, targetY) ? Main.tile[x, targetY] : null;
                if (targetTile == null || targetTile.type != 698 || targetTile.frameY != 0 || targetTile.frameX != tile.frameX) targetTile = null;
            }
            bool visibleTile = Visible(targetTile, targetX, targetY, echo);
            if (!tile.active() || tile.type == 323)
            {
                PalmHit palm; PalmHitState state = NativePalmGeometry.Resolve(point, out palm);
                if (state == PalmHitState.Found)
                {
                    targetTile = palm.Tile; targetX = palm.X; targetY = palm.Y; value.WorldBounds = palm.Bounds;
                    visibleTile = Visible(targetTile, targetX, targetY, echo);
                    if (!visibleTile) value.Reject(TargetIssue.NotVisible, "这里看不见东西");
                }
                else
                {
                    if (tile.type == 323 && tile.active()) visibleTile = false;
                    if (state == PalmHitState.Overlap) value.Reject(TargetIssue.Overlap, "可见树形重叠，无法确定目标，未发送宣告");
                    else if (state == PalmHitState.Unconfirmed) value.Reject(TargetIssue.Unconfirmed, "暂时无法确定这里的目标，未发送宣告");
                }
            }
            // The jar's native sprite is 36x44 over a 1x2 tile body. Resolve its
            // static visible footprint only when no foreground was hit; keep
            // liquid/wires/wall observations tied to the original cursor cell.
            if (!visibleTile && !tile.active() && value.Issue == TargetIssue.None) visibleTile = TryJar(point, x, y, echo, out targetTile, out targetX, out targetY, out ambiguousJar);
            if (visibleTile)
            {
                NaturalName natural = NativeNaturalNames.Resolve(targetTile);
                // Descriptive public identity is not a veto on an existing
                // reliable query placement (e.g. sapling -> native Acorn).
                // Invalid natural frames still cannot borrow that fallback.
                bool queryPlacement = !announcement && natural.Handled && natural.ItemType == 0 && natural.Description != null;
                value.Display = NativeDisplayContents.Capture(targetTile, targetX, targetY);
                if (targetX != x || targetY != y) FreezeTileIdentity(value, targetTile, targetX, targetY);
                value.Identity.Add(() => Visible(Main.tile[targetX, targetY], targetX, targetY, Main.ShouldShowInvisibleBlocksAndWalls()));
                int item = natural.Handled && !queryPlacement ? natural.ItemType : catalog.PlacedItem(targetTile);
                value.ItemType = value.Display != null && value.Display.ItemType > 0 ? value.Display.ItemType : item;
                value.Quantity = value.Display != null && value.Display.ItemType > 0 ? value.Display.Quantity : item > 0 ? 1 : 0;
                string body = item > 0 ? ItemName(item) : natural.Handled ? natural.Description : value.Display?.FallbackName ?? MapName(targetTile, targetX, targetY);
                if (value.Display != null && !value.Display.Known)
                {
                    // Unknown contents block the entire announcement. Query
                    // may still know this complete carrier's own item ID;
                    // StillMatches retains body/entity/visibility validation.
                    if (announcement) value.ItemType = value.Quantity = 0;
                    value.Reject(TargetIssue.Unconfirmed, value.Display.UnconfirmedMessage);
                }
                else if (string.IsNullOrEmpty(body)) value.Reject(TargetIssue.Unknown, "无法确认这里的物件，未发送宣告");
                // Keep the original entry position for a bounded cold resolver.
                // Unknown placeholders are never formatted by the chat consumer.
                value.Entries.Add(value.Display == null ? body : value.Display.Describe(body));
                if ((!natural.Handled || queryPlacement) && (value.Display == null || value.Display.Known || !announcement)) FreezePlacement(value, targetTile, targetX, targetY, false, catalog);
            }
            else if (ambiguousJar) value.Reject(TargetIssue.Overlap, "可见物件重叠，无法确定目标，未发送宣告");
            if (lit && tile.liquid > 0 && (!tile.active() || !Main.tileSolid[tile.type] || Main.tileSolidTop[tile.type] || tile.inActive()))
                value.Entries.Add(tile.liquidType() == 1 ? "熔岩" : tile.liquidType() == 2 ? "蜂蜜" : tile.liquidType() == 3 ? "微光" : "水");
            if (wires.Count > 0) value.Entries.Add(string.Join("、", wires));
            if (tile.actuator()) value.Entries.Add("执行器");
            // WallDrawing.FullTile explicitly does not occlude walls behind an
            // echo-painted foreground when echo vision is off. Keep the wall's
            // own echo gate independent, including fullbright hidden walls.
            bool wallExposed = !tile.active() || tile.invisibleBlock() && !echo;
            if (value.Entries.Count == 0 && tile.wall > 0 && (!tile.invisibleWall() && tile.wall != 318 || echo) && (lit || tile.fullbrightWall() || tile.wall == 318 && echo) && wallExposed)
            {
                int item = catalog.WallItem(tile.wall); value.ItemType = item; value.Quantity = item > 0 ? 1 : 0;
                value.Entries.Add(item > 0 ? ItemName(item) : "背景墙");
                if (item <= 0) value.Reject(TargetIssue.Unknown, "背景墙资料无法确认，未发送宣告");
                FreezePlacement(value, tile, x, y, true, catalog);
            }
            // Reliable wires/liquid cannot turn an unseen foreground into a
            // successful partial declaration. A genuinely selected visible wall
            // retains its existing independent echo/lighting contract above.
            if (!visibleTile && tile.active() && value.ItemType == 0 && value.Issue == TargetIssue.None)
                value.Reject(TargetIssue.NotVisible, "这里看不见东西");
            if (value.Entries.Count == 0)
            {
                value.EmptyAir = value.Issue == TargetIssue.None && lit && !tile.active() && tile.wall == 0 && tile.liquid == 0;
                value.Literal = value.EmptyAir;
                // Vary Legacy's air phrases without consuming gameplay RNG.
                uint choice = unchecked((uint)x * 73856093u ^ (uint)y * 19349663u ^ (uint)Main.GameUpdateCount);
                if (value.EmptyAir && value.Issue == TargetIssue.None) value.Entries.Add(airPhrases[choice % airPhrases.Length]);
                else if (value.Issue == TargetIssue.None) value.Reject(TargetIssue.NotVisible, "这里看不见东西");
            }
            return value;
        }
        private static bool TryJar(Vector2 point, int x, int y, bool echo, out Tile tile, out int tx, out int ty, out bool ambiguous)
        {
            tile = null; tx = ty = 0; ambiguous = false;
            // At most twelve anchors, only on an explicit world gesture. Do
            // not inspect unreceived sections or call native placement helpers.
            for (int ax = x - 1; ax <= x + 1; ax++) for (int ay = y - 2; ay <= y + 1; ay++)
            {
                if (!NativeDisplayContents.Loaded(ax, ay)) continue;
                Tile candidate = Main.tile[ax, ay];
                if (candidate == null || !candidate.active() || candidate.type != 698 || candidate.frameY != 0 || candidate.frameX < 0 || candidate.invisibleBlock() && !echo) continue;
                int top = ay * 16 - 2;
                if (!NativeDisplayContents.Loaded(ax, ay - 1)) continue;
                Tile above = Main.tile[ax, ay - 1];
                if (above != null && above.active() && TileID.Sets.Platforms[above.type] && !above.halfBrick() && above.slope() == 0) top -= 8;
                if (point.X < ax * 16 - 10 || point.X >= ax * 16 + 26 || point.Y < top || point.Y >= top + 44) continue;
                if (!Visible(candidate, ax, ay, echo)) continue;
                // Multiple overlapping silhouettes are ambiguous. Leave the
                // target unknown rather than picking hidden neighbour contents.
                if (tile != null) { tile = null; ambiguous = true; return false; }
                tile = candidate; tx = ax; ty = ay;
            }
            return tile != null;
        }
        private static bool Visible(Tile tile, int x, int y, bool echo)
        {
            if (tile == null || !tile.active()) return false;
            bool hidden = tile.invisibleBlock() || tile.type == 541 || tile.type == 631 || tile.type == 19 && tile.frameY / 18 == 48;
            if (hidden && !echo) return false;
            // Native light-independent drawing still has its separate echo gate.
            if (tile.fullbrightBlock() || TileID.Sets.IgnoreDrawLightConditions[tile.type] || Main.tileGlowMask[tile.type] != -1 || Main.tileFlame[tile.type] ||
                tile.wall > 0 && (tile.wall == 318 || tile.fullbrightWall()) || NativeDisplayContents.JarGlows(tile, x, y)) return true;
            try { Color light = Lighting.GetColor(x, y); if (light.R > 0 || light.G > 0 || light.B > 0) return true; } catch { }
            return VisionReveals(tile, x, y);
        }
        // Main.DrawMouseOver uses the current source frame at Bottom, including
        // transparent edges. GetDrawHitbox may load an asset, so only call it
        // for an explicit gesture or its frozen identities, never on idle frames.
        private static bool TryDropBounds(WorldItem drop, out Rectangle bounds)
        {
            bounds = Rectangle.Empty;
            try
            {
                Rectangle frame = Item.GetDrawHitbox(drop.inner.type, null);
                if (frame.Width <= 0 || frame.Height <= 0) return false;
                Vector2 bottom = drop.Bottom;
                bounds = new Rectangle((int)(bottom.X - frame.Width * .5f), (int)(bottom.Y - frame.Height), frame.Width, frame.Height);
                return true;
            }
            catch (Exception error) when (!(error is OutOfMemoryException || error is StackOverflowException)) { return false; }
        }

        private static bool DroppedItems(TargetValue value, Point position, bool announcement)
        {
            WorldItem first = null;
            int slots = Math.Min(Main.maxItems, Main.item.Length);
            for (int i = 0; i < slots; i++)
            {
                WorldItem drop = Main.item[i];
                if (drop == null || !drop.active || drop.inner == null || drop.inner.IsAir) continue;
                if (!TryDropBounds(drop, out Rectangle draw))
                {
                    // A missing earlier frame cannot certify a later item or air.
                    value.Reject(TargetIssue.Unconfirmed, "暂时无法确认掉落物范围");
                    return true;
                }
                if (draw.Contains(position)) { first = drop; break; }
            }
            if (first == null) return false;
            int tx = (int)Math.Floor(first.Center.X / 16), ty = (int)Math.Floor(first.Center.Y / 16);
            var counts = new Dictionary<int, long>(); var order = new List<int>();
            // Keep Legacy's fixed neighbourhood, not a transitive flood fill.
            // One additional pass aggregates every type, instead of rescanning
            // the world-item array once for each co-located item.
            for (int index = 0; index < slots; index++)
            {
                var drop = Main.item[index];
                if (drop == null || !drop.active || drop.inner == null || drop.inner.IsAir || !announcement && drop.inner.type != first.inner.type ||
                    Math.Abs((int)Math.Floor(drop.Center.X / 16) - tx) > 1 || Math.Abs((int)Math.Floor(drop.Center.Y / 16) - ty) > 1) continue;
                long count; if (!counts.TryGetValue(drop.inner.type, out count)) order.Add(drop.inner.type);
                counts[drop.inner.type] = count + drop.inner.stack;
                int slot = index, type = drop.type, stack = drop.stack, prefix = drop.prefix, age = drop.timeSinceItemSpawned;
                Item item = drop.inner;
                value.Identity.Add(() => slot < Main.item.Length && ReferenceEquals(Main.item[slot], drop) && ReferenceEquals(drop.inner, item) && drop.active &&
                    drop.type == type && drop.stack == stack && drop.prefix == prefix && drop.timeSinceItemSpawned >= age &&
                    TryDropBounds(drop, out Rectangle draw) && InView(draw));
            }
            value.ItemType = first.inner.type; value.Quantity = (int)Math.Min(int.MaxValue, counts[first.inner.type]); value.JoinItems = announcement;
            value.LocationBound = false;
            foreach (int type in order) value.Entries.Add(counts[type] + " 个 " + ItemName(type));
            return true;
        }
        private static string MapName(Tile tile, int x, int y)
        {
            var counts = MapHelper.tileOptionCounts; var lookups = MapHelper.tileLookup; var legend = Lang._mapLegendCache;
            int type = tile.type;
            if (counts == null || lookups == null || legend == null || type >= counts.Length || type >= lookups.Length || counts[type] <= 0) return null;
            int option = 0;
            // These .8 options inspect neighbours or SceneMetrics. Use their
            // generic map label rather than reading unreceived neighbouring tiles.
            if (type != 80 && type != 529 && type != 530 && type != 461) MapHelper.GetTileBaseOption(x, y, type, tile, ref option);
            if (option < 0 || option >= counts[type]) return null;
            int index = lookups[type] + option;
            if (index < 0 || index >= legend.Length || legend[index] == null) return null;
            string text = Name(legend[index].Value); return text.Length == 0 ? null : text;
        }
        private static void FreezePlacement(TargetValue value, Tile tile, int x, int y, bool wall, NativeItemCatalog catalog)
        {
            if (catalog.PlacementReady) return;
            value.Placement = new Tile(); value.Placement.CopyFrom(tile);
            value.PlacementX = x; value.PlacementY = y; value.WallPlacement = wall; value.PlacementEntry = value.Entries.Count - 1;
        }
        private static void FreezeTileIdentity(TargetValue value, Tile tile, int x, int y)
        {
            var copy = new Tile(); copy.CopyFrom(tile);
            value.Identity.Add(() => NativeDisplayContents.Loaded(x, y) && ReferenceEquals(Main.tile[x, y], tile) && tile.isTheSameAs(copy));
        }
        internal static bool InView(Rectangle bounds)
        {
            Vector2 center = Main.screenPosition + PlayerInput.OriginalScreenSize / 2f;
            Vector2 half = PlayerInput.OriginalScreenSize / (2f * Main.GameViewMatrix.RenderZoom.X);
            return bounds.Right > center.X - half.X && bounds.Bottom > center.Y - half.Y && bounds.Left < center.X + half.X && bounds.Top < center.Y + half.Y;
        }
        internal static bool ResolvePlacement(TargetValue value, NativeItemCatalog catalog)
        {
            Tile observed = value.Placement, current = Main.tile[value.PlacementX, value.PlacementY];
            // Resolve only the frozen target. A changed tile cancels instead of
            // silently declaring a replacement after the bounded cold capture.
            if (current == null || current.type != observed.type || current.wall != observed.wall || current.frameX != observed.frameX || current.frameY != observed.frameY ||
                current.active() != observed.active() || current.invisibleBlock() != observed.invisibleBlock() || current.invisibleWall() != observed.invisibleWall()) return false;
            if (value.Display != null && !value.Display.StillMatches()) return false;
            int item = value.WallPlacement ? catalog.WallItem(observed.wall) : catalog.PlacedItem(observed);
            value.ItemType = value.Display != null && value.Display.ItemType > 0 ? value.Display.ItemType : item;
            value.Quantity = value.Display != null && value.Display.ItemType > 0 ? value.Display.Quantity : item > 0 ? 1 : 0;
            if (item > 0)
            {
                string name = ItemName(item); value.Entries[value.PlacementEntry] = value.Display == null ? name : value.Display.Describe(name);
                if (value.Issue == TargetIssue.Unknown) { value.Issue = TargetIssue.None; value.LocalMessage = null; }
            }
            value.Placement = null; return true;
        }
        private static bool VisionReveals(Tile tile, int x, int y)
        {
            Player player = Main.SceneMetrics?.PerspectivePlayer; if (player == null) return false;
            if (player.findTreasure && Main.IsTileSpelunkable(tile)) return true;
            Color color = Color.White;
            if (player.biomeSight && Main.IsTileBiomeSightable(tile.type, tile.frameX, tile.frameY, ref color)) return true;
            return player.dangerSense && dangerous != null && (bool)dangerous.Invoke(null, new object[] { player, x, y, tile, tile.type });
        }
    }
}
