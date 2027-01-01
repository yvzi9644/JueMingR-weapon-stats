using System;
using JueMingR.Features.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;

namespace JueMingR.TerrariaHost.Blueprint
{
    internal sealed class BlueprintWorldLayer
    {
        private readonly HostBlueprint host;
        private readonly World.WorldTileObservation geometry;
        internal BlueprintWorldLayer(HostBlueprint host, World.WorldTileObservation geometry) { this.host = host; this.geometry = geometry; }
        internal void DrawZones()
        {
            if (host.HasSession && Rendering.WorldPresentation.CanDraw && Main.spriteBatch != null &&
                geometry.TryView(0,out var view)) host.Shell?.DrawZones(view);
            else host.Shell?.InvalidateZonePass();
        }
        private long displayedMapping = -1;
        internal long Pass { get; private set; }
        private BlueprintProjectionPlacement displayedCandidate;
        private long session, scene, revision;
        private Matrix zoom;
        private float gravity;
        internal void Suspend()
        {
            displayedMapping = -1;
            host.State.Interrupt();
            host.InterruptDisplayGesture();
        }
        internal bool Presented(long mapping) => displayedMapping == mapping && host.HasSession && session == host.UiSession &&
            (scene == host.SceneRevision || host.ProjectionMode == BlueprintProjectionMode.Following &&
             ReferenceEquals(displayedCandidate, host.ProjectionCandidate)) && revision == host.TrimPreviewRevision &&
            zoom == Main.GameViewMatrix.ZoomMatrix && gravity == Main.LocalPlayer.gravDir;
        internal bool DisplayedTarget(BlueprintProjectionPlacement target) => target != null &&
            target.WasDisplayed(Pass, target.OriginX, target.OriginY, false);
        private void BeginPass() { displayedMapping = -1; displayedCandidate = null; Pass++; }
        internal void Draw()
        {
            BeginPass();
            if (!host.HasSession || !Rendering.WorldPresentation.CanDraw || Main.spriteBatch == null) return;
            Platform.WorldTargets.WorldTargetView view;
            if (!geometry.TryView(0, out view)) return;
            if (host.Shell?.EditingZones == true) return;
            var pixel = TextureAssets.MagicPixel?.Value;
            if (pixel == null || pixel.IsDisposed) return;
            int right = view.X + view.Width, bottom = view.Y + view.Height;
            bool preview = host.ProjectionCandidate != null && host.ProjectionCandidateVisible && host.Pointer.HasPoint;
            if (host.ProjectionVisible || preview)
            {
                host.UpdateProjectionWindow(view);
                foreach (var fixedProjection in host.ProjectionScene)
                    if (!ReferenceEquals(fixedProjection, host.ProjectionMovingSource) &&
                        !DrawProjection(fixedProjection, fixedProjection.OriginX, fixedProjection.OriginY)) return;
                var projection = host.ProjectionCandidate;
                int ox = projection?.OriginX ?? 0, oy = projection?.OriginY ?? 0;
                if (preview) host.ProjectionPose(host.Pointer.CellX, host.Pointer.CellY, out ox, out oy);
                if (host.ProjectionCandidateVisible && (preview || projection?.Positioned == true) && !DrawProjection(projection, ox, oy)) return;
                foreach (var fixedProjection in host.ProjectionScene)
                    if (!ReferenceEquals(fixedProjection,host.ProjectionMovingSource) &&
                        Outline(fixedProjection.OriginX,fixedProjection.OriginY,fixedProjection.Summary.Width,fixedProjection.Summary.Height,view,
                            ReferenceEquals(fixedProjection,host.ProjectionEditTarget) ? Color.FromNonPremultiplied(255,210,75,220) : Color.FromNonPremultiplied(90,215,240,180)))
                        fixedProjection.RecordOutline(Pass);
                if (host.ProjectionEditing && host.ProjectionCandidateVisible && projection?.Summary != null)
                {
                    int x = ox + (projection.Summary.Width - 1) / 2, y = oy + (projection.Summary.Height - 1) / 2;
                    bool anchor = Cross(x, y);
                    // Following has no hit entity. A completely read, empty
                    // view is usable, but neither a pending core nor a missing
                    // on-screen sprite can be certified by the cross alone.
                    if (anchor && host.ProjectionMode == BlueprintProjectionMode.Following && preview &&
                        projection.Renderer.PreviewComplete && CoresReady(projection))
                        projection.RecordDisplay(Pass, ox, oy, false);
                    if (host.WaitingForPlacementRelease && host.ProjectionWaitHint != null && host.CanRetainEdit && !Main.hideUI)
                        DrawPlacementHint(x, y, host.ProjectionWaitHint);
                    Outline(ox, oy, projection.Summary.Width, projection.Summary.Height, view, Color.FromNonPremultiplied(255,210,75,220));
                }
            }
            bool red = host.CreatingRed || host.RemovingRed || host.RedRegions.Count != 0;
            if (red) DrawRed(view);
            if (host.TrimPointerVisible)
            {
                DrawTrimGeometry(host.TrimManualGeometry, 0, 0, view,
                    Color.FromNonPremultiplied(255,200,42,78), Color.FromNonPremultiplied(255,220,68,230));
                DrawTrimGeometry(host.TrimObjectGeometry, 0, 0, view,
                    Color.FromNonPremultiplied(255,180,36,96), Color.FromNonPremultiplied(255,230,75,245));
                var bounds = host.TrimDisplayBounds;
                if (host.TrimDragging && bounds.Width > 0 && bounds.Height > 0)
                {
                    FillClipped(bounds.Left, bounds.Top, bounds.Width, bounds.Height, view, Color.FromNonPremultiplied(255,190,32,65));
                    Outline(bounds.Left, bounds.Top, bounds.Width, bounds.Height, view, Color.Gold);
                }
                if (!host.TrimDragging && host.CanRetainEdit && host.Pointer.HasPoint)
                    FillClipped(host.Pointer.CellX, host.Pointer.CellY, 1, 1, view, Color.FromNonPremultiplied(255,207,35,155));
            }
            if (host.State.Active) DrawCapture(view, right, bottom);
            else if (!red && !host.TrimPointerVisible && !host.ProjectionVisible && !preview) return;
            CompletePass();
        }
        private void CompletePass()
        {
            // Input consumes this completed world layer alongside its separate
            // native UI certificate on the next mapping, never the next draw.
            session = host.UiSession; scene = host.SceneRevision; revision = host.TrimPreviewRevision;
            displayedCandidate = host.ProjectionCandidate;
            zoom = Main.GameViewMatrix.ZoomMatrix; gravity = Main.LocalPlayer.gravDir;
            displayedMapping = host.Input.Mapping;
        }
        private void DrawCapture(Platform.WorldTargets.WorldTargetView view, int right, int bottom)
        {
            // Enumerate only visible rows/spans. A solid world-sized selection
            // takes one fill per visible row, never one object/draw per tile.
            foreach (var span in host.State.Selection.EnumerateVisible(view.X, view.Y, right, bottom))
                Fill(span.Left, span.Y, span.RightExclusive, span.Y + 1, Color.FromNonPremultiplied(35, 125, 255, 70));
            var preview = host.State.Preview;
            if (host.State.Dragging && !preview.IsEmpty)
            {
                int l = Math.Max(view.X, preview.Left), t = Math.Max(view.Y, preview.Top), r = Math.Min(right, preview.RightExclusive), b = Math.Min(bottom, preview.BottomExclusive);
                if (l < r && t < b) Fill(l, t, r, b, Color.FromNonPremultiplied(65, 155, 255, 95));
            }
            // A legal empty outer Update revokes new action permission, while
            // Draw may continue. Present the retained point without replaying
            // input; actual focus/UI/session rejection still hides stale points.
            if (host.CanRetainEdit && host.Pointer.HasPoint)
            {
                int x = host.Pointer.CellX, y = host.Pointer.CellY;
                if (x >= 0 && y >= 0 && x < Main.maxTilesX && y < Main.maxTilesY) {
                    Fill(x, y, x + 1, y + 1, Color.FromNonPremultiplied(80, 180, 255, 150));
                }
            }
        }
        private void DrawRed(Platform.WorldTargets.WorldTargetView view)
        {
            var box = new BlueprintRectangle(view.X, view.Y, view.X + view.Width, view.Y + view.Height);
            var fill = Color.FromNonPremultiplied(255, 45, 58, host.CreatingRed ? 90 : 58);
            foreach (var span in host.VisibleRed(box))
                Fill(span.Left, span.Y, span.RightExclusive, span.Y + 1, fill);
            var drag = host.RedDragBounds;
            if (!drag.IsEmpty) Outline(drag.Left, drag.Top, drag.RightExclusive - drag.Left, drag.BottomExclusive - drag.Top, view, Color.OrangeRed);
            if ((host.CreatingRed || host.RemovingRed) && host.CanRetainEdit && host.Pointer.HasPoint)
            {
                int x = host.Pointer.CellX, y = host.Pointer.CellY;
                FillClipped(x, y, 1, 1, view, Color.FromNonPremultiplied(255, 42, 50, 170));
                Outline(x, y, 1, 1, view, Color.OrangeRed);
            }
        }
        private static bool CoresReady(BlueprintProjectionPlacement item)
        {
            var area = item.Coverage;
            int size = item.CoreSize;
            if (!item.Opened || area.Width <= 0 || area.Height <= 0 ||
                ReferenceEquals(item.DrawFailureView, item.View)) return false;
            for (int y = area.Top; y < area.Bottom; y += size)
                for (int x = area.Left; x < area.Right; x += size)
                    if (!item.Windows.ContainsKey(new BlueprintProjectionBounds(x, y, size, size))) return false;
            return true;
        }
        private bool DrawProjection(BlueprintProjectionPlacement projection, int x, int y)
        {
            projection.Renderer.ObservePoint(projection.View.SourceX(host.Pointer.CellX - x), host.Pointer.CellY - y);
            projection.Renderer.Draw(x, y, projection.Summary.Width,projection.MirroredHorizontally);
            string error; if (projection.Renderer.TryTakeError(out error)) { host.ProjectionDrawFailed(projection, error); return false; }
            if (projection.Renderer.Submitted && (!ReferenceEquals(host.ProjectionCandidate,projection) ||
                host.ProjectionMode != BlueprintProjectionMode.Following && projection.Renderer.PreviewComplete))
                projection.RecordDisplay(Pass,x,y,projection.Renderer.SubmittedPoint);
            return true;
        }
        private static void DrawTrimGeometry(BlueprintTrimGeometry selected,int originX,int originY,Platform.WorldTargets.WorldTargetView view,Color fill,Color edgeInk)
        {
            if (selected == null || !selected.HasContent) return;
            int left=view.X-originX,top=view.Y-originY,right=left+view.Width,bottom=top+view.Height;
            foreach (BlueprintSpan span in selected.EnumerateVisible(left,top,right,bottom))
                Fill(originX+span.Left,originY+span.Y,originX+span.RightExclusive,originY+span.Y+1,fill);
            // Geometry was transformed to this fixed instance pose at admission.
            // Query its numeric visible edges; Draw never walks old selections,
            // object IDs, or complete source footprints to discover visibility.
            foreach (BlueprintTrimEdge edge in selected.EnumerateVisibleEdges(left,top,right,bottom))
            {
                if (edge.Side == BlueprintTrimEdgeSide.Top || edge.Side == BlueprintTrimEdgeSide.Bottom)
                {
                    float y=(originY+edge.Fixed)*16f;
                    if (edge.Side == BlueprintTrimEdgeSide.Bottom) y--;
                    FillPixels((originX+edge.Start)*16f,y,(originX+edge.EndExclusive)*16f,y+1,edgeInk);
                }
                else
                {
                    float x=(originX+edge.Fixed)*16f;
                    if (edge.Side == BlueprintTrimEdgeSide.Right) x--;
                    FillPixels(x,(originY+edge.Start)*16f,x+1,(originY+edge.EndExclusive)*16f,edgeInk);
                }
            }
        }
        private static void DrawPlacementHint(int x, int y, string text)
        {
            var font = FontAssets.MouseText?.Value;
            if (font == null) return;
            // The existing batch uses the game matrix. Clamp in screen space
            // before undoing its zoom, keeping the prompt readable at the edges.
            Matrix zoom = Main.GameViewMatrix.ZoomMatrix;
            if (!(zoom.M11 > 0 && zoom.M22 > 0)) return;
            Vector2 center = Main.ReverseGravitySupport(new Vector2(x * 16f + 8, y * 16f + 8) - Main.screenPosition);
            Vector2 point = Vector2.Transform(center, zoom);
            Vector2 size = font.MeasureString(text);
            point.X = Math.Max(4, Math.Min(Main.screenWidth - size.X - 4, point.X - size.X / 2));
            point.Y = Math.Max(4, Math.Min(Main.screenHeight - size.Y - 4, point.Y + 24));
            point = Vector2.Transform(point, Matrix.Invert(zoom));
            Utils.DrawBorderStringFourWay(Main.spriteBatch, font, text, point.X, point.Y, Color.Gold, Color.Black, Vector2.Zero, 1f / zoom.M11);
        }
        private static bool Cross(int x, int y)
        {
            if (x < 0 || y < 0 || x >= Main.maxTilesX || y >= Main.maxTilesY) return false;
            var center = Main.ReverseGravitySupport(new Vector2(x * 16f + 8, y * 16f + 8) - Main.screenPosition);
            var pixel = TextureAssets.MagicPixel.Value; var ink = Color.FromNonPremultiplied(120, 220, 255, 210);
            var horizontal = new Rectangle((int)center.X - 6, (int)center.Y - 1, 13, 2);
            var vertical = new Rectangle((int)center.X - 1, (int)center.Y - 6, 2, 13);
            Main.spriteBatch.Draw(pixel, horizontal, ink);
            Main.spriteBatch.Draw(pixel, vertical, ink);
            return Visible(horizontal) || Visible(vertical);
        }
        private static bool Visible(Rectangle rect)
        {
            Matrix transform = Main.GameViewMatrix.ZoomMatrix;
            var first = Vector2.Transform(new Vector2(rect.Left, rect.Top), transform);
            var last = Vector2.Transform(new Vector2(rect.Right, rect.Bottom), transform);
            return Math.Max(0, first.X) < Math.Min(Main.screenWidth, last.X) &&
                Math.Max(0, first.Y) < Math.Min(Main.screenHeight, last.Y);
        }
        private static bool Outline(int x, int y, int width, int height, Platform.WorldTargets.WorldTargetView view, Color color)
        {
            // Clip the four real edges before pixel conversion. Very large
            // offscreen bounds never become overflowing destination rectangles.
            int right = x + width, bottom = y + height, vr = view.X + view.Width, vb = view.Y + view.Height;
            int l = Math.Max(x, view.X), r = Math.Min(right, vr), t = Math.Max(y, view.Y), b = Math.Min(bottom, vb);
            if (l >= r || t >= b) return false;
            bool visible = false;
            void Edge(float x1, float y1, float x2, float y2)
            {
                // A visible tile may have its one-pixel edge entirely outside
                // the screen. Test the submitted integer rectangle after gravity
                // and the game layer's positive, axis-aligned zoom. An earlier
                // visible edge never suppresses submission of the remaining ones.
                Rectangle rect = FillPixels(x1, y1, x2, y2, color);
                if (!visible && rect.Width > 0 && rect.Height > 0) visible = Visible(rect);
            }
            if (y >= view.Y) Edge(l * 16f, y * 16f, r * 16f, y * 16f + 1);
            if (bottom <= vb) Edge(l * 16f, bottom * 16f - 1, r * 16f, bottom * 16f);
            if (x >= view.X) Edge(x * 16f, t * 16f, x * 16f + 1, b * 16f);
            if (right <= vr) Edge(right * 16f - 1, t * 16f, right * 16f, b * 16f);
            return visible;
        }
        private static void Fill(int left, int top, int right, int bottom, Color color)
        { FillPixels(left * 16f, top * 16f, right * 16f, bottom * 16f, color); }
        private static void FillClipped(int left,int top,int width,int height,Platform.WorldTargets.WorldTargetView view,Color color)
        {
            int l=Math.Max(left,view.X),t=Math.Max(top,view.Y),r=Math.Min(left+width,view.X+view.Width),b=Math.Min(top+height,view.Y+view.Height);
            if(l<r && t<b)Fill(l,t,r,b,color);
        }
        private static Rectangle FillPixels(float left, float top, float right, float bottom, Color color)
        {
            Vector2 a = Main.ReverseGravitySupport(new Vector2(left, top) - Main.screenPosition);
            Vector2 b = Main.ReverseGravitySupport(new Vector2(right, bottom) - Main.screenPosition);
            var destination = new Rectangle((int)Math.Min(a.X, b.X), (int)Math.Min(a.Y, b.Y),
                (int)Math.Abs(b.X - a.X), (int)Math.Abs(b.Y - a.Y));
            Main.spriteBatch.Draw(TextureAssets.MagicPixel.Value, destination, color);
            return destination;
        }
    }
}
