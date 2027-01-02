using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using JueMingR.Features.Instruments;
using JueMingR.Infrastructure.Instruments;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeInstrumentPanelChecks
    {
        private delegate void Sample(Vector2 point, bool down = false, int wheel = 0, string chars = "");
        private delegate void Press(string command, int index = 0);

        // Share the regular probe's native mapping, release gestures and
        // graphics pass. The only input substitute is the Windows IME.
        private static void CheckBrowsing(object context, Sample frame, Press click, Func<string, object[]> commands,
            Func<string> text, Action<int, int, float> viewport,
            Action<string, int, int> picture, Action wait, bool visual)
        {
            var shell = Get(context, "Shell");
            var panel = Get(shell, "InstrumentUi");
            var library = Get(context, "InstrumentLibrary");
            var worker = (InstrumentLibraryWorker)Get(library, "worker");
            int Page() => (int)Get(panel, "page");
            float Offset() => (float)Get(panel, "scroll");
            float Limit() => (float)Get(panel, "maxScroll");
            string Query() => (string)Get(panel, "query");
            bool Enabled(string action) => (bool)Get(commands(action).Single(), "Enabled");
            string[] Names() => commands("Play").Select(p => ((InstrumentEntry)Get(p, "Entry")).Name).ToArray();
            void Neutral() => frame(Vector2.Zero);
            void Reopen()
            {
                Call(shell, "CloseAndSubmitPosition");
                Neutral();
                Require((bool)Call(shell, "OpenInstrumentLibrary"), "reopen the same library through F5");
                Neutral();
            }
            void Wheel(int delta)
            {
                var clip = Get(panel, "frame");
                var pointer = new Vector2((float)Get(clip, "X") + 16, (float)Get(clip, "Y") + 16);
                int selected = Main.LocalPlayer.selectedItem;
                frame(pointer, wheel: delta);
                Require((bool)Get(panel, "ConsumeWheel") && PlayerInput.ScrollWheelDelta == 0 &&
                    PlayerInput.ScrollWheelDeltaForUI == 0 && Main.LocalPlayer.selectedItem == selected,
                    "no wheel action reaches the UI or hotbar, including the first and last boundaries");
                Neutral();
            }

            Require(text().Contains("共 13 首") && text().Contains("1 / 3") && text().Contains("搜索曲名") &&
                text().Contains("打开文件夹") && text().Contains("刷新") && Enabled("OpenFolder") && Enabled("Refresh") &&
                !Enabled("Clear") && !Enabled("Previous") && Enabled("Next"), "file library heading and first page actions");
            long completed = worker.Current.Completed;
            click("Next"); click("Next");
            Require(Page() == 2 && !Enabled("Next") && Names().SequenceEqual(new[] { "曲集 1" }),
                "last page has only the remaining entry");
            Wheel(-120);
            Require(Page() == 2 && Offset() == 0 && Limit() == 0, "wheel stops at the last page without wrapping");
            Wheel(120);
            Require(Page() == 1 && Offset() == Limit(), "a full-height view turns immediately to the previous page");
            Wheel(-120);
            Require(Page() == 2 && Offset() == 0, "a reverse step returns to the final entry");
            using (new NativeBlueprintInputContinuityChecks.ImeScope(Get(panel, "input")))
            {
                click("Search");
                Require((bool)Get(panel, "Searching") && (bool)Get(panel, "OwnsTextToken") &&
                    Main.blockInput && PlayerInput.WritingText, "search release owns the text lease");
                frame(Vector2.Zero, chars: "曲"); Neutral();
                Require(Page() == 0 && Query() == "曲" && text().Contains("找到 7 首") && text().Contains("1 / 2") &&
                    Names().Length == 6 && Names().All(n => n.Contains("曲")), "live search resets paging and filters by filename");
                long builds = (long)Get(panel, "LayoutBuilds"), cards = (long)Get(panel, "CardBuilds");
                for (int i = 0; i < 12; i++) Neutral();
                Require((long)Get(panel, "LayoutBuilds") == builds && (long)Get(panel, "CardBuilds") == cards,
                    "idle search reuses its prepared results and cards");
                click("Next");
                Require(Page() == 1 && text().Contains("2 / 2") && Names().SequenceEqual(new[] { "曲集 1" }) &&
                    !(bool)Get(panel, "OwnsTextToken"), "paging keeps the filter and releases text input");
                picture("filtered", 960, 760);
                click("Clear");
                Require(Query() == "" && Page() == 0 && !Enabled("Clear") && text().Contains("共 13 首") &&
                    (bool)Get(panel, "OwnsTextToken"), "clearing returns to all files ready for immediate typing");
                frame(Vector2.Zero, chars: "1");
                Require(Main.keyState.IsKeyUp(Keys.D1) && Main.blockInput && PlayerInput.WritingText,
                    "the editor consumes a number before it can be reused as a hotbar key");
                Neutral();
                Require(Query() == "1" && Names().SequenceEqual(new[] { "曲集 1" }), "first character reaches the cleared field");
                Call(shell, "CancelForFocusLoss");
                Require(!(bool)Get(panel, "OwnsTextToken") && !(bool)Get(panel, "OwnsPointer") && !Main.blockInput,
                    "loss of focus returns the text and pointer leases");
                Neutral(); Neutral();
                Require(Query() == "1" && !(bool)Get(panel, "Editing"), "focus recovery keeps results without resuming typing");
                click("Clear");
                frame(Vector2.Zero, chars: "谱内"); Neutral();
                Require(Names().Length == 0 && text().Contains("找到 0 首") && text().Contains("没有找到") &&
                    !Enabled("Next") && !Enabled("Previous"), "internal score titles do not count as filenames");
                frame(Vector2.Zero, chars: "\u001b"); Neutral();
                Require(!(bool)Get(panel, "Editing") && (bool)Get(panel, "Visible") && Query() == "谱内",
                    "Escape dismisses the editor without closing the library or losing its filter");
                click("Clear"); frame(Vector2.Zero, chars: "\r"); Neutral();
                Require(!(bool)Get(panel, "OwnsTextToken") && !Main.blockInput && Query() == "" && Names().Length == 6,
                    "Enter releases search without starting a song");
            }

            viewport(800, 400, 1);
            Wheel(120);
            Require(Page() == 0 && Offset() == 0 && Limit() > 48, "small window stops at the very first edge");
            int steps = (int)Math.Ceiling(Limit() / 48);
            long layout = (long)Get(panel, "LayoutBuilds");
            for (int i = 0; i < steps; i++) Wheel(-120);
            Require(Page() == 0 && Offset() == Limit() && layout == (long)Get(panel, "LayoutBuilds"),
                "scrolling the first page to its lower edge does not rebuild or turn it");
            Wheel(-120);
            Require(Page() == 1 && Offset() == 0 && Names()[0] == "全乐器", "the next tick turns to the top of page two");
            Wheel(-120);
            float retained = Offset();
            Reopen();
            Require(retained > 0 && Page() == 1 && Offset() == retained && Names()[0] == "全乐器",
                "closing F5 retains both page and scroll in this process");
            int remaining = (int)Math.Ceiling((Limit() - Offset()) / 48);
            for (int i = 0; i < remaining; i++) Wheel(-120);
            Require(Page() == 1 && Offset() == Limit(), "last visible row on page two is reachable");
            CheckNotices(context, frame, click, commands, viewport, picture, visual);
            Reopen();
            Require(Page() == 1 && Offset() == Limit() && GetOptional(panel, "notice") == null,
                "reopening after expiry does not replay a stale notice or lose the scroll position");
            steps = (int)Math.Ceiling(Limit() / 48);
            for (int i = 0; i < steps; i++) Wheel(120);
            Require(Page() == 1 && Offset() == 0, "scrolling up stops at the page header");
            Wheel(120);
            Require(Page() == 0 && Offset() == Limit() && Limit() > 0, "upward page turn lands at the previous bottom");
            for (int i = 0; i < (int)Math.Ceiling(Limit() / 48); i++) Wheel(120);
            viewport(960, 760, 1);
            Require(Page() == 0 && Offset() == 0 && completed == worker.Current.Completed,
                "search, paging, rejection and reopening did not enqueue any file operations");
            var ids = worker.Current.Entries.Select(e => e.Id).ToArray();
            click("Refresh"); wait(); Neutral();
            Require(worker.Current.Completed > completed && worker.Current.Entries.Select(e => e.Id).SequenceEqual(ids),
                "manual refresh reaches the real worker and retains unchanged file identities and order");
        }

        // Drive the stopped per-panel native clock across the boundary. Do
        // not sleep, change a global clock or extend the worker wait budget.
        private static void NoticeTime(Stopwatch clock, int ms)
        {
            clock.Stop();
            var elapsed = typeof(Stopwatch).GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                .Single(f => f.FieldType == typeof(long) && f.Name.TrimStart('_') == "elapsed");
            // Sample in the middle of each ElapsedMilliseconds bucket so
            // timer-frequency conversion cannot round down a whole bucket.
            elapsed.SetValue(clock, (2L * ms + 1) * Stopwatch.Frequency / 2000);
            Require(clock.ElapsedMilliseconds == ms, "controlled notice time at " + ms);
        }

        private static void CheckNotices(object context, Sample frame, Press click, Func<string, object[]> commands,
            Action<int, int, float> viewport, Action<string, int, int> picture, bool visual)
        {
            var shell = Get(context, "Shell"); var state = Get(shell, "State");
            var panel = Get(shell, "InstrumentUi"); var owner = Get(context, "InstrumentLibrary");
            var clock = (Stopwatch)Get(panel, "noticeClock");
            float V(object o, string name) => (float)Get(o, name);
            object Rect() => Get(Get(commands("Delete")[4], "Element"), "Rect");
            var rect = Rect();
            var hit = new Vector2(V(rect, "X") + V(rect, "Width") / 2, V(rect, "Bottom") - 5);
            float scroll = V(panel, "scroll"), max = V(panel, "maxScroll");
            Require(ReferenceEquals(Call(panel, "Hit", hit), commands("Delete")[4]), "control under the future toast is live");
            // The over-limit selection goes through the host. Only the full
            // library receipt is injected here: storage capacity is checked
            // separately, without manufacturing 512 files in the GPU probe.
            Call(owner, "ImportSelected", (object)new WindowsInstrumentFile[129]);
            frame(Vector2.Zero);
            Require(((string)Get(panel, "notice")).Contains("128") && clock.IsRunning && !(bool)Get(owner, "Saving"),
                "129 selections give the limit, not a write or a generic failure");
            NoticeTime(clock, 100);
            picture("limit-128", 800, 400);
            var original = Get(panel, "noticeBounds");
            foreach (float scale in new[] { 1.5f, 2f })
            {
                int width = (int)(800 * scale), height = (int)(400 * scale);
                viewport(width, height, scale);
                Require(original.Equals(Get(panel, "noticeBounds")) && rect.Equals(Rect()) && V(panel, "scroll") == scroll,
                    "at equal logical size, UI scale preserves the overlay and card positions");
                picture("limit-128-" + (int)(scale * 100), width, height);
            }
            viewport(800, 400, 1);
            Call(owner, "Notify", "曲库已满，最多 512 首");
            frame(Vector2.Zero);
            Require(clock.IsRunning && ((string)Get(panel, "notice")).Contains("512"), "new capacity receipt replaces prior feedback");
            NoticeTime(clock, 3499);
            frame(Vector2.Zero);
            var notice = Get(panel, "noticeBounds");
            var window = Call(Get(Get(state, "Layout"), "Window"), "Offset", V(state, "X"), V(state, "Y"));
            Require(((string)Get(panel, "notice")).Contains("512") && V(notice, "Height") == 30 &&
                Math.Abs(V(notice, "Bottom") + 15 - V(window, "Bottom")) < .01f &&
                Math.Abs(V(notice, "X") + V(notice, "Right") - V(window, "X") - V(window, "Right")) < .01f &&
                V(notice, "Width") < V(window, "Width") && V(panel, "scroll") == scroll && V(panel, "maxScroll") == max &&
                rect.Equals(Rect()), "bottom-center receipt overlays the panel through 3499 ms without moving cards");
            if (visual)
            {
                picture("limit-512", 800, 400);
                Require(notice.Equals(Get(panel, "drawnNotice")) && (bool)Call(notice, "Contains", hit.X, hit.Y) &&
                    Call(panel, "Hit", hit) == null, "the last drawn notice masks the real Delete button");
                frame(hit, true);
                Require((bool)Get(panel, "ConsumeLeft") && !Main.mouseLeft && !PlayerInput.Triggers.Current.MouseLeft,
                    "click on the notice cannot reach the world");
                frame(hit); frame(hit, wheel: -120); frame(Vector2.Zero);
                Require(commands("Confirm").Length == 0 && (int)Get(panel, "page") == 1 && V(panel, "scroll") == scroll,
                    "overlay prevents both accidental deletion and a wheel page turn");
            }
            NoticeTime(clock, 3500);
            frame(Vector2.Zero);
            Require(GetOptional(panel, "notice") == null && rect.Equals(Rect()) && V(panel, "scroll") == scroll,
                "the receipt expires at 3500 ms without scrolling or moving its underlying control");
            if (visual)
            {
                Require(Call(panel, "Hit", hit) == null, "expired but still drawn pixels block the same control");
                picture("limit-expired", 800, 400);
                Require(ReferenceEquals(Call(panel, "Hit", hit), commands("Delete")[4]),
                    "a clean frame exposes exactly the original control again");
                frame(hit, true); frame(hit); frame(Vector2.Zero);
                Require(commands("Confirm").Length == 1, "a fresh click after the clean draw can open confirmation");
                click("Back");
            }
        }
    }
}
