using System;
using System.Linq;
using System.Text;
using System.Runtime.Serialization.Json;
using System.Xml;
using System.Xml.Linq;
using JueMingR.Platform.Persistence;
using JueMingR.Platform.Settings;

namespace JueMingR.Features.Processing
{
    public sealed class ProcessingSettings : IDisposable
    {
        private DocumentWorker<ProcessingOptions> worker;
        private readonly SettingsReadLease<ProcessingOptions> lease;
        public bool CanReload => lease.Available && Loaded && !Busy;
        public bool Reload()
        {
            if (!CanReload || !lease.Request(worker)) return false;
            Loaded = feedback = false;
            Revision++;
            return true;
        }
        private readonly bool reforge;
        private ProcessingOptions pending,latest;
        public ProcessingOptions Selection => latest??pending??Value;
        private long command;
        private bool feedback;
        public ProcessingOptions Value {get;private set;}=new ProcessingOptions();
        public bool Loaded {get;private set;}
        public bool Busy {get;private set;}
        public bool Protected {get;private set;}
        public bool Ready {get{return Loaded && !Busy && !Protected && Message==null;}}
        public long Revision {get;private set;}
        // Observe the existing commit, without a second worker result consumer.
        public long AcceptedCommandId {get;private set;}
        public long CompletedCommandId {get;private set;}
        public bool CompletionSucceeded {get;private set;}
        public string Message {get;private set;}
        public ProcessingSettings(IPreferenceStorage storage,int domain,Action retainLegacy=null, Func<IPreferenceStorage> reopen = null, Action<IPreferenceStorage> retainReopened = null)
        {
            if(domain<0 || domain>2)throw new ArgumentOutOfRangeException(nameof(domain));
            string identity="JueMingR."+new[]{"ContinuousBags","Extraction","Reforge"}[domain];
            reforge=domain==2;
            worker = new DocumentWorker<ProcessingOptions>(storage, bytes=>Decode(bytes,identity,domain,retainLegacy),value=>Encode(value,identity,domain),Value);
            lease = new SettingsReadLease<ProcessingOptions>(reopen, file =>
                new DocumentWorker<ProcessingOptions>(file, bytes=>Decode(bytes,identity,domain,() => retainReopened?.Invoke(file)),value=>Encode(value,identity,domain),new ProcessingOptions()));
        }
        public bool Set(ProcessingOptions value)
        {
            if(!Loaded || Busy || Protected || value==null || !worker.TrySubmit(++command,value))return false;
            AcceptedCommandId=command;pending=value;
            // The previous consumption permission ends on submission, before
            // asynchronous disk work. Only a confirmed commit publishes it.
            Busy=true;Revision++;return true;
        }
        // Only the prefix grid combines edits. The latest full selection is
        // based on the previous pending edit, never an older receipt. Keep
        // authorization and hotkey feedback tied to confirmed writes.
        public bool Select(ProcessingOptions value)
        {
            if(!reforge || value==null || value.Enabled!=Selection.Enabled)return false;
            if(!Busy)return Set(value);
            latest=value;return true;
        }
        public void Poll()
        {
            DocumentResult<ProcessingOptions> r;if(!lease.TryTake(ref worker, out r))return;
            if(r.CommandId==0)Loaded=true;
            else {CompletedCommandId=r.CommandId;CompletionSucceeded=r.Success;}
            var next=latest;latest=pending=null;
            Busy=false;Protected=r.IsProtected || r.CommitUnconfirmed || r.CommandId==0 && !r.Success;
            if(r.Success){Value=r.Value;Message=null;feedback=false;}
            else{Message=r.CommitUnconfirmed?"设置保存结果未确认，已暂停并保护文件。":"设置无法保存或读取，已暂停；原文件保留。";feedback=true;}
            Revision++;
            if(r.Success && next!=null && !Set(next)){Message="最新前缀选择未保存，请重新选择。";feedback=true;}
        }
        public void TakeFeedback(Action<string> display){if(feedback){feedback=false;display(Message);}}
        public bool Stop(int milliseconds){var next=latest;return lease.Stop(ref worker, milliseconds,current=>next??current);}
        public void Dispose(){if(!Stop(3000))throw new TimeoutException("Processing settings worker is still active.");}
        private static ProcessingOptions Decode(byte[] bytes,string identity,int domain,Action retainLegacy)
        {
            if(domain==0)return new ProcessingOptions(Enabled(PreferenceJson.Read(bytes,identity,"format","version","enabled")));
            try
            {
                if(bytes==null || bytes.Length==0 || bytes.Length>PreferenceJson.MaximumBytes)throw PreferenceJson.Invalid();
                new UTF8Encoding(false,true).GetCharCount(bytes);
                var quotas=new XmlDictionaryReaderQuotas{MaxDepth=8,MaxStringContentLength=PreferenceJson.MaximumBytes,MaxBytesPerRead=PreferenceJson.MaximumBytes};
                using(var reader=JsonReaderWriterFactory.CreateJsonReader(bytes,quotas))
                {
                    var root=XElement.Load(reader);
                    if(root.DescendantsAndSelf().Attributes().Any(a=>a.Name!="type"))throw PreferenceJson.Invalid();
                    var format=PreferenceJson.Required(root,"format","string");
                    if((string)root.Attribute("type")!="object" || format.HasElements || format.Value!=identity)throw PreferenceJson.Invalid();
                    int version=PreferenceJson.Integer(PreferenceJson.Required(root,"version","number"));
                    if(version!=1 && version!=2)throw new PreferenceFormatException(PreferenceStatus.UnsupportedVersion,"Unsupported processing version.");
                    if(domain==1)
                    {
                        PreferenceJson.ExactFields(root,version==1?new[]{"format","version","enabled"}:new[]{"format","version","enabled","materials"});
                        int mask=version==1?ProcessingOptions.DefaultMaterials:PreferenceJson.Integer(PreferenceJson.Required(root,"materials","number"));
                        var extraction=new ProcessingOptions(Enabled(root),materials:mask);
                        if(version==1)retainLegacy?.Invoke();
                        return extraction;
                    }
                    PreferenceJson.ExactFields(root,version==1?new[]{"format","version","enabled","names"}:new[]{"format","version","enabled","names","prefixes"});
                    var names=Rows(root,"names","string").Select(e=>e.Value);
                    var ids=version==1?null:Rows(root,"prefixes","number").Select(PreferenceJson.Integer);
                    var value=new ProcessingOptions(Enabled(root),names,ids);
                    // The storage retains exact accepted bytes before replacement;
                    // ordinary backup rotation must never erase the v1 source.
                    if(version==1)retainLegacy?.Invoke();
                    return value;
                }
            }
            catch(Exception error)when(error is XmlException || error is ArgumentException || error is InvalidOperationException){throw PreferenceJson.Invalid();}
        }
        private static XElement[] Rows(XElement root,string field,string type)
        {
            var rows=PreferenceJson.Required(root,field,"array").Elements().ToArray();
            if(rows.Any(e=>e.Name!="item" || (string)e.Attribute("type")!=type || e.HasElements))throw PreferenceJson.Invalid();
            return rows;
        }
        private static bool Enabled(XElement root)
        {
            var enabled=PreferenceJson.Required(root,"enabled","boolean");
            if(enabled.HasElements || enabled.Value!="true" && enabled.Value!="false")throw PreferenceJson.Invalid();
            return enabled.Value=="true";
        }
        private static byte[] Encode(ProcessingOptions value,string identity,int domain)
        {
            bool list=domain==2;
            string names=list?",\"names\":["+string.Join(",",value.Names.Select(s=>"\""+s.Replace("\\","\\\\").Replace("\"","\\\"")+"\""))+"]":"";
            if(list)names+=",\"prefixes\":["+string.Join(",",value.Prefixes)+"]";
            if(domain==1)names=",\"materials\":"+value.Materials.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var bytes=new UTF8Encoding(false,true).GetBytes("{\"format\":\""+identity+"\",\"version\":"+(domain==0?"1":"2")+",\"enabled\":"+(value.Enabled?"true":"false")+names+"}\n");
            if(bytes.Length>PreferenceJson.MaximumBytes)throw PreferenceJson.Invalid();return bytes;
        }
    }
}
