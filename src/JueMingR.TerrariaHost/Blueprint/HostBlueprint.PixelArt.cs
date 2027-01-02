using System;
using JueMingR.Features.Blueprint;
using Terraria;

namespace JueMingR.TerrariaHost.Blueprint
{
    // Staged Blueprint Library save bridge for the Pixel Art Blueprint Converter.
    // Reuses LibraryState's BeginStage -> AppendChunk -> SealDraft -> Create pipeline
    // independently of the player's manual selection/capture Flow.
    internal sealed partial class HostBlueprint
    {
        private enum PixelArtSaveStage : byte
        {
            Idle = 0,
            BeginStage = 1,
            Appending = 2,
            Sealing = 3,
            Creating = 4
        }

        private PixelArtSaveStage pixelArtStage;
        private CaptureToken pixelArtToken;
        private ContentHandle pixelArtHandle;
        private long pixelArtCommandId;
        private string pixelArtName = "像素画";
        private CaptureCell[] pixelArtCells;
        private int pixelArtOffset;
        private int pixelArtWidth;
        private int pixelArtHeight;
        private ulong pixelArtStartTick;

        internal bool PixelArtSaveBusy
        {
            get { return pixelArtStage != PixelArtSaveStage.Idle; }
        }

        internal bool PixelArtSaveSucceeded { get; private set; }
        internal Guid? PixelArtSavedAssetId { get; private set; }
        internal string PixelArtSaveMessage { get; private set; } = string.Empty;

        internal bool TryBeginPixelArtSave(string name, CaptureCell[] cells, int width, int height, out string error)
        {
            error = null;
            if (!HasSession)
            {
                error = "请先进入世界后再存入蓝图库";
                return false;
            }
            if (Library == null)
            {
                error = "蓝图库当前不可用";
                return false;
            }
            if (PixelArtSaveBusy)
            {
                error = "正在保存上一张像素画蓝图，请稍候";
                return false;
            }
            if (HasActiveCaptureWork)
            {
                error = "请先完成或退出当前的手动蓝图采集";
                return false;
            }
            if (ExchangeBusy || Library.Snapshot.Busy)
            {
                error = "蓝图库正在处理其他任务，请稍候";
                return false;
            }
            if (cells == null || cells.Length == 0 || width <= 0 || height <= 0)
            {
                error = "没有可保存的像素画方块数据";
                return false;
            }

            string cleanName = string.IsNullOrWhiteSpace(name) ? ("像素画 " + width + "x" + height) : name.Trim();
            if (cleanName.Length > 48) cleanName = cleanName.Substring(0, 48);

            var token = new CaptureToken(Guid.NewGuid(), generation, 0, 0);
            if (!Library.TryBeginStage(token))
            {
                error = "无法启动蓝图库暂存任务，请稍后重试";
                return false;
            }

            pixelArtToken = token;
            pixelArtHandle = new ContentHandle(token.OperationId);
            pixelArtCommandId = Library.AcceptedCommandId;
            pixelArtName = cleanName;
            pixelArtCells = cells;
            pixelArtOffset = 0;
            pixelArtWidth = width;
            pixelArtHeight = height;
            pixelArtStartTick = latestTick;
            pixelArtStage = PixelArtSaveStage.BeginStage;
            PixelArtSaveSucceeded = false;
            PixelArtSavedAssetId = null;
            PixelArtSaveMessage = "正在准备写入蓝图库…";
            return true;
        }

        internal bool TryOpenSavedPixelArtInLibrary()
        {
            if (!CanOpenLibrary || Shell?.BlueprintUi == null) return false;
            Pointer.Cancel();
            Toolbar.Cancel();
            State.Interrupt();
            Shell.CloseBlueprintReplacementConfiguration();
            Shell.BlueprintUi.OpenLibraryAt(PixelArtSavedAssetId);
            return true;
        }

        private void AdvancePixelArtSave()
        {
            if (pixelArtStage != PixelArtSaveStage.Appending || Library == null || Library.Snapshot.Busy)
            {
                return;
            }
            if (pixelArtCells == null)
            {
                ResetPixelArtSave("像素画数据已失效");
                return;
            }

            if (pixelArtOffset < pixelArtCells.Length)
            {
                int remaining = pixelArtCells.Length - pixelArtOffset;
                int batchCount = Math.Min(CaptureChunk.MaximumRecords, remaining);
                var slice = new CaptureCell[batchCount];
                Array.Copy(pixelArtCells, pixelArtOffset, slice, 0, batchCount);
                var chunk = new CaptureChunk(slice, batchCount);
                if (Library.TryAppendChunk(pixelArtHandle, chunk))
                {
                    pixelArtCommandId = Library.AcceptedCommandId;
                    pixelArtOffset += batchCount;
                    PixelArtSaveMessage = "正在写入像素画 " + pixelArtOffset + " / " + pixelArtCells.Length + " …";
                }
                return;
            }

            var summary = new CaptureSummary
            {
                Left = 0,
                Top = 0,
                Width = pixelArtWidth,
                Height = pixelArtHeight,
                ContentCount = pixelArtCells.Length,
                UnreliableObjectCount = 0,
                StartTick = pixelArtStartTick,
                EndTick = latestTick,
                TargetVersion = typeof(Main).Assembly.GetName().Version.ToString()
            };
            if (Library.TrySealDraft(pixelArtHandle, summary))
            {
                pixelArtCommandId = Library.AcceptedCommandId;
                pixelArtStage = PixelArtSaveStage.Sealing;
                PixelArtSaveMessage = "正在整理像素画蓝图…";
            }
        }

        private bool TryApplyPixelArtReceipt(LibraryReceipt receipt)
        {
            if (pixelArtToken.OperationId == Guid.Empty || receipt.OperationId != pixelArtToken.OperationId)
            {
                return false;
            }
            if (receipt.CommandId != pixelArtCommandId)
            {
                return true;
            }
            pixelArtCommandId = 0;

            if (receipt.Kind == LibraryCommandKind.BeginStage)
            {
                if (receipt.Status == LibraryStatus.Completed)
                {
                    pixelArtStage = PixelArtSaveStage.Appending;
                    PixelArtSaveMessage = "开始写入 " + (pixelArtCells != null ? pixelArtCells.Length : 0) + " 格像素数据…";
                }
                else
                {
                    ResetPixelArtSave(receipt.Error ?? "蓝图库暂存启动失败");
                }
                return true;
            }

            if (receipt.Kind == LibraryCommandKind.AppendChunk)
            {
                if (receipt.Status != LibraryStatus.Completed)
                {
                    ResetPixelArtSave(receipt.Error ?? "写入像素数据块失败");
                }
                return true;
            }

            if (receipt.Kind == LibraryCommandKind.SealDraft)
            {
                if (receipt.Status == LibraryStatus.Completed)
                {
                    if (Library.TryCreate(pixelArtHandle, pixelArtName, pixelArtToken, false, null))
                    {
                        pixelArtCommandId = Library.AcceptedCommandId;
                        pixelArtStage = PixelArtSaveStage.Creating;
                        PixelArtSaveMessage = "正在提交至蓝图库…";
                    }
                    else
                    {
                        ResetPixelArtSave("无法提交像素画蓝图至库");
                    }
                }
                else
                {
                    ResetPixelArtSave(receipt.Error ?? "整理像素画草稿失败");
                }
                return true;
            }

            if (receipt.Kind == LibraryCommandKind.Create)
            {
                if (receipt.Status == LibraryStatus.Saved)
                {
                    Guid savedId = receipt.AssetId;
                    pixelArtStage = PixelArtSaveStage.Idle;
                    pixelArtToken = default(CaptureToken);
                    pixelArtHandle = default(ContentHandle);
                    pixelArtCells = null;
                    PixelArtSaveSucceeded = true;
                    PixelArtSavedAssetId = savedId;
                    PixelArtSaveMessage = "已存入蓝图库！点击「打开蓝图库」即可投放投影";
                }
                else
                {
                    ResetPixelArtSave(receipt.Error ?? "保存像素画蓝图失败");
                }
                return true;
            }

            return true;
        }

        private void ResetPixelArtSave(string message)
        {
            pixelArtStage = PixelArtSaveStage.Idle;
            pixelArtToken = default(CaptureToken);
            pixelArtHandle = default(ContentHandle);
            pixelArtCommandId = 0;
            pixelArtCells = null;
            pixelArtOffset = 0;
            PixelArtSaveSucceeded = false;
            PixelArtSaveMessage = message ?? "保存失败";
        }
    }
}
