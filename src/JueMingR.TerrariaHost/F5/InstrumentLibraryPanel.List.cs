using System;
using System.Collections.Generic;
using System.Diagnostics;
using JueMingR.Features.Text;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.F5
{
    internal sealed partial class InstrumentLibraryPanel
    {
        private bool seenRefresh, seenFolder, previousBottom;
        private string query = "", filteredQuery;
        private long importRevision, filteredRevision;
        private readonly List<int> matches = new List<int>();
        private bool Listing => !help && detail == null && deleting == null && renaming == null;
        internal bool Searching => Editing && renaming == null;

        private readonly Stopwatch noticeClock = new Stopwatch();
        private long noticeRevision;
        private string notice, noticeText;
        private F5Rect noticeBounds, drawnNotice;
        private Vector2 pointer, armedPoint;

        private void BeginSearch(bool clear)
        {
            if (clear)
            {
                if (Searching) input.Release(true);
                SetQuery("");
            }
            if (!Searching || clear)
                Editor = new TextEditBuffer(query, true, 255, 255, "请输入更短的关键词。");
            input.ActivateEditor(library.Input);
        }

        // Only committed characters filter the list. An IME candidate or a
        // moving caret updates SingleLineEditView without touching any cards.
        private void SetQuery(string value)
        {
            if (value == query) return;
            query = value;
            page = 0; scroll = 0; previousBottom = false;
            armed = null; ready = dragging = false;
        }

        private void RefreshListing(bool geometry)
        {
            // A cancelled selection and a rejected batch both leave the
            // current page intact. A successful receipt may arrive while
            // the library is closed or while a nested page is in front.
            if (importRevision != library.ImportRevision)
            {
                importRevision = library.ImportRevision;
                if (Searching) CancelEdit();
                query = ""; page = 0; parentScroll = 0; previousBottom = false;
                if (Listing) scroll = 0;
                armed = null; ready = dragging = false;
            }
            if (noticeRevision != library.NoticeRevision)
            {
                noticeRevision = library.NoticeRevision;
                ShowNotice(library.Message);
            }
            if (Searching && (input.Error ?? Editor.Error) is string error && error != editError)
                ShowNotice(error);
            if (notice != null && noticeClock.ElapsedMilliseconds >= 3500) ShowNotice(null);
            if (notice != null && (geometry || noticeBounds.Width == 0))
            {
                // Same normal-action surface and text metrics as the AI
                // window. Overlay the inner edge at every viewport height.
                var window = state.Layout.Window.Offset(state.X, state.Y);
                noticeText = Fit(notice, window.Width - 48, .65f);
                float width = Measure(noticeText, .65f).Width + 24;
                noticeBounds = new F5Rect(window.X + (window.Width - width) / 2, window.Bottom - 45, width, 30);
            }
        }

        private void ShowNotice(string message)
        {
            notice = string.IsNullOrEmpty(message) ? null : message;
            noticeText = null; noticeBounds = default;
            if (notice == null) noticeClock.Reset(); else noticeClock.Restart();
        }

        private void DrawNotice()
        {
            renderer.Panel(noticeBounds);
            renderer.Text(noticeText, new F5Rect(noticeBounds.X + 10, noticeBounds.Y,
                noticeBounds.Width - 20, noticeBounds.Height), Color.White, .65f);
        }

        private void CancelCoveredPress()
        {
            // The visible pixels, including an expired notice awaiting a new
            // draw, own this area. Returning to the button cannot revive a
            // press that started under, or passed through, the overlay.
            bool covered = drawnNotice.Contains(pointer.X, pointer.Y);
            if (covered || drawnNotice.Contains(armedPoint.X, armedPoint.Y)) armed = null;
            if (covered) hovered = null;
        }

        private int ResultCount => query.Length == 0 ? library.Entries.Count : matches.Count;

        private void Wheel(int delta)
        {
            armed = null;
            if (Searching)
            {
                string prior = query;
                if (!RequestFinish() || prior != query) return;
            }
            bool up = delta > 0;
            if (!Listing || (up ? scroll > 0 : scroll < maxScroll))
            {
                Project(scroll - Math.Sign(delta) * 48);
                return;
            }
            // A wheel step that reaches the edge stops there. The *next*
            // step continues into the adjacent page at its nearest edge.
            if (up ? page == 0 : (page + 1) * 6 >= ResultCount) return;
            page += up ? -1 : 1;
            previousBottom = up; scroll = 0; ready = false;
        }

        private float ListHeading(int count, int pages)
        {
            float b = buttonHeight, w = frame.Width;
            float first = 6, second = first + b + 4;
            string summary = query.Length == 0 ? "共 " + count + " 首" : "找到 " + count + " 首";
            float title = Math.Max(36, Measure("曲库", .77f).Width);
            float summaryWidth = Measure(summary, .67f).Width;
            // Keep the two rows at the standard font metrics. A wider
            // resource-pack label may move the actions to their own row.
            bool wrap = title + summaryWidth + 32 > w - 368;
            float actions = wrap ? second : first;
            if (wrap) second += b + 4;
            float height = second + b + 6;
            Add(F5ElementKind.Panel, new F5Rect(0, 0, w, height));
            Label("曲库", 9, first, title, b, null, .77f);
            Label(summary, 16 + title, first, summaryWidth, b, Color.LightGray, .67f);
            Button("打开文件夹", Command.OpenFolder, w - 368, actions, 86, seenFolder);
            Button("刷新", Command.Refresh, w - 276, actions, 48, seenRefresh);
            Button("导入曲目", Command.Import, w - 222, actions, 77, seenImport);
            Button("乐谱说明", Command.Help, w - 139, actions, 77);
            Button("返回", Command.Back, w - 56, actions, 48);

            string number = (page + 1) + " / " + pages;
            float numberWidth = Measure(number, .70f).Width;
            float slot = Math.Max(72, numberWidth + 12);
            float previous = w - 132 - slot;
            var field = Add(F5ElementKind.Field, new F5Rect(8, second, previous - 78, b));
            field.Action = Command.Search; field.Enabled = true;
            if (Searching) editorPart = field;
            else Label(query.Length == 0 ? "搜索曲名" : query, 18, second, previous - 99, b,
                query.Length == 0 ? Color.LightGray : Color.White, .72f);
            Button("清空", Command.Clear, previous - 64, second, 48, query.Length > 0);
            Button("上一页", Command.Previous, previous, second, 62, page > 0);
            Label(number, previous + 62 + (float)Math.Round((slot - numberWidth) / 2), second, slot, b, null, .70f);
            Button("下一页", Command.Next, w - 70, second, 62, page + 1 < pages);
            return height + 8;
        }

        private float BuildLibrary()
        {
            // Cache only indices, never a second set of song references.
            // Paging through a stable result does not scan the directory
            // or even repeat the in-memory substring search.
            var entries = library.Entries;
            if (query.Length != 0 && (filteredQuery != query || filteredRevision != revision))
            {
                matches.Clear();
                for (int i = 0; i < entries.Count; i++)
                    if (entries[i].Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                        matches.Add(i);
                filteredQuery = query; filteredRevision = revision;
            }
            int count = ResultCount, pages = Math.Max(1, (count + 5) / 6);
            page = Math.Max(0, Math.Min(page, pages - 1));
            float y = ListHeading(count, pages);
            float w = (frame.Width - 8) / 2;
            float h = line + 4 * Math.Max(22, line) + buttonHeight + 23;
            int visible = Math.Min(6, count - page * 6);
            for (int i = 0; i < visible; i++)
            {
                int index = page * 6 + i;
                var entry = entries[query.Length == 0 ? index : matches[index]];
                var card = cards[i];
                if (card == null || card.Entry != entry || card.Writable != seenEdit || card.Top != y)
                {
                    cards[i] = card = new Card { Entry = entry, Writable = seenEdit, Top = y };
                    target = card.Parts;
                    BuildCard(entry, new F5Rect(i % 2 * (w + 8), y + i / 2 * (h + 8), w, h));
                    target = parts; CardBuilds++;
                }
                parts.AddRange(card.Parts);
            }
            for (int i = visible; i < 6; i++) cards[i] = null;
            if (visible == 0)
                return Paragraph(!library.Loaded ? "正在读取曲库。" :
                    !library.Writable && entries.Count == 0 ? "曲库暂时不可用，请稍后刷新。" :
                    query.Length > 0 ? "没有找到匹配的曲目。" : "暂无曲目。可导入 TXT 乐谱，或打开文件夹放入乐谱后刷新。",
                    8, y, frame.Width - 16, Color.LightGray);
            return y + (visible + 1) / 2 * (h + 8) - 8;
        }
    }
}
