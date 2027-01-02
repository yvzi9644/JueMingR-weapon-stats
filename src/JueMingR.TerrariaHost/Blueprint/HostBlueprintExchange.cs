using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using JueMingR.Features.Blueprint;
using JueMingR.Infrastructure.Blueprint;
using JueMingR.Infrastructure.Storage;
using JueMingR.Platform.Blueprint;
using Terraria;

namespace JueMingR.TerrariaHost.Blueprint
{
    internal sealed partial class HostBlueprint
    {
        private IBlueprintFileDialog exchangeDialog;
        private FileBlueprintExchange externalFiles;
        private Task openFolder;
        private long folderSession;
        internal bool CanOpenTemplateFolder => externalFiles != null && openFolder == null && ControlsEnabled;
        internal void OpenTemplateFolder()
        {
            if (!CanOpenTemplateFolder || !Input.CanStartActions) return;
            folderSession = generation;
            openFolder = Task.Run(externalFiles.OpenTemplateFolder);
        }
        internal sealed class ImportBatch
        {
            internal readonly IBlueprintImportSelection Selection;
            internal readonly List<string> Failures = new List<string>();
            internal string Current, Summary, Warning;
            internal bool Waiting, Cancelled;
            internal Guid LastAsset;
            internal int Imported, Duplicates;
            internal int Processed => Imported + Duplicates + Failures.Count;
            internal ImportBatch(IBlueprintImportSelection selection) { Selection = selection; }
            internal void Fail(string reason)
            {
                Failures.Add((Current ?? "第 " + (Processed + 1) + " 项") + "　" + (reason ?? "未能读取蓝图文件"));
            }
        }
        private ImportBatch batch;
        internal ImportBatch Batch { get; private set; }
        internal bool CanCancelBatch => batch != null && !batch.Cancelled && exchangeSession == generation && HasSession;
        internal void CancelBatch()
        {
            if (!CanCancelBatch) return;
            batch.Cancelled = true; Library.CancelExchange(exchangeRequest);
        }
        internal void DismissBatch() { if (batch == null) Batch = null; }
        private Guid exchangeRequest;
        private long exchangeSession, exchangeUi;
        private BlueprintTemplateKey exchangeTemplate;
        private string exchangeName, exchangeVersion;
        private BlueprintExportNameProposal exchangeProposal;
        private bool exchangeShowing, exchangeResumedName;
        private IBlueprintImportProfile exchangeImportProfile;
        internal bool ExchangeBusy { get { return exchangeRequest != Guid.Empty || Library?.ExchangeBusy == true; } }
        internal string ExchangeDisabledReason
        {
            get {
                if (!ControlsEnabled || Library == null || exchangeDialog == null) return "蓝图文件交换暂不可用";
                if (ExchangeBusy) return "正在处理蓝图文件，请稍候";
                if (HasActiveCaptureWork || ProjectionEditing || pendingProjection != null) return "请先完成或取消当前蓝图操作";
                if (Library.Snapshot.Busy) return "蓝图库正在处理，请稍候";
                if (typeof(Main).Assembly.GetName().Version == null) return "游戏版本信息尚未就绪";
                return null;
            }
        }
        private void InitializeExchange(string directory)
        {
            if (Library == null) return;
            string root = Path.Combine(directory, "JueMingRData", "blueprints");
            externalFiles = new FileBlueprintExchange(Path.Combine(root, "templates"));
            Library.ConfigureExchange(externalFiles, new AtomicFileDocument(Path.Combine(root, "exchange-state.json"), 65536, true));
            exchangeDialog = new WindowsBlueprintFileDialog();
        }
        internal void BeginImport() { BeginExchange(null, null); }
        internal void BeginExport(BlueprintTemplateKey key, string name) { if (key != null) BeginExchange(key, name); }
        private void BeginExchange(BlueprintTemplateKey key, string name)
        {
            if (ExchangeDisabledReason != null || !Input.CanStartActions) return;
            exchangeRequest = Guid.NewGuid(); exchangeSession = generation; exchangeUi = Shell?.BlueprintUi?.BeginExchangeIntent() ?? -1;
            // versionNumber is display text (it may contain a leading 'v').
            // The verified host assembly owns the canonical target identity.
            exchangeTemplate = key; exchangeName = name; exchangeVersion = typeof(Main).Assembly.GetName().Version.ToString(); exchangeProposal = null;
            exchangeImportProfile = key == null ? BlueprintHorizontalMirrorResolver.Create() : null;
            Pointer.Cancel(); Toolbar.Cancel(); State.Interrupt();
            if (key == null) { if (Library.TryReserveExchange(exchangeRequest)) ShowExchangeDialog(); else RetireExchange(); }
            else if (!Library.TryBeginExchange(new BlueprintExchangeRequest { RequestId = exchangeRequest, Kind = BlueprintExchangeKind.PrepareExport }))
            { projectionFeedback = "蓝图库正在处理，请稍候"; RetireExchange(); }
        }
        private void ShowExchangeDialog()
        {
            Guid id = exchangeRequest;
            if (!HasSession || exchangeSession != generation || !Input.TryAcquireExternalModal(id)) { Library.CancelExchange(id); RetireExchange(); return; }
            IntPtr owner = Input.CaptureGameWindow();
            if (owner == IntPtr.Zero) { Input.ReturnExternalModal(id); Library.CancelExchange(id); projectionFeedback = "暂时无法打开文件窗口，请重新尝试"; RetireExchange(); return; }
            var request = new BlueprintFileDialogRequest(id, exchangeTemplate == null ? BlueprintFileDialogKind.Import : BlueprintFileDialogKind.Export, owner, exchangeSession,
                exchangeProposal?.ExportDate ?? default(DateTime), exchangeProposal?.CounterCandidate ?? 0, exchangeProposal?.SuggestedLeaf);
            if (!exchangeDialog.TryShow(request)) { Input.ReturnExternalModal(id); Library.CancelExchange(id); projectionFeedback = "暂时无法打开文件窗口，请重新尝试"; RetireExchange(); return; }
            exchangeShowing = true;
        }
        private void PumpExchange()
        {
            if (openFolder != null && openFolder.IsCompleted)
            {
                if (openFolder.Exception != null && folderSession == generation && HasSession)
                    projectionFeedback = "未能打开蓝图文件夹，请确认目录和访问权限";
                openFolder = null;
            }
            if (batch != null && !batch.Waiting) AdvanceBatch();
            BlueprintFileDialogResult selected;
            if (exchangeDialog != null && exchangeDialog.TryTake(out selected))
            {
                Input.ReturnExternalModal(selected.RequestId); exchangeShowing = false;
                bool current = selected.RequestId == exchangeRequest && selected.SessionGeneration == exchangeSession && HasSession && generation == exchangeSession;
                if (!current || selected.Outcome != BlueprintFileDialogOutcome.Selected)
                {
                    selected.Batch?.Dispose(); selected.Ticket?.Dispose(); Library?.CancelExchange(selected.RequestId);
                    if (current && selected.Outcome == BlueprintFileDialogOutcome.Failed) projectionFeedback = "未能打开或选择蓝图文件，原件已保留";
                    if (selected.RequestId == exchangeRequest) RetireExchange();
                }
                else if (selected.Batch != null)
                {
                    Batch = batch = new ImportBatch(selected.Batch);
                    AdvanceBatch();
                }
                else
                {
                    Batch = null;
                    if (!SubmitExchange(selected.Ticket, selected.Leaf, selected.CounterCandidate))
                    { Library.CancelExchange(exchangeRequest); projectionFeedback = "未能开始文件操作，请重新尝试"; RetireExchange(); }
                }
            }
            BlueprintExchangeReceipt receipt;
            if (Library == null || !Library.TryTakeExchangeReceipt(out receipt)) return;
            bool owns = receipt.RequestId == exchangeRequest;
            if (owns && batch != null)
            {
                if (receipt.Status == BlueprintExchangeStatus.NeedsName)
                { Library.CancelExchange(exchangeRequest); return; }
                batch.Waiting = false;
                if (receipt.Status == BlueprintExchangeStatus.Completed || receipt.Status == BlueprintExchangeStatus.AlreadyExists)
                {
                    if (receipt.Status == BlueprintExchangeStatus.Completed) batch.Imported++; else batch.Duplicates++;
                    batch.LastAsset = receipt.AssetId;
                    if (receipt.RefreshNeeded) batch.Warning = receipt.Message;
                }
                else if (receipt.Status != BlueprintExchangeStatus.Cancelled || !batch.Cancelled) batch.Fail(receipt.Message);
                AdvanceBatch();
                return;
            }
            if (receipt.Kind == BlueprintExchangeKind.PrepareExport && receipt.Status == BlueprintExchangeStatus.Completed)
            {
                if (owns && HasSession && exchangeSession == generation) { exchangeProposal = receipt.Proposal; ShowExchangeDialog(); }
                else { Library.CancelExchange(receipt.RequestId); if (owns) RetireExchange(); }
                return;
            }
            if (receipt.Status == BlueprintExchangeStatus.NeedsName)
            {
                if (!owns || !HasSession || exchangeSession != generation ||
                    Shell?.BlueprintUi?.AcceptImportName(receipt.RequestId, exchangeUi, receipt.SourceName, receipt.Message) != true)
                    Library.CancelExchange(receipt.RequestId);
                return;
            }
            // Durable results remain facts in menus or a later session. Only
            // the still-current presentation may now auto-open the library,
            // after trustworthy input release, never on an old world's behalf.
            if (!String.IsNullOrEmpty(receipt.Message)) projectionFeedback = receipt.Message;
            if (owns && exchangeSession == generation && HasSession && receipt.Kind == BlueprintExchangeKind.Import &&
                (receipt.Status == BlueprintExchangeStatus.Completed || receipt.Status == BlueprintExchangeStatus.AlreadyExists))
            {
                Shell?.BlueprintUi?.AcceptExchangeAsset(receipt.AssetId, exchangeUi);
                Shell?.BlueprintUi?.UpdateAfterImport(receipt.RefreshNeeded ? receipt.Message : null);
            }
            if (owns) Shell?.BlueprintUi?.EndImportName(receipt.RequestId);
            if (owns) RetireExchange();
        }
        private bool SubmitExchange(IBlueprintExchangeTicket ticket, string leaf, long counter)
        {
            if (ticket == null) return false;
            var request = new BlueprintExchangeRequest { RequestId = exchangeRequest,
                Kind = exchangeTemplate == null ? BlueprintExchangeKind.Import : BlueprintExchangeKind.Export,
                TemplateKey = exchangeTemplate, Name = exchangeName ?? Path.GetFileNameWithoutExtension(leaf), Batch = batch != null,
                SupportedTargetVersion = exchangeVersion, Ticket = ticket, Proposal = exchangeProposal, CounterCandidate = counter, ImportProfile = exchangeImportProfile };
            if (Library.TryBeginExchange(request)) return true;
            ticket.Dispose(); return false;
        }
        // One operation owns the worker and external stream until its terminal
        // receipt. Even invalid selections advance at most one per pump. A
        // concurrent page/preview read delays admission instead of losing a file.
        private void AdvanceBatch()
        {
            bool current = exchangeSession == generation && HasSession;
            if (current && !batch.Cancelled && batch.Processed < batch.Selection.Count)
            {
                if (Library.Snapshot.Busy) return;
                var ticket = batch.Selection.TakeNext(out batch.Current);
                batch.Waiting = SubmitExchange(ticket, batch.Current, 0);
                if (!batch.Waiting) batch.Fail(ticket == null ? "无法读取所选路径或文件类型不支持" : "未能开始导入");
                return;
            }
            if (current)
            {
                batch.Summary = (batch.Cancelled ? "已取消导入" : "导入结束") + "　成功 " + batch.Imported +
                    "　重复 " + batch.Duplicates + "　失败 " + batch.Failures.Count +
                    (batch.Cancelled ? "　未处理 " + (batch.Selection.Count - batch.Processed) : "");
                if (batch.Warning != null) batch.Summary += "　" + batch.Warning;
                if (Shell?.BlueprintUi?.Visible != true) projectionFeedback = batch.Summary;
                if (!batch.Cancelled && batch.LastAsset != Guid.Empty) Shell?.BlueprintUi?.AcceptExchangeAsset(batch.LastAsset, exchangeUi);
                if (batch.Imported > 0) Shell?.BlueprintUi?.UpdateAfterImport(null);
            }
            Library.CancelExchange(exchangeRequest);
            batch.Selection.Dispose(); batch = null; RetireExchange();
        }
        internal bool ResumeImportName(Guid request, long presentation, string name)
        {
            if (!HasSession || exchangeSession != generation || exchangeUi != presentation || exchangeRequest != request ||
                Library?.ResumeImportName(request, name) != true) return false;
            exchangeResumedName = true;
            return true;
        }
        internal void CancelImportName(Guid request)
        { if (exchangeRequest == request && !exchangeResumedName) Library?.CancelExchange(request); }
        private void CancelSessionExchange()
        {
            Batch = null;
            if (batch != null)
            {
                batch.Cancelled = true; batch.Selection.Dispose();
                if (!batch.Waiting) { Library?.CancelExchange(exchangeRequest); batch = null; RetireExchange(); }
            }
            if (exchangeRequest == Guid.Empty) return;
            Library?.CancelExchange(exchangeRequest);
            if (exchangeShowing) exchangeDialog?.RequestClose(exchangeRequest);
            // Keep request identity until its accepted write/dialog reports.
            // This cannot transfer its presentation rights to the new session.
        }
        private void RetireExchange() { exchangeRequest = Guid.Empty; exchangeTemplate = null; exchangeName = exchangeVersion = null; exchangeProposal = null; exchangeImportProfile = null; exchangeShowing = exchangeResumedName = false; }
    }
}
