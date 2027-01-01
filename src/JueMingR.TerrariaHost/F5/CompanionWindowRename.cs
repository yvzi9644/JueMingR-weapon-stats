using System;
using System.Collections.Generic;
using JueMingR.Features.Companions;
using JueMingR.Features.Text;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.Input;
using JueMingR.TerrariaHost.Notes;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.F5
{
    internal sealed partial class CompanionWindow
    {
        private readonly RenameInput rename;
        private Control renameField, renameConfirm;
        private string shownRenameBlock;

        private float BuildProfileName(CompanionProfile profile, float x, float y, float width, float row)
        {
            shownRenameBlock = host.RenameBlock(profile);
            renameField = renameConfirm = null;
            float fieldWidth = Math.Min(width * .45f, 256);
            var rect = new F5Rect(x, y, fieldWidth, row);
            labels.Add(new F5Element(F5ElementKind.Text, rect, ShortCaption(configurationName, fieldWidth),
                default, .7f, F5Command.None, description: new F5RowDescription("profile-name", configurationName), hintRect: rect));
            return fieldWidth;
        }

        private string ShortCaption(string name, float width)
        {
            if (measure(name, .7f).Width <= width) return name;
            var boundaries = TextElements.Boundaries(name);
            int end = boundaries.Length - 1;
            while (end > 0 && measure(name.Substring(0, boundaries[end]) + "…", .7f).Width > width) end--;
            return name.Substring(0, boundaries[end]) + "…";
        }

        private void BuildRenameAction(CompanionProfile profile, float row)
        {
            var bounds = new F5Rect(configurationViewport.X, contentY, configurationViewport.Width, row);
            contentY += row + 6;
            if (!ConfigurationVisible(bounds)) return;
            if (rename.Editor == null)
            {
                var start = Button("rename", "改名", new F5Rect(bounds.X, bounds.Y, ConfigurationWidth("改名"), row),
                    () => rename.Click(profile), shownRenameBlock == null && !rename.AwaitingReceipt);
                start.Hint = shownRenameBlock ?? "改名可能影响当天的渔夫任务资格。";
                return;
            }
            float confirmWidth = ConfigurationWidth("确定");
            configurationNameRect = new F5Rect(bounds.X, bounds.Y, bounds.Width - confirmWidth - 6, row);
            renameField = Button("rename-field", "", configurationNameRect, null);
            renameConfirm = Button("rename-confirm", "确定", new F5Rect(bounds.Right - confirmWidth, bounds.Y, confirmWidth, row),
                () => rename.RequestFinish());
        }

        // The password field's masked buffer and clipboard restrictions cannot
        // own a real name. Keep this lease scoped to one exact offline revision.
        private sealed class RenameInput : ITextEditSession
        {
            private readonly CompanionWindow window;
            private readonly SingleLineEditView view = new SingleLineEditView();
            private int preparedSkin;
            private long session, revision = -1, caretRevision;
            private string composition;
            private float width;
            private CompanionProfile target;
            private CompanionRename pending;
            // A page/selection change retires the text lease, not accepted work.
            // Keep at most one receipt per character in this human/world session.
            // No draft or native character is kept for a detached notification.
            private readonly Dictionary<Guid, CompanionRename> detached = new Dictionary<Guid, CompanionRename>();
            private TextEditBuffer draft;
            public TextEditBuffer Editor => pending == null ? draft : null;
            internal bool HasDraft => draft != null;
            // The manager owns pending and protected states, even after reopening.
            // Keep the local guard until a retryable failure resumes its editor.
            internal bool AwaitingReceipt => pending != null || window.host.Renaming(window.selected);
            internal readonly TextEditInput Input;

            internal RenameInput(CompanionWindow window)
            {
                this.window = window;
                Input = new TextEditInput(this, new NotesClipboard(() => Main.instance.Window.Handle));
            }

            internal void ForgetReceipts() => detached.Clear();
            internal void Click(CompanionProfile profile)
            {
                if (draft != null || window.CurrentProfile() != profile || window.host.RenameBlock(profile) != null ||
                    window.confirmingReset || window.deletionTarget != null || Input.OtherTextOwner) return;
                session = window.host.CreationSessionToken;
                if (session == 0) return;
                target = profile;
                draft = new TextEditBuffer(profile.Name, true, 128, 128, "名字过长。");
                draft.SelectAll();
                Input.ActivateEditor(window.input);
                if (!Input.HasCurrentEditorLease) { CancelEdit(); return; }
                window.CloseConfigurationPopups();
                window.Invalidate();
            }

            internal void BeforeSample(bool active)
            {
                if (!active || Input.OtherTextOwner || window.page != GeneralPage) CancelEdit();
                if (active && window.SettingsPage && draft == null && detached.Count != 0 &&
                    !Input.OtherTextOwner && detached.TryGetValue(window.selected, out var receipt) && receipt.Completed &&
                    window.CurrentProfile() != null)
                {
                    detached.Remove(window.selected);
                    window.ShowNotice(receipt.Error ?? "已改名。");
                }
                if (draft != null)
                {
                    if (session != window.host.CreationSessionToken || target.Id != window.selected) CancelEdit();
                    else if (pending?.Completed == true)
                    {
                        string error = pending.Error;
                        pending = null;
                        window.ShowNotice(error ?? "已改名。");
                        if (error == null || window.host.RenameBlock(target) != null) CancelEdit();
                        else { Input.ActivateEditor(window.input); window.Invalidate(); }
                    }
                    else if (pending == null && window.host.RenameBlock(target) != null) CancelEdit();
                }
                Input.BeforeSample(active);
            }

            public void PreserveUncommittedInput(TextEditBuffer editor) { }
            public bool RequestFinish() => Editor != null && Input.HasCurrentEditorLease && Input.Submit(Submit);
            private bool Submit()
            {
                // Clipboard failures leave the draft unchanged. Only invalid
                // draft text vetoes submission after the IME lease finalizes.
                if (Editor.Error != null) return false;
                try
                {
                    pending = window.host.Rename(target, session, draft.Text);
                    if (pending == null) CancelEdit();
                    else { Input.Release(false); window.Invalidate(); }
                    return true;
                }
                catch (Exception e) { window.ShowNotice(e.Message); return false; }
            }

            public void CancelEdit()
            {
                if (draft == null) return;
                Input.Release(true);
                if (pending != null && session == window.host.CreationSessionToken)
                    detached[target.Id] = pending;
                pending = null; target = null; draft = null; revision = -1;
                window.Invalidate();
            }

            internal void Prepare()
            {
                if (window.renameField == null || Editor == null || !Input.CanPresentEditor(window.input, draft)) return;
                if (revision >= 0 && revision != draft.Revision) Input.ClearError();
                float available = window.configurationNameRect.Width - 13;
                if (revision == draft.Revision && caretRevision == draft.CaretRevision && composition == Input.Composition &&
                    width == available && preparedSkin == window.skin) return;
                view.Prepare(draft, Input.Composition, available, window.measureSource);
                revision = draft.Revision; caretRevision = draft.CaretRevision; composition = Input.Composition;
                width = available; preparedSkin = window.skin;
            }

            internal void Draw()
            {
                if (window.renameField == null || Editor == null || window.preparedGeneration != window.generation || !Input.CanPresentEditor(window.input, draft)) return;
                var field = window.configurationNameRect;
                float x = field.X + 6;
                if (view.SelectionRight > view.SelectionLeft)
                    Fill(new F5Rect(x + view.SelectionLeft, field.Y + 4, view.SelectionRight - view.SelectionLeft, field.Height - 8), Color.CornflowerBlue);
                window.renderer.Label(new F5Element(F5ElementKind.Text, new F5Rect(x, field.Y + (field.Height - view.Size.Height) / 2,
                    view.Size.Width, view.Size.Height), view.Text, view.Size, .7f, F5Command.None));
                Fill(new F5Rect(x + view.Caret, field.Y + 5, 1, field.Height - 10), Color.White);
                Main.instance.SetIMEPanelAnchor(new Vector2(x + view.Caret, field.Bottom + 32), 0);
            }
        }
    }
}
