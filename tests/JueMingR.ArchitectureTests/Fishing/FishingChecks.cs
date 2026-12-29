using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Text;
using System.Threading;
using JueMingR.Features.Fishing;
using JueMingR.Infrastructure.Storage;
using JueMingR.Platform.Settings;

namespace JueMingR.ArchitectureTests
{
    internal static class FishingChecks
    {
        internal static void Check(List<string> failures)
        {
            try
            {
                Names();Filters();Scopes();ContinuousOptions();Persistence();
                Equipment();
            }
            catch(Exception error){failures.Add("Fishing: "+error);}
        }
        private static void Names()
        {
            Require(PlayerNameRules.Increment("Test009")=="Test010","ASCII carry preserves width");
            Require(PlayerNameRules.Increment("名字")=="名字1","names without suffix append one");
            Require(PlayerNameRules.Increment("9999999999999999999")=="10000000000000000000","string carry has no integer overflow");
            Require(PlayerNameRules.Normalize(" \t 名\r字\n\t ")=="名字","normalize prior to native save");
            Require(PlayerNameRules.Increment("名９")=="名９1","non ASCII digits are name content");
            Reject(()=>PlayerNameRules.Normalize(" \r\n\t"));Reject(()=>PlayerNameRules.Increment(new string('9',20)));
            Reject(()=>PlayerNameRules.Increment(new string('a',20)));Reject(()=>PlayerNameRules.Normalize("bad\ud800"));
            Require(PlayerNameRules.Normalize(new string('鱼',20)).Length==20,"20 UTF16 units accepted unchanged");
        }
        private static void Equipment()
        {
            int[] ids={2367,2368,2369,5591,5592,5593,5064,3721,2374,5139,5140,5141,5142,5143,5144,5145,5146,2373,2375,4881,3035,3034,855,5331,3250,3251,3252,1250,1251,1252,396,158};
            foreach(int id in ids){FishingGear gear;Require(FishingEquipmentCatalog.TryGet(id,true,out gear),"complete fixed fishing equipment directory: "+id);}
            FishingGear unused;Require(!FishingEquipmentCatalog.TryGet(1,true,out unused) && !FishingEquipmentCatalog.TryGet(4881,false,out unused),"unknown items and dry lava hook excluded");
            Require(FishingEquipmentCatalog.LoadoutScore(new[]{5591,5592,5593,5064,3721,2374},false)==45,"loadout uses 5/10 heuristic, not item ranking weights");
            var candidates=ids.Select(id=>new FishingGearCandidate(id,2,0)).ToArray();
            Require(FishingEquipmentCatalog.Accessories(candidates,true).Select(x=>x.Type).SequenceEqual(new[]{5064,3721,2374,5146,3035,5331}),"distinct bags and earring kept; one bobber/coin/horseshoe; redundant line/box/hook removed");
            Require(!FishingEquipmentCatalog.BestArmor(candidates,0,5591).HasValue && FishingEquipmentCatalog.BestArmor(candidates,0,2367).Value.Type==5591,"strict upgrade; same score does not churn");
            var tie=new[]{new FishingGearCandidate(2374,2,1),new FishingGearCandidate(2374,0,7),new FishingGearCandidate(2374,1,12)};
            Require(FishingEquipmentCatalog.Accessories(tie,false)[0].Source==0,"equal score retains currently worn item");
            Require(FishingEquipmentCatalog.Accessories(new[]{new FishingGearCandidate(3721,2,1),new FishingGearCandidate(4881,2,2)},true).Count==2,"ordinary bag does not cover lava hook");
        }
        private static void Filters()
        {
            var item=new FishKey(FishKind.Item,100);var npc=new FishKey(FishKind.Npc,100);
            var options=new FishingOptions(filterMode:1,crates:0,quests:0,npcs:0).WithList(1,0,new FishList(new[]{item}));
            Require(FishFilter.Keep(options,item,"fish",true,false,false),"explicit whitelist item kept");
            Require(!FishFilter.Keep(options,npc,"fish",true,false,false),"NPC and item same ID cannot collide");
            Require(FishFilter.Keep(options,npc,"fish",false,false,false) && FishFilter.Keep(options,null,null,true,false,false),"missing sonar and unknown always keep");
            Require(FishFilter.Keep(options.Change(5,2).WithList(2,0,new FishList(new[]{item})).Change(7,1),item,"crate",true,true,false),"special allow overrides an explicit blacklist entry");
            Require(!FishFilter.Keep(options.Change(7,2),item,"crate",true,true,false),"special deny overrides an explicit whitelist entry");
            foreach(int mode in new[]{1,2})foreach(int match in new[]{0,1})
            {
                var empty=new FishingOptions(filterMode:mode,match:match,crates:1,quests:1,npcs:2);
                Require(FishFilter.Keep(empty,item,"crate",true,true,false) && FishFilter.Keep(empty,item,"quest",true,false,true) && !FishFilter.Keep(empty,npc,"npc",true,false,false),"empty active list still honors each explicit special rule, mode="+mode+" match="+match);
                Require(FishFilter.Keep(empty.Change(5,0),npc,"npc",true,false,false) && FishFilter.Keep(empty,npc,"npc",false,false,false),"disabled filter and missing sonar override even explicit special refusal");
            }
            Require(FishFilter.Keep(options.Change(7,1).Change(8,2),npc,"both",true,true,true),"crate special precedes quest and NPC");
            Require(!FishFilter.Keep(options.Change(8,2).Change(9,1),npc,"quest NPC",true,false,true),"quest special precedes NPC allow");
            var old=CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("tr-TR");
                var words=options.Change(6,1).WithList(1,1,new FishList(keywords:new[]{"ışık"}));
                Require(FishFilter.Keep(words,item,"IŞIK balık",true,false,false),"localized current-culture ignore-case matching");
                Require(!FishFilter.Keep(words,item,"InternalNameOnly",true,false,false),"unmatched display name cannot match other metadata");
            }
            finally{CultureInfo.CurrentCulture=old;}
            var defaults=new FishingOptions(filterMode:1);
            Require(FishFilter.Keep(defaults,item,"crate",true,true,false) && FishFilter.Keep(defaults,item,"quest",true,false,true) && !FishFilter.Keep(defaults,npc,"npc",true,false,false),"default special behavior");
        }
        private static void Scopes()
        {
            var items=Enumerable.Range(1,300).Select(x=>new FishKey(FishKind.Item,x)).ToArray();
            var options=new FishingOptions().WithList(1,0,new FishList(items)).WithList(2,1,new FishList(keywords:new[]{"a\"b","空 格"})).SavePreset(1,0).SavePreset(2,1);
            Require(options.List(1,0).Exact.Count==300 && options.List(2,0).Exact.Count==0 && options.List(1,1).Keywords.Count==0,"four scopes independent beyond display cap");
            var cleared=options.WithList(1,0,new FishList());
            Require(options.List(1,0).Exact.Count==300 && cleared.List(2,1).Keywords.Count==2,"immutable clear affects current only");
            var applied=cleared.ApplyPreset(options.Presets[0],1,0);
            Require(applied.List(1,0).Exact.Count==300 && !applied.Auto && applied.FilterMode==0 && applied.Crates==1,"preset only replaces list");
            Reject(()=>options.ApplyPreset(options.Presets[0],2,0));
            Require(options.SavePreset(1,0).Presets.Count==2,"same scoped content replaces stable auto preset");
            Require(options.DeletePreset(1,0,options.Presets[0].Name).Presets.Count==1,"delete exact scoped preset");
            var exclusive=options.Change(1,1).Change(2,1);Require(exclusive.Equipment && !exclusive.Loadout,"equip modes exclusive in committed candidate");
            Require(exclusive.Change(1,1).Loadout && !exclusive.Change(1,1).Equipment,"reverse exclusivity");
            Require(options.Change(3,2).Toggle(3).WithList(2,0,new FishList()).Toggle(3).StoreMode==2,"store last reliable mode survives unrelated edits");
            Require(options.Change(5,2).Toggle(5).Change(6,1).Toggle(5).FilterMode==2,"filter toggle restores remembered non-off mode");
        }
        private static void Reject(Action action){try{action();}catch(ArgumentException){return;}throw new InvalidOperationException("Invalid command accepted.");}
        private static void ContinuousOptions()
        {
            var options=new FishingOptions(auto:true,loadout:true,cut:true,storeMode:2,filterMode:2,match:1,crates:2,quests:0,npcs:1,anglerContinuous:true);
            for(int mode=1;mode<=2;mode++)for(int match=0;match<=1;match++)
            {
                var list=match==0?new FishList(new[]{new FishKey(FishKind.Item,mode)}):new FishList(keywords:new[]{"scope"+mode});
                options=options.WithList(mode,match,list).SavePreset(mode,match);
                Require(options.AnglerContinuous,"list and preset saves preserve continuous turn-ins");
                var preset=options.Presets.Last();
                var applied=options.WithList(mode,match,new FishList()).ApplyPreset(preset,mode,match);
                Require(applied.AnglerContinuous && applied.List(mode,match)==list && applied.DeletePreset(mode,match,preset.Name).AnglerContinuous,"clear/apply/delete preserve continuous turn-ins in every scope");
            }
            for(int feature=0;feature<10;feature++)
                Require(options.Change(feature,0).AnglerContinuous && options.Change(feature,1).AnglerContinuous,"old feature edits preserve continuous turn-ins: "+feature);
            foreach(int feature in Enumerable.Range(0,6))Require(options.Toggle(feature).AnglerContinuous,"old toggles preserve continuous turn-ins");
            Require(!new FishingOptions().AnglerContinuous && options.State(10)==1 && !options.Toggle(10).AnglerContinuous && options.Toggle(10).Toggle(10).AnglerContinuous,"continuous feature defaults off and toggles independently");
            Require(options.Change(10,0).Auto && options.Change(10,0).Loadout && options.Change(10,0).StoreMode==2,"continuous command retains other settings");
            Reject(()=>options.Change(10,2));Reject(()=>options.Change(10,-1));Reject(()=>options.Change(12,0));Reject(()=>options.Change(11,2));Reject(()=>options.Change(11,-1));
            var codec=new FishingCodec();
            Require(codec.Encode(codec.Decode(codec.Encode(options))).SequenceEqual(codec.Encode(options)),"v2 roundtrip retains enabled switch and every scoped list/preset");
            string v2=Encoding.UTF8.GetString(codec.Encode(options.Change(10,0)));
            Require(v2.Contains("\"version\":2") && v2.Contains("\"anglerContinuous\":false"),"writer emits explicit v2 boolean");
            string legacy=v2.Replace("\"version\":2","\"version\":1").Replace(",\"anglerContinuous\":false","");
            var read=codec.Decode(Encoding.UTF8.GetBytes(legacy));
            Require(!read.Chum && !codec.Decode(Encoding.UTF8.GetBytes(v2)).Chum && !new FishingOptions().Chum,
                "legacy v1/v2 and new fishing defaults do not spend chum");
            var chum=options.Toggle(11).WithList(1,0,options.List(1,0)).SavePreset(1,0).Change(10,0).Toggle(0);
            string v3=Encoding.UTF8.GetString(codec.Encode(chum));
            var restored=codec.Decode(Encoding.UTF8.GetBytes(v3));
            Require(restored.State(11)==1 && !restored.Auto && !restored.AnglerContinuous &&
                restored.Presets.Count==chum.Presets.Count && restored.Toggle(11).State(11)==0 &&
                v3.Contains("\"version\":3") && v3.Contains("\"chum\":true"),"chum survives scoped edits, other switches and reload");
            foreach(string invalid in new[]{v3.Replace(",\"chum\":true",""),v3.Replace("\"chum\":true","\"chum\":1"),
                v3.Replace("\"version\":3","\"version\":4"),v3.Replace("\"chum\":true","\"chum\":true,\"chum\":false"),
                v3.Replace("\"version\":3","\"version\":2")})
            {try{codec.Decode(Encoding.UTF8.GetBytes(invalid));throw new InvalidOperationException("Malformed chum settings accepted.");}catch(PreferenceFormatException){}}
            Require(!read.AnglerContinuous && codec.Encode(read).SequenceEqual(codec.Encode(options.Change(10,0))),"strict v1 migration retains all switches, modes, four lists and scoped presets");
            foreach(string invalid in new[]{legacy.Replace("\"version\":1","\"version\":2"),legacy.Replace("\"auto\":true","\"auto\":true,\"anglerContinuous\":false"),
                legacy.Replace("\"auto\":true","\"auto\":true,\"future\":false"),legacy.Replace("\"auto\":true","\"auto\":true,\"auto\":false"),
                v2.Replace("\"anglerContinuous\":false","\"anglerContinuous\":2"),v2.Replace("\"anglerContinuous\":false","\"anglerContinuous\":\"false\""),
                v2.Replace("\"anglerContinuous\":false","\"anglerContinuous\":null"),v2.Replace("\"anglerContinuous\":false","\"anglerContinuous\":false,\"anglerContinuous\":true")})
            {try{codec.Decode(Encoding.UTF8.GetBytes(invalid));throw new InvalidOperationException("Malformed v1/v2 fishing file accepted.");}catch(PreferenceFormatException){}}
        }
        private static void Persistence()
        {
            var codec=new FishingCodec();
            var options=new FishingOptions(storeMode:2,filterMode:2,anglerContinuous:true).WithList(1,0,new FishList(Enumerable.Range(1,6200).Select(i=>new FishKey(FishKind.Item,i))))
                .WithList(2,1,new FishList(keywords:new[]{"鱼\\\"\t名","换\n行","😀"})).SavePreset(2,1).Toggle(3).Toggle(5);
            byte[] bytes=codec.Encode(options);var read=codec.Decode(bytes);
            Require(read.List(1,0).Exact.Count==6200 && read.List(2,1).Keywords.SequenceEqual(new[]{"鱼\\\"\t名","换\n行","😀"}) && read.Presets.Count==1,"full catalog and escaped localized keywords persist beyond 96");
            Require(read.AnglerContinuous && read.Toggle(3).StoreMode==2 && read.Toggle(5).FilterMode==2,"restart retains continuous turn-ins and both non-off modes");
            string json=Encoding.UTF8.GetString(codec.Encode(new FishingOptions()));
            foreach(string invalid in new[]{json.Replace("\"version\":2","\"version\":77"),json.Replace("\"auto\":false","\"auto\":false,\"future\":true"),
                json.Replace("\"auto\":false","\"auto\":false,\"auto\":true"),json.Replace("\"storeMode\":0","\"storeMode\":2"),json.Replace("\"keywords\":[]","\"keywords\":[],\"extra\":0")})
            {try{codec.Decode(Encoding.UTF8.GetBytes(invalid));throw new InvalidOperationException("Unknown/ambiguous fishing file accepted.");}catch(PreferenceFormatException){}}
            string directory=Path.Combine(Path.GetTempPath(),"JueMingR-fishing-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
            try
            {
                string path=Path.Combine(directory,"fishing.json");
                using(var settings=new FishingSettings(new AtomicFileDocument(path,FishingCodec.MaximumBytes)))
                {
                    Until(()=>{settings.Poll();return settings.Loaded;});Require(settings.Ready && !settings.Value.Auto && !settings.Value.AnglerContinuous && !File.Exists(path),"missing file defaults off without writing defaults");
                    Require(settings.Set(options) && settings.Busy && settings.Requested.AnglerContinuous && !settings.Value.AnglerContinuous && settings.Value.List(1,0).Exact.Count==0,"accepted save does not publish before receipt");
                    Require(!settings.Set(new FishingOptions()),"one consistency command at a time");
                    Until(()=>{settings.Poll();return !settings.Busy;});Require(settings.CompletionSucceeded && settings.CompletedCommandId==settings.AcceptedCommandId && settings.Value.AnglerContinuous && settings.Value.List(1,0).Exact.Count==6200,"matching reliable save publishes whole list and continuous turn-ins");
                }
                using(var settings=new FishingSettings(new AtomicFileDocument(path,FishingCodec.MaximumBytes)))
                {Until(()=>{settings.Poll();return settings.Loaded;});Require(settings.Value.AnglerContinuous && settings.Value.List(1,0).Exact.Count==6200,"actual file restart roundtrip");}
                string legacy=Encoding.UTF8.GetString(codec.Encode(options.Change(10,0))).Replace("\"version\":2","\"version\":1").Replace(",\"anglerContinuous\":false","");
                File.WriteAllText(path,legacy,new UTF8Encoding(false));
                byte[] original=File.ReadAllBytes(path);
                using(var settings=new FishingSettings(new AtomicFileDocument(path,FishingCodec.MaximumBytes)))
                {
                    Until(()=>{settings.Poll();return settings.Loaded;});
                    Require(settings.Ready && !settings.Value.AnglerContinuous && settings.Value.List(1,0).Exact.Count==6200 && File.ReadAllBytes(path).SequenceEqual(original),"loading valid v1 is read-only with new switch off");
                    Require(settings.Set(settings.Value.Change(10,1)),"first real legacy edit accepted");
                    Until(()=>{settings.Poll();return !settings.Busy;});
                    Require(settings.CompletionSucceeded && settings.Value.AnglerContinuous && Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains("\"version\":2") && File.ReadAllBytes(path+".bak").SequenceEqual(original),"real save upgrades to v2 and preserves v1 backup");
                }
                string saved=File.ReadAllText(path);
                foreach(string invalid in new[]{saved.Replace("\"version\":2","\"version\":77"),saved.Replace(",\"anglerContinuous\":true",""),
                    saved.Replace("\"anglerContinuous\":true","\"anglerContinuous\":2"),saved.Replace("\"anglerContinuous\":true","\"anglerContinuous\":true,\"future\":false")})
                {
                    File.WriteAllText(path,invalid,new UTF8Encoding(false));
                    byte[] protectedBytes=File.ReadAllBytes(path);
                    using(var settings=new FishingSettings(new AtomicFileDocument(path,FishingCodec.MaximumBytes)))
                    {Until(()=>{settings.Poll();return settings.Loaded;});Require(settings.Protected && !settings.Set(options) && File.ReadAllBytes(path).SequenceEqual(protectedBytes),"future, incomplete, mistyped or unknown v2 file protected without rewriting");}
                }
                Recovery(Path.Combine(directory,"recover.json"));
                foreach(bool unknown in new[]{false,true})using(var settings=new FishingSettings(new FailingStorage(unknown)))
                {
                    Until(()=>{settings.Poll();return settings.Loaded;});Require(settings.Set(options),"failure candidate accepted");
                    Until(()=>{settings.Poll();return !settings.Busy;});
                    Require(!settings.CompletionSucceeded && !settings.Value.AnglerContinuous && settings.Requested==null && settings.Value.List(1,0).Exact.Count==0 && settings.Protected==unknown && settings.Message!=null,"failed or unknown receipt never publishes candidate");
                    Require(!unknown || settings.Message.Contains("无法确认") && !settings.Reload(),"unknown outcome cannot offer reload or replay");
                    Require(settings.Set(options)!=unknown,"only known not-committed failure permits explicit retry");
                }
                foreach(bool unknown in new[]{false,true})using(var settings=new FishingSettings(new FailingStorage(unknown,options)))
                {
                    Until(()=>{settings.Poll();return settings.Loaded;});Require(settings.Value.AnglerContinuous && settings.Set(options.Change(10,0)),"disable accepted from saved enabled value");
                    Require(settings.Value.AnglerContinuous && !settings.Requested.AnglerContinuous,"pending disable retains reliable value");
                    Until(()=>{settings.Poll();return !settings.Busy;});
                    Require(!settings.CompletionSucceeded && settings.Value.AnglerContinuous && settings.Protected==unknown,"failed disable preserves reliably saved enabled value");
                }
            }
            finally
            {
                string full=Path.GetFullPath(directory),temp=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
                if(!full.StartsWith(temp,StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(full).StartsWith("JueMingR-fishing-",StringComparison.Ordinal))throw new InvalidOperationException("Unsafe cleanup");
                Directory.Delete(full,true);
            }
        }
        private static void Recovery(string path)
        {
            var codec=new FishingCodec();
            var original=codec.Encode(new FishingOptions());
            File.WriteAllBytes(path,original);
            Func<IPreferenceStorage> open=()=>new AtomicFileDocument(path,FishingCodec.MaximumBytes,false,true,true);
            Func<FishingSettings> create=()=>new FishingSettings(new AtomicFileDocument(path,FishingCodec.MaximumBytes,false,true,false),open);
            Action<FishingSettings> drain=s=>Until(()=>{s.Poll();return s.Loaded && !s.Busy;});
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
            using (var writeOnly = new AtomicFileDocument(path, FishingCodec.MaximumBytes, true, classifyWriteIo:true))
                Require(writeOnly.Read().Error == "document-read-io-failure", "write-only diagnostics keep their existing read contract");
            foreach (string target in new[] { path + ".lock", path })
            using(var lease=File.Open(target,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None))
            using(var settings=create())
            {
                drain(settings);
                Require(!settings.Ready && settings.Message.Contains("读取") && settings.Message.Contains("占用"),"exclusive access blocks initial read of " + Path.GetFileName(target));
                int notices=0;
                for(int i=0;i<120;i++){settings.Poll();settings.TakeFeedback(_=>notices++);}
                Require(notices==1 && settings.CanReload,"idle failure reports once without automatic retry");
                lease.Dispose();
                Require(settings.Reload() && !settings.Reload(),"one manual reread with an idle lock file");
                drain(settings);
                Require(settings.Ready && !settings.Value.Auto && settings.Message==null && File.ReadAllBytes(path).SequenceEqual(original),
                    "new worker reacquired lease and read old bytes");
                if (target != path) continue;
                using(File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None))
                {
                    Require(settings.Set(settings.Value.Change(0,1)),"save when primary is busy");drain(settings);
                    Require(settings.CanReload && settings.Message.Contains("未保存") && settings.Message.Contains("占用") &&
                        !settings.Value.Auto && !File.Exists(path+".tmp"),"precommit busy is distinct from read failure");
                }
                Require(settings.Reload(),"explicit reload");drain(settings);
                Require(settings.Ready && !settings.Value.Auto && File.ReadAllBytes(path).SequenceEqual(original),"read does not replay toggle");
                Require(settings.Set(settings.Value.Change(0,1)),"fresh manual change");drain(settings);
                Require(settings.Ready && settings.Value.Auto,"actual reliable save after reacquisition");
            }
            using(var settings=create())
            {
                drain(settings);Require(settings.Value.Auto,"restart sees confirmed value");
                using(File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None))
                {Require(settings.Set(settings.Value.Change(0,0)),"busy before external change");drain(settings);}
                File.WriteAllBytes(path,original);
                Require(settings.Reload(),"recheck file");drain(settings);
                Require(!settings.Ready && settings.Value.Auto && !settings.Reload() && settings.Message.Contains("外部") &&
                    File.ReadAllBytes(path).SequenceEqual(original),"replacement cannot impersonate an accepted revision");
            }
            File.WriteAllText(path+".tmp","candidate");
            using(var settings=create())
            {
                drain(settings);Require(settings.Ready && settings.Set(settings.Value.Change(0,1)),"existing temporary blocks write, not ordinary startup");
                drain(settings);Require(settings.Protected && !settings.Reload() && settings.Message.Contains("临时文件") &&
                    File.ReadAllText(path+".tmp")=="candidate" && File.ReadAllBytes(path).SequenceEqual(original),"preserve unknown scratch and primary");
            }
            File.WriteAllText(path,"{");
            using(var settings=create())
            {drain(settings);Require(settings.Protected && settings.Message.Contains("格式") && !settings.Reload() && File.ReadAllText(path)=="{","bad format remains protected");}
        }
        private sealed class FailingStorage : IPreferenceStorage
        {
            private readonly bool unknown;
            private readonly byte[] initial;
            internal FailingStorage(bool unknown,FishingOptions initial=null){this.unknown=unknown;this.initial=initial==null?null:new FishingCodec().Encode(initial);}
            public PreferenceReadResult Read(){return new PreferenceReadResult(initial==null?PreferenceReadStatus.Missing:PreferenceReadStatus.Loaded,initial,initial==null?"missing":"initial",null);}
            public PreferenceWriteResult Write(string expectedIdentity,byte[] bytes)
            {return new PreferenceWriteResult(PreferenceWriteStatus.IoFailure,null,"injected before commit / unconfirmed",unknown,unknown);}
            public void Dispose(){}
        }
        private static void Until(Func<bool> done){for(int i=0;i<5000;i++){if(done())return;Thread.Sleep(1);}throw new TimeoutException("Fishing settings fixture");}
        private static void Require(bool value,string why){if(!value)throw new InvalidOperationException(why);}
    }
}
