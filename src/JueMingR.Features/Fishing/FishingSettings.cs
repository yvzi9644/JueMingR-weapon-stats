using System;
using JueMingR.Platform.Persistence;
using JueMingR.Platform.Settings;

namespace JueMingR.Features.Fishing
{
    public sealed class FishingSettings : IDisposable
    {
        private DocumentWorker<FishingOptions> worker;
        private readonly Func<IPreferenceStorage> reopen;
        private readonly object lifetime = new object();
        private bool retiring, stopped;
        private string identity;
        public bool CanReload { get; private set; }
        private long command;
        private bool feedback;
        public FishingOptions Value {get;private set;}=new FishingOptions();
        public FishingOptions Requested {get;private set;}
        public bool Loaded {get;private set;}
        public bool Busy {get;private set;}
        public bool Protected {get;private set;}
        public bool Ready {get{return Loaded && !Busy && !Protected && Message==null;}}
        public long Revision {get;private set;}
        public long AcceptedCommandId {get;private set;}
        public long CompletedCommandId {get;private set;}
        public bool CompletionSucceeded {get;private set;}
        public string Message {get;private set;}
        public FishingSettings(IPreferenceStorage storage, Func<IPreferenceStorage> reopen = null)
        { this.reopen = reopen; worker = Open(storage); }
        private static DocumentWorker<FishingOptions> Open(IPreferenceStorage storage)
        {
            var codec = new FishingCodec();
            return new DocumentWorker<FishingOptions>(storage, codec.Decode, codec.Encode, new FishingOptions());
        }
        // A protected worker cannot be unlocked by clearing the text. Retire
        // the lease asynchronously, then read once without replaying a command.
        public bool Reload()
        {
            if (!CanReload || Busy || !Loaded) return false;
            worker.BeginStop();
            retiring = true; CanReload = Loaded = feedback = false;
            Message = "正在重新读取钓鱼设置，自动操作已暂停。";
            Revision++;
            return true;
        }
        public bool Set(FishingOptions value)
        {
            if(!Loaded || Busy || Protected || value==null || !worker.TrySubmit(++command,value))return false;
            AcceptedCommandId=command;Requested=value;Busy=true;Revision++;return true;
        }
        public void Poll()
        {
            if (retiring)
            {
                if (!worker.IsFinished) return;
                lock (lifetime)
                {
                    if (stopped) return;
                    worker = Open(reopen()); retiring = false;
                }
            }
            DocumentResult<FishingOptions> result;if(!worker.TryTake(out result))return;
            if(result.CommandId==0)Loaded=true;else{CompletedCommandId=result.CommandId;CompletionSucceeded=result.Success;}
            Busy=false;Requested=null;Protected=result.IsProtected || result.CommitUnconfirmed || result.CommandId==0 && !result.Success;
            CanReload = false;
            // Preserve the last acknowledged byte identity even if a reopen
            // itself fails. Neither a replacement nor deletion can resume play.
            if (result.Success && result.CommandId == 0 && identity != null && identity != result.StorageIdentity)
            {
                Protected = feedback = true;
                Message = "重新读取时发现钓鱼设置已在外部更改。自动操作已暂停，请先核对配置文件。";
            }
            else if(result.Success)
            {
                Value=result.Value;identity=result.StorageIdentity;Message=null;feedback=false;
            }
            else
            {
                bool reading = result.CommandId == 0;
                CanReload = Protected && reopen != null && !result.CommitUnconfirmed &&
                    (reading || identity != null) && Recoverable(result.Error);
                Message = Explain(reading,result.Error,result.CommitUnconfirmed) + "自动操作已暂停。" +
                    (CanReload ? "处理后可重新读取。" : "");
                feedback=true;
            }
            Revision++;
        }
        private static bool Recoverable(string error)
        {
            switch(error)
            {
                case "another-writer": case "data-root-access-denied": case "data-root-io-failure":
                case "document-read-access-denied": case "document-read-io-failure": case "document-read-busy":
                case "document-write-access-denied": case "document-write-busy": case "document-disk-full":
                case "document-write-io-failure": case "document-directory-missing": return true;
                default: return false;
            }
        }
        private static string Explain(bool reading,string error,bool unknown)
        {
            if(unknown) return "无法确认钓鱼设置是否已保存。请保留相关文件并核对设置。";
            string stage=reading?"无法读取钓鱼设置。":"钓鱼设置未保存。";
            switch(error)
            {
                case "another-writer": case "document-read-busy": case "document-write-busy": return stage+"请解除文件占用。";
                case "data-root-access-denied": case "document-read-access-denied":
                case "document-write-access-denied": return stage+"请检查配置目录和文件权限。";
                case "document-disk-full": return stage+"请腾出磁盘空间。";
                case "document-temporary-exists": return stage+"发现未处理的临时文件，请保留并核对。";
                case "temporary-check-failed": return stage+"无法核对临时文件，请检查目录权限。";
                case "document-directory-missing": return stage+"请检查配置目录是否存在。";
                case "document-path-too-long": return stage+"配置文件路径过长。";
                case "external-document-change": case "document-disappeared": case "first-create-conflict":
                    return stage+"文件已在外部更改，请核对配置文件。";
                case "UnsupportedVersion": case "UnknownFields": return stage+"当前版本不支持该文件，请保留原件。";
                case "Invalid": return stage+"文件格式异常，请保留原件并检查文件。";
                case "document-too-large": return stage+"配置文件过大，请保留原件。";
                case "document-encoding-or-size-failed": return stage+"请检查名单内容和大小。";
                default: return stage+"请检查配置目录和文件。";
            }
        }
        public void TakeFeedback(Action<string> display){if(feedback){feedback=false;display(Message);}}
        public bool Stop(int milliseconds){lock(lifetime) stopped=true;return worker.Stop(milliseconds);}
        public void Dispose(){lock(lifetime) stopped=true;worker.Dispose();}
    }
}
