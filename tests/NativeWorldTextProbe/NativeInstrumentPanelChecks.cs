using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using JueMingR.Features.Instruments;
using JueMingR.Features.Text;
using JueMingR.Infrastructure.Instruments;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    // Isolated timing probes. The selection dialog, desktop clipboard and
    // OS IME are outside this test. Worker, shell, page and input are real.
    internal static partial class NativeInstrumentPanelChecks
    {
        internal static void Run(object context) => Check(context, null, null);
        internal static void Visual(object context, ProbeGraphics graphics, string output) => Check(context, graphics, output);

        // One second at 240 bpm, with deliberate differences in grid gaps.
        // Rain Song's impossible solo must override the playable guitar group.
        private const string Mixed = "速度=240\n每拍格数=2\n类型=旋律\n4 0 5 0 0 0 0 0 |\n" +
            "类型=指法\n乐器=吉他\n1 1 0 0 0 0 0 0 |\n类型=指法\n乐器=吉他斧\n1 1 0 0 0 0 0 0 |\n" +
            "类型=和弦\n乐器=雨歌\nC Cm 0 0 0 0 0 0 |";
        private const string All = "速度=60\n类型=旋律\n1 0 1 0 | 0 0 0 0 |\n类型=和弦\nG 0 G 0 | 0 0 0 0 |\n" +
            "类型=指法\n乐器=鼓槌\n1 0 1 0 | 0 0 0 0 |\n类型=指法\n乐器=吉他斧\n1 0 1 0 | 0 0 0 0 |";

        private static string[] DetailRow(object[] parts, int type)
        {
            int icon = Array.FindIndex(parts, p => (int)Get(p, "Item") == type);
            Require(icon >= 0, "the version has its own item icon");
            return parts.Skip(icon + 1).Select(p => Get(p, "Element"))
                .TakeWhile(e => Get(e, "Kind").ToString() == "Text").Select(e => (string)Get(e, "Text")).ToArray();
        }

        private static void CheckVersions(object[] parts, InstrumentSong song)
        {
            void CheckItem(int type, string grade, string plan, string duration)
            {
                var row = DetailRow(parts, type);
                Require(row.Length >= 4 && row[1] == grade &&
                    string.Concat(row.Skip(2).Take(row.Length - 3)) == song.Find(type).Reason + plan &&
                    row.Last() == duration, "grade, full reason, plan and duration for " + type);
            }
            CheckItem(508, "可演奏", "240 拍/分 · 升 1 个半音", "00:01");
            CheckItem(507, "可演奏", "240 拍/分 · 升 7 个半音", "00:01");
            CheckItem(494, "可演奏", "240 拍/分 · 不移调", "00:01");
            CheckItem(4057, "无法演奏", "", "—");
            CheckItem(4372, "需降速", "138 拍/分 · 不移调", "00:02");
            CheckItem(4715, "需降速", "138 拍/分 · 不移调", "00:02");
            CheckItem(1305, "需降速", "75 拍/分 · 不移调", "00:04");
            CheckItem(4673, "未提供乐谱", "", "—");
        }

        private static void CheckGuide(string text)
        {
            Require(text.Contains("UTF-8") && text.Contains("每拍格数") && text.Contains("未提供乐谱") &&
                text.Contains("单曲循环") && !text.Contains("MIDI") && !text.Contains("AI") && !text.Contains("提示词"),
                "the complete neutral guide includes the format, eligibility and actual playback limitations");
            foreach (string title in new[] { "扫弦练习", "两音练习", "降调练习", "换持练习" })
            {
                int start = text.IndexOf("曲名=" + title, StringComparison.Ordinal);
                Require(start >= 0, "copied guide has example " + title);
                int end = text.IndexOf("|\r\n\r\n", start, StringComparison.Ordinal);
                while (end >= 0 && text.IndexOf("类型=", end + 5, StringComparison.Ordinal) == end + 5)
                    end = text.IndexOf("|\r\n\r\n", end + 5, StringComparison.Ordinal);
                Require(end >= start, "complete example " + title);
                var song = InstrumentSong.Parse(Encoding.UTF8.GetBytes(text.Substring(start, end - start + 1)));
                Require(song.Name == title && song.Versions.Any(v => v.Playable) &&
                    (title != "两音练习" || song.Find(508).Transpose == 1) &&
                    (title != "降调练习" || song.Find(4057).Transpose == -3) &&
                    (title != "换持练习" || song.Find(4057).Tempo == 138 && song.Find(4673).Tempo == 150),
                    "copied example parses and matches its stated result " + title);
            }
        }

        private static void Check(object context, ProbeGraphics graphics, string output)
        {
            var library = Get(context, "InstrumentLibrary");
            var shell = Get(context, "Shell"); var state = Get(shell, "State");
            var panel = Get(shell, "InstrumentUi"); var input = Get(context, "Input");
            var painter = Get(shell, "renderer");
            var player = Get(library, "Player");
            string root = Path.Combine(Terraria.Program.SavePath, "panel-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var originalMouse = PlayerInput.MouseInfo;
            var oldKeys = Main.keyState;
            bool oldInterface = Main.LocalPlayer.mouseInterface, oldLeft = Main.mouseLeft;
            int oldWidth = Main.screenWidth, oldHeight = Main.screenHeight;
            var oldScreen = PlayerInput.OriginalScreenSize; var oldMatrix = Main.UIScaleMatrix;
            float oldScale = Main.UIScale;
            int oldWheel = PlayerInput.ScrollWheelDelta, oldUiWheel = PlayerInput.ScrollWheelDeltaForUI;
            object owner = Main.CurrentInputTextTakerOverride;
            bool block = Main.blockInput, writing = PlayerInput.WritingText, inventory = Main.playerInventory;
            var entries = new List<string>();
            object originalCopy = Get(panel, "copy");
            bool accept = false;
            int copies = 0;
            string copied = null;
            void Wait()
            {
                NativeQuickItemChecks.Until(() =>
                {
                    Call(library, "Poll");
                    // The initial empty snapshot is still loading. Once published,
                    // a protected library cannot become editable by polling again.
                    var snapshot = (InstrumentLibrarySnapshot)Get(library, "snapshot");
                    if (snapshot != InstrumentLibrarySnapshot.Empty && !snapshot.Writable)
                        throw new InvalidOperationException("Instrument panel library is write-protected after request " +
                            snapshot.Completed + ". " + snapshot.Message);
                    return (bool)Get(library, "CanEdit");
                });
            }
            object[] Parts() => ((IEnumerable)Get(panel, "parts")).Cast<object>().ToArray();
            object[] Commands(string kind) => Parts().Where(p => Get(p, "Action").ToString() == kind).ToArray();
            string Text() => string.Concat(Parts().Select(p => Get(Get(p, "Element"), "Text")));
            Vector2 At(object button)
            {
                var r = Get(Get(button, "Element"), "Rect");
                return new Vector2((float)Get(r, "X") + (float)Get(r, "Width") / 2,
                    (float)Get(r, "Y") + (float)Get(r, "Height") / 2);
            }
            void Frame(Vector2 point, bool down = false, int wheel = 0, string chars = "")
            {
                var raw = Vector2.Transform(point, Main.UIScaleMatrix);
                Call(input, "BeginUpdate"); Call(shell, "BeforeInput");
                PlayerInput.MouseInfo = new MouseState((int)(raw.X / PlayerInput.RawMouseScale.X),
                    (int)(raw.Y / PlayerInput.RawMouseScale.Y), 0, down ? ButtonState.Pressed : ButtonState.Released,
                    ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
                PlayerInput.ScrollWheelDelta = PlayerInput.ScrollWheelDeltaForUI = wheel;
                PlayerInput.Triggers.Reset();
                var tokens = down ? new List<string> { "Mouse1" } : new List<string>();
                Call(input, "AfterNativeMouse", tokens);
                Main.mouseLeft = PlayerInput.Triggers.Current.MouseLeft = tokens.Contains("Mouse1");
                PlayerInput.Triggers.Update(); Call(input, "AfterMapping");
                Main.keyState = chars.Contains("\r") ? new KeyboardState(Keys.Enter) :
                    chars.Contains("\u001b") ? new KeyboardState(Keys.Escape) :
                    chars == "1" ? new KeyboardState(Keys.D1) : default;
                Call(input, "AfterKeyboardRefresh");
                Main.keyCount = chars.Length;
                for (int i = 0; i < chars.Length; i++) { Main.keyInt[i] = chars[i]; Main.keyString[i] = chars[i].ToString(); }
                Call(shell, "ProcessInput");
                Require(!(bool)Get(shell, "Failed"), "instrument panel consumes a native sample without failing the shell");
            }
            void Click(string action, int index = 0)
            {
                var part = Commands(action)[index];
                Require((bool)Get(part, "Enabled"), action + " enabled for this entry");
                var at = At(part);
                Require(ReferenceEquals(part, Call(panel, "Hit", at)), action + " is visible in its current clip");
                Frame(at, true); Frame(at); Frame(Vector2.Zero);
            }
            void Viewport(int width, int height, float scale)
            {
                Main.screenWidth = width; Main.screenHeight = height; PlayerInput.CacheOriginalScreenDimensions();
                NativeBlueprintUiChecks.SetScale(scale);
                Call(painter, "Prepare", state, (float)width, (float)height, scale);
                Frame(Vector2.Zero);
            }
            void Picture(string name, int width = 960, int height = 760)
            {
                if (graphics == null) return;
                graphics.Image(Path.Combine(output, "instrument-" + name + ".png"), () =>
                {
                    Call(painter, "DrawInstrumentFrame", state); Call(panel, "Draw");
                }, Main.UIScaleMatrix, width, height);
            }
            void ScrollToButton(string action, string picture, int width, int height)
            {
                var frame = Get(panel, "frame");
                var point = new Vector2((float)Get(frame, "X") + 20, (float)Get(frame, "Y") + 30);
                var button = Commands(action).Single();
                int page = (int)Get(panel, "page");
                long before = (long)Get(panel, "LayoutBuilds");
                int measures = (int)Get(Get(state, "Layout"), "MeasurementCount");
                float max = (float)Get(panel, "maxScroll");
                Require(max > 0 && (float)Get(panel, "scroll") == 0 && (bool)Get(button, "Enabled"),
                    "short viewport starts above a reachable " + action);
                void Wheel(int delta)
                {
                    Frame(point, wheel: delta);
                    Require((bool)Get(panel, "ConsumeWheel") && PlayerInput.ScrollWheelDelta == 0 && PlayerInput.ScrollWheelDeltaForUI == 0,
                        "the library owns the wheel even at the ends");
                }
                int steps = (int)Math.Ceiling(max / 48) + 1;
                for (int i = 0; i < steps; i++) Wheel(-120);
                var rect = Get(Get(button, "Element"), "Rect");
                Require((float)Get(panel, "scroll") == max && (float)Get(rect, "Y") >= (float)Get(frame, "Y") &&
                    (float)Get(rect, "Bottom") <= (float)Get(frame, "Bottom") && ReferenceEquals(button, Call(panel, "Hit", At(button))),
                    "the scrolled " + action + " is fully visible and hit-tested at the drawn position");
                Picture(picture, width, height);
                for (int i = 0; i < steps; i++) Wheel(120);
                Require((int)Get(panel, "page") == page && (float)Get(panel, "scroll") == 0 && before == (long)Get(panel, "LayoutBuilds") &&
                    measures == (int)Get(Get(state, "Layout"), "MeasurementCount"), "scrolling reuses the prepared page and glyphs");
            }
            try
            {
                Set(panel, "copy", (Func<string, bool>)(value => { copies++; copied = value; return accept; }));
                Call(shell, "CloseAndSubmitPosition");
                Main.playerInventory = Main.LocalPlayer.mouseInterface = Main.blockInput = PlayerInput.WritingText = false;
                Main.CurrentInputTextTakerOverride = null;
                Call(library, "Open"); Wait();
                var worker = (InstrumentLibraryWorker)Get(library, "worker");
                string brokenPath = Path.Combine(root, "练习 6.txt");
                void Import(string path, string text)
                {
                    int count = worker.Current.Entries.Count;
                    File.WriteAllText(path, text, new UTF8Encoding(false));
                    Call(library, "ImportSelected", (object)new[] { new WindowsInstrumentFile(path) }); Wait();
                    NativeQuickItemChecks.Until(() =>
                    {
                        Call(library, "Poll");
                        return worker.Current.Entries.Count > count && !worker.Current.Entries[0].Pending;
                    });
                    entries.Add(worker.Current.Entries[0].Id);
                }
                // Two full pages and one trailing card. Keep the filenames
                // independent from the score headers, including the bad file.
                for (int i = 1; i <= 6; i++)
                    Import(Path.Combine(root, "曲集 " + i + ".txt"), "曲名=附加 " + i + "\n" + All);
                for (int i = 0; i < 7; i++)
                {
                    string name = i == 6 ? new string('曲', 40) : i == 0 ? "全乐器" : "练习 " + (i + 1);
                    string data = i == 6 ? Mixed : i == 5 ? "类型=旋律\n8 9 10 11 |" :
                        i == 0 ? All : "类型=指法\n乐器=鼓槌\n" + i + " 0 0 0 |";
                    Import(Path.Combine(root, name + ".txt"), "曲名=谱内 " + i + "\n" + data);
                }
                if (graphics != null)
                {
                    Terraria.Localization.LanguageManager.Instance.SetLanguage("zh-Hans");
                    graphics.LoadItemTextures(worker.Current.Entries[0].Song.Versions.Select(v => v.ItemType));
                }
                Set(state, "Ready", true);
                Call(painter, "RefreshResources");
                Frame(Vector2.Zero); Frame(Vector2.Zero);
                Require((bool)Call(shell, "OpenInstrumentLibrary"), "open isolated library via shell");
                Viewport(960, 760, 1); Frame(Vector2.Zero);
                bool NoWarnings() => !Text().Contains("攻击") && !Text().Contains("消耗魔力") && !Text().Contains("破坏");
                var first = Commands("Play");
                Require(first.Length == 6 && At(first[1]).X > At(first[0]).X && At(first[2]).Y > At(first[0]).Y &&
                    NoWarnings() && !Text().Contains("手持"), "double column six-card page without permanent weapon reminders");
                Require(!(bool)Get(first[1], "Enabled") && (bool)Get(Commands("Detail")[1], "Enabled") &&
                    Parts().Count(p => (int)Get(p, "Item") > 0) == 40, "one bad score keeps details alongside five complete groups");
                var broken = worker.Current.Entries[1];
                var labels = Parts().Select(p => Get(p, "Element")).SkipWhile(e => (string)Get(e, "Text") != broken.Name)
                    .TakeWhile(e => Get(e, "Kind").ToString() == "Text").ToArray();
                Require(labels.Select(e => (string)Get(e, "Text")).SequenceEqual(new[] {
                        broken.Name, "无法演奏", "点「详情」查看和复制错误信息" }) &&
                    !Text().Contains("第 3 行") && !Text().Contains(broken.Status.Split('\n')[0]),
                    "the card directs players to details without exposing the first diagnostic or its line number");
                float CenterY(object e) => (float)Get(Get(e, "Rect"), "Y") + (float)Get(Get(e, "TextSize"), "Height") / 2;
                Require(Math.Abs(CenterY(labels[2]) - CenterY(labels[1]) - (float)Get(Get(labels[1], "Rect"), "Height")) < .01f,
                    "the details hint follows the status without a blank row");
                var firstIcons = Parts().Where(p => (int)Get(p, "Item") > 0).Take(8).ToArray();
                Require(firstIcons.Select(p => (int)Get(p, "Item")).SequenceEqual(new[] { 508, 507, 494, 1305, 4372, 4715, 4057, 4673 }),
                    "card icons are grouped by playable, slower, impossible and missing");
                long builds = (long)Get(panel, "LayoutBuilds");
                int measures = (int)Get(Get(state, "Layout"), "MeasurementCount");
                var icons = Get(panel, "icons");
                long loads = (long)Get(icons, "IconLoads");
                foreach (var image in firstIcons)
                {
                    int type = (int)Get(image, "Item");
                    Frame(At(image));
                    Require(ReferenceEquals(image, Get(panel, "hovered")) &&
                        (graphics == null || ((string)Get(((IDictionary)Get(panel, "names"))[type], "Text") == Lang.GetItemNameValue(type) &&
                        Call(icons, "Get", type) != null)), "each prepared card image owns its hover and game name " + type);
                }
                Picture("hover");
                Frame(Vector2.Zero);
                for (int i = 0; i < 120; i++) Call(panel, "Prepare", Main.UIScaleMatrix, PlayerInput.OriginalScreenSize);
                Require(builds == (long)Get(panel, "LayoutBuilds") && measures == (int)Get(Get(state, "Layout"), "MeasurementCount") &&
                    loads == (long)Get(icons, "IconLoads") && loads <= 8,
                    "hover and stable frames reuse the layout, glyphs and one texture per instrument");
                Picture("library");
                Frame(At(first[0]), true); Frame(Vector2.Zero);
                Require(!(bool)Get(player, "Visible") && (bool)Get(panel, "Visible"), "dragging off play cannot start a song");
                CheckBrowsing(context, Frame, Click, Commands, Text, Viewport, Picture, Wait, graphics != null);
                Click("Next"); Require(Commands("Play").Length == 6 && Text().Contains("全乐器"),
                    "the second page resumes at the expected filename");
                Viewport(960, 760, 1);
                Click("Detail");
                var solo = Parts();
                Require(Text().Contains("原谱 00:08") && NoWarnings(), "all-item example shows duration without weapon reminders");
                foreach (int type in new[] { 4057, 4372, 4715, 508, 507, 494, 1305, 4673 })
                {
                    var row = DetailRow(solo, type);
                    Require(row.Length >= 5 && row[1] == "可演奏" && row.Last() == "00:08" &&
                        string.Concat(row).Contains("60 拍/分"), "all items play at source speed including trailing rests " + type);
                }
                var play = Commands("Play").Single();
                Require((bool)Get(play, "Enabled") && ReferenceEquals(play, Call(panel, "Hit", At(play))) &&
                    (float)Get(Get(Get(play, "Element"), "Rect"), "Bottom") <= (float)Get(Get(panel, "frame"), "Bottom"),
                    "the scan Play button is fully visible and interactive");
                Picture("all");
                Click("Back");
                Click("Previous"); Click("Help");
                string help = Text();
                Require(help.Contains("乐谱说明") && help.Contains("UTF-8") && help.Contains(".txt") && help.Contains("多选") &&
                    help.Contains("复制完整制谱说明") && help.Contains("曲名=") && help.Contains("乐器=吉他") && !help.Contains("MIDI") &&
                    help.Contains("曲库文件夹") && help.Contains("刷新"),
                    "help explains local TXT files, the format and multi-select");
                Picture("guide");
                Viewport(800, 400, 1);
                Require((float)Get(panel, "maxScroll") == 0 && (bool)Get(Commands("Import").Single(), "Enabled"),
                    "the example and actions fit the compact window without scrolling");
                Picture("guide-compact", 800, 400);
                Viewport(800, 320, 1);
                ScrollToButton("Import", "guide-scrolled", 800, 320);
                Viewport(1280, 900, 1.5f);
                Require(Text() == help, "rescaling preserves the complete help text and import action");
                Picture("guide-scaled", 1280, 900);
                var copyAt = At(Commands("CopyGuide").Single());
                Frame(copyAt, true); Frame(Vector2.Zero);
                Require(copies == 0, "dragging off the guide button does not copy");
                Frame(copyAt, true); Call(shell, "CancelForFocusLoss"); Frame(copyAt); Frame(Vector2.Zero);
                Require(copies == 0 && Text().Contains("乐谱说明"), "lost focus cancels the copy gesture and retains the guide");
                Click("CopyGuide");
                Require(copies == 1 && Text().Contains("复制失败") && !Text().Contains("已复制"), "clipboard refusal is visible");
                accept = true;
                Click("CopyGuide");
                var guide = panel.GetType().Assembly.GetType("JueMingR.TerrariaHost.F5.InstrumentScoreGuide");
                Require(copies == 2 && Text().Contains("已复制") &&
                    copied == (string)guide.GetProperty("Text", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null),
                    "a successful retry delivers the complete guide, not the compact example");
                CheckGuide(copied);
                Click("Back"); Click("Detail");
                Require(Parts().Count(p => (int)Get(p, "Item") > 0) == 8 && NoWarnings() &&
                    !Text().Contains("手持") && !Text().Contains("时长已计入"), "detail shows all eight real versions without held-item decoration");
                Require(Text().Contains("适配详情") && Text().Contains("版本时长") && Text().Contains("原谱 00:01 · 240 拍/分"),
                    "detail identifies the source speed and time separately from each plan");
                CheckVersions(Parts(), worker.Current.Entries[0].Song);
                ScrollToButton("Play", "versions-scaled", 1280, 900);
                Viewport(960, 760, 1);
                var detailIcon = Parts().First(p => (int)Get(p, "Item") > 0);
                Frame(At(detailIcon));
                Require(ReferenceEquals(detailIcon, Get(panel, "hovered")), "detail icon uses its drawn hover rectangle");
                Picture("versions");
                Click("Back"); Click("Delete");
                Require(Commands("Confirm").Length == 1 && worker.Current.Entries.Count == 13 &&
                    Text().Contains(worker.Current.Entries[0].Name) && Text().Contains("recycle") && Text().Contains("找回"),
                    "confirmation identifies the full filename and explains how to recover a deletion");
                Click("Back");
                Click("Detail", 1);
                Require(broken.Song == null && broken.Status.Contains("第 3 行") && broken.Status.Contains("第 4 格") &&
                    Text().Contains(broken.Status.Replace("\n", "")) && Text().Contains("修改 TXT") && Text().Contains("刷新") &&
                    !Text().Contains("已复制") && Commands("Play").Length == 0, "bad score retains all error positions and cannot play");
                Picture("errors");
                Viewport(800, 320, 1);
                ScrollToButton("CopyError", "errors-scrolled", 800, 320);
                Viewport(960, 760, 1);
                Click("CopyError");
                Require(copies == 3 && copied == broken.Status && Text().Contains("已复制"), "copy preserves all error lines verbatim");
                Click("Back"); Click("Delete", 1); Click("Confirm"); Wait(); Frame(Vector2.Zero);
                Require(worker.Current.Find(broken.Id) == null && File.ReadAllText(brokenPath).Contains("8 9 10 11"),
                    "explicit removal never touches the original");
                Click("Next");
                Require((int)Get(panel, "page") == 1, "reimport starts away from the first page");
                Import(brokenPath, "曲名=已改正\n类型=旋律\n1 0 1 0 |");
                Frame(Vector2.Zero);
                Require((int)Get(panel, "page") == 0 && (float)Get(panel, "scroll") == 0 &&
                    (bool)Get(Commands("Play")[0], "Enabled") && Text().Contains("练习 6") && !Text().Contains("已改正") &&
                    worker.Current.Entries[0].Song.Name == "已改正" && worker.Current.Find(broken.Id) == null,
                    "successful reimport returns to page one, displaying the filename while retaining the new score title");
                // NTFS can reuse the old creation time when a name is
                // recreated. Exercise the new ID before any compensating
                // refresh, while a same-name copy is already in recycle.
                var corrected = worker.Current.Entries[0];
                long beforeDelete = worker.Current.Completed;
                Click("Delete"); Click("Confirm"); Wait(); Frame(Vector2.Zero);
                Require(worker.Current.Completed > beforeDelete && worker.Current.Find(corrected.Id) == null &&
                    worker.Current.Entries.Count == 12 && worker.Current.Entries[0].Id == entries[entries.Count - 2] &&
                    File.ReadAllText(brokenPath).Contains("曲名=已改正"),
                    "reimporting the same filename stays deletable without refreshing and preserves the original: " +
                    worker.Current.Message);
                entries.RemoveAt(entries.Count - 1);
                if (graphics == null)
                {
                    using (new NativeBlueprintInputContinuityChecks.ImeScope(Get(panel, "input")))
                    {
                        var rename = At(Commands("Rename").First());
                        Frame(rename, true); Frame(rename);
                        Require((bool)Get(panel, "OwnsTextToken"), "accepted rename release acquires the IME before another sample");
                        var editor = (TextEditBuffer)Get(panel, "Editor");
                        var composition = typeof(NativeBlueprintInputContinuityChecks).GetField("composition", BindingFlags.NonPublic | BindingFlags.Static);
                        composition.SetValue(null, "qu");
                        Frame(Vector2.Zero, chars: "\r");
                        Require((bool)Get(panel, "Editing") && !(bool)Get(library, "Saving"), "IME confirmation cannot also submit a rename");
                        composition.SetValue(null, "");
                        Frame(Vector2.Zero, chars: "曲库测试");
                        Require(editor.Text == "曲库测试", "the first committed name reaches the current native text lease");
                        Frame(Vector2.Zero); Click("Save"); Wait(); Frame(Vector2.Zero);
                        Require(worker.Current.Entries[0].Name == "曲库测试" && !(bool)Get(panel, "Editing"),
                            "only the confirmed matching renamed entry closes editing");
                    }
                }
                Main.playerInventory = true; Click("Play");
                Require((bool)Get(panel, "Visible") && ((string)Get(panel, "notice")).Contains("请先关闭背包") && !(bool)Get(player, "Visible"),
                    "blocked play explains the inventory restriction and leaves the library open");
                Main.playerInventory = false;
                Click("Play");
                Require(!(bool)Get(state, "Visible") && !(bool)Get(panel, "Visible") &&
                    (bool)Get(player, "Visible") && (string)Get(player, "SongId") == entries.Last(),
                    "accepted Play releases the library and F5 to the selected player session");
            }
            finally
            {
                Set(panel, "copy", originalCopy);
                Call(player, "Stop"); Call(shell, "CloseAndSubmitPosition");
                Main.CurrentInputTextTakerOverride = owner; Main.blockInput = block; PlayerInput.WritingText = writing;
                PlayerInput.MouseInfo = originalMouse; Main.playerInventory = inventory;
                Main.keyState = oldKeys; Main.LocalPlayer.mouseInterface = oldInterface; Main.mouseLeft = oldLeft;
                Main.screenWidth = (int)oldScreen.X; Main.screenHeight = (int)oldScreen.Y; PlayerInput.CacheOriginalScreenDimensions();
                Main.screenWidth = oldWidth; Main.screenHeight = oldHeight;
                NativeBlueprintUiChecks.SetScale(oldScale);
                typeof(Main).GetField("_uiScaleMatrix", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, oldMatrix);
                PlayerInput.ScrollWheelDelta = oldWheel; PlayerInput.ScrollWheelDeltaForUI = oldUiWheel;
                foreach (var id in entries) if ((bool)Call(library, "Delete", id)) Wait();
            }
        }
    }
}
