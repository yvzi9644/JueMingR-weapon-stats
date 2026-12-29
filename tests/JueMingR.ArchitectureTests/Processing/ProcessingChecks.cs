using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using JueMingR.Features.Processing;
using JueMingR.Infrastructure.Storage;
using JueMingR.Platform.Items;
using JueMingR.Platform.Settings;

namespace JueMingR.ArchitectureTests
{
    internal static class ProcessingChecks
    {
        internal static void Check(List<string> failures)
        {
            try{Storage();Ownership();}catch(Exception error){failures.Add("Processing: "+error);}
        }
        private static void Storage()
        {
            string root=Path.Combine(Path.GetTempPath(),"JueMingR-processing-settings-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
            try
            {
                ReopenExtraction(root);
                for(int domain=0;domain<3;domain++)
                {
                    string path=Path.Combine(root,domain+".json");string[] names=domain==2?Enumerable.Range(0,256).Select(i=>"完整词缀，含逗号 "+i).ToArray():new string[0];
                    using(var s=new ProcessingSettings(new AtomicFileDocument(path,65536),domain))
                    {
                        Until(()=>{s.Poll();return s.Loaded;});Require(s.Ready && !s.Value.Enabled && s.Value.Names.Count==0,"independent missing domain starts off/empty");
                        Require(s.Set(new ProcessingOptions(true,names)) && !s.Ready && s.Busy,"submission immediately revokes consumption readiness");Until(()=>{s.Poll();return !s.Busy;});Require(s.Ready && s.Value.Enabled,"committed preference publishes");
                        long revision=s.Revision;byte[] bytes=File.ReadAllBytes(path);for(int i=0;i<10000;i++)s.Poll();Require(s.Revision==revision && bytes.SequenceEqual(File.ReadAllBytes(path)),"stable poll does not mutate document or revision");
                    }
                    using(var s=new ProcessingSettings(new AtomicFileDocument(path,65536),domain))
                    {Until(()=>{s.Poll();return s.Loaded;});Require(s.Ready && s.Value.Enabled && s.Value.Names.SequenceEqual(names),"reload preserves full Unicode list identities, not comma splitting");}
                    var original=File.ReadAllBytes(path);string invalid=Encoding.UTF8.GetString(original).Replace("\"version\":"+(domain==0?"1":"2"),"\"version\":99");File.WriteAllText(path,invalid,new UTF8Encoding(false));
                    using(var s=new ProcessingSettings(new AtomicFileDocument(path,65536),domain))
                    {Until(()=>{s.Poll();return s.Loaded;});Require(!s.Ready && s.Protected && !s.Set(new ProcessingOptions(true)),"future domain stays protected, not silently reset");Require(File.ReadAllText(path)==invalid,"protected original stays unchanged");}
                }
                Extraction(root);
                var legacy=Path.Combine(root,"legacy.json");
                var source=Encoding.UTF8.GetBytes("{\"format\":\"JueMingR.Reforge\",\"version\":1,\"enabled\":true,\"names\":[\"虚弱\",\"旧名\"]}\n");
                File.WriteAllBytes(legacy,source);
                var file=new AtomicFileDocument(legacy,65536,true,".schema1-original");
                using(var s=new ProcessingSettings(file,2,file.RetainLoadedSource))
                {
                    Until(()=>{s.Poll();return s.Loaded;});
                    Require(s.Ready && s.Value.Names.SequenceEqual(new[]{"虚弱","旧名"}) && source.SequenceEqual(File.ReadAllBytes(legacy)) && !File.Exists(legacy+".schema1-original"),"v1 is read-only before the first edit");
                    Require(s.Set(new ProcessingOptions(true,new[]{"旧名"},new[]{56,93})) && s.Select(new ProcessingOptions(true,new[]{"旧名"},new[]{93})),"edits while saving are accepted");
                    Until(()=>{s.Poll();return !s.Busy;});
                    Require(s.Ready && s.Value.Prefixes.SequenceEqual(new[]{93}) && source.SequenceEqual(File.ReadAllBytes(legacy+".schema1-original")),"coalesced v2 writes preserve original v1 bytes separately from bak");
                }
                using(var s=new ProcessingSettings(new AtomicFileDocument(legacy,65536,true,".schema1-original"),2))
                {Until(()=>{s.Poll();return s.Loaded;});Require(s.Ready && s.Value.Prefixes.SequenceEqual(new[]{93}) && s.Value.Names.Single()=="旧名","restart keeps disambiguated IDs and unknown name");}
                using(var s=new ProcessingSettings(new UnconfirmedStorage(),2))
                {Until(()=>{s.Poll();return s.Loaded;});Require(s.Set(new ProcessingOptions(true,new[]{"完整目标"})),"isolated storage fault submit");Until(()=>{s.Poll();return !s.Busy;});Require(s.Protected && !s.Ready && !s.Set(new ProcessingOptions()),"unknown replace cannot become safe via another toggle");}
            }
            finally
            {
                string full=Path.GetFullPath(root),temp=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
                if(!full.StartsWith(temp,StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(full).StartsWith("JueMingR-processing-settings-",StringComparison.Ordinal))throw new InvalidOperationException("unsafe isolated fixture cleanup");
                Directory.Delete(full,true);
            }
        }
        private static void Extraction(string root)
        {
            var groups=new[]{new[]{424},new[]{1103},new[]{3347},new[]{2337,2338,2339},new[]{4354,4377,4378,4389,5127,5128},new[]{5395},new[]{1124},new[]{4090},new[]{173}};
            for(int i=0;i<groups.Length;i++)
            {
                var single=new ProcessingOptions(true,materials:1<<i);
                for(int j=0;j<groups.Length;j++)foreach(int type in groups[j])
                    Require(single.AllowsExtraction(type)==(i==j),"one independently selected material group "+i+" input "+type);
                Require(!single.AllowsExtraction(753) && !single.AllowsExtraction(11),"no pet seaweed or chlorophyte exchange");
            }
            string path=Path.Combine(root,"old-extraction.json");
            const string original="{\"format\":\"JueMingR.Extraction\",\"version\":1,\"enabled\":true}";
            File.WriteAllText(path,original,new UTF8Encoding(false));
            var file=new AtomicFileDocument(path,65536,true,".schema1-original");
            using(var s=new ProcessingSettings(file,1,file.RetainLoadedSource))
            {
                Until(()=>{s.Poll();return s.Loaded;});
                Require(s.Ready && s.Value.Enabled && s.Value.Materials==255 && File.ReadAllText(path)==original && !File.Exists(path+".schema1-original"),"v1 enabled preserved in memory, only obsidian off");
                Require(s.Set(new ProcessingOptions(true,materials:0)) && !s.Ready,"pending selection revokes consumption");
                Until(()=>{s.Poll();return !s.Busy;});
                Require(s.Ready && File.ReadAllText(path+".schema1-original")==original,"v1 protected on first change");
            }
            using(var s=new ProcessingSettings(new AtomicFileDocument(path,65536),1))
            {
                Until(()=>{s.Poll();return s.Loaded;});
                Require(s.Ready && s.Value.Enabled && s.Value.Materials==0,"all unchecked survives restart");
            }
            foreach(var field in new[]{"",",\"materials\":-1",",\"materials\":512",",\"materials\":true",",\"materials\":1,\"materials\":2"})
            {
                var invalid=original.Replace("\"version\":1","\"version\":2").Replace("}",field+"}");
                File.WriteAllText(path,invalid,new UTF8Encoding(false));
                using(var s=new ProcessingSettings(new AtomicFileDocument(path,65536),1))
                {
                    Until(()=>{s.Poll();return s.Loaded;});
                    Require(!s.Ready && s.Protected && File.ReadAllText(path)==invalid,"invalid v2 cannot silently grant permission");
                }
            }
        }
        private static void ReopenExtraction(string root)
        {
            foreach (int version in new[] { 1, 2 })
            {
                string path = Path.Combine(root, "extract-" + version + ".json");
                byte[] original = Encoding.UTF8.GetBytes("{\"format\":\"JueMingR.Extraction\",\"version\":" + version +
                    ",\"enabled\":true" + (version == 1 ? "" : ",\"materials\":1") + "}");
                File.WriteAllBytes(path, original);
                var first = new AtomicFileDocument(path, 65536, true, ".schema1-original");
                using (var held = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                using (var owner = new ProcessingSettings(first, 1, first.RetainLoadedSource,
                    () => new AtomicFileDocument(path, 65536, true, ".schema1-original", requireClearTemporary: true),
                    file => ((AtomicFileDocument)file).RetainLoadedSource()))
                {
                    Until(() => { owner.Poll(); return owner.Loaded; });
                    Require(!owner.Ready && owner.CanReload, "extraction initially protected");
                    held.Dispose();
                    Require(owner.Reload(), "extraction page retries the same domain");
                    Until(() => { owner.Poll(); return owner.Loaded; });
                    int mask = version == 1 ? ProcessingOptions.DefaultMaterials : 1;
                    Require(owner.Ready && owner.Value.Enabled && owner.Value.Materials == mask &&
                        original.SequenceEqual(File.ReadAllBytes(path)), "extraction schema and material mask survive read-only recovery");
                    Require(owner.Set(new ProcessingOptions(false, materials: mask)), "fresh extraction edit accepted");
                    Until(() => { owner.Poll(); return !owner.Busy; });
                    Require(owner.CompletionSucceeded && !owner.Value.Enabled && owner.Value.Materials == mask, "fresh extraction edit confirmed");
                    Require(version == 1 ? original.SequenceEqual(File.ReadAllBytes(path + ".schema1-original")) :
                        !File.Exists(path + ".schema1-original"), "reopened storage retains only the exact legacy source");
                }
            }
        }
        private static void Ownership()
        {
            var o=new ItemOperationOwnership();o.SetSession(1);var slots=new ulong[5];slots[0]=1UL<<12;slots[4]=1UL<<3;
            Require(o.TryBeginProcessing(1,slots,10),"bag and actual void-key resources acquired");
            Require(!o.TryBeginSale(1) && !o.TryBeginUse(1,12,11) && o.TryBeginUse(1,13,12),"sale/exact source conflicts but adjacent quick source can proceed");
            o.EndUse(1,12);o.EndProcessing(1,slots,99);Require(o.IsProtected(4,3),"wrong token cannot clear key lease");
            o.EndProcessing(1,slots,10);Require(!o.IsProtected(0,12) && !o.IsProtected(4,3) && o.TryBeginSale(1),"finished bag operation releases both accounts for subsequent trades");
            o.SetSession(2);Require(o.ProtectedSlots==0 && !o.IsProtected(4,3),"new owner generation ends prior resource domain");
        }
        private static void Until(Func<bool> done){for(int i=0;i<5000;i++){if(done())return;Thread.Sleep(1);}throw new TimeoutException("processing worker fixture");}
        private static void Require(bool condition,string why){if(!condition)throw new InvalidOperationException(why);}
        private sealed class UnconfirmedStorage : IPreferenceStorage
        {
            public PreferenceReadResult Read(){return new PreferenceReadResult(PreferenceReadStatus.Missing,null,null,null);}
            public PreferenceWriteResult Write(string identity,byte[] contents){return new PreferenceWriteResult(PreferenceWriteStatus.IoFailure,null,"isolated-post-replace",true,true);}
            public void Dispose(){}
        }
    }
}
