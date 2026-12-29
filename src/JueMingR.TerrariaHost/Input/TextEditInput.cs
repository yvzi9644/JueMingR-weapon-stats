using System;
using System.Text;
using JueMingR.Features.Text;
using JueMingR.Features.Notes;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Notes;
using Microsoft.Xna.Framework.Input;
using ReLogic.OS;
using ReLogic.Localization.IME;
using Terraria;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.Input
{
    internal class TextEditInput
    {
        private readonly object owner = new object();
        private readonly ITextEditSession workspace;
        private readonly INotesClipboard clipboard;
        private readonly INotesIme ime;
        private StringBuilder committed = new StringBuilder(100);
        private KeyboardState previous, sample;
        private TextEditBuffer bound;
        private TextEditBuffer prepared;
        private bool leased, priorBlock, previousComposition, enterTail, escapeTail, keyboardTail;
        private bool chatEnterTaken;
        private bool sampleAllowsEditing;
        private int leaseVersion, suspendedLease;
        private HostInputState editInput;
        private int repeatTicks;
        private Keys pendingNavigation;
        private long navigationRevision;
        private int navigationCaret;
        private long navigationSelection;
        private bool navigationExtend;
        private char pendingHighSurrogate;
        internal TextEditInput(ITextEditSession workspace, INotesClipboard clipboard, INotesIme ime = null)
        { this.workspace = workspace; this.clipboard = clipboard; this.ime = ime ?? new NativeIme(); }
        internal string Composition { get; private set; } = "";
        // The first phonetic event can arrive after the focus click and
        // before another sample. Only the map's live editor needs this
        // between-sample view. Remember IME priority if the OS consumes
        // Enter/Escape before our next sample, without draining any text.
        internal string PreviewComposition()
        {
            string current = ime.Composition ?? "";
            if (current.Length != 0 || ime.Candidates) previousComposition = true;
            return current;
        }

        internal string Error { get; private set; }
        // A field may retire feedback at its own edit/content boundary. Other
        // editors retain their existing error lifetime and input/IME ownership.
        internal void ClearError() { Error = null; }
        internal bool Owned { get { return leased; } }
        // The native token is cleared by outer Updates that may skip input but
        // still Draw. Presentation may retain only this exact editor's lease.
        internal bool HasCurrentEditorLease { get { return leased && bound != null && ReferenceEquals(bound, workspace.Editor); } }
        // A skipped input phase may leave a valid visual edit with a null native
        // token. Only the input phase may claim that token or consume characters.
        internal bool CanPresentEditor(HostInputState input, TextEditBuffer editor) =>
            ReferenceEquals(editor, bound) && HasCurrentEditorLease && input.CanPrepareText && !OtherTextOwner;
        internal bool OwnsTextToken { get { return ReferenceEquals(Main.CurrentInputTextTakerOverride, owner); } }
        internal bool HasComposition { get { return leased && (Composition.Length != 0 || ime.Candidates || pendingHighSurrogate != 0); } }
        internal bool OtherTextOwner
        {
            get { return Main.drawingPlayerChat || Main.editSign || Main.editChest ||
                Main.CurrentInputTextTakerOverride != null && !ReferenceEquals(Main.CurrentInputTextTakerOverride, owner); }
        }
        internal void BeforeSample(bool active)
        {
            sampleAllowsEditing = active;
            if (!active || !TryClaimEditor()) Release(false);
            if (keyboardTail && !OtherTextOwner) PlayerInput.WritingText = true;
        }
        internal void ActivateEditor(HostInputState input)
        {
            if (!input.CanUseInput || OtherTextOwner) return;
            // The control has accepted its pointer edge. Clear stale characters
            // before enabling IME so the next event can belong to this editor.
            editInput = input;
            sampleAllowsEditing = true;
            PrepareEditor();
            if (!HasCurrentEditorLease || !OwnsTextToken) TryClaimEditor();
        }
        private bool TryClaimEditor()
        {
            var editor = workspace.Editor;
            if (editor == null || OtherTextOwner) return false;
            if (leased && !ReferenceEquals(bound, editor))
            {
                // Normal field switching can retain the outer input lease, but
                // pending code units/navigation belong to the old editor identity.
                pendingHighSurrogate = (char)0; pendingNavigation = Keys.None;
            }
            if (!leased) { priorBlock = Main.blockInput; leased = true; if (prepared != editor) Main.clrInput(); }
            if (!ReferenceEquals(bound, editor)) unchecked { leaseVersion++; }
            bound = editor; Main.CurrentInputTextTakerOverride = owner;
            Main.blockInput = true; PlayerInput.WritingText = true; ime.Toggle(true);
            return true;
        }
        internal void PrepareEditor()
        {
            if (prepared == workspace.Editor) return;
            prepared = workspace.Editor;
            Error = null;
            // Discard pre-activation text at the click/completion boundary, not in
            // the next prefix where a newly typed first character may already wait.
            if (prepared != null && !OtherTextOwner) Main.clrInput();
        }
        internal void ForgetRetiredDraft()
        {
            if (leased || workspace.Editor != null || prepared == null) return;
            // Masked fields explicitly drop both the old buffer and its
            // committed-text scratch space after returning the IME lease.
            prepared = null;
            committed = new StringBuilder(100);
            Error = null;
        }
        internal void AfterSample(bool active, NotesTextLayout layout, KeyboardState physicalSample, bool focused)
        { ProcessSample(active, layout, physicalSample, focused, null); }
        internal void AfterSampleForImportName(bool active, KeyboardState physicalSample, bool focused, HostInputState input)
        { ProcessSample(active, null, physicalSample, focused, input); }
        internal void AfterSampleForCompanion(bool active, ChatDraftLayout layout, KeyboardState physicalSample, bool focused,
            HostInputState input, bool sendOnEnter)
        { ProcessSample(active, null, physicalSample, focused, input, sendOnEnter, layout); }
        private void ProcessSample(bool active, NotesTextLayout layout, KeyboardState physicalSample, bool focused,
            HostInputState textCommandInput, bool sendOnEnter = false, ChatDraftLayout chatLayout = null)
        {
            sample = physicalSample;
            sampleAllowsEditing = active && focused;
            if (!focused) { Release(false); return; }
            if (!active || OtherTextOwner || !ReferenceEquals(bound, workspace.Editor)) Release(false);
            if (leased)
            {
                int version = leaseVersion;
                Main.CurrentInputTextTakerOverride = owner; Main.blockInput = true; PlayerInput.WritingText = true;
                Composition = ime.Composition ?? "";
                bool composing = Composition.Length != 0 || ime.Candidates;
                bool imePriority = composing || previousComposition;
                if (imePriority && sample.IsKeyDown(Keys.Enter)) enterTail = true;
                if (imePriority && sample.IsKeyDown(Keys.Escape)) escapeTail = true;
                if (sample.IsKeyUp(Keys.Enter)) enterTail = false;
                if (sample.IsKeyUp(Keys.Escape)) escapeTail = false;
                ProcessText(imePriority || enterTail, imePriority || escapeTail, textCommandInput, sendOnEnter);
                if (HasCurrentEditorLease && leaseVersion == version)
                {
                    if (HasComposition) workspace.PreserveUncommittedInput(bound);
                    if (!imePriority) ProcessKeys(layout, chatLayout);
                    PlayerInput.WritingText = true;
                    previousComposition = composing;
                }
                // Raw shortcuts earlier in the next Update consume this cached state.
                // Never restore consumed keys after Update and replay them there.
                Main.keyState = default(KeyboardState); keyboardTail = textCommandInput == null && HostKeyboardActions.HasHeldOperationKey(sample);
            }
            else if (keyboardTail && !OtherTextOwner)
            {
                keyboardTail = HostKeyboardActions.HasHeldOperationKey(sample);
                Main.keyState = default(KeyboardState);
            }
            if (!leased && sample.IsKeyDown(Keys.Enter)) chatEnterTaken = true;
            if (sample.IsKeyUp(Keys.Enter)) chatEnterTaken = false;
            previous = sample;
        }
        private void ProcessText(bool suppressEnter, bool suppressEscape, HostInputState textCommandInput, bool sendOnEnter)
        {
            committed.Clear(); bool enter = false, escape = false;
            int count = Math.Min(Main.keyCount, Math.Min(Main.keyInt.Length, Main.keyString.Length));
            for (int i = 0; i < count; i++)
            {
                int key = Main.keyInt[i];
                if (key == 13) enter = true;
                else if (key == 27) escape = true;
                else if (key >= 32 && key != 127) committed.Append(Main.keyString[i]);
            }
            Main.clrInput();
            if (bound == null) return;
            InsertCommitted();
            // The queue identifies the text gesture. Mouse confirmations and
            // generic lease disposal never infer a keyboard press from state.
            // A queued IME confirmation/cancel stays with the same text owner.
            if (escape)
            {
                textCommandInput?.ConsumeTextCommandKey(Keys.Escape);
                if (!suppressEscape) { Release(true); workspace.CancelEdit(); return; }
            }
            if (!enter) return;
            textCommandInput?.ConsumeTextCommandKey(Keys.Enter);
            // A held Enter may queue repeated characters, including after an
            // IME confirmation. Admit at most one command until physical release.
            if (sendOnEnter)
            {
                bool taken = chatEnterTaken;
                chatEnterTaken = true;
                if (suppressEnter || taken || previous.IsKeyDown(Keys.Enter) && !sample.IsKeyDown(Keys.Enter)) return;
                if (sample.IsKeyDown(Keys.LeftShift) || sample.IsKeyDown(Keys.RightShift)) bound.Insert("\n");
                else if (!HasComposition) workspace.RequestFinish();
                return;
            }
            if (suppressEnter) return;
            if (bound.SingleLine) Submit(workspace.RequestFinish);
            else bound.Insert("\n");
        }
        private void ProcessKeys(NotesTextLayout layout, ChatDraftLayout chatLayout)
        {
            TextEditBuffer editor = workspace.Editor; if (editor == null) return;
            bool control = sample.IsKeyDown(Keys.LeftControl) || sample.IsKeyDown(Keys.RightControl);
            bool shift = sample.IsKeyDown(Keys.LeftShift) || sample.IsKeyDown(Keys.RightShift);
            bool cut = control && Pressed(Keys.X) || shift && Pressed(Keys.Delete);
            if (cut || control && Pressed(Keys.C) || control && Pressed(Keys.Insert))
            {
                if (!editor.HasSelection) return;
                if (clipboard.TryCopy(editor.SelectedText)) { if (cut) editor.DeleteSelection(); Error = null; }
                else Error = "无法复制到剪贴板，草稿未改动。";
                return;
            }
            if (control && Pressed(Keys.V) || shift && Pressed(Keys.Insert))
            {
                string text; if (clipboard.TryPaste(out text)) { editor.Insert(text); Error = null; }
                else Error = "无法粘贴：剪贴板不可用或内容过长。草稿未改动。";
                return;
            }
            if (control && Pressed(Keys.A)) { editor.SelectAll(); return; }
            if (control) return; // No undo contract: Ctrl+Z must never clear.
            if (sample == previous) repeatTicks++; else repeatTicks = 0;
            bool repeat = repeatTicks >= 24 && repeatTicks % 3 == 0;
            if (Pressed(Keys.Left) || repeat && sample.IsKeyDown(Keys.Left)) editor.Move(-1, shift);
            if (Pressed(Keys.Right) || repeat && sample.IsKeyDown(Keys.Right)) editor.Move(1, shift);
            if (Pressed(Keys.Back) || repeat && sample.IsKeyDown(Keys.Back)) editor.Backspace();
            if (Pressed(Keys.Delete) || repeat && sample.IsKeyDown(Keys.Delete)) editor.Delete();
            Keys navigation = Pressed(Keys.Up) || repeat && sample.IsKeyDown(Keys.Up) ? Keys.Up :
                Pressed(Keys.Down) || repeat && sample.IsKeyDown(Keys.Down) ? Keys.Down : Pressed(Keys.Home) ? Keys.Home : Pressed(Keys.End) ? Keys.End : Keys.None;
            if (navigation != Keys.None)
            { pendingNavigation = navigation; navigationRevision = editor.Revision; navigationCaret = editor.Caret; navigationSelection = editor.CaretRevision; navigationExtend = shift; }
            // Notes titles are single-line documents but may wrap visually;
            // only the map's unwrapped field has no Notes layout to navigate.
            if (editor.SingleLine && layout == null && chatLayout == null && navigation != Keys.None)
            {
                if (navigation == Keys.Home) editor.MoveTo(0, shift);
                else if (navigation == Keys.End) editor.MoveTo(editor.Text.Length, shift);
                pendingNavigation = Keys.None;
            }
            if (pendingNavigation == Keys.None) return;
            if (editor.Revision != navigationRevision || editor.Caret != navigationCaret || editor.CaretRevision != navigationSelection) { pendingNavigation = Keys.None; return; }
            if (chatLayout != null)
            {
                if (!ReferenceEquals(chatLayout.Text, editor.Text)) return;
                chatLayout.Navigate(editor, pendingNavigation, navigationExtend);
                pendingNavigation = Keys.None;
                return;
            }
            if (layout == null || !ReferenceEquals(layout.Text, editor.Text) || !layout.CanLocate(editor.Caret)) return;
            int target = pendingNavigation == Keys.Up ? layout.Vertical(editor.Caret, -1) : pendingNavigation == Keys.Down ? layout.Vertical(editor.Caret, 1) :
                pendingNavigation == Keys.Home ? layout.LineHome(editor.Caret) : layout.LineEnd(editor.Caret);
            if (target >= 0) { editor.MoveTo(target, navigationExtend); pendingNavigation = Keys.None; }
        }
        private bool Pressed(Keys key) { return sample.IsKeyDown(key) && previous.IsKeyUp(key); }
        internal bool Submit(Func<bool> submit, bool allowUnfinishedComposition = false)
        {
            if (workspace.Editor == null) return submit();
            if (OtherTextOwner) return false;
            if (!HasCurrentEditorLease) return submit();
            int version = leaseVersion;
            if (suspendedLease == version) return submit();
            suspendedLease = version;
            try
            {
                FinishComposition(false);
                return HasCurrentEditorLease && leaseVersion == version && !OtherTextOwner &&
                    (allowUnfinishedComposition || !HasComposition) && submit();
            }
            finally
            {
                if (suspendedLease == version) suspendedLease = 0;
                // Saving may reject, retain the draft for a receipt, or close
                // or replace it synchronously. Only the surviving lease resumes.
                if (HasCurrentEditorLease && leaseVersion == version && sampleAllowsEditing &&
                    (editInput == null || editInput.CanPrepareText) && !OtherTextOwner)
                    TryClaimEditor();
            }
        }

        private void FinishComposition(bool cancel)
        {
            var editor = bound;
            int version = leaseVersion;
            // Keep the old draft bound while Terraria finalizes IME. Synchronous
            // completion characters belong to it, before a save snapshot is frozen.
            PlayerInput.WritingText = false; ime.Toggle(false);
            if (!leased || leaseVersion != version || !ReferenceEquals(editor, bound) || OtherTextOwner) return;
            if (!cancel) DrainFinalText();
            Main.clrInput(); Composition = ""; previousComposition = false;
        }
        private void DrainFinalText()
        {
            committed.Clear();
            for (int i = 0; i < Math.Min(Main.keyCount, Math.Min(Main.keyInt.Length, Main.keyString.Length)); i++)
                if (Main.keyInt[i] >= 32 && Main.keyInt[i] != 127) committed.Append(Main.keyString[i]);
            InsertCommitted();
        }
        private void InsertCommitted()
        {
            if (bound == null || committed.Length == 0) return;
            if (pendingHighSurrogate != 0) { committed.Insert(0, pendingHighSurrogate); pendingHighSurrogate = (char)0; }
            // WM_CHAR can split a surrogate pair across adjacent samples. Retain
            // its first code unit for this editor only; never persist a half pair.
            if (Char.IsHighSurrogate(committed[committed.Length - 1]))
            { pendingHighSurrogate = committed[committed.Length - 1]; committed.Length--; }
            if (committed.Length != 0) bound.Insert(committed.ToString());
        }
        internal void Release(bool cancel)
        {
            if (!leased) return;
            int version = leaseVersion;
            try
            {
                if (!OtherTextOwner && suspendedLease != version) FinishComposition(cancel);
            }
            finally
            {
                // Final composition may call out into another editor; never
                // return that editor's lease or lose ours on a failing disable.
                if (leased && leaseVersion == version) ReturnLease();
            }
        }
        private void ReturnLease()
        {
            bool other = OtherTextOwner;
            if (ReferenceEquals(Main.CurrentInputTextTakerOverride, owner)) Main.CurrentInputTextTakerOverride = null;
            // Return our block lease even when chat/sign/chest takes over. Those
            // owners keep their own text/IME gates; leaving our bool set here
            // would block vanilla input after they close, with no lease to undo it.
            if (Main.blockInput) Main.blockInput = priorBlock;
            if (!other) PlayerInput.WritingText = false;
            bound = null; leased = false; Composition = ""; previousComposition = false;
            pendingHighSurrogate = (char)0; pendingNavigation = Keys.None;
            editInput = null;
        }
        private sealed class NativeIme : INotesIme
        {
            public string Composition { get { return ReLogic.OS.Platform.Get<IImeService>().CompositionString; } }
            public bool Candidates { get { return ReLogic.OS.Platform.Get<IImeService>().IsCandidateListVisible; } }
            public void Toggle(bool enabled) { PlayerInput.WritingText = enabled; Main.instance.HandleIME(); }
        }
    }
}
