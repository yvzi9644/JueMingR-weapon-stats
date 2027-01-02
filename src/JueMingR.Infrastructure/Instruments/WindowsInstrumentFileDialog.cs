using System;
using System.Collections.Generic;
using JueMingR.Infrastructure.Blueprint;
using JueMingR.Platform.Blueprint;
using JueMingR.Platform.Instruments;

namespace JueMingR.Infrastructure.Instruments
{
    public sealed class WindowsInstrumentFileDialog : IInstrumentFileDialog
    {
        private readonly WindowsBlueprintFileDialog dialog;
        private readonly int limit;
        private IReadOnlyList<IInstrumentFile> selection;

        public WindowsInstrumentFileDialog(int maximumFiles)
        {
            // Reuse the process-wide native dialog slot and STA shutdown.
            // This path bypasses blueprint tickets and export handling.
            limit = maximumFiles;
            dialog = new WindowsBlueprintFileDialog("导入乐谱（可多选）", "数字谱 (*.txt)", "*.txt", limit,
                paths => selection = Array.AsReadOnly(Array.ConvertAll(paths, path => new WindowsInstrumentFile(path))));
        }

        public bool TryShow(Guid request, IntPtr owner, long generation) =>
            dialog.TryShow(new BlueprintFileDialogRequest(request, BlueprintFileDialogKind.Import, owner,
                generation, default(DateTime), 0, null));

        public bool TryTake(out Guid request, out long generation, out IReadOnlyList<IInstrumentFile> files, out string error)
        {
            request = Guid.Empty; generation = 0; files = null; error = null;
            if (!dialog.TryTake(out var result)) return false;
            request = result.RequestId;
            generation = result.SessionGeneration;
            // TryTake acquires the STA publication lock before we inspect its selection.
            if (result.Outcome == BlueprintFileDialogOutcome.Selected) files = selection;
            selection = null;
            if (result.Outcome == BlueprintFileDialogOutcome.Failed ||
                result.Outcome == BlueprintFileDialogOutcome.Selected && files == null)
                error = result.ErrorCode == "dialog-selection-limit"
                    ? "一次最多导入 " + limit + " 首，请分批选择" : "未能打开或选择 TXT 文件。";
            return true;
        }

        public void RequestClose(Guid request) => dialog.RequestClose(request);
        public void BeginStop() => dialog.BeginStop();
    }
}
