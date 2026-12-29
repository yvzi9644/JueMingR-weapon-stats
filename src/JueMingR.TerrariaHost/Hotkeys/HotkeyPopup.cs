using System;
using JueMingR.Platform.Hotkeys;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Input;

namespace JueMingR.TerrariaHost.Hotkeys
{
    // One capture owner; completion belongs to Bindings independently of window
    // lifetime. An epoch prevents results leaking into another target.
    internal sealed class HotkeyPopup
    {
        private readonly HotkeyBindings bindings;
        private readonly HotkeyRegistry registry;
        private readonly HostInputState input;
        internal readonly HotkeyPopupLayout Layout = new HotkeyPopupLayout();
        internal string Target { get; private set; }
        internal string TrackingTarget => Target ?? lastClick;
        internal bool Visible { get { return Target != null; } }
        internal bool Capturing { get; private set; }
        internal HotkeyFeedback Feedback { get; private set; } = new HotkeyFeedback(HotkeyFeedbackKind.Ready);
        internal string Status { get { return Feedback.Message; } }
        internal bool OwnsPointer { get; private set; }
        internal bool BlockPointer { get; private set; }
        internal bool HelpVisible { get; private set; }
        internal bool DetailsExpanded { get; private set; }
        internal int DetailOffset { get; private set; }
        internal bool ConsumeWheel { get; private set; }
        internal HotkeyPopupCommand Hovered { get; private set; } = HotkeyPopupCommand.None;
        internal HotkeyPopupCommand Pressed { get { return armed; } }
        private string lastClick;
        private long lastClickTime, epoch, pendingEpoch, pendingCommand;
        private int lastGeneration, page, armedGeneration;
        private HotkeyPopupCommand armed = HotkeyPopupCommand.None;
        private F5Rect anchor, lastAnchor;
        private bool previousLeft, awaitingSaveSlot, entryTail;
        private HotkeyModifiers shownModifiers;
        private HotkeyChord candidate;
        private HotkeyPopupView view;
        internal HotkeyPopup(HotkeyBindings bindings, HotkeyRegistry registry, HostInputState input)
        { this.bindings = bindings; this.registry = registry; this.input = input; }
        private HotkeyFeedback InitialFeedback()
        {
            if (!bindings.Loaded) return bindings.Feedback;
            if (bindings.Protected)
            {
                // Protection is global; a new target must not inherit another
                // command's retained-binding claim or success/failure result.
                bool unknown = bindings.CommitUnconfirmed;
                string current = bindings.Get(Target) == null ? "此功能当前没有可用的快捷键。" : "当前快捷键仍然有效。";
                return new HotkeyFeedback(unknown ? HotkeyFeedbackKind.Unconfirmed : HotkeyFeedbackKind.Protected,
                    unknown ? "无法确认是否保存成功，暂时无法修改快捷键" : "快捷键文件已保护，暂时无法修改",
                    current + (bindings.Error(Target) ?? ""));
            }
            return bindings.Busy ? new HotkeyFeedback(HotkeyFeedbackKind.Saving, "其他设置正在保存，请稍候") : new HotkeyFeedback(HotkeyFeedbackKind.Ready);
        }
        // Shell asks before leaving another popup's draft. The first click
        // records a double-click candidate; it is not a navigation request.
        internal bool WillNavigate(string target,F5Rect bounds,int generation,int currentPage,long milliseconds)
        {
            if(Visible && Target==target)return true;
            var action=registry.Find(target);if(action==null || !action.CanConfigure)return false;
            return lastClick==target && lastGeneration==generation && page==currentPage && milliseconds-lastClickTime<=500 &&
                Math.Abs(lastAnchor.X-bounds.X)<=6 && Math.Abs(lastAnchor.Y-bounds.Y)<=6;
        }
        internal void Click(string target, F5Rect bounds, int generation, int page, long milliseconds)
        {
            if (Visible && Target == target) { Close(); return; }
            if (registry.Find(target) == null || !registry.Find(target).CanConfigure) return;
            bool twice = WillNavigate(target,bounds,generation,page,milliseconds);
            lastClick = target; lastGeneration = generation; this.page = page; lastAnchor = bounds; lastClickTime = milliseconds;
            if (!twice) return;
            EndCapture(); Target = target; anchor = bounds; epoch++; armed = HotkeyPopupCommand.None; lastClick = null;
            HelpVisible = DetailsExpanded = false; DetailOffset = 0; candidate = null; view = null; Layout.ResetAnchor();
            awaitingSaveSlot = bindings.Busy; Feedback = InitialFeedback();
        }
        internal bool ContainsPointer(float x, float y)
        { return Visible && (Layout.Panel.Contains(x, y) || HelpVisible && Layout.HelpPanel.Contains(x, y)); }
        internal bool EntryGesture;
        internal void Process(bool active, int currentPage, float x, float y, bool geometryCurrent, int wheel = 0)
        {
            bindings.Poll();
            if (Visible && (registry.Find(Target) == null || !registry.Find(Target).CanConfigure)) { Close(); return; }
            if (Visible && (awaitingSaveSlot && !bindings.Busy || Feedback.Kind == HotkeyFeedbackKind.Loading && bindings.Loaded))
            { awaitingSaveSlot = false; Feedback = InitialFeedback(); }
            if (pendingCommand != 0 && bindings.CompletionId == pendingCommand)
            {
                if (Visible && epoch == pendingEpoch && Target == bindings.CompletionAction) { Feedback = bindings.Feedback; candidate = null; }
                pendingCommand = 0;
            }
            OwnsPointer = BlockPointer = ConsumeWheel = false;
            bool left = input.Hotkeys.IsDown(256);
            if (!active || !input.SampleFocused || currentPage != page && Visible) { Close(); previousLeft = input.SampleFocused ? left : true; return; }
            if (!Visible) { previousLeft = left; return; }
            bool pressed = input.Hotkeys.IsNew(256), released = !left && previousLeft;
            bool wasHelp = HelpVisible && Layout.HelpPanel.Contains(x, y);
            Hovered = geometryCurrent && !wasHelp ? Layout.Hit(x, y, DetailOffset) : HotkeyPopupCommand.None;
            HelpVisible = geometryCurrent && (Hovered == HotkeyPopupCommand.Help || wasHelp);
            bool helpPointer = Hovered == HotkeyPopupCommand.Help || wasHelp;
            OwnsPointer = Capturing || ContainsPointer(x, y) || armed != HotkeyPopupCommand.None || input.HotkeyPointerOwned;
            BlockPointer = OwnsPointer;
            // Disabled controls and help reserve physical keys even in capture.
            // Suppression retains the tail; keycaps have no command or hover.
            bool controlPointer = geometryCurrent && Layout.OverControl(x, y);
            if ((!Capturing && ContainsPointer(x, y)) || controlPointer || helpPointer)
                for (int key = 256; key <= 260; key++)
                {
                    if (!Capturing) input.ClaimUiMousePress(key);
                    else if (input.Hotkeys.IsNew(key)) input.Hotkeys.SuppressKey(key);
                }
            bool cancelledGesture = armed != HotkeyPopupCommand.None && (!geometryCurrent || armedGeneration != Layout.Generation);
            if (!geometryCurrent || cancelledGesture)
            {
                armed = HotkeyPopupCommand.None;
                if (Capturing) Cancel("窗口布局已变化，录入已取消");
            }
            if (pressed && Hovered != HotkeyPopupCommand.None && !cancelledGesture)
            { armed = Hovered; armedGeneration = Layout.Generation; }
            // Entry clicks are UI gestures before recording considers Mouse1.
            // Retain the whole tail even if dragging away cancels activation.
            if(EntryGesture && pressed)entryTail=true;
            bool controlGesture = armed != HotkeyPopupCommand.None || cancelledGesture || EntryGesture || entryTail;
            if (released && armed != HotkeyPopupCommand.None)
            {
                var command = armed; bool valid = Hovered == command && armedGeneration == Layout.Generation; armed = HotkeyPopupCommand.None;
                if (valid)
                {
                    if (command == HotkeyPopupCommand.Close) Close();
                    else if (command == HotkeyPopupCommand.Details) { DetailsExpanded = !DetailsExpanded; DetailOffset = 0; }
                    else if (command == HotkeyPopupCommand.DetailUp) ScrollDetails(-1);
                    else if (command == HotkeyPopupCommand.DetailDown) ScrollDetails(1);
                    else if (command == HotkeyPopupCommand.Clear && !Capturing && !bindings.Busy && !bindings.Protected) Submit(null);
                    else if (command == HotkeyPopupCommand.Record)
                    {
                        if (Capturing) Cancel("录入已取消");
                        else if (bindings.Loaded && !bindings.Busy && !bindings.Protected)
                        { Capturing = input.HotkeyCapture = true; epoch++; candidate = null; DetailsExpanded = false; DetailOffset = 0; shownModifiers = HotkeyModifiers.None; input.Hotkeys.SuppressHeld(); Feedback = new HotkeyFeedback(HotkeyFeedbackKind.Capturing); }
                    }
                }
            }
            if (Capturing && !controlGesture) Capture();
            // The same wheel delta belongs to the popup even over its help or
            // controls; only an uncovered detail viewport changes its row offset.
            if (geometryCurrent && ContainsPointer(x, y) && wheel != 0)
            {
                ConsumeWheel = true;
                if (!helpPointer && DetailsExpanded && Layout.DetailViewport.Offset(Layout.Panel.X, Layout.Panel.Y).Contains(x, y))
                    ScrollDetails(wheel > 0 ? -3 : 3);
            }
            // The control keeps its release sample even if it closed the view.
            // Whole-keyboard ownership starts only when Record enters capture.
            if (Capturing) input.ConsumeHotkeyActions();
            if(!left)entryTail=false;
            previousLeft = left;
        }
        private void Cancel(string message)
        { EndCapture(); candidate = null; DetailsExpanded = false; DetailOffset = 0; Feedback = new HotkeyFeedback(HotkeyFeedbackKind.Cancelled, message); }
        private void ScrollDetails(int lines) { DetailOffset = Math.Max(0, Math.Min(Layout.DetailMaxOffset, DetailOffset + lines)); }
        private void Capture()
        {
            if (input.Hotkeys.IsNew(27)) { Cancel("录入已取消"); return; }
            if (input.Hotkeys.SystemModifier) { if (Feedback.Kind != HotkeyFeedbackKind.Rejected) Feedback = new HotkeyFeedback(HotkeyFeedbackKind.Rejected, "不能使用 Win 键"); return; }
            int key; int count = input.Hotkeys.NewPrimary(out key);
            if (count > 1) { EndCapture(); Feedback = new HotkeyFeedback(HotkeyFeedbackKind.Rejected, "同时按下了多个主键，未保存", "请重新录入，每次只按一个主键。"); return; }
            if (count == 0)
            {
                int modifiers = 0; for (int i = 0; i < 6; i++) if (((int)input.Hotkeys.Modifiers & (1 << i)) != 0) modifiers++;
                var kind = modifiers > 3 ? HotkeyFeedbackKind.Rejected : HotkeyFeedbackKind.Capturing;
                if (shownModifiers != input.Hotkeys.Modifiers || Feedback.Kind != kind)
                { shownModifiers = input.Hotkeys.Modifiers; Feedback = new HotkeyFeedback(kind, modifiers > 3 ? "请松开多余修饰键" : null); }
                return;
            }
            HotkeyChord chord; string reason;
            bool valid = HotkeyChord.TryCreate(key, input.Hotkeys.Modifiers, out chord, out reason);
            EndCapture();
            if (!valid) { Feedback = new HotkeyFeedback(HotkeyFeedbackKind.Rejected, reason); return; }
            Submit(chord);
        }
        private void Submit(HotkeyChord chord)
        {
            DetailsExpanded = false; DetailOffset = 0;
            string reason; long command;
            if (!bindings.TrySet(Target, chord, VanillaHotkeyConflicts.Check, out command, out reason))
            { candidate = null; Feedback = new HotkeyFeedback(HotkeyFeedbackKind.Rejected, reason); return; }
            pendingCommand = command; pendingEpoch = epoch; candidate = chord; Feedback = bindings.Feedback;
        }
        internal void Prepare(float width, float height, object font, Func<string, float, F5Size> measure, int skin = 0)
        {
            if (!Visible) return;
            var action = registry.Find(Target);
            if (action == null || !action.CanConfigure) { Close(); return; }
            var chord = bindings.Get(Target); bool editable = bindings.Loaded && !bindings.Busy && !bindings.Protected;
            bool known = bindings.Loaded && (chord != null || !bindings.Protected);
            if (view == null || view.Title != action.Name || !Equals(view.Effective, chord) || !Equals(view.Candidate, candidate) || view.Modifiers != shownModifiers ||
                !ReferenceEquals(view.Feedback, Feedback) || view.Editable != editable || view.Capturing != Capturing || view.Known != known || view.DetailsExpanded != DetailsExpanded)
                view = new HotkeyPopupView(action.Name, chord, candidate, shownModifiers, Feedback, editable, Capturing, known, DetailsExpanded);
            Layout.Build(width, height, font, anchor, view, measure, skin);
            ScrollDetails(0);
            if (HelpVisible) Layout.PrepareHelp(measure);
        }
        private void EndCapture() { if (Capturing) input.Hotkeys.SuppressHeld(); Capturing = input.HotkeyCapture = false; }
        internal void RetireFailedPointer()
        {
            OwnsPointer = BlockPointer = ConsumeWheel = entryTail = EntryGesture = false;
        }
        internal void Close()
        { EndCapture(); Target = null; epoch++; armed = Hovered = HotkeyPopupCommand.None; lastClick = null; awaitingSaveSlot = HelpVisible = DetailsExpanded = false; DetailOffset = 0; candidate = null; OwnsPointer = BlockPointer = false; }
    }
}
