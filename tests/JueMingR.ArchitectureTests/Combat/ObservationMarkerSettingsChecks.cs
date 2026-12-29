using System;
using System.IO;
using JueMingR.Infrastructure.Storage;
using System.Linq;
using System.Text;
using System.Threading;
using JueMingR.Features.Combat;
using JueMingR.Platform.Settings;

namespace JueMingR.ArchitectureTests
{
    internal static class ObservationMarkerSettingsChecks
    {
        internal static void Run()
        {
            const string legacy="{\"format\":\"JueMingR.CombatObservation\",\"version\":1,\"collision\":true,\"path\":true,\"clearLine\":true,\"mouseCenter\":true,\"dummy\":true,\"radius\":42}";
            Reopen(Encoding.UTF8.GetBytes(legacy));
            var storage=new Storage{Bytes=Encoding.UTF8.GetBytes(legacy)};
            using(var settings=new ObservationSettings(storage))
            {
                Until(()=>{settings.Poll();return settings.Loaded;});Require(settings.Ready && !settings.Value.Marker && settings.Value.Collision && settings.Value.Path && settings.Value.ClearLine && settings.Value.MouseCenter && settings.Value.Dummy && settings.Value.Radius==42,"Old legal document preserves every field and missing marker defaults OFF.");
                Require(!settings.Value.Aim,"Missing aim in the original version-one document defaults OFF.");
                var next=settings.Value.Toggle(5).Toggle(6).WithRadius(17).Toggle(0);Require(next.Aim && next.Marker && !next.Collision && next.Path && !settings.Value.Marker,"Immutable copies retain aim, marker and other committed values.");
                storage.Block=true;Require(settings.Set(next),"Aim/marker save is accepted through existing document worker.");Require(settings.Busy && !settings.Value.Aim && !settings.Value.Marker && !settings.Set(next.Toggle(6)),"Busy does not mutate committed aim/marker or admit another writer.");storage.Release.Set();Until(()=>{settings.Poll();return !settings.Busy;});Require(settings.CompletionSucceeded && settings.Value.Aim && settings.Value.Marker,"Successful save commits aim and marker.");
            }
            using(var read=new ObservationSettings(storage)){Until(()=>{read.Poll();return read.Loaded;});Require(read.Ready && read.Value.Aim && read.Value.Marker && !read.Value.Collision && read.Value.Path && read.Value.Radius==17,"Saved aim/marker and preserved fields survive a new settings owner.");}
            foreach(string suffix in new[]{",\"marker\":true,\"marker\":false",",\"unknown\":1",",\"marker\":\"true\"",",\"marker\":{}",",\"aim\":true,\"aim\":false",",\"aim\":\"true\""})
            {
                var bytes=Encoding.UTF8.GetBytes(legacy.Substring(0,legacy.Length-1)+suffix+"}");var invalid=new Storage{Bytes=bytes};using(var settings=new ObservationSettings(invalid)){Until(()=>{settings.Poll();return settings.Loaded;});Require(settings.Protected && !settings.Ready && !settings.Set(new ObservationOptions(marker:true)) && invalid.Writes==0 && invalid.Bytes.SequenceEqual(bytes),"Duplicate/unknown/wrong-type document is protected byte-for-byte.");}
            }
            var failed=new Storage{Bytes=(byte[])storage.Bytes.Clone(),Fail=true};using(var settings=new ObservationSettings(failed)){Until(()=>{settings.Poll();return settings.Ready;});var bytes=(byte[])failed.Bytes.Clone();Require(settings.Set(settings.Value.Toggle(5).Toggle(6)),"Failed write is accepted before its actual result.");Until(()=>{settings.Poll();return !settings.Busy;});Require(!settings.CompletionSucceeded && settings.Value.Aim && settings.Value.Marker && settings.Message!=null && failed.Bytes.SequenceEqual(bytes),"Failed aim/marker save keeps committed values, original bytes and existing feedback semantics.");}
        }
        private static void Reopen(byte[] original)
        {
            string root = Path.Combine(Path.GetTempPath(), "JMR-obs-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            string path = Path.Combine(root, "settings.json");
            int opens = 0;
            Func<IPreferenceStorage> reopen = () => { opens++; return new AtomicFileDocument(path, 65536, false, true, true); };
            try
            {
                File.WriteAllBytes(path, original);
                using (var held = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                using (var owner = new ObservationSettings(new AtomicFileDocument(path, 65536, false, true, false), reopen))
                {
                    Until(() => { owner.Poll(); return owner.Loaded; });
                    Require(!owner.CanRun && owner.CanReload && owner.Message.Contains("战斗页"), "busy first read exposes an actionable page reopen");
                    held.Dispose();
                    for (int i = 0; i < 40; i++) owner.Poll();
                    Require(opens == 0 && owner.Reload() && !owner.Reload(), "no implicit retry or duplicate opening");
                    Until(() => { owner.Poll(); return owner.Loaded; });
                    Require(opens == 1 && owner.Ready && owner.Value.Collision && owner.Value.Path &&
                        original.SequenceEqual(File.ReadAllBytes(path)) && owner.AcceptedCommandId == 0, "reopen restores both consumers with no write");
                    using (var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    {
                        Require(owner.Set(owner.Value.Toggle(0)) && owner.Busy && owner.CanRun && owner.Value.Collision, "pending save keeps the last confirmed consumer");
                        Until(() => { owner.Poll(); return !owner.Busy; });
                        Require(owner.CanReload && !owner.CanRun && !owner.CompletionSucceeded && owner.CompletedCommandId == 1, "known precommit failure is recoverable");
                    }
                    Require(owner.Reload(), "explicit reload accepted after release");
                    Until(() => { owner.Poll(); return owner.Loaded; });
                    Require(owner.Ready && owner.Value.Collision && original.SequenceEqual(File.ReadAllBytes(path)), "reload never repeats the failed toggle");
                    Require(owner.Set(owner.Value.Toggle(0)), "new manual toggle admitted");
                    Until(() => { owner.Poll(); return !owner.Busy; });
                    Require(owner.CompletionSucceeded && owner.CompletedCommandId == 2 && !owner.Value.Collision, "new command confirms exactly once");
                }
                using (var owner = new ObservationSettings(new AtomicFileDocument(path, 65536, false, true, false), reopen))
                {
                    Until(() => { owner.Poll(); return owner.Loaded; });
                    Require(owner.CanRun && !owner.Value.Collision && owner.Value.Path, "fresh instance reads saved off and untouched path");
                    using (var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    {
                        Require(owner.Set(owner.Value.Toggle(1)), "second conflict fixture accepted");
                        Until(() => { owner.Poll(); return !owner.Busy; });
                        Require(owner.Reload(), "retry while still locked");
                        Until(() => { owner.Poll(); return owner.Loaded; });
                        Require(!owner.CanRun && owner.CanReload, "failed reload retains the prior identity");
                    }
                    File.WriteAllBytes(path, original);
                    Require(owner.Reload(), "external replacement rechecked");
                    Until(() => { owner.Poll(); return owner.Loaded; });
                    Require(!owner.CanRun && !owner.CanReload && owner.Protected && !owner.Value.Collision &&
                        original.SequenceEqual(File.ReadAllBytes(path)), "replacement never becomes the accepted baseline");
                }
            }
            finally { Directory.Delete(root, true); }
        }
        private sealed class Storage : IPreferenceStorage
        {
            internal byte[] Bytes;internal int Writes;internal bool Block,Fail;internal readonly ManualResetEventSlim Release=new ManualResetEventSlim(false);
            public PreferenceReadResult Read(){return new PreferenceReadResult(Bytes==null?PreferenceReadStatus.Missing:PreferenceReadStatus.Loaded,Bytes,"fixture",null);}
            public PreferenceWriteResult Write(string identity,byte[] bytes){Writes++;if(Block)Release.Wait(3000);if(Fail)return new PreferenceWriteResult(PreferenceWriteStatus.IoFailure,null,"fixture-write");Bytes=(byte[])bytes.Clone();return new PreferenceWriteResult(PreferenceWriteStatus.Saved,"fixture",null);}
            public void Dispose(){}
        }
        private static void Until(Func<bool> test){Require(SpinWait.SpinUntil(test,3000),"Settings worker reached its actual bounded completion.");}
        private static void Require(bool value,string text){if(!value)throw new InvalidOperationException(text);}
    }
}
