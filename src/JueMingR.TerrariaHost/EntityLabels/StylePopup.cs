using System;
using JueMingR.Features.EntityLabels;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Input;
using JueMingR.TerrariaHost.Notes;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace JueMingR.TerrariaHost.EntityLabels
{
    // Exactly one target and one capture. Submitted preferences outlive the
    // popup; closing only discards the unfinished editor state.
    internal sealed class StylePopup
    {
        private readonly HostEntityLabels host;
        private readonly WorldTargets.HostWorldTargets worldTargets;
        private readonly IWorldObjectControls worldObjects;
        private readonly Information.IInformationControls information;
        private readonly IGuidanceControls guidance;
        private StyleTarget selection;
        private readonly HostInputState input;
        internal readonly StylePopupLayout Layout = new StylePopupLayout();
        internal readonly HexTextInput TextInput;
        internal EntityLabelKind? Target { get { return selection?.Entity; } }
        internal Platform.WorldTargets.WorldTargetKind? WorldTarget { get { return selection?.World; } }
        internal Platform.WorldObjectText.WorldObjectKind? WorldObject { get { return selection?.WorldObject; } }
        internal Platform.Information.InformationKind? InformationTarget { get { return selection?.Information; } }
        internal Features.Guidance.GuidanceKind? GuidanceTarget { get { return selection?.Guidance; } }
        internal StyleEditor Editor { get; private set; }
        internal bool Visible { get { return selection != null; } }
        internal bool OwnsPointer { get; private set; }
        internal bool BlockPointer { get; private set; }
        internal bool ConsumeWheel { get; private set; }
        internal int ActiveSlider { get; private set; } = -1;
        internal StylePopupCommand Hovered { get; private set; }
        internal StylePopupCommand Pressed { get { return armed; } }
        internal bool HasCapture { get { return ActiveSlider >= 0 || armed != StylePopupCommand.None || TextInput.Editing; } }
        internal string Failure { get; private set; }
        internal string FailureKey { get; private set; }
        private int page, armedGeneration;
        private bool previousLeft;
        private StylePopupCommand armed;
        internal StylePopup(HostEntityLabels host, HostInputState input, INotesClipboard clipboard = null, INotesIme ime = null, WorldTargets.HostWorldTargets worldTargets = null, IWorldObjectControls worldObjects = null, Information.IInformationControls information = null, IGuidanceControls guidance = null)
        { this.host = host; this.worldTargets = worldTargets; this.worldObjects = worldObjects; this.information = information; this.guidance = guidance; this.input = input; TextInput = new HexTextInput(input, clipboard, ime); }
        internal void Click(Features.Guidance.GuidanceKind target, F5Rect anchor, int currentPage)
        { if (guidance != null) Open(StyleTarget.For(guidance, target), currentPage); }
        internal void Click(Platform.Information.InformationKind target, F5Rect anchor, int currentPage)
        { if (information != null) Open(StyleTarget.For(information, target), currentPage); }
        internal void Click(EntityLabelKind target, F5Rect anchor, int currentPage)
        { if (host != null) Open(StyleTarget.For(host, target), currentPage); }
        internal void Click(Platform.WorldTargets.WorldTargetKind target, F5Rect anchor, int currentPage)
        { if (worldTargets != null) Open(StyleTarget.For(worldTargets, target), currentPage); }
        internal void Click(Platform.WorldObjectText.WorldObjectKind target, F5Rect anchor, int currentPage)
        { if (worldObjects != null) Open(StyleTarget.For(worldObjects, target), currentPage); }
        internal void OpenTint(string title, int currentPage, Color initial, Color defaults, Func<Color, bool> submit, Func<bool> canEdit)
        {
            // Entry toggling and world/command identity belong to the owning
            // window. Even a read-only tint can be inspected and closed.
            Close();
            var target = new StyleTarget { Title = title, DefaultTint = defaults, CanConfigure = canEdit };
            selection = target; page = currentPage; Failure = FailureKey = null;
            Editor = new StyleEditor(initial, color => selection == target && canEdit() && submit(color));
            Layout.Reset();
        }
        internal void SyncTint(Color published)
        {
            if (Editor?.HasOpacity == true) Editor.SyncTint(published, TextInput.Editing);
        }
        internal void OpenColorPage(string title, int currentPage, int initialRgb, int defaultRgb,
            Func<int, bool> submit, Func<bool> canEdit, Action back)
        {
            Close();
            var target = new StyleTarget { Title = title, CanConfigure = canEdit, DefaultRgb = defaultRgb, Back = back };
            selection = target; page = currentPage; Failure = FailureKey = null;
            Editor = new StyleEditor(initialRgb, rgb => selection == target && canEdit() && submit(rgb));
            Layout.Reset();
        }
        private void Open(StyleTarget target, int currentPage)
        {
            bool same = target.Same(selection); Close();
            if (same || !target.CanConfigure()) return;
            selection = target; page = currentPage; Failure = FailureKey = null;
            // The editor captures this target, never the next popup selection.
            Editor = new StyleEditor(target.Color(), target.SetColor); Layout.Reset();
        }
        internal int NameSize { get { return selection?.Size == null ? 0 : selection.Size(); } }
        internal string Message { get { return Editor?.Error ?? selection?.Message?.Invoke(); } }
        private bool Editable { get { return (Editor?.HasOpacity != true && selection?.Back == null) || selection.CanConfigure(); } }
        internal bool Enabled(StylePopupCommand command)
        { return command == StylePopupCommand.Close || command == StylePopupCommand.Back || Editable && StylePopupLayout.Enabled(command, NameSize); }
        internal bool ContainsPointer(float x, float y) { return Visible && Layout.Panel.Contains(x, y); }
        internal void BeforeInput(bool active) { TextInput.BeforeInput(active && Visible); }
        internal void YieldTextToEntry() { if (ActiveSlider < 0 && armed == StylePopupCommand.None) TextInput.End(true); }
        internal void RetireFailedPointer()
        {
            OwnsPointer = BlockPointer = ConsumeWheel = false;
        }
        internal void Close()
        {
            if (!Visible && Editor == null && !HasCapture) return;
            // Submitted settings belong to the captured target. Retire this draft
            // after releasing input so closed-shell samples cannot reload it.
            try { TextInput.End(true); }
            finally
            {
                Editor = null; selection = null; ActiveSlider = -1; armed = StylePopupCommand.None;
                Hovered = StylePopupCommand.None; OwnsPointer = BlockPointer = ConsumeWheel = false;
            }
        }
        internal void CancelGesture()
        { ActiveSlider = -1; armed = StylePopupCommand.None; TextInput.End(true); Editor?.CancelDraft(); }
        internal void Prepare(float width, float height, float scale, object font, Func<string, float, F5Size> measure, int skin, F5Rect anchor)
        {
            if (!Visible) return;
            try
            {
                int before = Layout.Generation;
                bool externalChange = before > 0 && !Layout.Matches(width, height, scale, font, skin, anchor);
                // Leaving an invalid HEX field clears its message. Hold that
                // row until mouse-up so the pressed track/button cannot move.
                bool inPlace = selection.Back != null;
                string message = (Editor.HasOpacity || inPlace) && (ActiveSlider >= 0 || armed != StylePopupCommand.None) ? Layout.Message : Message;
                Layout.Build(width, height, scale, font, measure, skin, anchor, selection.Title, selection.Entity == EntityLabelKind.Critter, Editor, NameSize, message, inPlace);
                // Error text may legitimately grow the panel while HEX owns its
                // draft. Only external geometry invalidates that text lease.
                if (before != Layout.Generation && (externalChange && HasCapture || ActiveSlider >= 0 || armed != StylePopupCommand.None))
                {
                    CancelGesture();
                    Layout.Build(width, height, scale, font, measure, skin, anchor, selection.Title, selection.Entity == EntityLabelKind.Critter, Editor, NameSize, Message, inPlace);
                }
            }
            catch (Exception e)
            {
                // The shell still deduplicates by exception type. Player wording
                // must not merge distinct failures or expose the diagnostic key.
                FailureKey = e.GetType().Name; Failure = "显示设置窗口暂不可用。"; Close();
            }
        }
        internal void Process(bool active, int currentPage, float x, float y, bool geometryCurrent, int wheel = 0)
        {
            OwnsPointer = BlockPointer = ConsumeWheel = false;
            bool left = input.Hotkeys.IsDown(256), wasEditing = TextInput.Editing, captured = HasCapture;
            if (!active || !input.SampleFocused || Visible && currentPage != page)
            { Close(); previousLeft = input.SampleFocused ? left : true; return; }
            if (!Visible) { previousLeft = left; return; }
            if (!geometryCurrent && captured)
            { CancelGesture(); BlockPointer = OwnsPointer = true; if (wasEditing) input.ConsumeHotkeyActions(); previousLeft = left; return; }
            TextInput.Process(active, readOnly: !Editable);
            bool pressed = input.Hotkeys.IsNew(256), released = !left && previousLeft;
            Hovered = geometryCurrent ? Layout.Hit(x, y) : StylePopupCommand.None;
            bool inside = ContainsPointer(x, y);
            OwnsPointer = captured || HasCapture || inside || input.HotkeyPointerOwned;
            BlockPointer = OwnsPointer;
            if (inside) for (int key = 256; key <= 260; key++) input.ClaimUiMousePress(key);
            if (!wasEditing && input.Hotkeys.IsNew((int)Keys.Escape))
            {
                input.ConsumeCancellation((int)Keys.Escape);
                if (ActiveSlider >= 0 || armed != StylePopupCommand.None) CancelGesture(); else Close();
                previousLeft = left; return;
            }
            if (geometryCurrent && pressed)
            {
                if (Layout.HexField.Offset(Layout.Panel.X, Layout.Panel.Y).Contains(x, y))
                {
                    // Only entering HEX takes a keyboard lease. Sliders and
                    // ordinary buttons retain their own mouse-button tails.
                    if (Editable && TextInput.Begin(Editor)) input.Hotkeys.SuppressHeld();
                }
                else
                {
                    if (Editable)
                    {
                        for (int i = 0; i < Layout.Sliders.Length; i++)
                            if (Layout.Sliders[i].Offset(Layout.Panel.X, Layout.Panel.Y).Contains(x, y))
                            { TextInput.End(true); ActiveSlider = i; armedGeneration = Layout.Generation; break; }
                    }
                    if (Hovered != StylePopupCommand.None && Enabled(Hovered))
                    { TextInput.End(true); armed = Hovered; armedGeneration = Layout.Generation; }
                }
            }
            if (ActiveSlider >= 0)
            {
                if (!geometryCurrent || armedGeneration != Layout.Generation || !Editable) CancelGesture();
                else
                {
                    F5Rect track = Layout.Sliders[ActiveSlider].Offset(Layout.Panel.X, Layout.Panel.Y);
                    float fraction = (x - track.X) / track.Width;
                    if (ActiveSlider == 3) Editor.PreviewOpacity(fraction);
                    else Editor.PreviewHsl(ActiveSlider, fraction * (ActiveSlider == 0 ? 360 : 100));
                    if (released) { Editor.Commit(); ActiveSlider = -1; }
                }
            }
            if (released && armed != StylePopupCommand.None)
            {
                StylePopupCommand command = armed; armed = StylePopupCommand.None;
                if (geometryCurrent && armedGeneration == Layout.Generation && command == Hovered && Enabled(command))
                {
                    if (command == StylePopupCommand.Close) Close();
                    else if (command == StylePopupCommand.Back)
                    {
                        // Return only after retiring the edit and text lease.
                        // Close/Esc never reopen the owning configuration page.
                        Action back = selection.Back;
                        Close(); back();
                    }
                    else if (command == StylePopupCommand.Smaller) selection.StepSize?.Invoke(-1);
                    else if (command == StylePopupCommand.Larger) selection.StepSize?.Invoke(1);
                    else if (command == StylePopupCommand.Reset)
                    {
                        if (selection.DefaultTint.HasValue) Editor.ResetTint(selection.DefaultTint.Value);
                        else if (selection.Back != null) Editor.ResetRgb(selection.DefaultRgb);
                        else { selection.Reset(); Editor.Load(selection.Color()); }
                    }
                }
            }
            OwnsPointer |= HasCapture; BlockPointer |= OwnsPointer;
            ConsumeWheel = OwnsPointer && wheel != 0;
            if (TextInput.Editing) input.ConsumeHotkeyActions();
            previousLeft = left;
        }
    }
}
