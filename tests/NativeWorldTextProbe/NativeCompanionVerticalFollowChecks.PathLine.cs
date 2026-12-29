using System;
using System.IO;
using System.Linq;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        // The owner stands below the wall. Only the worker can explain why
        // the selected step first travels left, away from the target on the right.
        internal static void PathLine(object context, object host, object profiles, Player human,
            ProbeGraphics graphics = null, string output = null)
        {
            // A flat approach may now be walked. Keep it and repeat with a
            // raised shelf forcing a genuine airborne forecast.
            PathDetour(host, profiles, human, false, graphics, output);
            PathDetour(host, profiles, human, true, null, null);
            BlockedPath(host, profiles, human, graphics, output);
            if (graphics == null)
            {
                PathTeam(context, host, profiles, human);
                LongPath(host, profiles, human);
            }
            Console.WriteLine("PASS PATH LINE " + (graphics == null ? "CPU view" : "XNA overlay"));
        }

        private static void PathDetour(object host, object profiles, Player human, bool jumpRequired, ProbeGraphics graphics, string output)
        {
            const int upper = 60, lower = 70;
            using (var run = new Scenario(host, profiles, human, jumpRequired ? "越障队友" : "队友", RoomX(60), upper, () =>
            {
                Fill(45, 69, upper, TileID.Stone);
                if (jumpRequired) for (int y = upper - 3; y < upper; y++) Fill(45, 55, y, TileID.Stone);
                Fill(30, 95, lower, TileID.Stone);
                for (int y = upper - 20; y < upper; y++) Fill(70, 70, y, TileID.Stone);
            }))
            {
                human.Bottom = new Vector2(RoomX(82), lower * 16);
                var nav = Navigator(run.Actor);
                var planner = NavigationType(host.GetType().Assembly, "CompanionRoutePlanner");
                run.StepOwner(Vector2.Zero);
                // One completed search provides a deterministic, unconsumed bend.
                // Regular movement checks continue to run without this barrier.
                NativeQuickItemChecks.Until(() => !(bool)planner.GetProperty("Busy", ReflectionMembers).GetValue(null));
                if (!jumpRequired)
                {
                    for (int i = 0; i < 25; i++) run.StepOwner(Vector2.Zero);
                }
                else
                {
                    bool launched = false;
                    for (int tick = 0; tick < 120; tick++)
                    {
                        run.StepOwner(Vector2.Zero);
                        if (tick % 15 == 0)
                            Console.WriteLine($"PATH takeoff t={tick} body={run.Body.Bottom}/{run.Body.velocity} {PlanStatus(nav)} {RouteTrace(nav)}");
                        if (run.Body.velocity.X >= 0 || run.Body.velocity.Y >= -1f ||
                            !(bool)Get(nav, "ActionCommitted") || GetOptional(nav, "route") == null) continue;
                        launched = true;
                        break;
                    }
                    Require(launched, "the raised shelf forces a genuine detour jump");
                }
                var route = Get(nav, "route");
                Require(!(bool)Get(route, "Partial") && run.Body.velocity.X < 0, "a real detour begins away from the lower owner");
                var view = PrepareLine(host, run.Actor);
                int count = (int)Get(view, "Count"), local = (int)Get(view, "ShortCount");
                var points = (Vector2[])Get(view, "Points");
                int cursor = (int)Get(route, "Cursor"), frame = (int)Get(nav, "programFrame");
                var forecast = new Vector2[160];
                int future = (int)Call(nav, "CopyPredictedTrail", forecast);
                var center = run.Body.Center + run.Body.netOffset;
                Vector2 end = forecast[Math.Max(0, future - 1)] + (center - run.Body.position);
                Console.WriteLine($"PATH detour local={local}/{future} total={count} cursor={cursor} join={Get(view, "RouteStart")} status={Get(view, "Status")} jumpRequired={jumpRequired} action={Get(Get(nav, "program"), "Kind")}");
                Require(future > 2 && local > 2 && points[0] == center && Vector2.Distance(points[local - 1], end) < 1f &&
                    points[local - 1].X < center.X && (!jumpRequired || points.Take(local).Min(p => p.Y) < center.Y - 10f),
                    "the forecast starts at this body, bends over a raised shelf and ends on its predicted landing");
                var vertices = (Vector2[])Get(route, "Points");
                var offset = center - run.Body.Bottom;
                Require((int)Get(view, "RouteStart") == local - 1 && count > local &&
                    points[count - 1] == vertices[vertices.Length - 1] + offset &&
                    points[count - 1].Y > points[local - 1].Y + 100 && points[count - 1].X > center.X,
                    "the remaining coarse direction continues at the landing, drops below the wall and then turns right");
                // Keep the original vertex order. A real edge drop must
                // first clear the upper support, then descend in the free column.
                var moves = (Array)Get(route, "Moves");
                int drop = Enumerable.Range(cursor, moves.Length - cursor).Single(i =>
                    moves.GetValue(i).ToString() == "EdgeDrop" && vertices[i + 1].Y == lower * 16);
                var corner = new Vector2(vertices[drop + 1].X, vertices[drop].Y) + offset;
                int bend = Array.FindIndex(points, local, count - local, p => Vector2.DistanceSquared(p, corner) < .01f);
                Require(bend >= local && bend < count - 1 && points[bend + 1] == vertices[drop + 1] + offset &&
                    points[bend + 1].X == points[bend].X && points[bend].X < 45 * 16,
                    "a real edge drop clears the stone lip before descending outside it");
                int next = cursor + 1;
                for (int i = local; i < count; i++)
                {
                    if (i == bend) { next = drop + 1; continue; }
                    while (next < vertices.Length && Vector2.DistanceSquared(points[i], vertices[next] + offset) > .01f) next++;
                    Require(next++ < vertices.Length, "each displayed coarse vertex follows actual route progress");
                }
                Require((string)Get(view, "Status") == "正在绕路" && GetOptional(view, "Stop") == null && GetOptional(view, "Marker") == null,
                    "a valid uphill jump along a detour is neither a blockage nor a gap");
                if (graphics != null)
                {
                    Main.screenPosition = new Vector2(540, 620);
                    Main.UIScale = 1;
                    PlayerInput.CacheOriginalScreenDimensions();
                    var pixels = PathPixels(graphics, host);
                    int painted = pixels.Count(p => p.A > 0);
                    int below = pixels.Skip(430 * Main.screenWidth).Count(p => p.A > 0);
                    Console.WriteLine($"PATH pixels={painted} lower={below} body={run.Body.Bottom} routePoints={((Vector2[])Get(route, "Points")).Length}");
                    SavePath(graphics, host, run.Body, human, output, "detour");
                    CheckPathPixels(graphics, host, run.Body, pixels);
                    Main.mapFullscreen = true;
                    try { Require(PathPixels(graphics, host).All(c => c.A == 0), "the full-screen map hides the path and its labels"); }
                    finally { Main.mapFullscreen = false; }
                    Require(below > 120, "the actual overlay continues below the bend instead of stopping at the local forecast");
                    // The lower horizontal run has both ink and regular gaps.
                    int runs = 0;
                    bool visible = false;
                    for (int x = 220; x < 720; x++)
                    {
                        bool paintedHere = pixels[479 * Main.screenWidth + x].B > 150;
                        if (paintedHere && !visible) runs++;
                        visible = paintedHere;
                    }
                    Require(runs >= 20, "the coarse lower section is visibly dashed, distinct from the short forecast");
                }
                IneligibleActors(host, run.Actor, view, graphics);
                Require((int)Get(route, "Cursor") == cursor && (int)Get(nav, "programFrame") == frame &&
                    ReferenceEquals(route, Get(nav, "route")), "reading and drawing never advance the worker path or local motion");
                human.Bottom -= new Vector2(160, 0);
                run.StepOwner(Vector2.Zero);
                Require((!jumpRequired || (bool)Get(nav, "ActionCommitted")) && (int)Get(PrepareLine(host, run.Actor), "RouteStart") == -1,
                    "a moved goal retires the long line even during the retained jump");
                Call(nav, "ResetPosition");
                Require(!(bool)Call(host, "TryPreparePathLine", run.Actor), "reset has no leftover path to display");
            }
        }

        private static object PrepareLine(object host, object actor)
        {
            Require((bool)Call(host, "TryPreparePathLine", actor), "the current eligible actor exposes a path through the production drawing gate");
            var view = Get(host, "pathView");
            int count = (int)Get(view, "Count"), local = (int)Get(view, "ShortCount");
            Require(count >= local && local >= 1 && local <= 121 && count - local <= 128 &&
                count <= ((Vector2[])Get(view, "Points")).Length && (int)Get(view, "RouteReads") <= 224,
                "local forecast, displayed suffix and search visits have separate bounds");
            return view;
        }

        private static void ToggleLine(object host, object actor)
        {
            var profile = Get(actor, "Profile");
            Call(host, "ToggleCompanionSetting", Get(profile, "OwnerId"), Get(profile, "Id"), CompanionSetting.PathLine);
        }

        private static void IneligibleActors(object host, object actor, object view, ProbeGraphics graphics)
        {
            ToggleLine(host, actor);
            Require(!(bool)Call(host, "TryPreparePathLine", actor), "the real configuration switch gates this actor");
            if (graphics != null)
                Require(PathPixels(graphics, host).All(p => p.A == 0), "a disabled line paints no text, marker or path pixels");
            ToggleLine(host, actor);
            foreach (string field in new[] { "Ready", "Closing", "Faulted", "RetiringForOwner" })
            {
                bool saved = (bool)Get(actor, field);
                Set(actor, field, !saved);
                try { Require(!(bool)Call(host, "TryPreparePathLine", actor), "the overlay rejects an ineligible actor: " + field); }
                finally { Set(actor, field, saved); }
            }
            var stamp = (uint)Get(actor, "LastUpdate");
            Set(actor, "LastUpdate", stamp - 1);
            try { Require(!(bool)Call(host, "TryPreparePathLine", actor), "a skipped update cannot replay the previous trajectory"); }
            finally { Set(actor, "LastUpdate", stamp); }
            Require(ReferenceEquals(view, PrepareLine(host, actor)), "a restored actor reuses the host's one scratch view");
        }

        private static void PathTeam(object context, object host, object profiles, Player human)
        {
            const int floor = 85;
            var start = new Vector2(RoomX(45), floor * 16);
            using (var run = new NativeFollowWorld(context, host, profiles, human, "path-pair", start,
                new Vector2(RoomX(96), floor * 16), () => PlaceFixtureStrip(25, 141, floor, TileID.Stone)))
            {
                run.JoinPeer("path-peer", start + new Vector2(140, 0));
                for (int i = 0; i < 25; i++) run.Step();
                ToggleLine(host, run.Actor);
                var second = PrepareLine(host, run.PeerActor);
                var points = (Vector2[])Get(second, "Points");
                Require(points[0] == run.Peer.Center + run.Peer.netOffset && !(bool)Call(host, "TryPreparePathLine", run.Actor),
                    "hiding one actor does not suppress a second actor's current path");
                var previous = run.Body.Center;
                for (int i = 0; i < 24; i++) run.Step();
                ToggleLine(host, run.Actor);
                Require(run.Body.Center.X > previous.X + 32 && ReferenceEquals(second, PrepareLine(host, run.Actor)) &&
                    points[0] == run.Body.Center + run.Body.netOffset && points[0] != run.Peer.Center,
                    "the disabled actor still moves, and resuming reads its current body without inheriting peer geometry");
                run.Recall();
                Require(!(bool)Call(host, "TryPreparePathLine", run.Actor) && !(bool)Call(host, "TryPreparePathLine", run.PeerActor),
                    "both recalled actors lose drawing rights");
            }
        }

        private static void LongPath(object host, object profiles, Player human)
        {
            using (var run = new Scenario(host, profiles, human, "path-partial", RoomX(25), 60,
                () => Fill(2, 153, 60, TileID.Stone)))
            {
                human.Bottom = new Vector2(RoomX(140), 960);
                var nav = Navigator(run.Actor);
                var planner = NavigationType(host.GetType().Assembly, "CompanionRoutePlanner");
                run.StepOwner(Vector2.Zero);
                NativeQuickItemChecks.Until(() => !(bool)planner.GetProperty("Busy", ReflectionMembers).GetValue(null));
                int reads = 0, cursor = -1, moving = 0;
                for (int i = 0; i < 160; i++)
                {
                    run.StepOwner(Vector2.Zero);
                    var route = GetOptional(nav, "route");
                    if (route == null || !(bool)Call(host, "TryPreparePathLine", run.Actor)) continue;
                    var view = Get(host, "pathView");
                    if ((int)Get(view, "RouteStart") < 0) continue;
                    Require((bool)Get(route, "Partial") && (bool)Get(view, "Partial") &&
                        (string)Get(view, "MarkerText") == "本段终点" && GetOptional(view, "Stop") == null,
                        "a limited search marks its own real endpoint, never an obstruction or the final destination");
                    var points = (Vector2[])Get(view, "Points");
                    var marker = (Vector2)Get(view, "Marker");
                    int count = (int)Get(view, "Count"), position = (int)Get(route, "Cursor");
                    Require(marker == points[count - 1] && marker.X < human.Center.X - 96 && position >= cursor,
                        "the partial suffix tracks actual progress and stops short of the owner");
                    for (int j = (int)Get(view, "RouteStart") + 1; j < count; j++)
                        Require(points[j].X >= points[j - 1].X - .1f && points[j].X >= run.Body.Center.X - .1f,
                            "no completed prefix can reappear behind the follower on the straight segment");
                    cursor = position;
                    reads = Math.Max(reads, (int)Get(view, "RouteReads"));
                    moving++;
                }
                Console.WriteLine($"PATH partial frames={moving} cursor={cursor} peakReads={reads}");
                Require(moving >= 60 && cursor > 0 && reads > 0 && reads <= 224,
                    "the follower advances through its initial real partial path under bounded inspection");
                StandWithDirection(nav, run.Body);
                PathBounds(host, run.Body);
                DeferredPath(host, run, human);
            }
        }

        // Presentation-only counterexample. Freeze the real route and
        // substitute a zero-input Stand on copies, never on the active player.
        // There is no failed movement attempt to count in this situation.
        private static void StandWithDirection(object navigator, Player body)
        {
            var clone = typeof(object).GetMethod("MemberwiseClone", ReflectionMembers);
            var nav = clone.Invoke(navigator, null);
            var sample = (Player)clone.Invoke(body, null);
            sample.velocity = Vector2.Zero;
            var program = Get(nav, "program");
            Set(program, "Kind", Enum.Parse(Get(program, "Kind").GetType(), "Stand"));
            Set(program, "Predicted", null);
            Set(program, "Landed", false);
            Set(program, "Length", 1);
            Set(nav, "program", program);
            Set(nav, "programFrame", 1);
            Set(nav, "committed", false);
            Set(nav, "supported", true);
            var view = Make(NavigationType(nav.GetType().Assembly, "CompanionPathView"));
            Require(GetOptional(nav, "route") != null && (bool)Call(nav, "CopyPathView", sample, view) &&
                (string)Get(view, "Status") == "未找到安全走法" && GetOptional(view, "Stop") is Vector2 &&
                (int)Get(view, "Count") == 1, "no local safe action explains a stop even when a distant route still exists");
            Set(nav, "routeJobId", 1);
            Set(nav, "lastRouteRequest", (uint)Main.GameUpdateCount - 20u);
            Require((bool)Call(nav, "CopyPathView", sample, view) && (string)Get(view, "Status") == "正在找路" &&
                GetOptional(view, "Stop") == null, "an outstanding search takes precedence over the stopped wording");
        }

        // Delay a real movement request at the delivery boundary. Do not feed
        // a new position or advance the selected program in place of the game.
        private static void DeferredPath(object host, Scenario run, Player human)
        {
            var assembly = host.GetType().Assembly;
            var behavior = Get(run.Actor, "Behavior");
            var nav = Navigator(run.Actor);
            var native = Get(run.Actor, "Mobility");
            var body = run.Body;
            for (int tick = 0; tick < 80; tick++)
            {
                var program = Get(nav, "program");
                if (body.controlRight && (int)Get(nav, "programFrame") + 1 < (int)Get(program, "Hold")) break;
                run.StepOwner(Vector2.Zero);
            }
            PrepareLine(host, run.Actor);
            NativeQuickItemChecks.BeginWorldStep();
            var request = Call(behavior, "DecideMobility", body, human, Get(run.Actor, "Preferences"),
                true, null, false, false, null, native, false, null);
            Require((int)Get(request, "Move") == 1, "delivery test begins with a genuine rightward pursuit request");
            bool right = body.controlRight;
            try
            {
                body.controlRight = false;
                var receipt = Make(NavigationType(assembly, "CompanionMovementDelivery"), body, native, request,
                    Enum.Parse(NavigationType(assembly, "CompanionMovementDeferral"), "HandBusy"));
                Require((bool)Get(receipt, "InputsDeferred"), "the requested input was withheld");
                Call(behavior, "RecordMovementDelivery", receipt);
                Call(nav, "Observe", body, native);
                Require(!(bool)Call(nav, "CopyPathView", body, Get(host, "pathView")),
                    "a deferred update does not present stale motion as the current forecast");
            }
            finally { body.controlRight = right; }
        }

        // Reuse the real partial-section scenarios. The control-only fixture
        // issues no client packets and does not enter native multiplayer.
        private static void CheckPathDependency(object actor, Player body, object request, Point? cell)
        {
            var nav = Navigator(actor);
            var native = Get(actor, "Mobility");
            var behavior = Get(actor, "Behavior");
            var assembly = nav.GetType().Assembly;
            var view = Make(NavigationType(assembly, "CompanionPathView"));
            bool left = body.controlLeft, right = body.controlRight, up = body.controlUp,
                down = body.controlDown, jump = body.controlJump;
            try
            {
                body.controlLeft = (int)Get(request, "Move") < 0;
                body.controlRight = (int)Get(request, "Move") > 0;
                body.controlJump = (bool)Get(request, "Jump");
                body.controlUp = (int)Get(request, "Vertical") < 0;
                body.controlDown = (int)Get(request, "Vertical") > 0 || (bool)Get(request, "Drop");
                var receipt = Make(NavigationType(assembly, "CompanionMovementDelivery"), body, native, request,
                    Enum.Parse(NavigationType(assembly, "CompanionMovementDeferral"), "None"));
                Require(!(bool)Get(receipt, "InputsDeferred"), "the section fixture delivers the requested keys before reading the HUD");
                Call(behavior, "RecordMovementDelivery", receipt);
                Call(behavior, "ObserveMovement", body, native);
            }
            finally
            {
                body.controlLeft = left; body.controlRight = right;
                body.controlJump = jump; body.controlUp = up; body.controlDown = down;
            }
            bool shown = (bool)Call(nav, "CopyPathView", body, view);
            if (cell is Point missing)
                Require(shown && GetOptional(view, "Marker") is Vector2 marker &&
                    marker == new Vector2(missing.X * 16 + 8, missing.Y * 16 + 8) && (string)Get(view, "MarkerText") == "地形未加载" &&
                    GetOptional(view, "Stop") == null && ((string)Get(view, "Status")).Contains("地形"),
                    "a real unloaded section is marked at the reported cell and not described as a wall");
            else Require(GetOptional(view, "Marker") == null && !((string)Get(view, "Status")).Contains("地形"),
                "an unrelated or loaded section cannot retain a missing-terrain warning");
        }

        // A malformed join, long synthetic suffix and offscreen crossing stress
        // only the geometry helper. No synthetic path is given to a navigator.
        private static void PathBounds(object host, Player body)
        {
            var view = Get(host, "pathView");
            var assembly = host.GetType().Assembly;
            var route = Make(NavigationType(assembly, "CompanionRoutePath"));
            var points = new Vector2[6200];
            for (int i = 0; i < points.Length; i++) points[i] = body.Bottom + new Vector2(i * 16f, (i & 1) * 16f);
            Set(route, "Points", points);
            Set(route, "Partial", true);
            void Sample(Vector2 start)
            {
                Call(view, "Clear");
                var line = (Vector2[])Get(view, "Points");
                line[0] = body.Center;
                line[1] = start;
                Set(view, "Count", 2);
                Set(view, "ShortCount", 2);
                Call(view, "Continue", route, body);
            }
            Sample(body.Center + new Vector2(0, -140));
            Require((int)Get(view, "RouteStart") < 0 && (int)Get(view, "Count") == 2,
                "a forecast far off the route cannot be joined with a fabricated chord");
            Sample(body.Center + new Vector2(5, 5));
            Require((int)Get(view, "Count") == 130 && (int)Get(view, "RouteReads") <= 224 &&
                !(bool)Get(view, "Partial") && GetOptional(view, "Marker") == null,
                "128 visible bends bound an arbitrarily long suffix without introducing a false end marker");
            var clip = view.GetType().GetMethod("Clip", ReflectionMembers);
            object[] endpoints = { new Vector2(-600, 14), new Vector2(1500, 14), 640, 400 };
            Require((bool)clip.Invoke(null, endpoints) && Math.Abs(((Vector2)endpoints[0]).X) < .01f &&
                Math.Abs(((Vector2)endpoints[1]).X - 640) < .01f, "an edge crossing the whole screen is clipped, not rejected");
        }

        private static void BlockedPath(object host, object profiles, Player human, ProbeGraphics graphics, string output)
        {
            const int y = 60;
            using (var run = new Scenario(host, profiles, human, "墙前", RoomX(60), y, () =>
            {
                Fill(30, 95, y, TileID.Stone);
                for (int row = y - 20; row < y; row++)
                {
                    Fill(48, 48, row, TileID.Stone);
                    Fill(70, 70, row, TileID.Stone);
                }
            }))
            {
                human.Bottom = new Vector2(RoomX(80), y * 16);
                bool stalled = false, endSeen = false;
                var planner = NavigationType(host.GetType().Assembly, "CompanionRoutePlanner");
                run.StepOwner(Vector2.Zero);
                NativeQuickItemChecks.Until(() => !(bool)planner.GetProperty("Busy", ReflectionMembers).GetValue(null));
                for (int i = 0; i < 400; i++)
                {
                    run.StepOwner(Vector2.Zero);
                    if (!(bool)Call(host, "TryPreparePathLine", run.Actor)) continue;
                    var view = Get(host, "pathView");
                    if (!endSeen && GetOptional(view, "Marker") is Vector2 marker)
                    {
                        Console.WriteLine($"PATH closed end={marker} text={Get(view, "MarkerText")} stop={GetOptional(view, "Stop")}");
                        Require((string)Get(view, "MarkerText") == "路线到此" && marker.X < 70 * 16 && marker.X > 67 * 16 &&
                            marker.Y == y * 16 && (int)Get(view, "RouteStart") == -1,
                            "a fully explored chamber marks the last reachable cell, with no long route through the sealed wall");
                        if (graphics != null)
                        {
                            var pixels = PathPixels(graphics, host);
                            Require(pixels.Count(p => p.R > p.B && p.A > 100) > 50,
                                "the separate end marker and its reason appear on the real target");
                            SavePath(graphics, host, run.Body, human, output, "end");
                        }
                        endSeen = true;
                    }
                    if (GetOptional(view, "Stop") == null) continue;
                    var stop = (Vector2)Get(view, "Stop");
                    string status = (string)Get(view, "Status");
                    Console.WriteLine($"PATH wall tick={i} stop={stop} end={GetOptional(view, "Marker")} status={status}");
                    Require(Vector2.Distance(stop, run.Body.Bottom) < 1f && status.Length <= 9 && status.Any(c => c >= 0x4e00 && c <= 0x9fff),
                        "a blocked move gives a short Chinese explanation and the actual stopping position");
                    if (graphics != null)
                    {
                        var pixels = PathPixels(graphics, host);
                        Require(pixels.Count(p => p.R > p.B && p.A > 100) > 50, "the stop and its explanation are visible on the real render target");
                        SavePath(graphics, host, run.Body, human, output, "wall");
                    }
                    stalled = true;
                    break;
                }
                Require(endSeen, "an exhausted search reports a true finite endpoint");
                Require(stalled, "the real blocked actor eventually gets an explanatory marker");
                for (int row = y - 20; row < y; row++) Main.tile[70, row].active(false);
                for (int i = 0; i < 250; i++) run.StepOwner(Vector2.Zero);
                Require(Math.Abs(run.Body.Bottom.X - human.Bottom.X) <= OrdinaryFollowSpacing &&
                    !(bool)Call(host, "TryPreparePathLine", run.Actor), "arrival after the wall opens clears the stale marker and trail");
            }
        }

        private static void CheckPathPixels(ProbeGraphics graphics, object host, Player body, Color[] pixels)
        {
            int Solid(Color[] image) => image.Count(c => c.A > 200 && c.G > 215 && c.B > 238);
            Require(Solid(pixels) > 100, "the near forecast uses a bright continuous stroke");
            Main.screenWidth = 1440;
            Main.screenHeight = 960;
            Main.GameViewMatrix.SetViewportOverride(new Viewport(0, 0, 1440, 960));
            PlayerInput.CacheOriginalScreenDimensions();
            Main.GameViewMatrix.Zoom = new Vector2(1.25f);
            Main.UIScale = 1.5f;
            try
            {
                foreach (float gravity in new[] { 1f, -1f })
                {
                    // Main.DoDraw normally updates the view effects before the HUD.
                    Main.LocalPlayer.gravDir = gravity;
                    Main.GameViewMatrix.Effects = gravity < 0 ? SpriteEffects.FlipVertically : SpriteEffects.None;
                    var projected = Vector2.Transform(body.Center + body.netOffset - Main.screenPosition, Main.GameViewMatrix.ZoomMatrix);
                    if (gravity < 0) projected.Y = Main.screenHeight - projected.Y;
                    var scaled = PathPixels(graphics, host);
                    int n = 0;
                    for (int y = (int)projected.Y - 5; y <= (int)projected.Y + 5; y++)
                        for (int x = (int)projected.X - 5; x <= (int)projected.X + 5; x++)
                            if (scaled[y * Main.screenWidth + x].G > 200) n++;
                    Console.WriteLine($"PATH projected={projected} gravity={gravity} cyan={n} scale={Main.UIScale}");
                    Require(n > 0, "world zoom, UI scale and viewer gravity preserve the path's body anchor");
                }
            }
            finally
            {
                Main.LocalPlayer.gravDir = 1f; Main.GameViewMatrix.Effects = SpriteEffects.None;
                Main.screenWidth = 960; Main.screenHeight = 640;
                Main.GameViewMatrix.SetViewportOverride(new Viewport(0, 0, 960, 640));
                PlayerInput.CacheOriginalScreenDimensions();
                Main.GameViewMatrix.Zoom = Vector2.One; Main.UIScale = 1f;
            }
        }

        private static Color[] PathPixels(ProbeGraphics graphics, object host) =>
            graphics.Pixels(() => Call(host, "DrawCompanionPathLines"), Main.UIScaleMatrix, Main.screenWidth, Main.screenHeight);

        // A tile strip and the two occupied player rectangles locate the
        // fixture. Every path, marker and explanation is drawn by the Host.
        private static void SavePath(ProbeGraphics graphics, object host, Player body, Player owner, string output, string name)
        {
            var stone = (Texture2D)Call(graphics, "TileTexture", (int)TileID.Stone);
            graphics.Image(Path.Combine(output, "path-" + name + ".png"), () =>
            {
                for (int y = 40; y <= 70; y++)
                    for (int x = 30; x <= 95; x++)
                    {
                        if (!Main.tile[x, y].active()) continue;
                        Main.spriteBatch.Draw(stone, new Vector2(x * 16, y * 16) - Main.screenPosition,
                            new Rectangle(18, 18, 16, 16), Color.White);
                    }
                foreach (var player in new[] { body, owner })
                {
                    var r = player.Hitbox;
                    r.Offset(-(int)Main.screenPosition.X, -(int)Main.screenPosition.Y);
                    Main.spriteBatch.Draw(TextureAssets.MagicPixel.Value, r, new Rectangle(0, 0, 1, 1),
                        player == body ? new Color(48, 108, 138) : new Color(172, 123, 76));
                }
                Call(host, "DrawCompanionNames");
                Call(host, "DrawCompanionPathLines");
            }, Main.UIScaleMatrix, Main.screenWidth, Main.screenHeight);
        }
    }
}
