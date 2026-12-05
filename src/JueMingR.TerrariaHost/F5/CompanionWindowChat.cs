using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using JueMingR.Features.Text;
using JueMingR.Platform.Llm;
using JueMingR.TerrariaHost.Companions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;

namespace JueMingR.TerrariaHost.F5
{
    internal sealed partial class CompanionWindow
    {
        private const float ChatScale = .76f, ChatStatusScale = .65f;
        private const float ChatDraftTop = 9, ChatDraftBottom = 5;
        private static readonly string[] ChatTokenUnits = { "", "k", "m", "b", "t", "q", "qi" };
        private sealed class ChatDraft
        {
            internal TextEditBuffer Text = NewChatDraft();
            internal float Offset;
            internal bool FollowLatest = true;
        }
        private sealed class ChatBlock
        {
            internal LlmHistoryEntry Entry;
            internal ChatTextLayout Lines;
            internal Guid? ProcessId;
            internal Control Toggle;
            internal float Top, Bottom, HeaderHeight;
        }
        private readonly Dictionary<Tuple<Guid, Guid>, ChatDraft> chatDrafts = new Dictionary<Tuple<Guid, Guid>, ChatDraft>();
        private readonly List<ChatBlock> chatBlocks = new List<ChatBlock>();
        private Dictionary<Guid, ChatBlock> chatEntryBlocks = new Dictionary<Guid, ChatBlock>();
        private readonly HashSet<Guid> expandedChatProcesses = new HashSet<Guid>();
        private Guid chatOwner, chatProfile;
        private ChatDraft currentChatDraft;
        private CompanionChatView chatView;
        private IReadOnlyList<LlmHistoryEntry> chatEntries;
        private string chatStream;
        private ChatDraftLayout chatDraftLayout;
        private DynamicSpriteFont chatDraftFont;
        private F5Element chatCompositionLabel, chatPlaceholder;
        private float chatCompositionPen;
        private ChatTextLayout chatStreamLayout;
        private float chatStreamHeaderHeight;
        private DynamicSpriteFont chatHistoryFont;
        private bool chatHistoryReflow;
        private F5Rect chatHistoryView, chatDraftRect, chatUsageFooter;
        // Only the outer rectangle owns the click target. The content rectangle
        // is the shared origin and viewport for drawing, hit testing and IME.
        private F5Rect ChatDraftContent => new F5Rect(chatDraftRect.X + 7, chatDraftRect.Y + ChatDraftTop,
            Math.Max(0, chatDraftRect.Width - 16), Math.Max(0, chatDraftRect.Height - ChatDraftTop - ChatDraftBottom));
        private LlmChatProgress shownChatProgress;
        private LlmChatUsage shownChatUsage;
        private string chatUsageLine;
        private float chatOffset, chatMaximum, chatDraftOffset, chatDraftWidth, chatHistoryWidth, chatLineHeight, chatDraftLineHeight, chatDraftUiScale;
        private int chatHistorySkin = -1, chatConfirmation;
        private bool followChat = true, chatInputShift;

        private static TextEditBuffer NewChatDraft() => new TextEditBuffer("", false, 8192, 8192, "消息过长。");

        private void ObserveChat()
        {
            var profile = CurrentProfile();
            if ((profile?.OwnerId ?? Guid.Empty) != chatOwner || (profile?.Id ?? Guid.Empty) != chatProfile)
            {
                RetireChatTarget();
                if (profile != null)
                {
                    chatOwner = profile.OwnerId;
                    chatProfile = profile.Id;
                    var key = Tuple.Create(chatOwner, chatProfile);
                    if (!chatDrafts.TryGetValue(key, out currentChatDraft)) chatDrafts.Add(key, currentChatDraft = new ChatDraft());
                    chatOffset = currentChatDraft.Offset;
                    followChat = currentChatDraft.FollowLatest;
                }
                Invalidate();
            }
            if (profile == null) return;
            var updated = host.GetChat(chatOwner, chatProfile);
            if (chatView == null || updated == null || updated.IsRunning != chatView.IsRunning || updated.CanSend != chatView.CanSend ||
                updated.ManualActivity != chatView.ManualActivity || updated.Connection != chatView.Connection ||
                updated.Lifecycle != chatView.Lifecycle || updated.ActionReason != chatView.ActionReason || updated.Status != chatView.Status ||
                (updated.Entries.Count == 0) != (chatView.Entries.Count == 0)) contentInvalidated = true;
            chatView = updated;
            ObserveChatTask();
        }

        private void RetireChatSession()
        {
            if (aiInput.Chat) aiInput.End(true);
            RetireChatTarget();
            // Profile keys are now shared across humans. Unsent text is not.
            chatDrafts.Clear();
        }

        private void RetireChatTarget()
        {
            if (aiInput.Chat) aiInput.End(false);
            if (currentChatDraft != null)
            {
                currentChatDraft.Offset = chatOffset;
                currentChatDraft.FollowLatest = followChat;
                if (currentChatDraft.Text.Text.Length == 0 && followChat) chatDrafts.Remove(Tuple.Create(chatOwner, chatProfile));
            }
            currentChatDraft = null;
            chatOwner = chatProfile = Guid.Empty;
            chatConfirmation = 0;
            ResetChatTask();
            shownChatProgress = null;
            shownChatUsage = null;
            chatUsageLine = null;
            chatView = null;
            chatDraftLayout = null;
            chatCompositionLabel = null;
            chatDraftOffset = 0;
            chatStream = null;
            chatStreamLayout = null;
            chatEntries = null;
            chatBlocks.Clear();
            chatEntryBlocks.Clear();
            expandedChatProcesses.Clear();
        }

        private void BuildChat(float row)
        {
            ObserveChat();
            chatHistoryView = chatDraftRect = chatUsageFooter = default(F5Rect);
            chatTaskHeading = default(F5Rect);
            float width = Math.Min(760, bodyView.Width - 24);
            float x = bodyView.X + (bodyView.Width - width) / 2, top = bodyView.Y;
            var profile = CurrentProfile();
            if (profile == null)
            {
                Text("选择或创建队友后即可聊天。", new F5Rect(x, top, width, row));
                BuildAiActions(x, top + row + 4, width, bodyView, new[] { ChatAction("open-model", "去设置模型", OpenModelSetupFromChat) });
                return;
            }

            float line = Math.Max(20, row - 10);
            string profileLabel = host.ProfileLabel(profile);
            string role = chatView?.Lifecycle ?? "正在读取状态";
            Text(profileLabel + " · " + role + (chatView?.CanAct == false ? " · 仅聊天" : ""), new F5Rect(x, top, width, line));
            top += line;
            bool connected = !String.IsNullOrWhiteSpace(chatView?.Connection);
            Text(connected ? chatView.Connection : "模型连接当前不可用", new F5Rect(x, top, width, line), ChatStatusScale);
            top += line;
            var status = String.IsNullOrWhiteSpace(chatView?.Status) ? chatView?.ActionReason : chatView.Status;
            if (!String.IsNullOrWhiteSpace(status))
            {
                Text(status, new F5Rect(x, top, width, line), ChatStatusScale);
                top += line;
            }
            top = BuildChatActions(x, top + 3, width, profileLabel) + 3;
            if (chatTask != null) top = BuildChatTask(x, top, width, row);

            float bottom = bodyView.Bottom - 3;
            // A status update or a task receipt can change the history viewport,
            // but cannot move the active editor or its candidate baseline.
            float fieldHeight = Math.Max(GetChatLineHeight() + ChatDraftTop + ChatDraftBottom, Math.Min(72, bodyView.Height * .30f));
            float editTop = bottom - fieldHeight - row - 4;
            chatHistoryView = new F5Rect(x, top, width, Math.Max(0, editTop - top - 5));
            chatDraftRect = new F5Rect(x, editTop, width, fieldHeight);
            var fieldButton = Button("chat-draft", "", chatDraftRect, FocusChatDraft);
            fieldButton.Element = null;
            float actionTop = bottom - row;
            var actions = new List<(string, string, Action, bool)>(3);
            if (!followChat && !chatTaskDetails) actions.Add(ChatAction("latest", "回到最新", () => { followChat = true; chatOffset = chatMaximum; Invalidate(); }));
            if (!String.IsNullOrWhiteSpace(status)) actions.Add(ChatAction("copy-status", "复制状态", () =>
                ShowNotice(aiInput.TryCopy(status) ? "已复制当前状态。" : "无法复制当前状态。")));
            actions.Add(connected ? ChatAction("send", "发送", () => SendChat(), chatView.CanSend, blur: false)
                : ChatAction("configure", "去设置模型", OpenModelSetupFromChat));
            int firstAction = controls.Count;
            BuildAiActions(x, actionTop, width, bodyView, actions.ToArray(), alignLastRight: true);
            if (controls.Count == firstAction + actions.Count)
            {
                // Use the space left by this row's actual hit rectangles. The
                // meter never takes space from a button or participates in input.
                F5Rect last = controls[controls.Count - 1].Rect;
                float left = x;
                for (int i = firstAction; i < controls.Count - 1; i++)
                    if (controls[i].Rect.Y == last.Y) left = controls[i].Rect.Right + 8;
                chatUsageFooter = new F5Rect(left, last.Y, Math.Max(0, last.X - left - 8), last.Height);
            }
        }

        private void PrepareChatUsage()
        {
            var progress = chatView?.Progress;
            var usage = chatView?.Usage ?? LlmChatUsage.Empty;
            if (ReferenceEquals(shownChatProgress, progress) && ReferenceEquals(shownChatUsage, usage)) return;
            shownChatProgress = progress;
            shownChatUsage = usage;
            var input = progress?.LastInputTokens;
            var window = progress?.ContextWindowTokens;
            // The client request-size budget measures serialized characters.
            // Only provider usage and known model metadata can populate this ratio.
            string lastRequest = input.HasValue || window.HasValue
                ? "上次输入 " + (input.HasValue ? CompactChatTokens(input.Value, false) : "—") + " / " +
                    (window.HasValue ? CompactChatTokens(window.Value, false) : "—") + " tokens"
                : "上次输入未提供";
            chatUsageLine = lastRequest + " · 总用量 " + FormatChatTokens(usage.Total, usage.PriorUsageUnknown);
        }

        private static string FormatChatTokens(LlmUsageTotals total, bool priorUsageUnknown)
        {
            if (total.Requests == 0) return priorUsageUnknown ? "未提供" : "0 tokens";
            if (!total.Total.HasValue) return "—";
            bool partial = priorUsageUnknown || total.UnknownRequests > 0;
            return CompactChatTokens(total.Total.Value, partial) + (partial ? "+" : "") + " tokens";
        }

        private static string CompactChatTokens(long value, bool partial)
        {
            decimal compact = value;
            int unit = 0;
            for (; compact >= 1000m && unit < ChatTokenUnits.Length - 1; unit++) compact /= 1000m;
            if (unit > 0)
            {
                // A partial sum is a lower bound, including at a suffix boundary.
                compact = partial ? Math.Floor(compact * 10m) / 10m : Math.Round(compact, 1, MidpointRounding.AwayFromZero);
                if (compact >= 1000m && unit < ChatTokenUnits.Length - 1) { compact /= 1000m; unit++; }
            }
            return compact.ToString("0.#", CultureInfo.InvariantCulture) + ChatTokenUnits[unit];
        }

        private float BuildChatActions(float x, float top, float width, string profileLabel)
        {
            if (chatConfirmation != 0)
            {
                int operation = chatConfirmation;
                Guid targetOwner = chatOwner, targetProfile = chatProfile;
                long session = viewSession;
                string question = operation == 1 ? "清空「" + profileLabel + "」的聊天记录？队友会继续当前活动。" :
                    "与「" + profileLabel + "」另起对话？聊天记录会保留。";
                Text(question, new F5Rect(x, top, width, rowHeight), ChatStatusScale);
                return BuildAiActions(x, top + rowHeight, width, bodyView, new[]
                {
                    ChatAction("confirm", "确认", () =>
                    {
                        if (chatConfirmation != operation || chatOwner != targetOwner || chatProfile != targetProfile ||
                            host.CreationSessionToken != session || !host.ArchiveIdentityCurrent()) return;
                        bool done = operation == 1 ? host.ClearChat(targetOwner, targetProfile) : host.RestartChatContext(targetOwner, targetProfile);
                        ConfirmChat(0);
                        if (!done) ShowNotice("队友状态已变化，请重新选择。");
                    }),
                    ChatAction("cancel", "取消", () => ConfirmChat(0))
                });
            }
            bool hasHistory = chatView?.Entries.Count > 0;
            var actions = new List<(string, string, Action, bool)>(5)
            {
                ChatAction("copy", "复制", CopyChat, hasHistory),
                ChatAction("clear", "清空", () => ConfirmChat(1), hasHistory),
                ChatAction("restart", "另起对话", () => ConfirmChat(2), hasHistory)
            };
            if (chatView?.IsRunning == true) actions.Add(ChatAction("stop-reply", "停止回复", () => host.StopChatReply(chatOwner, chatProfile)));
            var activity = chatView?.ManualActivity ?? CompanionManualActivity.None;
            if (!chatTaskStoppable && activity != CompanionManualActivity.None)
            {
                bool fishing = activity == CompanionManualActivity.Fishing;
                var owner = chatOwner;
                var profile = chatProfile;
                actions.Add(ChatAction(fishing ? "stop-fishing" : "stop-follow", fishing ? "结束钓鱼" : "停止跟随", () =>
                {
                    if (!host.StopChatManualActivity(owner, profile, activity)) ShowNotice("当前活动已变化。");
                }));
            }
            return BuildAiActions(x, top, width, bodyView, actions.ToArray());
        }

        private void OpenModelSetupFromChat()
        {
            SelectPage(ModelPage);
            OpenModelPage(ModelPageView.Setup);
        }

        private (string Key, string Label, Action Run, bool Enabled) ChatAction(string key, string text, Action action,
            bool enabled = true, bool blur = true) => ("chat-" + key, text, () => { if (!blur || BlurAiInput()) action(); }, enabled);

        private void ConfirmChat(int operation)
        {
            chatConfirmation = operation;
            Invalidate();
        }

        private void FocusChatDraft()
        {
            if (currentChatDraft == null) return;
            aiInput.EditChat(currentChatDraft.Text);
            if (chatDraftLayout == null) return;
            var content = ChatDraftContent;
            float x = pointer.X - content.X;
            float y = Math.Max(0, Math.Min(content.Height - 1, pointer.Y - content.Y));
            int line = (int)Math.Floor((y + chatDraftOffset) / chatLineHeight);
            chatDraftLayout.Click(currentChatDraft.Text, x, line, chatInputShift);
        }

        private bool SendChat()
        {
            if (page != ChatPage || currentChatDraft == null) return false;
            return aiInput.SubmitChat(SubmitChatDraft);
        }

        private bool SubmitChatDraft()
        {
            var draft = currentChatDraft;
            string text = draft.Text.Text;
            if (String.IsNullOrWhiteSpace(text)) return false;
            if (!host.SendChat(chatOwner, chatProfile, text, out string reason))
            {
                ShowNotice(reason ?? "消息未发送。草稿已保留。");
                return false;
            }
            // Retire this text only after the runtime admits the frozen owner,
            // target and message. An old stream never gets this draft back.
            draft.Text.SelectAll();
            draft.Text.DeleteSelection();
            draft.Text.AcceptBaseline("");
            chatDraftOffset = 0;
            followChat = true;
            return true;
        }

        private void CopyChat()
        {
            if (chatView == null) return;
            var result = new StringBuilder();
            foreach (var entry in chatView.Entries)
                result.Append(ChatEntryName(entry.Kind)).Append(' ').Append(entry.Time.ToLocalTime().ToString("HH:mm")).AppendLine().AppendLine(entry.Text);
            if (chatView.DraftReply?.Length > 0) result.AppendLine(chatView.DraftReply);
            if (result.Length > 0) ShowNotice(aiInput.TryCopy(result.ToString()) ? "已复制聊天记录。" : "无法复制聊天记录。");
        }

        private static string ChatEntryName(string kind)
        {
            switch (kind)
            {
                case "user": return "你";
                case "assistant": return "队友";
                case "action": return "游戏动作";
                case "query": return "查询结果";
                case "status": return "活动状态";
                default: return "消息";
            }
        }

        private float GetChatLineHeight() => Math.Max(21, (FontAssets.MouseText?.Value?.LineSpacing ?? rowHeight) * ChatScale + 2);

        private ChatTextLayout LayoutChatText(string text, float width, ChatTextLayout previous = null) =>
            new ChatTextLayout(text, FontAssets.MouseText?.Value, ChatScale, width, chatLineHeight, MeasureOutlined, previous);

        private void PrepareChatPresentation()
        {
            if (currentChatDraft == null || chatDraftRect.Width <= 16) return;
            chatLineHeight = GetChatLineHeight();
            PrepareChatTaskDetails();
            PrepareChatUsage();
            float historyWidth = Math.Max(1, chatHistoryView.Width - 20);
            var font = FontAssets.MouseText?.Value;
            if (chatHistoryWidth != historyWidth || chatHistorySkin != skin || !ReferenceEquals(chatHistoryFont, font))
            {
                chatHistoryReflow = true;
                chatHistoryWidth = historyWidth; chatHistorySkin = skin; chatHistoryFont = font;
            }
            var entries = chatView?.Entries;
            float streamInset = chatOffset - ChatStreamTop - chatStreamHeaderHeight;
            var streamAnchor = !followChat && streamInset >= 0 && chatStreamLayout != null
                ? chatStreamLayout.Lines[chatStreamLayout.FirstAt(streamInset)] : null;
            bool reflow = chatHistoryReflow;
            if (reflow || !ReferenceEquals(chatEntries, entries)) UpdateChatHistory(entries);
            string stream = chatView?.DraftReply ?? "";
            if (reflow || stream != chatStream)
            {
                // The completed cards keep their layout. A stream normally only
                // lengthens its last lines, so keep the previous metrics prefix.
                chatStreamLayout = stream.Length == 0 ? null : LayoutChatText(FormatChatReply(stream), historyWidth, reflow ? null : chatStreamLayout);
                chatStream = stream;
                if (streamAnchor != null && chatStreamLayout != null)
                {
                    var line = chatStreamLayout.LineForOffset(streamAnchor.Start).Label.Rect;
                    chatOffset = ChatStreamTop + chatLineHeight + line.Y + Math.Min(streamInset - streamAnchor.Label.Rect.Y, line.Height - 1);
                }
                chatStreamHeaderHeight = chatLineHeight;
            }
            float below = chatBlocks.Count == 0 ? 5 : chatBlocks[chatBlocks.Count - 1].Bottom;
            if (chatStreamLayout != null) below += chatStreamLayout.Height + chatLineHeight + 11;
            chatMaximum = Math.Max(0, below + 5 - chatHistoryView.Height);
            chatOffset = followChat ? chatMaximum : Math.Min(chatMaximum, chatOffset);

            TextEditBuffer draft = currentChatDraft.Text;
            var draftContent = ChatDraftContent;
            float draftWidth = draftContent.Width;
            if (font != chatDraftFont || chatDraftWidth != draftWidth || chatDraftLineHeight != chatLineHeight || chatDraftUiScale != matrix.M11)
            { chatDraftLayout = null; chatCompositionLabel = null; chatPlaceholder = null; }
            if (chatPlaceholder == null)
            {
                const string placeholder = "输入消息 · Enter 发送 · Shift+Enter 换行";
                var size = MeasureOutlined(placeholder, ChatScale);
                chatPlaceholder = new F5Element(F5ElementKind.Text, new F5Rect(0, 0, size.Width, chatLineHeight),
                    placeholder, size, ChatScale, F5Command.None);
            }
            if (chatDraftLayout == null || !ReferenceEquals(chatDraftLayout.Text, draft.Text))
            {
                chatDraftLayout = new ChatDraftLayout(draft, font, ChatScale, draftWidth, chatLineHeight, MeasureOutlined, chatDraftLayout);
                chatDraftWidth = draftWidth;
                chatDraftLineHeight = chatLineHeight;
                chatDraftUiScale = matrix.M11;
                chatDraftFont = font;
            }
            int caretLine = chatDraftLayout.CurrentLine(draft);
            chatDraftOffset = Math.Max(0, Math.Min(caretLine * chatLineHeight,
                Math.Max(chatDraftOffset, (caretLine + 1) * chatLineHeight - draftContent.Height)));
            string composition = aiInput.Composition;
            if (composition.Length == 0) chatCompositionLabel = null;
            else if (chatCompositionLabel?.Text != composition)
            {
                var size = MeasureOutlined(composition, ChatScale);
                chatCompositionLabel = new F5Element(F5ElementKind.Text, new F5Rect(3, 0, size.Width, chatLineHeight),
                    composition, size, ChatScale, F5Command.None);
                chatCompositionPen = 3 - size.OffsetX + (font == null ? size.Width :
                    ChatDraftLayout.Advance(font, composition, 0, composition.Length, true) * ChatScale);
            }
        }

        private void UpdateChatHistory(IReadOnlyList<LlmHistoryEntry> entries)
        {
            bool reflow = chatHistoryReflow;
            chatHistoryReflow = false;
            if (entries == null)
            {
                chatEntries = null;
                chatBlocks.Clear();
                chatEntryBlocks.Clear();
                expandedChatProcesses.Clear();
                return;
            }
            int anchorIndex = followChat ? chatBlocks.Count : FirstChatBlockAt(chatOffset);
            ChatBlock anchor = anchorIndex < chatBlocks.Count ? chatBlocks[anchorIndex] : null;
            float inset = anchor == null ? 0 : chatOffset - anchor.Top;
            float bodyInset = inset - (anchor?.HeaderHeight ?? 0);
            var anchorLine = anchor?.Lines != null && bodyInset >= 0 ? anchor.Lines.Lines[anchor.Lines.FirstAt(bodyInset)] : null;
            Guid? previousTail = chatEntries?.Count > 0 ? chatEntries[chatEntries.Count - 1].Id : (Guid?)null;
            bool streamAnchor = !followChat && anchor == null && chatStreamLayout != null;
            float streamTop = ChatStreamTop;
            float streamInset = chatOffset - streamTop;
            ChatBlock fallback = null, restored = null, completedStream = null;
            var previous = chatEntryBlocks;
            chatEntryBlocks = new Dictionary<Guid, ChatBlock>(entries.Count);
            var processes = new Dictionary<Guid, List<LlmHistoryEntry>>();
            foreach (var entry in entries)
            {
                if (entry.Presentation != LlmHistoryPresentation.Process || !entry.ProcessId.HasValue) continue;
                Guid id = entry.ProcessId.Value;
                if (!processes.TryGetValue(id, out var process)) processes.Add(id, process = new List<LlmHistoryEntry>());
                process.Add(entry);
            }
            expandedChatProcesses.RemoveWhere(id => !processes.ContainsKey(id));
            chatBlocks.Clear();
            float top = 5;
            bool afterTail = !previousTail.HasValue;
            foreach (var entry in entries)
            {
                if (entry.Presentation == LlmHistoryPresentation.Process && entry.ProcessId.HasValue)
                {
                    Guid id = entry.ProcessId.Value;
                    List<LlmHistoryEntry> process = processes[id];
                    if (entry.Id != process[0].Id) continue;
                    bool expanded = expandedChatProcesses.Contains(id);
                    string label = expanded ? "▾ 处理过程" : "▸ 处理过程";
                    F5Size size = MeasureCached(label, ChatStatusScale);
                    var rect = new F5Rect(0, 0, Math.Min(chatHistoryWidth, size.Width + 18), chatLineHeight + 2);
                    var element = new F5Element(F5ElementKind.Button, rect, label, size, ChatStatusScale, F5Command.None);
                    var group = new ChatBlock
                    {
                        ProcessId = id,
                        Toggle = new Control { Key = "chat-process:" + id, Enabled = true, Element = element, Execute = () => ToggleChatProcess(id) }
                    };
                    Add(group, chatLineHeight + 8);
                    if (anchor?.Entry?.ProcessId == id) fallback = group;
                    foreach (var step in process) AddEntry(step, expanded);
                }
                else AddEntry(entry, true);
            }
            if (anchor != null)
            {
                if (restored == null) chatOffset = fallback?.Top ?? 0;
                else if (anchorLine == null) chatOffset = restored.Top + Math.Min(inset, restored.Bottom - restored.Top - 1);
                else
                {
                    var line = restored.Lines.LineForOffset(anchorLine.Start).Label.Rect;
                    chatOffset = restored.Top + chatLineHeight + line.Y + Math.Min(bodyInset - anchorLine.Label.Rect.Y, line.Height - 1);
                }
            }
            else if (streamAnchor && completedStream != null)
            {
                float formerBody = streamInset - chatStreamHeaderHeight;
                if (formerBody < 0) chatOffset = completedStream.Top + streamInset;
                else
                {
                    var oldLine = chatStreamLayout.Lines[chatStreamLayout.FirstAt(formerBody)];
                    var line = completedStream.Lines.LineForOffset(oldLine.Start).Label.Rect;
                    chatOffset = completedStream.Top + completedStream.HeaderHeight + line.Y + Math.Min(formerBody - oldLine.Label.Rect.Y, line.Height - 1);
                }
            }
            chatEntries = entries;

            void Add(ChatBlock block, float height)
            {
                block.Top = top;
                top = block.Bottom = top + height;
                chatBlocks.Add(block);
                if (anchor != null && anchor.Entry?.Id == block.Entry?.Id && anchor.ProcessId == block.ProcessId) restored = block;
            }

            void AddEntry(LlmHistoryEntry entry, bool visible)
            {
                previous.TryGetValue(entry.Id, out ChatBlock old);
                var lines = !reflow && old != null && old.Entry.Text == entry.Text && old.Entry.Kind == entry.Kind ? old.Lines : null;
                var block = new ChatBlock { Entry = entry, Lines = lines, HeaderHeight = chatLineHeight };
                chatEntryBlocks[entry.Id] = block;
                if (visible)
                {
                    string text = entry.Text ?? "";
                    if (block.Lines == null) block.Lines = LayoutChatText(entry.Kind == "assistant" ? FormatChatReply(text) : text, chatHistoryWidth);
                    Add(block, block.Lines.Height + chatLineHeight + 11);
                    if (afterTail && completedStream == null && entry.Kind == "assistant") completedStream = block;
                }
                if (entry.Id == previousTail) afterTail = true;
            }
        }

        private float ChatStreamTop => chatBlocks.Count == 0 ? 5 : chatBlocks[chatBlocks.Count - 1].Bottom;

        private void ToggleChatProcess(Guid id)
        {
            if (!expandedChatProcesses.Add(id)) expandedChatProcesses.Remove(id);
            followChat = false;
            contentInvalidated = true;
            UpdateChatHistory(chatEntries);
        }

        private F5Rect ChatProcessRect(ChatBlock block) => block.Toggle.Element.Rect.Offset(chatHistoryView.X + 10, chatHistoryView.Y + block.Top - chatOffset);

        private Control HitChatProcess(Vector2 point)
        {
            if (chatTaskDetails || !chatHistoryView.Contains(point.X, point.Y)) return null;
            int index = FirstChatBlockAt(chatOffset + point.Y - chatHistoryView.Y);
            if (index >= chatBlocks.Count) return null;
            ChatBlock block = chatBlocks[index];
            return block.Toggle != null && ChatProcessRect(block).Contains(point.X, point.Y) ? block.Toggle : null;
        }

        // Display simple prose formatting. Raw history and clipboard text retain
        // the original Markdown, including content in fenced code and long replies.
        private static string FormatChatReply(string value)
        {
            if (value.IndexOf('*') < 0 && value.IndexOf('-') < 0 && value.IndexOf('`') < 0 && value.IndexOf('#') < 0) return value;
            var result = new StringBuilder(value.Length);
            bool fenced = false;
            string[] lines = value.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) result.Append('\n');
                string line = lines[i].TrimEnd('\r');
                if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
                {
                    fenced = !fenced;
                    result.Append(line);
                    continue;
                }
                if (fenced) { result.Append(line); continue; }
                int at = 0;
                if (line.StartsWith("- ", StringComparison.Ordinal)) { result.Append("• "); at = 2; }
                else
                {
                    int marks = 0;
                    while (marks < line.Length && line[marks] == '#') marks++;
                    if (marks > 0 && marks <= 6 && marks < line.Length && line[marks] == ' ') at = marks + 1;
                }
                while (at < line.Length)
                {
                    char marker = line[at];
                    int markerLength = marker == '`' ? 1 : marker == '*' && at + 1 < line.Length && line[at + 1] == '*' ? 2 : 0;
                    if (markerLength > 0 && (at == 0 || line[at - 1] != '\\'))
                    {
                        int content = at + markerLength;
                        int end = line.IndexOf(markerLength == 1 ? "`" : "**", content, StringComparison.Ordinal);
                        if (end > content && !Char.IsWhiteSpace(line[content]) && !Char.IsWhiteSpace(line[end - 1]))
                        {
                            result.Append(line, content, end - content);
                            at = end + markerLength;
                            continue;
                        }
                    }
                    result.Append(marker);
                    at++;
                }
            }
            return result.ToString();
        }

        private void DrawChat()
        {
            if (currentChatDraft == null || chatDraftRect.Width <= 16) return;
            if (chatTaskHeading.Width > 0) renderer.Pass(matrix, bodyView, DrawChatTaskHeading);
            if (chatHistoryView.Height > 0) renderer.Pass(matrix, chatHistoryView, chatTaskDetails ? (Action)DrawChatTaskDetails : DrawChatHistory);
            renderer.Pass(matrix, ChatDraftContent, DrawChatDraft);
            renderer.Pass(matrix, panel, () =>
            {
                ScrollIndicator(chatHistoryView, (int)(chatTaskDetails ? chatTaskOffset : chatOffset), (int)(chatTaskDetails ? chatTaskMaximum : chatMaximum));
                if (chatUsageFooter.Width > 20) renderer.Text(chatUsageLine, chatUsageFooter, Color.LightSteelBlue, ChatStatusScale);
            });
        }

        private void DrawChatHistory()
        {
            Fill(chatHistoryView, new Color(23, 32, 54, 220));
            float end = chatOffset + chatHistoryView.Height;
            for (int i = FirstChatBlockAt(chatOffset); i < chatBlocks.Count && chatBlocks[i].Top < end; i++)
            {
                var block = chatBlocks[i];
                if (block.Toggle != null)
                {
                    F5Rect rect = ChatProcessRect(block);
                    bool hover = chatHistoryView.Contains(pointer.X, pointer.Y) && rect.Contains(pointer.X, pointer.Y);
                    renderer.Button(Move(block.Toggle.Element, rect.X, rect.Y), expandedChatProcesses.Contains(block.ProcessId.Value), true, false,
                        hover, hover && armedKey == block.Toggle.Key);
                    continue;
                }
                bool action = block.Entry.Kind == "action" || block.Entry.Kind == "status";
                Color tint = action ? new Color(70, 66, 48, 210) : new Color(41, 55, 80, 205);
                if (block.Entry.Kind == "user") tint = new Color(52, 72, 111, 225);
                if (block.Entry.Kind == "query") tint = new Color(40, 70, 74, 215);
                DrawChatBlock(block.Top, block.Bottom, ChatEntryName(block.Entry.Kind) + " · " + block.Entry.Time.ToLocalTime().ToString("HH:mm"), block.Lines,
                    tint);
            }
            if (chatStreamLayout == null) return;
            float top = ChatStreamTop;
            if (top < end) DrawChatBlock(top, top + chatStreamLayout.Height + chatLineHeight + 11, "队友正在回复…", chatStreamLayout, new Color(51, 74, 93, 220));
        }

        private int FirstChatBlockAt(float offset)
        {
            int low = 0, high = chatBlocks.Count;
            while (low < high)
            {
                int mid = (low + high) / 2;
                if (chatBlocks[mid].Bottom <= offset) low = mid + 1;
                else high = mid;
            }
            return low;
        }

        private void DrawChatBlock(float top, float bottom, string header, ChatTextLayout text, Color tint)
        {
            float y = chatHistoryView.Y + top - chatOffset;
            float x = chatHistoryView.X + 10;
            Fill(new F5Rect(x - 5, y, chatHistoryView.Width - 10, bottom - top - 5), tint);
            if (y + chatLineHeight >= chatHistoryView.Y)
                renderer.Text(header, new F5Rect(x, y, chatHistoryView.Width - 20, chatLineHeight), Color.LightSteelBlue, ChatStatusScale);
            DrawChatText(text, x, y + chatLineHeight);
        }

        private void DrawChatText(ChatTextLayout text, float x, float y)
        {
            if (text == null) return;
            var lines = text.Lines;
            for (int i = text.FirstAt(chatHistoryView.Y - y); i < lines.Count && y + lines[i].Label.Rect.Y < chatHistoryView.Bottom; i++)
                renderer.Label(lines[i].Label, x, y);
        }

        private void DrawChatDraft()
        {
            if (chatDraftLayout == null) return;
            var draft = currentChatDraft.Text;
            var content = ChatDraftContent;
            float x = content.X, y = content.Y - chatDraftOffset;
            bool editingChat = aiInput.Chat && CanDrawAiEdit(draft);
            if (!editingChat && draft.Text.Length == 0)
            {
                renderer.Label(chatPlaceholder, x, content.Y, Color.LightSteelBlue);
                return;
            }
            int first = Math.Max(0, (int)(chatDraftOffset / chatLineHeight));
            for (int i = first; i < chatDraftLayout.Lines.Count && y + i * chatLineHeight < content.Bottom; i++)
            {
                var line = chatDraftLayout.Lines[i];
                float top = y + i * chatLineHeight;
                if (editingChat && draft.HasSelection && chatDraftLayout.Start(line) < draft.SelectionEnd && chatDraftLayout.End(line) > draft.SelectionStart)
                {
                    float a = chatDraftLayout.X(line, draft.SelectionStart);
                    float b = chatDraftLayout.X(line, draft.SelectionEnd);
                    if (b > a) Fill(new F5Rect(x + a, top, b - a, chatLineHeight), new Color(62, 101, 170));
                }
                renderer.Label(line.Label, x, y);
            }
            if (!editingChat) return;
            int caretLine = chatDraftLayout.CurrentLine(draft);
            float caretX = x + chatDraftLayout.X(chatDraftLayout.Lines[caretLine], draft.Caret);
            float caretY = y + caretLine * chatLineHeight;
            if (chatCompositionLabel != null)
            {
                float width = Math.Max(chatCompositionLabel.Rect.Right, chatCompositionPen) + 2;
                float left = Math.Max(content.X, Math.Min(caretX, content.Right - width));
                Fill(new F5Rect(left, caretY, width, chatLineHeight), new Color(20, 31, 49));
                renderer.Label(chatCompositionLabel, left, caretY, Color.Gold);
                // The composition strip is painted above the committed text.
                // Its end is the visible caret while the candidate is edited.
                caretX = left + chatCompositionPen;
            }
            renderer.ImeCaret(content, new F5Rect(caretX, caretY, 1, chatLineHeight - 2), pinHorizontal: true);
            if (!String.IsNullOrEmpty(aiInput.Error)) renderer.Text(aiInput.Error,
                new F5Rect(x, content.Bottom - chatLineHeight, content.Width, chatLineHeight), Color.Gold, ChatScale);
        }
    }
}
