using System;
using System.Collections.Generic;
using JueMingR.Features.Instruments;
using JueMingR.Features.Text;
using JueMingR.TerrariaHost.Input;
using JueMingR.TerrariaHost.Instruments;
using JueMingR.TerrariaHost.Items;
using JueMingR.TerrariaHost.Notes;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameContent;

namespace JueMingR.TerrariaHost.F5
{
    // The shell owns the outer frame, navigation and native modal return.
    // The panel retains the query, page and scroll position for this run
    // and owns editing, gestures and transient notices while open. The
    // library worker owns the entries and all changes to files.
    internal sealed partial class InstrumentLibraryPanel : ITextEditSession
    {
        private enum Command { None, Help, CopyGuide, CopyError, OpenFolder, Refresh, Import, Search, Clear, Previous, Next, Back, Play, Detail, Rename, Delete, Confirm, Save }
        private sealed class Part
        {
            internal F5Element Local, Element;
            internal Command Action;
            internal InstrumentEntry Entry;
            internal bool Enabled;
            internal int Item;
            internal Color Ink;
        }
        private sealed class Card
        {
            internal InstrumentEntry Entry;
            internal bool Writable;
            internal float Top;
            internal readonly List<Part> Parts = new List<Part>();
        }
        private static readonly Color[] Colors = { Color.LightGreen, Color.Gold, Color.Salmon, Color.LightGray };
        private static readonly string[] Grades = { "可演奏", "需降速", "无法演奏", "未提供乐谱" };
        private readonly HostInstrumentLibrary library;
        private readonly F5Interaction state;
        private readonly Action onPlay, drawPage, drawNotice;
        private readonly Func<string, bool> copy;
        private readonly TextEditInput input;
        private readonly ItemsRenderer renderer = new ItemsRenderer { ScaledTextOutline = true };
        private readonly PreparedItemIcons icons = new PreparedItemIcons();
        private readonly Dictionary<int, F5Element> names = new Dictionary<int, F5Element>();
        private F5Element missingIcon;
        private readonly SingleLineEditView edit = new SingleLineEditView();
        private readonly List<Part> parts = new List<Part>();
        private readonly Card[] cards = new Card[6];
        private List<Part> target;
        private Part armed, hovered, editorPart;
        private Matrix transform;
        private Vector2 dimensions;
        private F5Rect frame, track, thumb;
        private float scroll, maxScroll, parentScroll, dragOffset, line, buttonHeight;
        private bool help, left, right, leftTail, rightTail, dragging, ready, resources, submitted, resumed;
        private bool seenImport, seenEdit, hasIcons;
        private bool? copied;
        private string detail, deleting, renaming, editError, composition;
        private int page, metricGeneration, skinGeneration;
        private long revision, editRevision, caretRevision;
        private F5Element editText;
        internal long CardBuilds { get; private set; }
        internal long LayoutBuilds { get; private set; }
        internal bool Visible { get; private set; }
        internal bool Editing => Editor != null;
        internal bool BlocksNavigation => Editing || deleting != null;
        public TextEditBuffer Editor { get; private set; }
        internal bool OwnsTextToken => input.OwnsTextToken;
        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }
        internal bool ConsumeRight { get; private set; }
        internal bool ConsumeWheel { get; private set; }

        internal InstrumentLibraryPanel(HostInstrumentLibrary library, F5Interaction state, Action onPlay)
        {
            this.library = library; this.state = state; this.onPlay = onPlay;
            var clipboard = new NotesClipboard(() => Main.instance.Window.Handle);
            input = new TextEditInput(this, clipboard);
            copy = clipboard.TryCopy;
            drawPage = DrawPage; drawNotice = DrawNotice;
        }
        internal void Open()
        {
            Visible = true; ready = false;
            left = library.Input.RawMouseLeft; right = library.Input.RawMouseRight;
        }
        internal void Close()
        {
            // Keep the listing's position across Play and F5, never the
            // nested page's offset or its input lease.
            LoseFocus();
            if (!Listing) scroll = parentScroll;
            if (Editing) CancelEdit();
            Visible = help = false; detail = null; ShowNotice(null);
        }
        internal bool Contains(Vector2 point) => Visible && state.Layout.ContentPanel.Offset(state.X, state.Y).Contains(point.X, point.Y);
        internal void LoseFocus()
        {
            input.Release(false);
            if (Searching) CancelEdit();
            if (deleting != null) { deleting = null; scroll = parentScroll; }
            drawnNotice = default;
            resumed = true;
            ConsumeLeft = ConsumeRight = ConsumeWheel = OwnsPointer = ready = leftTail = rightTail = dragging = false;
            armed = hovered = editorPart = null; parts.Clear(); target = null;
            Array.Clear(cards, 0, cards.Length); icons.Clear(); names.Clear(); missingIcon = null; copied = null; renderer.Dispose();
        }
        internal bool Back()
        {
            if (Searching) { CancelEdit(); return true; }
            if (Editing) CancelEdit();
            else if (deleting != null) deleting = null;
            else if (help || detail != null) { help = false; detail = null; }
            else return false;
            scroll = parentScroll; ready = false; armed = null; copied = null;
            return true;
        }
        internal void BeforeInput() { input.BeforeSample(Visible && Editing && !submitted); }
        public void PreserveUncommittedInput(TextEditBuffer value) { }
        public void CancelEdit()
        {
            input.Release(true);
            if (Searching) SetQuery(Editor.Text);
            else scroll = parentScroll;
            Editor = null; renaming = null; submitted = false;
            ready = false; editText = null; armed = null;
        }
        public bool RequestFinish()
        {
            if (!Editing || submitted) return false;
            return input.Submit(() =>
            {
                if (Searching) { CancelEdit(); return true; }
                if (!library.Rename(renaming, Editor.Text)) return false;
                // Wait for this ID's successful rename. Resolving a name
                // collision may add a suffix to the submitted filename.
                submitted = true;
                input.Release(false); ready = false; return true;
            });
        }

        internal void Prepare(Matrix matrix, Vector2 screen)
        {
            if (!Visible) return;
            resources = renderer.Refresh();
            var next = state.Layout.Viewport.Offset(state.X, state.Y);
            if (next.Width < 1 || next.Height < 1) { ready = false; return; }
            if (submitted && !library.Saving)
            {
                submitted = false;
                if (library.RenamedId == renaming) CancelEdit();
                // After a rejected write the existing draft is reclaimed by
                // BeforeInput, never by a draw-only Prepare.
                ready = false;
            }
            bool geometry = dimensions != screen || transform != matrix || !frame.Equals(next) ||
                metricGeneration != state.Layout.FontMetricsGeneration || skinGeneration != renderer.Generation;
            if (geometry)
            {
                Array.Clear(cards, 0, cards.Length); names.Clear(); missingIcon = null; armed = null; dragging = false;
                metricGeneration = state.Layout.FontMetricsGeneration; skinGeneration = renderer.Generation;
            }
            transform = matrix; dimensions = screen; frame = next;
            track = state.Layout.ScrollTrack.Offset(state.X, state.Y);
            RefreshListing(geometry);
            if (!ready || geometry || revision != library.Revision || library.CanImport != seenImport ||
                library.CanEdit != seenEdit || library.CanRefresh != seenRefresh || library.CanOpenFolder != seenFolder ||
                (Editing ? input.Error ?? Editor.Error : null) != editError)
            {
                seenRefresh = library.CanRefresh; seenFolder = library.CanOpenFolder;
                seenImport = library.CanImport; seenEdit = library.CanEdit; revision = library.Revision; editError = Editing ? input.Error ?? Editor.Error : null;
                Build(); LayoutBuilds++; Project(previousBottom ? maxScroll : scroll); previousBottom = false;
                if (!parts.Contains(armed)) armed = null;
                hovered = null;
                ready = true;
            }
            if (resources && hasIcons) icons.Prepare();
            if (Editing && editorPart != null && (editText == null || Editor.Revision != editRevision ||
                Editor.CaretRevision != caretRevision || input.Composition != composition))
            {
                editRevision = Editor.Revision; caretRevision = Editor.CaretRevision; composition = input.Composition;
                var box = editorPart.Element.Rect;
                edit.Prepare(Editor, composition, box.Width - 14, Measure);
                editText = new F5Element(F5ElementKind.Text, new F5Rect(0, 0, edit.Size.Width, edit.Size.Height), edit.Text,
                    edit.Size, .70f, F5Command.None);
            }
        }

        private void Project(float value)
        {
            float next = MathHelper.Clamp(value, 0, maxScroll);
            if (next != scroll) armed = null;
            scroll = next;
            foreach (var part in parts)
            {
                var e = part.Local;
                part.Element = new F5Element(e.Kind, e.Rect.Offset(frame.X, frame.Y - scroll), e.Text, e.TextSize, e.TextScale, F5Command.None);
            }
            float h = Math.Min(track.Height, Math.Max(20, track.Height * frame.Height / (frame.Height + maxScroll)));
            thumb = new F5Rect(track.X, track.Y + (maxScroll == 0 ? 0 : scroll / maxScroll * (track.Height - h)), track.Width, h);
        }
        private Part Hit(Vector2 point)
        {
            if (!frame.Contains(point.X, point.Y) || drawnNotice.Contains(point.X, point.Y)) return null;
            for (int i = parts.Count - 1; i >= 0; i--)
                if ((parts[i].Action != Command.None || parts[i].Item != 0) &&
                    parts[i].Element.Rect.Contains(point.X, point.Y)) return parts[i];
            return null;
        }
        internal void ProcessInput(KeyboardState keys, Vector2 point, bool focused, int wheel)
        {
            if (!focused) { LoseFocus(); return; }
            input.AfterSampleForImportName(Editing && !submitted, keys, focused, library.Input);
            if (Searching) SetQuery(Editor.Text);
            bool down = library.Input.RawMouseLeft, secondary = library.Input.RawMouseRight;
            if (resumed)
            {
                // The native neutral sample may already have retired while
                // this view was hidden. Trust only the shared fresh edges.
                left = down && !library.Input.Hotkeys.IsNew(256);
                right = secondary && !library.Input.Hotkeys.IsNew(257);
                resumed = false;
            }
            bool inside = Contains(point);
            if (inside && down && !left) leftTail = true;
            if (inside && secondary && !right) rightTail = true;
            OwnsPointer = inside || leftTail || rightTail;
            ConsumeLeft = leftTail; ConsumeRight = rightTail; ConsumeWheel = inside && wheel != 0;
            pointer = point;
            bool covered = drawnNotice.Contains(point.X, point.Y);
            if (covered) armed = null;
            if (ConsumeWheel && ready && !dragging && !covered && !input.HasComposition) Wheel(wheel);
            hovered = ready ? Hit(point) : null;
            if (down && !left && !covered && ready)
            {
                if (Searching && hovered == null) RequestFinish();
                if (inside && maxScroll > 0 && track.Contains(point.X, point.Y))
                {
                    dragging = true;
                    dragOffset = thumb.Contains(point.X, point.Y) ? point.Y - thumb.Y : thumb.Height / 2;
                }
                else { armed = hovered?.Enabled == true ? hovered : null; armedPoint = point; }
            }
            if (dragging && ready) Project((point.Y - track.Y - dragOffset) * maxScroll / Math.Max(1, track.Height - thumb.Height));
            var released = !down && left && !dragging && hovered == armed ? armed : null;
            if (!down) { leftTail = dragging = false; armed = null; }
            if (!secondary) rightTail = false;
            left = down; right = secondary;
            if (released != null && released.Enabled) Execute(released);
        }

        private void Execute(Part part)
        {
            var entry = part.Entry;
            if (entry != null && !ReferenceEquals(entry, library.Find(entry.Id))) return;
            if (Searching && part.Action != Command.Search && part.Action != Command.Clear)
            {
                // Finishing IME may synchronously publish a new result set.
                // Never apply this release to a card from the old one.
                string prior = query;
                if (!RequestFinish() || query != prior) return;
            }
            // The host publishes operation eligibility separately. A transient
            // failure (such as a blocked Play) needs no new listing geometry.
            if (part.Action == Command.OpenFolder) { library.OpenFolder(); return; }
            if (part.Action == Command.Refresh) { library.Refresh(); return; }
            if (part.Action == Command.Import) { if (library.CanImport) library.Import(); return; }
            if (part.Action == Command.Play)
            {
                if (entry.CanPlay && library.Start(entry.Id)) { onPlay(); ConsumeLeft = true; }
                return;
            }
            if ((part.Action == Command.Rename || part.Action == Command.Delete) && !CanWrapName(entry.Name))
            {
                ShowNotice("文件名无法完整显示，请在曲库文件夹中处理。");
                return;
            }
            ready = false; copied = null;
            switch (part.Action)
            {
                // Only a complete release on the same page/entry may write.
                // Copy the worker's original diagnostic, never fitted glyphs.
                case Command.CopyGuide: copied = copy(InstrumentScoreGuide.Text); break;
                case Command.CopyError: copied = copy(entry.Status); break;
                case Command.Search: BeginSearch(false); break;
                case Command.Clear: BeginSearch(true); break;
                case Command.Previous: page--; scroll = 0; break;
                case Command.Next: page++; scroll = 0; break;
                case Command.Help: parentScroll = scroll; scroll = 0; help = true; break;
                case Command.Back:
                    if (!Back()) { Close(); ConsumeLeft = true; }
                    break;
                case Command.Detail: parentScroll = scroll; scroll = 0; detail = entry.Id; break;
                case Command.Rename:
                    if (!library.CanEdit || !entry.CanEdit) break;
                    parentScroll = scroll; scroll = 0; renaming = entry.Id;
                    Editor = new TextEditBuffer(entry.Name, true, 40, 40, "曲名最多 40 个字符。");
                    Editor.SelectAll(); input.ActivateEditor(library.Input); break;
                case Command.Save: RequestFinish(); break;
                case Command.Delete: parentScroll = scroll; scroll = 0; deleting = entry.Id; break;
                case Command.Confirm:
                    if (deleting == entry.Id && library.Delete(entry.Id)) Back();
                    break;
            }
        }

        private F5Size Measure(string value, float scale)
        {
            var size = state.Layout.DynamicTextSize(value, scale);
            float edge = 2 - scale;
            return new F5Size(size.Width - 2 * edge, size.Height - 2 * edge, size.OffsetX + edge, size.OffsetY + edge);
        }
        private string Fit(string text, float width, float scale)
        {
            if (Measure(text, scale).Width <= width) return text;
            var boundaries = TextElements.Boundaries(text);
            int lo = 0, hi = boundaries.Length - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (Measure(text.Substring(0, boundaries[mid]) + "…", scale).Width <= width) lo = mid;
                else hi = mid - 1;
            }
            return text.Substring(0, boundaries[lo]) + "…";
        }
        private Part Add(F5ElementKind kind, F5Rect box, string text = "", float scale = .64f, Color? ink = null)
        {
            var size = text.Length == 0 ? default(F5Size) : Measure(text, scale);
            if (kind == F5ElementKind.Text) box = box.Offset(0, Math.Max(0, (box.Height - size.Height) / 2));
            var part = new Part { Local = new F5Element(kind, box, text, size, scale, F5Command.None), Ink = ink ?? Color.White };
            target.Add(part); return part;
        }
        private void Label(string text, float x, float y, float w, float h, Color? ink = null, float scale = .64f)
        { Add(F5ElementKind.Text, new F5Rect(x, y, w, h), Fit(text, w, scale), scale, ink); }
        private float Paragraph(string text, float x, float y, float width, Color ink)
        {
            var rows = BlueprintMaterialsLayout.Wrap(text, width, .64f, Measure);
            PlaceLines(rows, x, y, ink);
            return y + BlueprintMaterialsLayout.BlockHeight(rows, 2) + 6;
        }
        private void PlaceLines(List<F5Element> rows, float x, float y, Color ink)
        {
            foreach (var row in rows)
                target.Add(new Part { Ink = ink, Local = new F5Element(row.Kind, row.Rect.Offset(x, y),
                    row.Text, row.TextSize, row.TextScale, row.Command) });
        }
        private void Button(string text, Command action, float x, float y, float width, bool enabled = true, InstrumentEntry entry = null)
        {
            float scale = .64f;
            float actual = Measure(text, scale).Width;
            if (actual > width - 8) scale = Math.Max(.52f, scale * (width - 8) / actual);
            var part = Add(F5ElementKind.Button, new F5Rect(x, y, width, buttonHeight), Fit(text, width - 6, scale), scale);
            part.Action = action; part.Entry = entry; part.Enabled = enabled;
        }
        private static string Duration(long us)
        {
            long seconds = (us + 999999) / 1000000;
            return (seconds / 60).ToString("00") + ":" + (seconds % 60).ToString("00");
        }
        private static int Grade(InstrumentVersion version) =>
            !version.HasScore ? 3 : !version.Playable ? 2 : version.Adapted ? 1 : 0;
        private void Build()
        {
            target = parts; parts.Clear(); editorPart = null; editText = null;
            line = Math.Max(20, Measure("乐器 Ag", .64f).Height + 3);
            buttonHeight = Math.Max(27, line + 5);
            string current = detail ?? deleting ?? renaming;
            var entry = current == null ? null : library.Find(current);
            if (current != null && entry == null)
            { CancelEdit(); detail = deleting = null; scroll = parentScroll; }
            float bottom;
            if (help) bottom = BuildHelp();
            else if (entry != null && detail != null) bottom = BuildDetail(entry);
            else if (entry != null) bottom = BuildChange(entry);
            else bottom = BuildLibrary();
            // Reused cards do not call BuildCard. Register their images too,
            // once per changed page, deduplicated by the shared texture cache.
            icons.BeginVisibleSet();
            hasIcons = false;
            foreach (var part in parts)
                if (part.Item > 0 && part.Item < TextureAssets.Item.Length && TextureAssets.Item[part.Item] != null)
                { icons.AddVisible(part.Item); hasIcons = true; }
            icons.EndVisibleSet();
            maxScroll = Math.Max(0, bottom + 4 - frame.Height);
        }
        private float Heading(string title, string subtitle)
        {
            float width = frame.Width, height = Math.Max(43, 2 * line + 4);
            float backWidth = Measure("返回曲库", .64f).Width + 16;
            float labelWidth = width - backWidth - 22;
            Add(F5ElementKind.Panel, new F5Rect(0, 0, width, height));
            bool fullName = detail != null && Measure(title, .72f).Width > labelWidth;
            Label(fullName ? "曲目详情" : title, 8, 2, labelWidth, line, null, .72f);
            Label(subtitle, 8, 2 + line, labelWidth, line, Color.LightGray);
            Button("返回曲库", Command.Back, width - backWidth - 8, (height - buttonHeight) / 2, backWidth);
            if (!fullName) return height + 8;
            return Paragraph(CanWrapName(title) ? title : "文件名无法完整显示，请在曲库文件夹中查看。",
                12, height + 8, width - 24, Color.White);
        }
        private bool CanWrapName(string name)
        {
            // An external filename can contain a single joined sequence
            // wider than the whole viewport. Never split it or confirm a
            // destructive operation on an ambiguous, abbreviated name.
            int[] boundaries = TextElements.Boundaries(name);
            for (int i = 1; i < boundaries.Length; i++)
            {
                int start = boundaries[i - 1], length = boundaries[i] - start;
                if (length > 1 && Measure(name.Substring(start, length), .64f).Width > frame.Width - 24)
                    return false;
            }
            return true;
        }
        private void BuildCard(InstrumentEntry entry, F5Rect box)
        {
            Add(F5ElementKind.Panel, box);
            float x = box.X + 8, width = box.Width - 16, y = box.Y + 7;
            string duration = entry.Song == null ? "" : Duration(entry.Song.DurationUs);
            float timeWidth = duration.Length == 0 ? 0 : Measure(duration, .64f).Width;
            Label(entry.Name, x, y, width - timeWidth - 5, line, null, .72f);
            if (timeWidth > 0) Label(duration, x + width - timeWidth, y, timeWidth, line, Color.LightGray);
            y += line + 5;
            if (entry.Song == null)
            {
                if (entry.Pending) Label(entry.Status ?? "正在检查乐谱", x, y, width, line, Color.LightGoldenrodYellow);
                else
                {
                    Label("无法演奏", x, y, width, line, Colors[2]);
                    Label("点「详情」查看和复制错误信息", x, y + line, width, line, Color.LightGray);
                }
            }
            else
            {
                float indent = Measure(Grades[3], .64f).Width + 8;
                float row = Math.Max(22, line);
                for (int group = 0; group < Grades.Length; group++)
                {
                    int count = 0;
                    foreach (var version in entry.Song.Versions)
                        if (Grade(version) == group) count++;
                    Label(Grades[group], x, y, indent - 4, row, Colors[group]);
                    if (count == 0) Label("—", x + indent, y, width - indent, row, Color.LightGray);
                    else
                    {
                        float step = Math.Min(row + 3, (width - indent) / count), left = x + indent;
                        foreach (var version in entry.Song.Versions)
                        {
                            if (Grade(version) != group) continue;
                            Icon(version.ItemType, new F5Rect(left, y, step, row));
                            left += step;
                        }
                    }
                    y += row;
                }
            }
            float by = box.Bottom - buttonHeight - 8;
            float unit = (width - 15) / 4.5f;
            Button(entry.Pending ? "检查中" : "开始演奏", Command.Play, x, by, unit * 1.5f, entry.CanPlay, entry);
            x += unit * 1.5f + 5;
            Button("详情", Command.Detail, x, by, unit, !entry.Pending, entry);
            Button("改名", Command.Rename, x + unit + 5, by, unit, seenEdit && entry.CanEdit, entry);
            Button("删除", Command.Delete, x + 2 * unit + 10, by, unit, seenEdit && entry.CanEdit, entry);
        }

        // Only the eight item types share these measured names. Their hit
        // rectangles follow the same projection and clip as the borrowed art.
        private void Icon(int type, F5Rect box)
        {
            if (missingIcon == null) missingIcon = IconText("?");
            if (!names.ContainsKey(type))
            {
                string name = Lang.GetItemNameValue(type);
                names[type] = IconText(string.IsNullOrEmpty(name) ? "物品 " + type : Fit(name, frame.Width - 16, .65f));
            }
            Add(F5ElementKind.Image, box).Item = type;
        }
        private F5Element IconText(string value) =>
            new F5Element(F5ElementKind.Text, default(F5Rect), value, Measure(value, .65f), .65f, F5Command.None);

        private float BuildDetail(InstrumentEntry entry)
        {
            float width = frame.Width;
            if (entry.Song == null)
            {
                float top = Heading(entry.Name, "无法演奏");
                // One bad row may report several cells. Keep each report on
                // its own measured lines and let the page scroll as a whole.
                foreach (var message in (entry.Status ?? "请检查乐谱文件。").Split('\n'))
                    top = Paragraph(message, 12, top, width - 24, Colors[2]);
                top = Paragraph("在曲库文件夹中修改 TXT，保存后点「刷新」即可重新检查。", 12, top + 4, width - 24, Color.LightGray);
                return CopyRow(top + 4, entry);
            }
            float y = Heading(entry.Name, "原谱 " + Duration(entry.Song.DurationUs) + " · " + entry.Song.Tempo + " 拍/分");
            float grade = 135, reason = grade + Math.Max(81, Measure(Grades[3], .64f).Width + 8);
            const string durationTitle = "版本时长";
            float timeWidth = Math.Max(62, Measure(durationTitle, .64f).Width);
            foreach (var version in entry.Song.Versions)
                if (version.Playable) timeWidth = Math.Max(timeWidth, Measure(Duration(version.DurationUs), .64f).Width);
            float time = width - timeWidth - 6, available = time - reason - 8;
            Label("乐器", 10, y, 120, line, Color.LightGray);
            Label("状态", grade, y, reason - grade - 6, line, Color.LightGray);
            Label("适配详情", reason, y, available, line, Color.LightGray);
            Label(durationTitle, time, y, timeWidth, line, Color.LightGray);
            y += line + 4;
            foreach (var version in entry.Song.Versions)
            {
                int group = Grade(version);
                var lines = BlueprintMaterialsLayout.Wrap(version.Reason ?? "", available, .64f, Measure);
                float block = BlueprintMaterialsLayout.BlockHeight(lines, 2);
                float planOffset = block + 2;
                List<F5Element> plan = null;
                if (version.Playable)
                {
                    string shift = version.Transpose == 0 ? "不移调" :
                        (version.Transpose > 0 ? "升 " : "降 ") + Math.Abs(version.Transpose) + " 个半音";
                    plan = BlueprintMaterialsLayout.Wrap(version.Tempo + " 拍/分 · " + shift, available, .64f, Measure);
                    block += 2 + BlueprintMaterialsLayout.BlockHeight(plan, 2);
                }
                float h = Math.Max(47, block + 10);
                Add(F5ElementKind.Panel, new F5Rect(0, y, width, h));
                Icon(version.ItemType, new F5Rect(7, y + (h - 34) / 2, 34, 34));
                Label(names[version.ItemType].Text, 47, y, grade - 51, h);
                Label(Grades[group], grade, y, reason - grade - 6, h, Colors[group]);
                float start = y + (h - block) / 2;
                PlaceLines(lines, reason, start, Color.White);
                if (plan != null) PlaceLines(plan, reason, start + planOffset, Color.LightGray);
                Label(version.Playable ? Duration(version.DurationUs) : "—", time, y, timeWidth, h);
                y += h + 4;
            }
            Button("开始演奏", Command.Play, width - 96, y + 2, 96, entry.CanPlay, entry);
            return y + buttonHeight + 4;
        }
        private float CopyRow(float y, InstrumentEntry error = null)
        {
            bool guide = error == null;
            string caption = guide ? "复制完整制谱说明" : "复制错误信息";
            float width = Measure(caption, .64f).Width + 24;
            Button(caption, guide ? Command.CopyGuide : Command.CopyError, 12, y, width,
                guide || !string.IsNullOrEmpty(error.Status), error);
            float x = 12 + width + 8;
            if (guide)
            {
                Button("导入曲目", Command.Import, x, y, 94, seenImport);
                x += 102;
            }
            if (copied.HasValue)
                Label(copied.Value ? "已复制。" : "复制失败，请重试。", x, y, frame.Width - x - 8, buttonHeight,
                    copied.Value ? Color.LightGreen : Colors[2]);
            return y + buttonHeight + 6;
        }
        private float BuildHelp()
        {
            float y = Heading("乐谱说明", "TXT 数字谱 · 版本 1");
            float sampleWidth = Math.Max(140, Measure("曲名=指法练习", .64f).Width + 24);
            float x = sampleWidth + 20, width = frame.Width - x - 12;
            float text = Paragraph("每首曲子保存为一个 UTF-8 纯文本文件（.txt）。", x, y, width, Color.White);
            text = Paragraph("可写指法、旋律或和弦。左边是吉他指法，数字表示档位，0 表示空拍。", x, text, width, Color.White);
            text = Paragraph("点「导入曲目」选取本地文件，可多选。也可以把 TXT 放入曲库文件夹，再点「刷新」。", x, text, width, Color.White);
            Add(F5ElementKind.Panel, new F5Rect(8, y, sampleWidth, line * 4 + 12));
            y += 6;
            foreach (string sample in new[] { "曲名=指法练习", "类型=指法", "乐器=吉他", "1 0 1 0 |" })
            {
                Label(sample, 20, y, sampleWidth - 24, line, Color.LightGreen);
                y += line;
            }
            return CopyRow(Math.Max(text, y + 6) + 8);
        }
        private float BuildChange(InstrumentEntry entry)
        {
            float y = Heading(Editing ? "修改曲名" : "删除曲目", Editing ? entry.Name : "移至曲库旁的 recycle 文件夹，可从中找回");
            float width = frame.Width - 24;
            if (Editing)
            {
                editorPart = Add(F5ElementKind.Field, new F5Rect(12, y, width, buttonHeight + 6));
                y += buttonHeight + 14;
                if (!string.IsNullOrEmpty(editError ?? Editor.Error))
                    y = Paragraph(editError ?? Editor.Error, 12, y, width, Colors[2]);
                Button("保存", Command.Save, 12, y, 78, library.CanEdit && entry.CanEdit && !submitted);
            }
            else
            {
                y = Paragraph("确定删除《" + entry.Name + "》？", 12, y, width, Color.White);
                Button("确认删除", Command.Confirm, 12, y, 78, library.CanEdit && entry.CanEdit, entry);
            }
            Button("取消", Command.Back, 98, y, 78);
            return y + buttonHeight + 6;
        }
        internal void Draw()
        {
            if (Visible && ready && resources && renderer.ResourcesCurrent && transform == Main.UIScaleMatrix)
            {
                renderer.Pass(transform, new F5Rect(frame.X, frame.Y, track.Right - frame.X, frame.Height), drawPage);
                if (notice != null)
                    renderer.Pass(transform, state.Layout.Window.Offset(state.X, state.Y), drawNotice);
                drawnNotice = notice == null ? default : noticeBounds;
                CancelCoveredPress();
            }
        }
        private void DrawPage()
        {
            foreach (var part in parts)
            {
                var element = part.Element; var r = element.Rect;
                if (r.Y >= frame.Bottom || r.Bottom <= frame.Y) continue;
                switch (element.Kind)
                {
                    case F5ElementKind.Panel: renderer.Panel(r); break;
                    case F5ElementKind.Image:
                        var texture = icons.Get(part.Item);
                        if (texture != null && !texture.IsDisposed) renderer.PreparedItem(part.Item, texture, r);
                        else renderer.Label(missingIcon, r.X + (r.Width - missingIcon.TextSize.Width) / 2,
                            r.Y + (r.Height - missingIcon.TextSize.Height) / 2);
                        break;
                    case F5ElementKind.Text: renderer.Label(element, part.Ink); break;
                    case F5ElementKind.Button:
                        renderer.Button(element, false, part.Enabled, false, part == hovered, part == armed && part == hovered);
                        break;
                    case F5ElementKind.Field:
                        renderer.Panel(r);
                        if (editText == null) break;
                        float y = r.Y + (r.Height - edit.Size.Height) / 2;
                        if (edit.SelectionRight > edit.SelectionLeft)
                            renderer.Divider(new F5Rect(r.X + 6 + edit.SelectionLeft, y, edit.SelectionRight - edit.SelectionLeft, edit.Size.Height));
                        renderer.Label(editText, r.X + 6, y);
                        if (input.CanPresentEditor(library.Input, Editor))
                            renderer.ImeCaret(r, new F5Rect(r.X + 6 + edit.Caret, y, 1, edit.Size.Height));
                        break;
                }
            }
            if (maxScroll > 0)
            {
                renderer.Divider(new F5Rect(track.X + 3, track.Y, 4, track.Height));
                renderer.Panel(thumb);
            }
            if (hovered != null && hovered.Item > 0 && !dragging && !leftTail && !rightTail)
            {
                var name = names[hovered.Item];
                var hint = F5HintLayout.Place(hovered.Element.Rect, frame, name.TextSize.Width + 16, name.TextSize.Height + 16);
                renderer.Panel(hint);
                renderer.Label(name, hint.X + 8, hint.Y + 8);
            }
        }
    }
}
