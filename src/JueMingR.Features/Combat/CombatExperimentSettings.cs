using System;
using System.Globalization;
using System.Text;
using JueMingR.Platform.Persistence;
using JueMingR.Platform.Settings;

namespace JueMingR.Features.Combat
{
    // The two hidden settings documents commit independently. Busy keeps the
    // last reliable value live, but commands serialize within their own file.
    public abstract class HiddenCombatSettings<T> : IDisposable
    {
        private DocumentWorker<T> worker;
        private readonly SettingsReadLease<T> lease;
        public bool CanReload => lease.Available && Loaded && !Busy;
        public bool Reload()
        {
            if (!CanReload || !lease.Request(worker)) return false;
            Loaded = feedback = false;
            Revision++;
            return true;
        }
        private readonly string label;
        private long command;
        private bool feedback;
        public T Value {get;private set;}
        public bool Loaded {get;private set;}
        public bool Busy {get;private set;}
        public bool Protected {get;private set;}
        // An accepted disk command has not changed the committed preference.
        // Keep healthy runtime consumers on Value until its actual completion;
        // only further configuration is serialized by Busy.
        public bool CanRun {get{return Loaded && !Protected && Message==null;}}
        public bool Ready {get{return CanRun && !Busy;}}
        public long Revision {get;private set;}
        public long AcceptedCommandId {get;private set;}
        public long CompletedCommandId {get;private set;}
        public bool CompletionSucceeded {get;private set;}
        public string Message {get;private set;}
        internal HiddenCombatSettings(IPreferenceStorage storage,string label,T initial,Func<byte[],T> decode,Func<T,byte[]> encode, Func<IPreferenceStorage> reopen = null)
        {
            this.label=label;Value=initial;
            worker = new DocumentWorker<T>(storage, decode,encode,initial);
            lease = new SettingsReadLease<T>(reopen, file =>
                new DocumentWorker<T>(file, decode,encode,initial), verifyWrites: true);
        }
        public bool Set(T value)
        {
            if(!Ready || ReferenceEquals(value,null) || !worker.TrySubmit(++command,value))return false;
            AcceptedCommandId=command;Busy=true;Revision++;return true;
        }
        public void Poll()
        {
            DocumentResult<T> result;if(!lease.TryTake(ref worker, out result))return;
            if (lease.IdentityChanged)
            {
                Loaded = Protected = feedback = true;
                Message = "重新读取时发现设置已在外部更改，已暂停使用，请先核对文件。";
                Revision++;
                return;
            }
            if(result.CommandId==0)Loaded=true;
            else{CompletedCommandId=result.CommandId;CompletionSucceeded=result.Success;}
            Busy=false;Protected=result.IsProtected || result.CommitUnconfirmed || result.CommandId==0 && !result.Success;
            if(result.Success){Value=result.Value;Message=null;feedback=false;}
            else{Message=FailureMessage(result) + (CanReload ? "处理后请重新进入战斗页。" : "");feedback=true;}
            Revision++;
        }
        public void TakeFeedback(Action<string> display){if(feedback){feedback=false;display(Message);}}
        public bool Stop(int milliseconds){return lease.Stop(ref worker, milliseconds);}
        public void Dispose(){if (!Stop(3000)) throw new TimeoutException("Settings worker still owns storage.");}
        private string FailureMessage(DocumentResult<T> result)
        {
            if(result.CommitUnconfirmed)return label+"保存结果未确认，已暂停并保护文件。";
            string error=result.Error??string.Empty;
            string reason=error=="UnsupportedVersion"?"版本不受支持":error=="UnknownFields"?"含有未知字段":error=="Invalid"?"内容损坏或字段无效":
                error.IndexOf("access-denied",StringComparison.Ordinal)>=0?"没有文件访问权限":error.IndexOf("identity",StringComparison.Ordinal)>=0?"文件已被其它程序修改":
                error=="another-writer"?"文件正由其它程序使用":error=="document-too-large"?"文件超过允许大小":result.CommandId==0?"读取失败":"保存失败";
            return label+reason+"，已暂停；原文件保留。";
        }
    }

    // All three switches commit together. These indices are local to the
    // equipment document and never participate in the attack modifier mask.
    public sealed class SocialEquipmentOptions
    {
        public bool Accessories { get; }
        public bool Armor { get; }
        public bool Loadouts { get; }
        public SocialEquipmentOptions(bool accessories = false, bool armor = false, bool loadouts = false)
        { Accessories = accessories; Armor = armor; Loadouts = loadouts; }

        public bool Enabled(int index)
        {
            switch (index)
            {
                case 0: return Accessories;
                case 1: return Armor;
                case 2: return Loadouts;
                default: throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        public SocialEquipmentOptions WithEnabled(int index, bool value)
        {
            if (Enabled(index) == value) return this;
            return new SocialEquipmentOptions(index == 0 ? value : Accessories,
                index == 1 ? value : Armor, index == 2 ? value : Loadouts);
        }
    }

    public sealed class SocialEquipmentSettings : HiddenCombatSettings<SocialEquipmentOptions>
    {
        public SocialEquipmentSettings(IPreferenceStorage storage, Func<IPreferenceStorage> reopen = null)
            :base(storage,"装备解锁设置",new SocialEquipmentOptions(),Decode,Encode,reopen) { }
        private static SocialEquipmentOptions Decode(byte[] bytes)
        {
            var root = PreferenceJson.ReadOptionals(bytes, "JueMingR.SocialEquipment",
                new[] { "armor", "loadouts" }, new[] { "format", "version", "enabled" });
            bool Flag(string name)
            {
                var field = PreferenceJson.Required(root, name, "boolean");
                if (field.HasElements || field.Value != "true" && field.Value != "false") throw PreferenceJson.Invalid();
                return field.Value == "true";
            }
            return new SocialEquipmentOptions(Flag("enabled"), root.Element("armor") != null && Flag("armor"),
                root.Element("loadouts") != null && Flag("loadouts"));
        }
        private static byte[] Encode(SocialEquipmentOptions value)
        {
            // With the new switches off, keep the legacy v1 representation.
            string armor = value.Armor ? ",\"armor\":true" : "";
            string loadouts = value.Loadouts ? ",\"loadouts\":true" : "";
            return new UTF8Encoding(false,true).GetBytes("{\"format\":\"JueMingR.SocialEquipment\",\"version\":1,\"enabled\":"+
                (value.Accessories ? "true" : "false") + armor + loadouts + "}\n");
        }
    }

    public sealed class CombatExperimentSettings : HiddenCombatSettings<CombatExperimentOptions>
    {
        public CombatExperimentSettings(IPreferenceStorage storage, Func<IPreferenceStorage> reopen = null)
            :base(storage,"隐藏战斗设置",new CombatExperimentOptions(),Decode,Encode,reopen) { }
        private static CombatExperimentOptions Decode(byte[] bytes)
        {
            var root=PreferenceJson.Read(bytes,"JueMingR.CombatExperiments",new[]{"format","version","enabledMask"});
            int mask;
            var field=PreferenceJson.Required(root,"enabledMask","number");
            if(field.HasElements || !int.TryParse(field.Value,NumberStyles.None,CultureInfo.InvariantCulture,out mask))throw PreferenceJson.Invalid();
            try{return new CombatExperimentOptions(mask);}catch(ArgumentException){throw PreferenceJson.Invalid();}
        }
        private static byte[] Encode(CombatExperimentOptions value)
        {return new UTF8Encoding(false,true).GetBytes("{\"format\":\"JueMingR.CombatExperiments\",\"version\":1,\"enabledMask\":"+value.EnabledMask+"}\n");}
    }
}
