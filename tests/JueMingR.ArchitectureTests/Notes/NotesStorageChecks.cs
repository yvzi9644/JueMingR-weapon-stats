using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Diagnostics;
using JueMingR.Features.Notes;
using JueMingR.Infrastructure.Storage;
using JueMingR.Platform.Persistence;
using JueMingR.Platform.Settings;

namespace JueMingR.ArchitectureTests
{
    internal static class NotesStorageChecks
    {
        internal static DocumentWorker<Notebook> Open(string path)
        {
            var codec = new NotebookCodec();
            return new DocumentWorker<Notebook>(new AtomicFileDocument(path, Notebook.MaximumBytes, true), codec.Decode, codec.Encode, Notebook.Empty);
        }
        internal static DocumentResult<Notebook> Take(DocumentWorker<Notebook> worker)
        {
            DocumentResult<Notebook> result = null;
            if (!SpinWait.SpinUntil(() => worker.TryTake(out result), 5000)) throw new InvalidOperationException("worker result deadline");
            return result;
        }
        internal static void Check(IList<string> failures)
        {
            NotesDomainChecks.Run(failures, "single-click pin survives real worker restart", () => WithRoot(root =>
            {
                string path = Path.Combine(root, "notes.json");
                string id;
                using (var worker = Open(path))
                {
                    var w = new NotesWorkspace(new NotesFeature(worker));
                    NotesDomainChecks.Require(SpinWait.SpinUntil(() => { w.Poll(); return w.Feature.Loaded; }, 5000), "load pin fixture");
                    NotesDomainChecks.Require(w.CreatePinned("样本的配方", "木材 ×3\n石块 ×2", 801, 40, null, out string refusal) && refusal == null, "submit one complete pin");
                    NotesDomainChecks.Require(SpinWait.SpinUntil(() => { w.Poll(); return !w.Feature.Busy; }, 5000) &&
                        w.Feature.Saved.Notes.Count == 1 && !File.Exists(path + ".bak"), "no intermediate empty note");
                    id = w.Feature.Saved.Notes[0].Id;
                }
                using (var worker = Open(path))
                {
                    var book = Take(worker).Value;
                    var pin = book.Find(id);
                    NotesDomainChecks.Require(book.SourceSchema == 2 && pin.Title == "样本的配方" && pin.Body == "木材 ×3\n石块 ×2" &&
                        pin.Pinned && pin.Reading.Same(NoteReading.Default) && pin.X == 801 && pin.Y == 40, "reloaded exact physical pin and content");
                }
            }));
            NotesDomainChecks.Run(failures, "notes bounded large documents and hostile element counts", () => WithRoot(root =>
            {
                var watch = Stopwatch.StartNew(); var codec = new NotebookCodec();
                var notes = new List<Note>();
                for (int i = 0; i < 15; i++) notes.Add(Note.Create().WithText(false, new string((char)('a' + i), Note.MaximumBodyUnits)));
                var book = new Notebook(notes); string path = Path.Combine(root, "large.json");
                using (var worker = Open(path))
                {
                    Take(worker); worker.TrySubmit(1, book); NotesDomainChecks.Require(Take(worker).Success, "15 MiB body aggregate writes");
                }
                using (var worker = Open(path))
                {
                    var read = Take(worker); NotesDomainChecks.Require(read.Success && read.Value.Notes.Count == 15 && read.Value.Notes[14].Body == notes[14].Body, "large real readback retains every body");
                }
                bool rejected = false;
                // Schema 2 reserves 64 KiB for the metadata added to legal schema 1
                // documents; exceed that explicit new limit as well as the bodies.
                try { codec.Encode(book.Add(Note.Create().WithText(false, new string('z', Note.MaximumBodyUnits)))
                    .Add(Note.Create().WithText(false, new string('q', 64 * 1024)))); }
                catch (InvalidOperationException) { rejected = true; }
                NotesDomainChecks.Require(rejected, "aggregate limit rejects entire candidate without truncation");
                var hostile = new StringBuilder("{\"schema\":1,\"notes\":[");
                for (int i = 0; i < 20000; i++) { if (i != 0) hostile.Append(','); hostile.Append("{}"); }
                hostile.Append("]}"); rejected = false;
                try { codec.Decode(Encoding.UTF8.GetBytes(hostile.ToString())); } catch (Exception) { rejected = true; }
                NotesDomainChecks.Require(rejected, "many tiny nodes rejected before tree materialization");
                var many = new List<Note>(); for (int i = 0; i < Notebook.MaximumNotes; i++) many.Add(Note.Create());
                NotesDomainChecks.Require(codec.Decode(codec.Encode(new Notebook(many))).Notes.Count == 1024, "maximum note count roundtrip");
                Note large = Note.Create().WithText(false, new string('中', Note.MaximumBodyUnits));
                var layoutClock = Stopwatch.StartNew(); var layout = new NotesTextLayout(large.Body, 40, value => 1, large.BodyBoundaries); layoutClock.Stop();
                long construction = layoutClock.ElapsedTicks, maxStep = 0;
                while (!layout.Complete)
                {
                    layoutClock.Restart(); int used = layout.Continue(8192); layoutClock.Stop(); maxStep = Math.Max(maxStep, layoutClock.ElapsedTicks);
                    NotesDomainChecks.Require(used <= 8192, "layout never exceeds unit work allowance");
                }
                NotesDomainChecks.Require(layout.Lines.Count == 26215, "maximum body linear visual layout");
                var edit = new NoteEditor(false, large.Body); layoutClock.Restart();
                for (int i = 0; i < 20; i++) { edit.Backspace(); edit.Insert("中"); }
                layoutClock.Stop();
                NotesDomainChecks.Require(edit.Text == large.Body && !edit.Dirty, "maximum-body repeated tail edits preserve content");
                Console.WriteLine("Notes scale evidence: 15 MiB real file roundtrip + 1024 notes + malformed-node guard in {0} ms; 1 Mi UTF16 neutral layout constructor {1:F3} ms, max 8192-unit step {2:F3} ms, 40 tail mutations {3} ms; process peak {4} MiB (not FPS or real font).", watch.ElapsedMilliseconds, construction * 1000.0 / Stopwatch.Frequency, maxStep * 1000.0 / Stopwatch.Frequency, layoutClock.ElapsedMilliseconds, Process.GetCurrentProcess().PeakWorkingSet64 / (1024 * 1024));
            }));
            NotesDomainChecks.Run(failures, "notes real files commit, backup and reload", () => WithRoot(root =>
            {
                string path = Path.Combine(root, "notes.json"); Note note = Note.Create().WithText(false, new string('中', 50000));
                using (var worker = Open(path))
                {
                    NotesDomainChecks.Require(Take(worker).Success && !File.Exists(path), "missing doesn't write defaults");
                    NotesDomainChecks.Require(worker.TrySubmit(1, Notebook.Empty.Add(note)), "accept create");
                    NotesDomainChecks.Require(!worker.TrySubmit(2, Notebook.Empty), "no command overwrite queue");
                    NotesDomainChecks.Require(Take(worker).Success, "full content committed");
                    NotesDomainChecks.Require(worker.TrySubmit(2, Notebook.Empty.Add(note.WithText(true, "重命名"))), "accept rename");
                    NotesDomainChecks.Require(Take(worker).Success && File.Exists(path + ".bak"), "backup actual previous document");
                }
                using (var worker = Open(path))
                {
                    var read = Take(worker);
                    NotesDomainChecks.Require(read.Success && read.Value.Notes[0].Body == note.Body && read.Value.Notes[0].Title == "重命名", "new owner readback");
                    byte[] external = Encoding.UTF8.GetBytes("{\"schema\":1,\"notes\":[]}"); File.WriteAllBytes(path, external);
                    worker.TrySubmit(3, Notebook.Empty.Add(note));
                    NotesDomainChecks.Require(!Take(worker).Success && File.ReadAllText(path) == Encoding.UTF8.GetString(external), "external change retained");
                }
            }));
            NotesDomainChecks.Run(failures, "notes missing with recovery and unknown source protection", () => WithRoot(root =>
            {
                string path = Path.Combine(root, "notes.json"); File.WriteAllText(path + ".bak", "only surviving user bytes");
                using (var worker = Open(path))
                { NotesDomainChecks.Require(!Take(worker).Success && !worker.TrySubmit(1, Notebook.Empty), "missing plus recovery refuses empty overwrite"); }
                NotesDomainChecks.Require(!File.Exists(path) && File.ReadAllText(path + ".bak") == "only surviving user bytes", "recovery original untouched");
                File.WriteAllText(path, "{\"schema\":7,\"notes\":[]}");
                using (var worker = Open(path))
                { NotesDomainChecks.Require(!Take(worker).Success && !worker.TrySubmit(1, Notebook.Empty), "future schema protected"); }
                NotesDomainChecks.Require(File.ReadAllText(path) == "{\"schema\":7,\"notes\":[]}", "unknown version not downgraded");
            }));
        }
        internal static void WithRoot(Action<string> action)
        {
            string root = Path.Combine(Path.GetTempPath(), "JueMingR-notes-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
            // Every using above waits for actual worker termination before this cleanup.
            // A stop timeout throws before cleanup, preserving the root still owned by I/O.
            action(root); Directory.Delete(root, true);
        }
    }
}
