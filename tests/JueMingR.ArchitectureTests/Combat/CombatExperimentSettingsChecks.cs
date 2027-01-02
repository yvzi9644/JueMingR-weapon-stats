using System;
using System.Linq;
using System.Text;
using JueMingR.Features.Combat;
namespace JueMingR.ArchitectureTests
{
    internal static class CombatExperimentSettingsChecks
    {
        internal static void Run()
        {
            SocialEquipment();
            var storage=new HotkeyCoreChecks.MemoryStorage();
            using(var settings=new CombatExperimentSettings(storage))
            {
                Wait(settings,()=>settings.Ready);
                Require(settings.Value.EnabledMask==0 && storage.Bytes==null,"Missing experiment document is all off without a write");
                storage.Block.Reset();Require(settings.Set(settings.Value.WithEnabled(0,true)),"Accept explicit lock preference");
                Require(settings.Busy && settings.CanRun && settings.Value.EnabledMask==0,"Pending save does not publish an optimistic switch");
                storage.Block.Set();Wait(settings,()=>!settings.Busy);
                Require(settings.CompletionSucceeded && settings.Value.EnabledMask==1,"Reliable saved mask publishes exactly its accepted value");
                storage.Fail=true;Require(settings.Set(settings.Value.WithEnabled(2,true)),"Accept candidate for controlled failure");Wait(settings,()=>!settings.Busy);
                Require(!settings.CompletionSucceeded && settings.Value.EnabledMask==1 && !settings.CanRun && settings.Message!=null,"Failure retains committed preference and pauses this domain");
            }
            foreach(string field in new[]{"8","-1","true","1.0"})
            {
                var bad=new HotkeyCoreChecks.MemoryStorage{Bytes=Encoding.UTF8.GetBytes("{\"format\":\"JueMingR.CombatExperiments\",\"version\":1,\"enabledMask\":"+field+"}")};
                using(var settings=new CombatExperimentSettings(bad)){Wait(settings,()=>settings.Loaded);Require(settings.Protected && settings.Value.EnabledMask==0 && !settings.CanRun,"Invalid experiment document stays protected");}
            }
            var unknown=new HotkeyCoreChecks.MemoryStorage{Unknown=true,Fail=true};
            using(var settings=new CombatExperimentSettings(unknown))
            {Wait(settings,()=>settings.Ready);settings.Set(new CombatExperimentOptions(7));Wait(settings,()=>!settings.Busy);Require(settings.Protected && !settings.CanRun && settings.Value.EnabledMask==0,"Unknown commit cannot publish or retry");}
        }
        private static void SocialEquipment()
        {
            var storage=new HotkeyCoreChecks.MemoryStorage();
            using(var settings=new SocialEquipmentSettings(storage))
            {
                Wait(settings,()=>settings.Ready);
                var empty=settings.Value;
                Require(!empty.Accessories && !empty.Armor && !empty.Loadouts && storage.Bytes==null,"Missing social equipment file stays absent and off");
                storage.Block.Reset();
                Require(settings.Set(empty.WithEnabled(0,true)) && settings.Value==empty && settings.Busy,"Pending enable must not publish");
                storage.Block.Set();Wait(settings,()=>settings.Ready);
                Require(settings.Value.Accessories && settings.CompletionSucceeded &&
                    Encoding.UTF8.GetString(storage.Bytes)=="{\"format\":\"JueMingR.SocialEquipment\",\"version\":1,\"enabled\":true}\n",
                    "Committed accessory switch retains the previous v1 representation");
            }
            var copy=new HotkeyCoreChecks.MemoryStorage{Bytes=storage.Bytes};
            using(var settings=new SocialEquipmentSettings(copy))
            {
                Wait(settings,()=>settings.Ready);
                Require(settings.Value.Accessories && !settings.Value.Armor && !settings.Value.Loadouts && copy.Bytes==storage.Bytes,
                    "Old v1 restores only the existing accessory switch without a startup write");
                copy.Fail=true;
                Require(settings.Set(settings.Value.WithEnabled(0,false)),"Submit disable for failure injection");
                Wait(settings,()=>!settings.Busy);
                Require(!settings.CanRun && settings.Value.Accessories && !settings.CompletionSucceeded && copy.Bytes==storage.Bytes,
                    "Failure before replacement retains the document and preference but suspends equipment");
            }
            var documents=new byte[8][];
            for(int mask=0;mask<8;mask++)
            {
                var sink=new HotkeyCoreChecks.MemoryStorage();
                using(var settings=new SocialEquipmentSettings(sink))
                {
                    Wait(settings,()=>settings.Ready);
                    var next=settings.Value;
                    for(int i=0;i<3;i++)next=next.WithEnabled(i,(mask&(1<<i))!=0);
                    Require(settings.Set(next),"Accept equipment combination "+mask);
                    Wait(settings,()=>settings.Ready);
                    Require(settings.CompletionSucceeded,"Commit equipment combination "+mask);
                    documents[mask]=sink.Bytes;
                }
            }
            for(int mask=0;mask<8;mask++)
            {
                // Unknown simulates a replacement that already happened before
                // confirmation failed. Only the in-memory value stays at mask.
                var reader=new HotkeyCoreChecks.MemoryStorage{Bytes=documents[mask],Fail=true,Unknown=true};
                using(var settings=new SocialEquipmentSettings(reader))
                {
                    Wait(settings,()=>settings.Ready);
                    var prior=settings.Value;
                    Require(prior.Accessories==((mask&1)!=0) && prior.Armor==((mask&2)!=0) && prior.Loadouts==((mask&4)!=0),
                        "Every independent combination survives a new settings owner "+mask);
                    Require(settings.Set(prior.WithEnabled(2,!prior.Loadouts)) && settings.CanRun && settings.Value==prior,
                        "Pending loadout change keeps the old committed flags");
                    Wait(settings,()=>!settings.Busy);
                    Require(reader.Bytes.SequenceEqual(documents[mask ^ 4]),
                        "The storage replacement contains exactly the toggled loadout preference for mask "+mask);
                    Require(settings.Protected && !settings.CanRun && !settings.CompletionSucceeded && settings.Value==prior &&
                        settings.CompletedCommandId==settings.AcceptedCommandId && !settings.Set(prior),
                        "Unconfirmed write suspends all three flags without publishing or retrying the edit for mask "+mask);
                }
            }
            foreach(string doc in new[]{
                "{\"format\":\"JueMingR.CombatExperiments\",\"version\":1,\"enabledMask\":7}",
                "{\"format\":\"JueMingR.SocialEquipment\",\"version\":1,\"enabled\":1}",
                "{\"format\":\"JueMingR.SocialEquipment\",\"version\":2,\"enabled\":true}",
                "{\"format\":\"JueMingR.SocialEquipment\",\"version\":1,\"armor\":true}",
                "{\"format\":\"JueMingR.SocialEquipment\",\"version\":1,\"enabled\":true,\"armor\":1}",
                "{\"format\":\"JueMingR.SocialEquipment\",\"version\":1,\"enabled\":true,\"loadouts\":\"true\"}",
                "{\"format\":\"JueMingR.SocialEquipment\",\"version\":1,\"enabled\":false,\"armor\":true,\"armor\":false}",
                "{\"format\":\"JueMingR.SocialEquipment\",\"version\":1,\"enabled\":true,\"extra\":true}"})
            using(var settings=new SocialEquipmentSettings(new HotkeyCoreChecks.MemoryStorage{Bytes=Encoding.UTF8.GetBytes(doc)}))
            {
                Wait(settings,()=>settings.Loaded);
                Require(settings.Protected && !settings.CanRun && !settings.Set(new SocialEquipmentOptions(true)),"Bad or unrelated documents cannot enable or be overwritten");
            }
        }
        private static void Wait<T>(HiddenCombatSettings<T> settings,Func<bool> done)
        {var time=System.Diagnostics.Stopwatch.StartNew();while(!done() && time.ElapsedMilliseconds<5000){settings.Poll();System.Threading.Thread.Sleep(1);}Require(done(),"Controlled experiment worker completed");}
        private static void Require(bool value,string message){if(!value)throw new InvalidOperationException(message);}
    }
}
