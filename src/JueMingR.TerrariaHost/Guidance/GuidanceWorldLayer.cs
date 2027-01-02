using System;
using System.Globalization;
using JueMingR.Features.Guidance;
using JueMingR.TerrariaHost.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;

namespace JueMingR.TerrariaHost.Guidance
{
    internal sealed class GuidanceWorldLayer
    {
        private readonly HostGuidance host;
        internal readonly GuidanceText RareText = new GuidanceText(), MerchantText = new GuidanceText(), EquipmentText = new GuidanceText();
        internal readonly GuidanceText TreasureText = new GuidanceText();
        internal Func<bool> BrowserPicking;
        internal readonly GuidanceText PickText = new GuidanceText { FitSingleLine = true };
        private bool pickVisible, pickFailed;
        private Vector2 pickLabel;
        private readonly Rectangle[] reserved = new Rectangle[7];
        private int reservedCount;
        internal readonly NearbyTextOccupancy Occupancy = new NearbyTextOccupancy();
        private Texture2D arrow;
        private Matrix inverse;
        private Vector2 rarePoint, rareLabel, merchantLabel, equipmentLabel;
        private Vector2 treasurePoint, treasureLabel;
        private int treasureDistance = -1;
        private string treasureName, treasureContent;
        private float treasureRotation;
        private Color treasureColor;
        private bool treasureVisible, treasureTextVisible;
        private float rotation, alpha, arrowScale;
        private Color rareColor, merchantColor;
        private bool rareVisible, rareOutside, merchantVisible, equipmentVisible;
        private int failed, rareDistance = -1, merchantDistance = -1;
        private string rareName, location, rareContent, merchantContent;
        private int resourcesChanged;
        internal GuidanceWorldLayer(HostGuidance host) { this.host = host; Terraria.Localization.LanguageManager.Instance.OnLanguageChanged += ResourcesChanged; }
        private void ResourcesChanged(Terraria.Localization.LanguageManager manager) { System.Threading.Interlocked.Exchange(ref resourcesChanged, 1); }
        internal void Stop() { Terraria.Localization.LanguageManager.Instance.OnLanguageChanged -= ResourcesChanged; }
        // Later directional hints reserve only the merchant label actually visible in this pass.
        internal Rectangle MerchantBounds => merchantVisible && host.CanDraw
            ? new Rectangle((int)merchantLabel.X, (int)merchantLabel.Y, (int)Math.Ceiling(MerchantText.Width), (int)Math.Ceiling(MerchantText.Height))
            : Rectangle.Empty;
        internal int Failures { get { return failed; } }
        internal bool DisplaySuspended => failed == 15 && System.Threading.Volatile.Read(ref resourcesChanged) == 0;
        internal void Recover(GuidanceKind kind)
        { failed &= ~(1 << (int)kind); if (kind == GuidanceKind.Rare) RareText.Invalidate(); else if (kind == GuidanceKind.Merchant) MerchantText.Invalidate(); else if (kind == GuidanceKind.Equipment) EquipmentText.Invalidate(); else if (kind == GuidanceKind.Treasure) TreasureText.Invalidate(); }
        internal F5.F5FailureReport Report { get; set; }
        internal void DisplayFailed(){Clear();failed=15;}
        internal void Reset(){Clear();failed=0;}
        internal void Clear()
        {
            rareVisible = rareOutside = merchantVisible = equipmentVisible = treasureVisible = treasureTextVisible = pickVisible = pickFailed = false; Occupancy.Clear();
            if (arrow != null) { try { arrow.Dispose(); } catch (Exception error) { Report?.Report("guidance", "dispose", error, "cleanup-incomplete"); } arrow = null; }
        }
        internal static Vector2 Project(Vector2 world, Matrix zoom)
        {
            Vector2 p = world - Main.screenPosition;
            if (Main.LocalPlayer.gravDir == -1) p.Y = Main.screenHeight - p.Y;
            return Vector2.Transform(p, zoom);
        }
        internal void Prepare()
        {
            try{PrepareCore();}
            catch(Exception error)
            {
                if(error is OutOfMemoryException || error is AccessViolationException)throw;
                DisplayFailed();
                Report?.Report("guidance", "prepare", error, "display-suspended");
            }
        }
        private void PrepareCore()
        {
            // Resource replacement is an explicit lifetime event, even while
            // no failed display currently has observation demand.
            if(System.Threading.Interlocked.Exchange(ref resourcesChanged,0)!=0)
            {failed=0;pickFailed=false;PickText.Invalidate();RareText.Invalidate();MerchantText.Invalidate();EquipmentText.Invalidate();TreasureText.Invalidate();}
            if(failed==15){Clear();return;}
            if(host.CanDraw && (host.Equipment.Alpha>0 || BrowserPicking?.Invoke()==true))Occupancy.Capture();else Occupancy.Clear();
            ProjectPresentation();
        }
        // No discovery or future calculation here. Reproject the prepared
        // facts and cached text against this Draw's final camera/matrices.
        private void ProjectPresentation()
        {
            if (System.Threading.Interlocked.Exchange(ref resourcesChanged, 0) != 0)
            { failed=0;pickFailed=false;PickText.Invalidate();RareText.Invalidate(); MerchantText.Invalidate(); EquipmentText.Invalidate(); TreasureText.Invalidate(); }
            rareVisible = rareOutside = merchantVisible = equipmentVisible = treasureVisible = treasureTextVisible = pickVisible = false;
            if (!host.CanDraw || !WorldPresentation.CanDraw || Main.GameViewMatrix == null) return;
            bool picking = BrowserPicking?.Invoke() == true;
            if (!picking) pickFailed = false;
            if (!picking && !host.Rare.Visible && !host.Merchant.Visible && host.Equipment.Alpha <= 0 && !host.Treasure.HasValue) { Occupancy.Clear(); return; }
            Matrix zoom = Main.GameViewMatrix.ZoomMatrix;
            if (zoom.M11 <= 0 || zoom.M22 <= 0 || float.IsNaN(zoom.M11) || float.IsNaN(zoom.M22)) return;
            // Text shares the information HUD's UI scale, while anchors and
            // the circle remain in physical pixels, independent of Game zoom.
            float uiScale = Main.UIScaleMatrix.M11;
            if (uiScale <= 0 || float.IsNaN(uiScale) || float.IsInfinity(uiScale)) return;
            inverse = Matrix.Invert(zoom);
            Vector2 center = Main.LocalPlayer.Center, player = Project(center, zoom);
            float width = Main.screenWidth, height = Main.screenHeight;
            var font = FontAssets.MouseText?.Value;
            float aspect = Math.Max(zoom.M11 / zoom.M22, zoom.M22 / zoom.M11);
            Vector2 treasureAnchor = player, rareAnchor = player;
            try
            {
                if ((failed & 8) == 0 && host.Treasure.HasValue)
                {
                    Vector2 target = host.Treasure.Value, point = Project(target, zoom);
                    var style = host.Preferences.Value.Style(GuidanceKind.Treasure);
                    treasureColor = ColorFrom(style.Rgb);
                    var outer = DirectionProjection.Treasure(player.X, player.Y, point.X, point.Y, aspect);
                    if (outer.Visible && DirectionProjection.ShowArrow(center.X, center.Y, target.X, target.Y))
                    {
                        treasureAnchor = new Vector2((float)outer.X, (float)outer.Y);
                        treasurePoint = Vector2.Transform(treasureAnchor, inverse);
                        treasureRotation = (float)Math.Atan2(Math.Sin(outer.Angle) * inverse.M22, Math.Cos(outer.Angle) * inverse.M11);
                        treasureVisible = true;
                    }
                    // A nearby (even coincident) detector hit still identifies
                    // the treasure. Only the arrow needs a direction.
                    if (font != null)
                    {
                        int distance = DirectionProjection.Tiles(center.X, center.Y, target.X, target.Y);
                        if (treasureName != host.TreasureName || treasureDistance != distance)
                        {
                            treasureName = host.TreasureName;
                            treasureDistance = distance;
                            treasureContent = treasureName + "\n约" + distance.ToString(CultureInfo.InvariantCulture) + "格";
                        }
                        TreasureText.Prepare(font, treasureContent, style.Size / 100f * uiScale, width - 16);
                        treasureTextVisible = TreasureText.Height > 0 && TreasureText.Height <= height - 16;
                    }
                }
            }
            catch (Exception error) { Report?.Report("guidance-8", "prepare", error, "part-suspended"); failed |= 8; treasureVisible = treasureTextVisible = false; }
            try
            {
                if ((failed & 1) == 0 && host.Rare.Visible && Current(host.Rare.Target))
                {
                    var style = host.Preferences.Value.Style(GuidanceKind.Rare); rareColor = ColorFrom(style.Rgb);
                    var target = host.Rare.Target; Vector2 point = Project(new Vector2(target.DrawX, target.DrawY), zoom);
                    var pose = DirectionProjection.Circle(player.X, player.Y, point.X, point.Y, 46);
                    if (pose.Visible && DirectionProjection.ShowArrow(center.X, center.Y, target.X, target.Y))
                    {
                        rareAnchor = new Vector2((float)pose.X, (float)pose.Y);
                        rareVisible = true; rarePoint = Vector2.Transform(rareAnchor, inverse);
                        arrowScale = (float)pose.Scale;
                        rotation = (float)Math.Atan2(Math.Sin(pose.Angle) * inverse.M22, Math.Cos(pose.Angle) * inverse.M11);
                    }
                    if (font != null && !DirectionProjection.OnScreen(point.X, point.Y, width, height))
                    {
                        string name = (target.Identity as NPC)?.GivenOrTypeName; if (string.IsNullOrWhiteSpace(name)) name = "稀有生物";
                        int distance = DirectionProjection.Tiles(center.X, center.Y, target.X, target.Y);
                        if (name != rareName || distance != rareDistance)
                        { rareName = name; rareDistance = distance; rareContent = name + "\n约" + distance.ToString(CultureInfo.InvariantCulture) + "格"; }
                        RareText.Prepare(font, rareContent, style.Size / 100f * uiScale, width - 16);
                        rareOutside = RareText.Height > 0 && RareText.Height <= height - 16;
                    }
                }
            }
            catch (Exception error) { Report?.Report("guidance-1", "prepare", error, "part-suspended"); failed |= 1; rareVisible = rareOutside = false; }
            try
            {
                if ((failed & 2) == 0 && host.Merchant.Visible && Current(host.Merchant.Target) && font != null)
                {
                    var style = host.Preferences.Value.Style(GuidanceKind.Merchant); merchantColor = ColorFrom(style.Rgb);
                    var target = host.Merchant.Target; Vector2 point = Project(new Vector2(target.DrawX, target.DrawY), zoom);
                    if (!DirectionProjection.OnScreen(point.X, point.Y, width, height))
                    {
                        int distance = DirectionProjection.Tiles(Main.LocalPlayer.Center.X, Main.LocalPlayer.Center.Y, target.X, target.Y);
                        if (distance != merchantDistance || location != host.Location.Text)
                        { merchantDistance = distance; location = host.Location.Text; merchantContent = "旅商\n约" + distance.ToString(CultureInfo.InvariantCulture) + "格\n" + location; }
                        MerchantText.Prepare(font, merchantContent, style.Size / 100f * uiScale, width - 16);
                        var pose = DirectionProjection.Ellipse(point.X, point.Y, width, height);
                        merchantVisible = pose.Visible && MerchantText.Height <= height - 16;
                        merchantLabel = MerchantText.Clamp(new Vector2((float)pose.X, (float)pose.Y), width, height);
                    }
                }
            }
            catch (Exception error) { Report?.Report("guidance-2", "prepare", error, "part-suspended"); failed |= 2; merchantVisible = false; }
            try
            {
                alpha = host.Equipment.Alpha;
                if ((failed & 4) == 0 && alpha > 0 && font != null)
                {
                    EquipmentText.Prepare(font, EquipmentWarning.Text, uiScale, width - 16);
                    equipmentVisible = EquipmentText.Height <= height - 16;
                }
            }
            catch (Exception error) { Report?.Report("guidance-4", "prepare", error, "part-suspended"); failed |= 4; equipmentVisible = false; }
            if (picking && !pickFailed && font != null)
                try
                {
                    PickText.Prepare(font, "左键点击需要查询的物品，Esc/右键 取消", uiScale, width - 16);
                    pickVisible = PickText.Height > 0 && PickText.Height <= height - 16;
                }
                catch (Exception error) { pickFailed = true; Report?.Report("browser", "pick-hint", error, "display-suspended"); }
            if (equipmentVisible || pickVisible)
            {
                // Both labels share a single native occupancy pass and one
                // mirrored head anchor. Only the equipment warning fades.
                Vector2 head = Project(Main.LocalPlayer.gravDir == -1 ? Main.LocalPlayer.Bottom : Main.LocalPlayer.Top, zoom);
                float w = Math.Max(equipmentVisible ? EquipmentText.Width : 0, pickVisible ? PickText.Width : 0);
                float gap = equipmentVisible && pickVisible ? 4 : 0;
                float h = (equipmentVisible ? EquipmentText.Height : 0) + (pickVisible ? PickText.Height : 0) + gap;
                Vector2 top = Occupancy.Place(head - new Vector2(0, 26), w, h, width, height, zoom);
                if (equipmentVisible) equipmentLabel = top + new Vector2((w - EquipmentText.Width) / 2, 0);
                if (pickVisible) pickLabel = top + new Vector2((w - PickText.Width) / 2, h - PickText.Height);
            }
            else Occupancy.Clear();
            if (!rareOutside && !treasureTextVisible) return;
            // Reserve the final physical bounds, not the unzoomed world
            // positions. Text may move, but a bearing must never be clamped.
            reservedCount = 0;
            var body = new Vector2(Main.LocalPlayer.width * zoom.M11, Main.LocalPlayer.height * zoom.M22);
            Reserve(player - body / 2, body.X, body.Y);
            float guard = 15 * aspect;
            if (rareVisible) Reserve(rareAnchor - new Vector2(guard), 2 * guard, 2 * guard);
            if (treasureVisible) Reserve(treasureAnchor - new Vector2(guard), 2 * guard, 2 * guard);
            if (merchantVisible) Reserve(merchantLabel, MerchantText.Width, MerchantText.Height);
            if (equipmentVisible) Reserve(equipmentLabel, EquipmentText.Width, EquipmentText.Height);
            if (pickVisible) Reserve(pickLabel, PickText.Width, PickText.Height);
            if (rareOutside)
            {
                rareLabel = Place(RareText, rareAnchor, width, height);
                Reserve(rareLabel, RareText.Width, RareText.Height);
            }
            if (treasureTextVisible) treasureLabel = Place(TreasureText, treasureAnchor, width, height);
        }
        private void Reserve(Vector2 p, float width, float height)
        {
            reserved[reservedCount++] = new Rectangle((int)Math.Floor(p.X) - 4, (int)Math.Floor(p.Y) - 4,
                (int)Math.Ceiling(width) + 9, (int)Math.Ceiling(height) + 9);
        }
        private Vector2 Place(GuidanceText text, Vector2 anchor, float width, float height)
        {
            float y = anchor.Y + 24 + text.Height <= height - 8 ? anchor.Y + 24 : anchor.Y - 24 - text.Height;
            Vector2 preferred = text.Clamp(new Vector2(anchor.X, y + text.Height / 2), width, height);
            // First try the usual anchor. Only on collision consider the edges
            // of at most six occupied boxes, without scanning viewport pixels.
            Vector2 best = preferred;
            float bestCost = float.MaxValue;
            for (int x = 0; x <= 2 * reservedCount; x++)
            {
                float left = x == 0 ? preferred.X : x % 2 == 1 ? reserved[x / 2].Right : reserved[x / 2 - 1].Left - text.Width;
                if (left < 8 || left + text.Width > width - 8) continue;
                for (int j = 0; j <= 2 * reservedCount; j++)
                {
                    float top = j == 0 ? preferred.Y : j % 2 == 1 ? reserved[j / 2].Bottom : reserved[j / 2 - 1].Top - text.Height;
                    if (top < 8 || top + text.Height > height - 8) continue;
                    var candidate = new Vector2(left, top);
                    float cost = Vector2.DistanceSquared(candidate, preferred);
                    if (cost >= bestCost) continue;
                    int i = 0;
                    for (; i < reservedCount; i++)
                    {
                        Rectangle box = reserved[i];
                        if (left < box.Right && left + text.Width > box.Left && top < box.Bottom && top + text.Height > box.Top) break;
                    }
                    if (i != reservedCount) continue;
                    if (cost == 0) return candidate;
                    best = candidate;
                    bestCost = cost;
                }
            }
            return best;
        }
        private Texture2D Arrow(SpriteBatch batch)
        {
            if (arrow == null || arrow.IsDisposed || !ReferenceEquals(arrow.GraphicsDevice, batch.GraphicsDevice))
            { if (arrow != null) arrow.Dispose(); arrow = WorldTargets.WorldTargetWorldLayer.CreateArrow(batch.GraphicsDevice); }
            return arrow;
        }
        internal bool Draw()
        {
            if(failed==15)return true;
            if (!host.CanDraw || !WorldPresentation.CanDraw || Main.spriteBatch == null) return true;
            ProjectPresentation();
            SpriteBatch batch = Main.spriteBatch; var gold = new Color(255, 224, 96);
            try
            {
                if (rareVisible) batch.Draw(Arrow(batch), rarePoint, null, rareColor, rotation, new Vector2(10), new Vector2(inverse.M11, inverse.M22) * arrowScale, SpriteEffects.None, 0);
                if (rareOutside) RareText.Draw(batch, rareLabel, inverse, rareColor);
            }
            catch (Exception error) { Report?.Report("guidance-1", "draw", error, "part-suspended"); failed |= 1; rareVisible = rareOutside = false; }
            try
            {
                if (treasureVisible) batch.Draw(Arrow(batch), treasurePoint, null, treasureColor, treasureRotation,
                    new Vector2(10), new Vector2(inverse.M11, inverse.M22), SpriteEffects.None, 0);
                if (treasureTextVisible) TreasureText.Draw(batch, treasureLabel, inverse, treasureColor);
            }
            catch (Exception error) { Report?.Report("guidance-8", "draw", error, "part-suspended"); failed |= 8; treasureVisible = treasureTextVisible = false; }
            try { if (merchantVisible) MerchantText.Draw(batch, merchantLabel, inverse, merchantColor); } catch (Exception error) { Report?.Report("guidance-2", "draw", error, "part-suspended"); failed |= 2; merchantVisible = false; }
            try { if (equipmentVisible) EquipmentText.Draw(batch, equipmentLabel, inverse, gold * alpha); } catch (Exception error) { Report?.Report("guidance-4", "draw", error, "part-suspended"); failed |= 4; equipmentVisible = false; }
            try { if (pickVisible) PickText.Draw(batch, pickLabel, inverse, Color.White); }
            catch (Exception error) { pickVisible = false; pickFailed = true; Report?.Report("browser", "pick-hint", error, "display-suspended"); }
            return true;
        }
        private static bool Current(JueMingR.Platform.Guidance.GuidanceNpc target)
        {var n=target.Slot>=0 && Main.npc!=null && target.Slot<Main.npc.Length?Main.npc[target.Slot]:null;return n!=null && n.active && n.life>0 && ReferenceEquals(n,target.Identity) && n.generation==target.Generation && n.type==target.Type && n.netID==target.NetId;}
        private static Color ColorFrom(int rgb) { return new Color((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb); }
    }
}
