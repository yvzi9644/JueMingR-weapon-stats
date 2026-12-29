using System;
using System.Reflection;
using System.Text;
using JueMingR.Features.Combat;

namespace JueMingR.ArchitectureTests
{
    internal static class ObservationAimSettingsChecks
    {
        internal static void Run()
        {
            var aim=typeof(ObservationOptions).GetProperty("Aim");
            Require(aim!=null,"Standard aim switch is absent; radius and path cannot stand in for it.");
            Require(!(bool)aim.GetValue(new ObservationOptions()),"New aim switch defaults OFF.");
            Require(!new ObservationOptions().Critters,"Critter targeting defaults OFF.");
            Require(!new ObservationOptions().AimLock,"Lock shortcut permission defaults OFF.");
            const string old="{\"format\":\"JueMingR.CombatObservation\",\"version\":1,\"collision\":true,\"path\":true,\"clearLine\":true,\"mouseCenter\":true,\"dummy\":true,\"radius\":42}";
            var decode=typeof(ObservationSettings).GetMethod("Decode",BindingFlags.NonPublic|BindingFlags.Static);
            var encode=typeof(ObservationSettings).GetMethod("Encode",BindingFlags.NonPublic|BindingFlags.Static);
            foreach(string suffix in new[]{"",",\"marker\":true",",\"aim\":true",",\"marker\":true,\"aim\":false",",\"aimLock\":false",",\"aimLock\":true",",\"marker\":true,\"aim\":true,\"aimLock\":true"})
            {
                var value=(ObservationOptions)decode.Invoke(null,new object[]{Encoding.UTF8.GetBytes(old.Substring(0,old.Length-1)+suffix+"}")});
                Require((bool)aim.GetValue(value)==suffix.Contains("\"aim\":true"),"Only explicit accepted aim=true enables aim; old legal preferences survive.");
                Require(value.AimLock==suffix.Contains("\"aimLock\":true") && value.Marker==suffix.Contains("\"marker\":true"),"Only explicit true enables each optional preference, independently of Aim.");
                Require(value.Path && value.Collision && value.ClearLine && value.MouseCenter && value.Dummy && value.Radius==42,"Additive switch preserves shared and independent display preferences.");
                var next=value.Toggle(6).WithRadius(0).Toggle(0);
                Require((bool)aim.GetValue(next)!=(bool)aim.GetValue(value) && next.Path && !next.Collision && next.Marker==value.Marker,"All immutable setting copies preserve independent aim state.");
                var round=(ObservationOptions)decode.Invoke(null,new object[]{encode.Invoke(null,new object[]{next})});
                Require((bool)aim.GetValue(round)==(bool)aim.GetValue(next) && round.Marker==next.Marker && round.Radius==0,"Saved aim state round-trips in the existing owner.");
                Require(round.AimLock==value.AimLock,"Aim, collision and radius changes preserve lock permission.");
                Require(!round.Critters,"Older preferences never authorize critters.");
                var withCritters=next.Toggle(8).WithRadius(13).Toggle(3);
                var restored=(ObservationOptions)decode.Invoke(null,new object[]{encode.Invoke(null,new object[]{withCritters})});
                Require(restored.Critters && restored.Radius==13 && !restored.MouseCenter && restored.Aim==next.Aim &&
                    restored.AimLock==value.AimLock && !Encoding.UTF8.GetString((byte[])encode.Invoke(null,new object[]{restored.Toggle(8)})).Contains("\"critters\""),
                    "Explicit opt-in survives copies, disk and other toggles. OFF restores older readers' field set.");
                var changed=value.Toggle(7);
                var bytes=(byte[])encode.Invoke(null,new object[]{changed});
                Require(Encoding.UTF8.GetString(bytes).Contains("\"aimLock\"")==changed.AimLock,"OFF saves keep the v1 field set readable by pre-lock builds.");
                var saved=(ObservationOptions)decode.Invoke(null,new object[]{bytes});
                Require(saved.AimLock!=value.AimLock && saved.Aim==value.Aim && saved.Marker==value.Marker &&
                    saved.Collision && saved.Path && saved.ClearLine && saved.MouseCenter && saved.Dummy && saved.Radius==42,
                    "Changing only lock permission preserves every existing preference through storage.");
                for(int field=0;field<7;field++)Require(saved.Toggle(field).AimLock==saved.AimLock,"Existing toggle preserves lock permission: "+field);
            }
            foreach(string suffix in new[]{",\"aim\":true,\"aim\":false",",\"aim\":\"true\"",",\"aim\":{}",",\"unknown\":true",
                ",\"critters\":1",",\"critters\":true,\"critters\":false",",\"aimLock\":true,\"aimLock\":false",",\"aimLock\":\"true\"",",\"aimLock\":null",",\"aimLock\":1",",\"aimLock\":{}"})
            {
                bool rejected=false;try{decode.Invoke(null,new object[]{Encoding.UTF8.GetBytes(old.Substring(0,old.Length-1)+suffix+"}")});}
                catch(TargetInvocationException e){rejected=e.InnerException is JueMingR.Platform.Settings.PreferenceFormatException;}
                Require(rejected,"Invalid additive fields retain existing protection rather than silently enabling aim.");
            }
        }
        private static void Require(bool value,string message){if(!value)throw new InvalidOperationException(message);}
    }
}
