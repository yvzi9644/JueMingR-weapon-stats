using System;
using System.IO;
using System.Text;
using JueMingR.Infrastructure.Storage;
using JueMingR.Features.Guidance;
using JueMingR.Platform.Settings;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeGuidanceStyleChecks
    {
        internal const string Legacy = "{\"format\":\"JueMingR.Guidance\",\"version\":1,\"enabled\":0}\n";
        internal static void Seed(string root)
        {
            string file = Path.Combine(root,"JueMingRData/config/features/guidance.json");
            Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllText(file,Legacy,new UTF8Encoding(false));
        }
        internal static void Codec()
        {
            var codec=new GuidancePreferenceCodec();
            string json="{\"format\":\"JueMingR.Guidance\",\"version\":2,\"enabled\":5,\"rare\":{\"rgb\":11259375,\"size\":150},\"merchant\":{\"rgb\":1193046,\"size\":60}}";
            var value=codec.Decode(Encoding.UTF8.GetBytes(json));
            Require(!value.Enabled(GuidanceKind.Treasure) && value.Style(GuidanceKind.Treasure).Rgb==0xFF0000,"v2 adds red and disabled without changing other settings");
            Require(value.Mask==5 && (int)Get(Call(value,"Style",GuidanceKind.Rare),"Size")==150,"schema2 independent sizes and mask decode");
            Require(codec.Decode(codec.Encode(value)).Equals(value),"style preferences roundtrip");
            Require(Call(value.WithEnabled(GuidanceKind.Merchant,true),"Style",GuidanceKind.Rare).Equals(Call(value,"Style",GuidanceKind.Rare)),"toggle preserves selected styles");
            for(int mask=0;mask<8;mask++)
            {
                var old=codec.Decode(Encoding.UTF8.GetBytes(Legacy.Replace("\"enabled\":0","\"enabled\":"+mask)));
                Require(old.Mask==mask && (int)Get(Call(old,"Style",GuidanceKind.Merchant),"Size")==100,"every schema1 mask retains switches with larger default text");
            }
            string current=Encoding.UTF8.GetString(codec.Encode(value));
            foreach(string invalid in new[]{json.Replace("\"version\":2","\"version\":3"),json.Replace("\"size\":150","\"size\":49"),
                Legacy.Replace("\"enabled\":0","\"enabled\":8"),json.Replace("\"enabled\":5","\"enabled\":8"),
                current.Replace("\"version\":3","\"version\":4"),current.Replace("16711680","16777216"),
                json.Replace("\"size\":150","\"size\":181"),json.Replace("\"size\":150","\"size\":150,\"unknown\":1"),
                json.Replace("\"enabled\":5","\"enabled\":5,\"enabled\":5"),json.Replace("\"size\":60", "\"other\":60")})
            {
                bool rejected=false;try{codec.Decode(Encoding.UTF8.GetBytes(invalid));}catch(PreferenceFormatException){rejected=true;}
                Require(rejected,"invalid/future/unknown preferences remain protected");
            }
        }
        internal static void Migration(object host,string root)
        {
            string path=Path.Combine(root,"schema2-retention.json");
            const string original="{\"format\":\"JueMingR.Guidance\",\"version\":2,\"enabled\":5,\"rare\":{\"rgb\":1,\"size\":120},\"merchant\":{\"rgb\":2,\"size\":60}}";
            File.WriteAllText(path,original,new UTF8Encoding(false));File.WriteAllText(path+".schema1-original","older");
            var file=new AtomicFileDocument(path,65536,true,".schema1-original",new[]{".schema2-original"});
            var codec=(IPreferenceCodec<GuidancePreferences>)Activator.CreateInstance(host.GetType().GetNestedType("RetainingCodec",NativeGuidanceChecks.Flags),
                NativeGuidanceChecks.Flags,null,new object[]{file},null);
            var document=new PreferenceDocument<GuidancePreferences>(file,codec,GuidancePreferences.Default);
            try
            {
                NativeGuidanceChecks.Until(()=>document.Snapshot.IsLoaded);
                Require(document.Snapshot.Value.Mask==5 && File.ReadAllText(path)==original && !File.Exists(path+".schema2-original"),"schema2 load is read-only");
                Require(document.Set(document.Snapshot.Value.WithEnabled(GuidanceKind.Treasure,true)),"explicit treasure switch commits migration");
                NativeGuidanceChecks.Until(()=>document.Snapshot.Status==PreferenceStatus.Saved);
                var updated=new GuidancePreferenceCodec().Decode(File.ReadAllBytes(path),out int version);
                Require(version==3 && updated.Mask==13 && updated.Style(GuidanceKind.Rare).Size==120 &&
                    File.ReadAllText(path+".schema2-original")==original && File.ReadAllText(path+".schema1-original")=="older","schema2 source retained separately and schema3 reload verified");
            }
            finally{Require(document.Stop(750),"schema2 migration worker closed");}
        }
        internal static void Popup(object context, object host, Action<int,string> click, string root)
        {
            object popup=Get(Get(context,"Shell"),"StylePopup"), previous=null;
            foreach(GuidanceKind kind in new[]{GuidanceKind.Rare,GuidanceKind.Merchant})
            {
                var before=((PreferenceSnapshot<GuidancePreferences>)Get(host,"Preferences")).Value;
                click(2,kind==GuidanceKind.Rare?"ConfigureRare":"ConfigureMerchant");
                var target=Get(popup,"selection");var editor=Get(popup,"Editor");
                Require((bool)Get(popup,"Visible")&&(GuidanceKind)Get(popup,"GuidanceTarget")==kind,"real configuration button opens its captured target");
                Require(previous==null||!(bool)Call(target,"Same",previous),"two guidance styles never share popup identity");
                Call(editor,"BeginHex");Call(editor,"Insert",kind==GuidanceKind.Rare?"ABCDEF":"123456");
                ((Func<int,bool>)Get(target,"StepSize"))(1);
                var after=((PreferenceSnapshot<GuidancePreferences>)Get(host,"Preferences")).Value;
                Require(after.Mask==before.Mask&&(int)Get(Call(after,"Style",kind),"Size")==110&&
                    (int)Get(Call(after,"Style",kind),"Rgb")== (kind==GuidanceKind.Rare?0xABCDEF:0x123456),"color and size apply without toggling feature");
                var other=kind==GuidanceKind.Rare?GuidanceKind.Merchant:GuidanceKind.Rare;
                Require(Call(after,"Style",other).Equals(Call(before,"Style",other)),"editing one style retains the other");
                ((Action)Get(target,"Reset"))();
                Require(Call(((PreferenceSnapshot<GuidancePreferences>)Get(host,"Preferences")).Value,"Style",kind).Equals(Call(GuidancePreferences.Default,"Style",kind)),"reset restores only selected style");
                Call(editor,"BeginHex");Call(editor,"Insert",kind==GuidanceKind.Rare?"AACCFF":"FFAA88");
                ((Func<int,bool>)Get(target,"StepSize"))(1); previous=target; Call(popup,"Close");
            }
            click(2,"ConfigureTreasure");
            var treasure=Get(popup,"selection");var color=Get(popup,"Editor");
            Require((int)Get(popup,"NameSize")==0 && GetOptional(treasure,"StepSize")==null,"treasure offers only a colour");
            Call(color,"BeginHex");Call(color,"Insert","15A1F0");
            GuidancePreferences Read()=>((PreferenceSnapshot<GuidancePreferences>)Get(host,"Preferences")).Value;
            Require(Read().Style(GuidanceKind.Treasure).Rgb==0x15A1F0 && Read().Style(GuidanceKind.Rare).Rgb==0xAACCFF && Read().Style(GuidanceKind.Merchant).Rgb==0xFFAA88,"independent arrow colour from real popup");
            ((Action)Get(treasure,"Reset"))();Require(Read().Style(GuidanceKind.Treasure).Rgb==0xFF0000,"reset restores red");
            Call(popup,"Close");
            NativeGuidanceChecks.Until(()=>((PreferenceSnapshot<GuidancePreferences>)Get(host,"Preferences")).Status==PreferenceStatus.Saved);
            Require(File.ReadAllText(Path.Combine(root,"JueMingRData/config/features/guidance.json.schema1-original"))==Legacy,"first real save archives exact validated schema1 bytes");
            Console.WriteLine("PASS: v1/v2 retention and strict v3, three actual config buttons, independent color/size/reset.");
        }
    }
}
