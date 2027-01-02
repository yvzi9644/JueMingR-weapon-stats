using System;
using System.Collections.Generic;
using JueMingR.Features.Instruments;
using JueMingR.Infrastructure.Instruments;
using JueMingR.Platform.Instruments;
using JueMingR.Platform.Runtime;
using JueMingR.TerrariaHost.Tools;
using Terraria;

namespace JueMingR.TerrariaHost.Instruments
{
    internal sealed class HostInstrumentLibrary : IRuntimeFeature
    {
        internal const string ActionId = "instruments.library";
        internal readonly HostInstrumentPlayer Player;
        private readonly HostTools tools;
        private readonly string gameDirectory;
        private IInstrumentFileDialog dialog;
        private Guid selection;
        private long session;
        private InstrumentLibraryWorker worker;
        private InstrumentLibrarySnapshot snapshot = InstrumentLibrarySnapshot.Empty;
        private long pending, commandSession;
        private string deleting, playbackBlock;
        private bool failed, stopping;

        internal HostInstrumentLibrary(string gameDirectory, HostTools tools)
        {
            this.gameDirectory = gameDirectory;
            this.tools = tools;
            Player = new HostInstrumentPlayer(tools);
            AppDomain.CurrentDomain.ProcessExit += OnExit;
        }

        public bool Enabled => Player.Visible;
        internal Input.HostInputState Input => tools.Input;
        internal bool Available => !failed && !stopping && tools.Player != null;
        internal bool Loaded => snapshot != InstrumentLibrarySnapshot.Empty;
        internal bool Writable => snapshot.Writable;
        private bool CanRequest => Loaded && Available && pending == 0 && selection == Guid.Empty && MatchesSession();
        internal bool CanEdit => Writable && CanRequest;
        internal bool Saving => pending != 0;
        internal bool CanRefresh => CanRequest && !tools.Input.ExternalModalBusy;
        internal bool CanOpenFolder => CanRefresh;
        internal bool CanImport => Writable && CanRefresh;
        internal long Revision { get; private set; }
        internal long NoticeRevision { get; private set; }
        internal long ImportRevision { get; private set; }
        internal string RenamedId { get; private set; }
        internal string Message { get; private set; }
        internal IReadOnlyList<InstrumentEntry> Entries => snapshot.Entries;
        internal InstrumentEntry Find(string id) => snapshot.Find(id);

        // The installed library survives closing F5 and changing worlds.
        // Playback and any unaccepted native selection belong to one session.
        internal void Open()
        {
            if (!Available || worker != null || !MatchesSession()) return;
            commandSession = session;
            worker = new InstrumentLibraryWorker(new InstrumentLibraryStorage(gameDirectory));
        }

        // Notices have their own lifetime in the panel. A new action may
        // report the same text twice; background parsing must not replay it.
        private void Notify(string message)
        {
            playbackBlock = null;
            if (message == null && Message == null) return;
            Message = message;
            NoticeRevision++;
        }

        private bool Submit(long ticket, string rejection)
        {
            if (ticket == 0) { Notify(rejection); return false; }
            pending = ticket;
            commandSession = session;
            RenamedId = null;
            Notify(null);
            return true;
        }

        internal void Refresh()
        {
            if (CanRefresh) Submit(worker.Refresh(), "暂时无法刷新曲库，请重试。");
        }

        internal void OpenFolder()
        {
            if (CanOpenFolder) Submit(worker.OpenFolder(), "暂时无法打开曲库文件夹。");
        }

        // PollOwners can collect a dialog result before Runtime notices a
        // changed world or socket. Both ends must match the retained human
        // session, even while its generation number is still unchanged.
        private bool MatchesSession()
        {
            var player = tools.Player;
            return tools.MatchesRetainedSession(player) && tools.Items.World.OwnsSessionPlayer(player);
        }

        internal void Import()
        {
            if (!CanImport) return;
            if (Entries.Count >= InstrumentLibraryWorker.MaximumEntries)
            { Notify("曲库已满，最多 512 首"); return; }
            if (dialog == null) dialog = new WindowsInstrumentFileDialog(InstrumentLibraryWorker.MaximumSelection);
            var id = Guid.NewGuid();
            if (!tools.Input.TryAcquireExternalModal(id)) return;
            selection = id;
            try
            {
                var owner = tools.Input.CaptureGameWindow();
                if (owner != IntPtr.Zero && dialog.TryShow(id, owner, session))
                {
                    Notify(null);
                    return;
                }
            }
            catch (Exception) { }
            tools.Input.ReturnExternalModal(id);
            selection = Guid.Empty;
            Notify("暂时无法打开文件窗口，请重试。");
        }

        private void PumpSelection()
        {
            if (!dialog.TryTake(out var id, out long generation, out var files, out string error)) return;
            tools.Input.ReturnExternalModal(id);
            if (id != selection) return;
            selection = Guid.Empty;
            if (generation != session || !Available || !MatchesSession()) return;
            if (error != null) Notify(error);
            else if (files != null) ImportSelected(files);
        }

        private void ImportSelected(IReadOnlyList<IInstrumentFile> files)
        {
            // The input lease now waits for neutral controls. It need not
            // block a background read of an already accepted selection.
            if (!CanEdit || files == null || files.Count == 0) return;
            if (files.Count > InstrumentLibraryWorker.MaximumSelection)
            { Notify("一次最多导入 128 首，请分批选择"); return; }
            Submit(worker.Import(files), "未能开始导入，请重试。");
        }

        internal bool Rename(string id, string name)
        {
            if (!CanEdit || Find(id)?.CanEdit != true) return false;
            return Submit(worker.Rename(id, name?.Trim()), "请输入 1 至 40 个字符的单行曲名。");
        }

        internal bool Delete(string id)
        {
            if (!CanEdit || Find(id)?.CanEdit != true) return false;
            if (Player.SongId == id) Player.Stop();
            if (!Submit(worker.Delete(id), "暂时无法移除曲目，请刷新后重试。")) return false;
            deleting = id;
            return true;
        }

        // Native overlays hide the play bar. Do not queue attacks behind
        // them or close the player's own inventory on their behalf.
        internal static string NativePlaybackBlock =>
            Main.playerInventory ? "请先关闭背包，再开始演奏。" :
            Main.drawingPlayerChat || Main.editChest || Main.editSign || Main.clothesWindow || Main.hairWindow ||
            !string.IsNullOrEmpty(Main.npcChatText) ? "请先关闭原版窗口，再开始演奏。" : null;

        internal bool Start(string id)
        {
            if (!Available || id == deleting || selection != Guid.Empty || !MatchesSession()) return false;
            var entry = Find(id);
            if (entry?.Song == null) return false;
            if (!entry.CanPlay) { Notify("没有适合这首曲目的乐器。"); return false; }
            var blocked = NativePlaybackBlock;
            Notify(blocked);
            if (blocked != null) { playbackBlock = blocked; return false; }
            if (Player.Start(id, entry.Name, entry.Song)) return true;
            Notify("暂时无法开始演奏。");
            return false;
        }

        internal void Poll()
        {
            if (playbackBlock != null && playbackBlock != NativePlaybackBlock)
                Notify(null);
            if (selection != Guid.Empty) PumpSelection();
            var next = worker?.Current;
            if (next != null && next != snapshot)
            {
                bool first = !Loaded;
                bool completed = pending != 0 && next.Completed == pending;
                bool interrupted = snapshot.Writable && !next.Writable;
                snapshot = next;
                Revision++;
                if (completed)
                {
                    pending = 0;
                    deleting = null;
                    // The retained search and page follow this installation's
                    // library, even if a confirmed import spans two worlds.
                    if (next.Imported > 0) ImportRevision++;
                    // Imports can reconcile external changes, too. IDs
                    // survive verified renames, never replacement files.
                    // Keep the live timeline only for that same source.
                    if (Player.Visible)
                    {
                        var entry = Find(Player.SongId);
                        if (entry?.CanPlay != true) Player.Stop();
                        else Player.Rename(entry.Name);
                    }
                }
                // Feedback and the submitting rename editor are session-local.
                if ((first || completed || interrupted) && commandSession == session && MatchesSession())
                {
                    if (completed) RenamedId = next.RenamedId;
                    Notify(next.Message);
                }
            }
            Player.Poll();
        }

        public void OnSessionStarted() { session++; }
        public void OnSessionEnded()
        {
            session++;
            Player.Stop();
            RenamedId = null;
            Notify(null);
            if (selection != Guid.Empty) dialog.RequestClose(selection);
        }

        public void Update(ulong updateTick) { } // Poll is also reached in menus and while play is paused.

        public void FailClosed()
        {
            failed = true;
            Player.Stop();
            worker?.Stop(0);
            dialog?.BeginStop();
            if (selection != Guid.Empty) tools.Input.ReturnExternalModal(selection);
            selection = Guid.Empty;
            Notify("曲库暂时不可用。");
            Revision++;
        }

        private void OnExit(object sender, EventArgs args)
        {
            stopping = true;
            AppDomain.CurrentDomain.ProcessExit -= OnExit;
            dialog?.BeginStop();
            worker?.Stop(750);
        }
    }
}
