using System;
using HarmonyLib;
using JueMingR.Features.Notes;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;

namespace NativeWorldTextProbe
{
    internal static partial class NativeOuterInputBoundaryChecks
    {
        private static string notesImeComposition = "", notesImeFinal = "";

        private static void NotesInputLifecycle(Harmony patch, System.Reflection.Assembly host)
        {
            var presentation = Get(shell, "notes");
            var workspace = (NotesWorkspace)Get(presentation, "workspace");
            var notesInput = Get(presentation, "input");
            var ime = host.GetType("JueMingR.TerrariaHost.Input.TextEditInput").GetNestedType("NativeIme", F);
            // Only the OS IME endpoints are replaced. Use the composed Notes
            // presentation, editor/lease, native char queue and document worker.
            patch.Patch(ime.GetProperty("Composition", F).GetGetMethod(true),
                new HarmonyMethod(typeof(NativeOuterInputBoundaryChecks).GetMethod(nameof(NotesImeComposition), F)));
            patch.Patch(ime.GetProperty("Candidates", F).GetGetMethod(true),
                new HarmonyMethod(typeof(NativeOuterInputBoundaryChecks).GetMethod(nameof(NoGamepad), F)));
            patch.Patch(ime.GetMethod("Toggle", F), new HarmonyMethod(typeof(NativeOuterInputBoundaryChecks).GetMethod(nameof(NotesImeToggle), F)));

            bool Request(NotesAction action) => (bool)Call(presentation, "Request", action);
            void Drain() => NativeQuickItemChecks.Until(() => { workspace.Poll(); return !workspace.Feature.Busy; });
            void Sample(string text, params Keys[] keys)
            {
                Call(notesInput, "BeforeSample", true);
                QueueNotesChars(text);
                Call(notesInput, "AfterSample", true, null, new KeyboardState(keys), true);
            }
            void Retire()
            {
                notesImeComposition = notesImeFinal = "";
                Call(notesInput, "Release", true);
                workspace.CancelEdit();
            }

            try
            {
                NativeQuickItemChecks.Until(() => { workspace.Poll(); return workspace.Feature.Loaded; });
                Require(workspace.Feature.Readable && Request(new NotesAction(NotesActionKind.Create)), "actual Notes worker accepts a new isolated note");
                Drain();
                string id = workspace.Feature.Saved.Notes[0].Id;
                void Begin(bool title = false)
                {
                    var note = workspace.Feature.Saved.Find(id);
                    Require(Request(new NotesAction(NotesActionKind.BeginEdit, id, title, title ? note.Title.Length : 0)), "real Notes editor opens");
                    Call(notesInput, "PrepareEditor");
                }

                Begin();
                Sample("开头");
                notesImeFinal = "尾";
                var editor = workspace.Editor;
                Require(Request(new NotesAction(NotesActionKind.Save)) && ReferenceEquals(workspace.Editor, editor) &&
                    PlayerInput.WritingText && (bool)Get(notesInput, "OwnsTextToken"), "saving retains and immediately resumes the same real Notes input lease");
                Drain();
                Require(workspace.Feature.Saved.Find(id).Body == "开头尾", "synchronous IME final text is committed once in the actual Notes document");
                Retire();

                foreach (bool surrogate in new[] { false, true })
                {
                    Begin();
                    workspace.Editor.SelectAll();
                    string saved = surrogate ? "保存乙" : "保存甲";
                    Sample(saved);
                    editor = workspace.Editor;
                    long revision = editor.Revision;
                    Require(Request(new NotesAction(NotesActionKind.FinishEdit)), "real Notes accepts completion while the current draft is settled");
                    if (!surrogate) notesImeComposition = "ni";
                    Sample(surrogate ? "\ud83d" : "");
                    Require(editor.Revision == revision && (bool)Get(notesInput, "HasComposition"), "a new partial queue belongs to the old still-visible draft");
                    Drain();
                    Require(ReferenceEquals(workspace.Editor, editor) && workspace.Feature.Saved.Find(id).Body == saved,
                        "acknowledging the real saved revision preserves the active composition or pending surrogate");
                    notesImeComposition = "";
                    Sample(surrogate ? "\ude00" : "你");
                    Require(editor.Text == saved + (surrogate ? "😀" : "你") && editor.Dirty, "late characters appear exactly once without rewriting the saved revision");
                    Retire();
                }

                Begin(title: true);
                workspace.Editor.SelectAll();
                Sample(" ");
                workspace.Editor.SelectAll();
                Require(Request(new NotesAction(NotesActionKind.FinishEdit)), "real title completion admits the current blank draft");
                notesImeComposition = "ni";
                Sample("");
                Drain();
                Require(workspace.Feature.Saved.Find(id).Title == "新笔记" && workspace.Editor.Text == " " && workspace.Editor.SelectedText == " ",
                    "canonical stored title does not replace the active IME range");
                notesImeComposition = "";
                Sample("你");
                Require(workspace.Editor.Text == "你" && workspace.Editor.Dirty, "title IME replaces the original selected range once");
                Retire();

                foreach (var command in new[] { new NotesAction(NotesActionKind.FinishEdit), new NotesAction(NotesActionKind.Leave, x: -1),
                    new NotesAction(NotesActionKind.Leave, x: 9), new NotesAction(NotesActionKind.Create), new NotesAction(NotesActionKind.Pin, id) })
                {
                    Begin(title: true);
                    editor = workspace.Editor;
                    string current = editor.Text;
                    Sample("\ud83d");
                    Require(!editor.Dirty && (bool)Get(notesInput, "HasComposition") && !Request(command) &&
                        ReferenceEquals(editor, workspace.Editor) && !workspace.Feature.Busy && workspace.TakeNavigation() == null,
                        "an incomplete native char pair defers Notes finish, leave, create or pin: " + command.Kind);
                    Sample("\r", Keys.Enter);
                    Require(ReferenceEquals(editor, workspace.Editor) && !workspace.Feature.Busy, "title Enter cannot retire an incomplete pair");
                    Sample("\ude00");
                    Require(editor.Text == current + "😀", "deferred Notes action retains the remaining code unit and consumes it once");
                    Retire();
                }
                var state = Get(shell, "State");
                bool wasVisible = (bool)Get(state, "Visible"), wasReady = (bool)Get(state, "Ready");
                int priorPage = (int)Get(state,"Page");
                var entered = (Action<int>)Get(state,"PageEntered");
                int entries = 0;
                try
                {
                    Set(state,"Ready",true); Call(state,"Navigate",4); Call(state,"RestoreVisible");
                    Set(state,"PageEntered",(Action<int>)(page => { entered(page); entries++; }));
                    Begin(); Sample("保存并导航");
                    Require(!((Func<int,bool>)Get(state,"BeforeLeave"))(8) && workspace.Feature.Busy &&
                        entries == 0 && (int)Get(state,"Page") == 4, "notes save only schedules navigation");
                    Drain(); Call(presentation,"ApplyNavigation"); Call(presentation,"ApplyNavigation");
                    Require((int)Get(state,"Page") == 8 && entries == 1 && workspace.Editor == null,
                        "acknowledged notes navigation enters the settings page exactly once");
                }
                finally
                {
                    Set(state,"PageEntered",entered);
                    if (!wasVisible) Call(state,"Close");
                    Call(state,"Navigate",priorPage); Set(state,"Ready",wasReady);
                }
                Console.WriteLine("PASS real Notes presentation, shared native text queue and atomic save acknowledgements preserve live IME, partial characters and editor ownership.");
            }
            finally { Retire(); }
        }

        private static void QueueNotesChars(string text)
        {
            Main.keyCount = text.Length;
            for (int i = 0; i < text.Length; i++)
            { Main.keyInt[i] = text[i]; Main.keyString[i] = text[i].ToString(); }
        }

        private static bool NotesImeComposition(ref string __result)
        {
            __result = notesImeComposition;
            return false;
        }

        private static bool NotesImeToggle(bool enabled)
        {
            PlayerInput.WritingText = enabled;
            if (!enabled && notesImeFinal.Length != 0)
            {
                QueueNotesChars(notesImeFinal);
                notesImeFinal = "";
            }
            return false;
        }
    }
}
