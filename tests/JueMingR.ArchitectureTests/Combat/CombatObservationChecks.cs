using System;
using System.Reflection;
using System.Text;
using System.Threading;
using JueMingR.Features.Combat;

namespace JueMingR.ArchitectureTests
{
    internal static class CombatObservationChecks
    {
        internal static void Run()
        {
            var assembly=typeof(JueMingR.Features.Combat.CombatOptions).Assembly;
            var type=assembly.GetType("JueMingR.Features.Combat.ObservationOptions");
            Require(type!=null,"first-batch observation preferences must exist independently of combat attack switches");
            object value=Activator.CreateInstance(type,new object[]{false,false,false,false,false,25});
            Require(!(bool)type.GetProperty("Collision").GetValue(value) && !(bool)type.GetProperty("Path").GetValue(value),"both real displays default off");
            foreach(int radius in new[]{0,25,50})
            {
                object a=Activator.CreateInstance(type,new object[]{true,false,true,true,true,radius});
                Require((int)type.GetProperty("Radius").GetValue(a)==radius,"mouse radius survives round trip without controlling player mode");
                object b=type.GetMethod("Toggle").Invoke(a,new object[]{1});
                Require((bool)type.GetProperty("Collision").GetValue(b) && (bool)type.GetProperty("Path").GetValue(b),"path toggle preserves independent collision and shared preferences");
                Require(!(bool)type.GetProperty("Path").GetValue(a),"preference edits are immutable");
            }
            foreach(int radius in new[]{-1,51})
            {
                bool rejected=false;
                try{Activator.CreateInstance(type,new object[]{false,false,false,false,false,radius});}
                catch(TargetInvocationException e){rejected=e.InnerException is ArgumentOutOfRangeException;}
                Require(rejected,"invalid radius cannot silently normalize");
            }
            ExplosionPreferences();
        }
        private static void ExplosionPreferences()
        {
            const string legacy="{\"format\":\"JueMingR.CombatObservation\",\"version\":1,\"collision\":false,\"path\":true,\"clearLine\":true,\"mouseCenter\":false,\"dummy\":false,\"radius\":17";
            var storage=new HotkeyCoreChecks.MemoryStorage{Bytes=Encoding.UTF8.GetBytes(legacy+"}")};
            using(var settings=new ObservationSettings(storage))
            {
                Settle(settings);
                var old=settings.Value;
                Require(settings.Ready && !old.ExplosionRange && old.ExplosionDamage && old.ExplosionTerrain &&
                    old.Path && old.ClearLine && old.Radius==17 && Encoding.UTF8.GetString(storage.Bytes)==legacy+"}",
                    "absent v1 explosion preferences default to off/on/on without rewriting the old document");
                var terrainOff=old.Toggle(ObservationOptions.ExplosionTerrainField);
                Require(!terrainOff.ExplosionTerrain && terrainOff.ExplosionDamage && !terrainOff.ExplosionRange,"terrain is independent");
                var bothOff=terrainOff.Toggle(ObservationOptions.ExplosionDamageField).WithRadius(33).Toggle(8);
                Require(settings.Set(bothOff) && settings.Busy && settings.Value==old,"an accepted edit keeps the committed options until Poll");
                Settle(settings);
                Require(settings.CompletionSucceeded && !settings.Value.ExplosionDamage && !settings.Value.ExplosionTerrain,
                    "both layers can be explicitly disabled with the master switch off");
            }
            var restart=new HotkeyCoreChecks.MemoryStorage{Bytes=storage.Bytes};
            using(var settings=new ObservationSettings(restart))
            {
                Settle(settings);
                var value=settings.Value;
                Require(settings.Ready && !value.ExplosionRange && !value.ExplosionDamage && !value.ExplosionTerrain &&
                    value.Path && value.ClearLine && value.Critters && value.Radius==33,"restart preserves both explicit false flags and adjacent preferences");
                Require(settings.Set(value.Toggle(ObservationOptions.ExplosionRangeField)),"master change accepted");
                Settle(settings);
            }
            var failure=new HotkeyCoreChecks.MemoryStorage{Bytes=restart.Bytes,Fail=true};
            using(var settings=new ObservationSettings(failure))
            {
                Settle(settings);
                var value=settings.Value;
                Require(value.ExplosionRange && !value.ExplosionDamage && !value.ExplosionTerrain && value.Path && value.ClearLine,
                    "turning on only the master leaves both layers and prediction settings untouched");
                Require(settings.Set(value.Toggle(ObservationOptions.ExplosionDamageField)),"attempt isolated write failure");
                Settle(settings);
                Require(!settings.CompletionSucceeded && !settings.CanRun && settings.Value==value && failure.Bytes==restart.Bytes,
                    "failed write preserves the previous settings and does not authorize drawing");
            }
            foreach(var suffix in new[]{",\"explosionTerrain\":0",",\"explosionDamage\":\"false\"",",\"explosionRange\":true,\"explosionRange\":false"})
            {
                var bytes=Encoding.UTF8.GetBytes(legacy+suffix+"}");
                var invalid=new HotkeyCoreChecks.MemoryStorage{Bytes=bytes};
                using(var settings=new ObservationSettings(invalid))
                {
                    Settle(settings);
                    Require(settings.Protected && !settings.Set(new ObservationOptions()) && invalid.Bytes==bytes,
                        "invalid or duplicated explosion preferences protect the document");
                }
            }
        }
        private static void Settle(ObservationSettings settings)
        {
            Require(SpinWait.SpinUntil(()=>{settings.Poll();return settings.Loaded && !settings.Busy;},3000),
                "observation settings worker reached its read or write completion");
        }
        private static void Require(bool condition,string text){if(!condition)throw new InvalidOperationException(text);}
    }
}
