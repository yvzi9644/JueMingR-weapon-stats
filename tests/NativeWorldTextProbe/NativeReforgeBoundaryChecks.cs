using System;
using System.Linq;
using System.Reflection;
using JueMingR.Features.Processing;
using Terraria;
using Terraria.Localization;
using Terraria.Utilities;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeReforgeBoundaryChecks
    {
        private const BindingFlags Flags=BindingFlags.Static|BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        internal static void Run(object context,object host,object input)
        {
            var p=Main.LocalPlayer;var owner=Get(host,"Reforge");var targets=Get(owner,"Targets");var settings=((ProcessingSettings[])Get(host,"Settings"))[2];
            Main.playerInventory=Main.InReforgeMenu=true;p.SetTalkNPC(0);p.discountAvailable=false;p.currentShoppingSettings.PriceAdjustment=1;
            foreach(var item in p.inventory)item.TurnToAir();for(int a=0;a<4;a++)foreach(var item in NativeCoinChecks.Bank(p,a).item)item.TurnToAir();
            SharedTargets(context,host,input);
            Main.reforgeItem=new Item();Main.reforgeItem.SetDefaults(53);p.bank.item[0]=NativeCoinChecks.Coin(74,3);
            foreach(var names in new[]{new string[0],new[]{"not-a-prefix"},new[]{Lang.prefix[81].Value}})
            {
                NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true,names));
                Main.reforgeItem.ResetPrefix();
                long before=NativeReforgeChecks.Total(p),fee=(long)Main.reforgeItem.value/3;Press(owner,input);
                Require(before-NativeReforgeChecks.Total(p)==fee && Main.reforgeItem.prefix!=0,"empty/unknown/incompatible selection still pays and rolls: "+string.Join("|",names));
                NativeReforgeChecks.Sample(input,false);Call(owner,"Update");Main.reforgeItem.ResetPrefix();
            }
            var saved=Main.rand;int chosen=0,seed=0;bool top;
            try
            {
                NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true,Main.reforgeItem.GetRollablePrefixes().Select(id=>Lang.prefix[id].Value).Distinct()));
                NativeReforgeChecks.Sample(input,false);Call(owner,"Update");
                owner.GetType().GetField("quoteReady",Flags).SetValue(owner,false);
                long initialFee=(long)Main.reforgeItem.value/3,initialMoney=NativeReforgeChecks.Total(p);
                NativeReforgeChecks.SampleWorld(input,true);Call(owner,"Update");Call(owner,"Observe",true,120,310,15,initialFee);
                Require(!(bool)Call(owner,"NativePayment",p,initialFee,-1) && initialMoney==NativeReforgeChecks.Total(p),"first press with a late quote is owned before native Draw payment");
                NativeReforgeChecks.SampleWorld(input,true);Main.mouseLeftRelease=false;Call(owner,"Update");
                Require(initialMoney-NativeReforgeChecks.Total(p)==initialFee && Main.reforgeItem.prefix!=0,"first held gesture proceeds on the next Update without another click");
                NativeReforgeChecks.Sample(input,false);Call(owner,"Update");Main.reforgeItem.ResetPrefix();
                owner.GetType().GetField("quoteReady",Flags).SetValue(owner,false);
                initialFee=(long)Main.reforgeItem.value/3;initialMoney=NativeReforgeChecks.Total(p);
                NativeReforgeChecks.SampleWorld(input,true);Call(owner,"Update");
                NativeReforgeChecks.SampleWorld(input,true);Main.mouseLeftRelease=false;Call(owner,"Update");
                Call(owner,"Observe",true,120,310,15,initialFee);
                Require(!(bool)Call(owner,"NativePayment",p,initialFee,-1) && initialMoney==NativeReforgeChecks.Total(p),"frame skip late first Draw still owns the original press without a native debit");
                NativeReforgeChecks.SampleWorld(input,true);Call(owner,"Update");
                Require(initialMoney-NativeReforgeChecks.Total(p)==initialFee && Main.reforgeItem.prefix!=0,"multiple Updates before the first Draw do not require a second click");
                foreach(int change in Enumerable.Range(0,4))
                {
                    NativeReforgeChecks.Sample(input,false);Call(owner,"Update");Main.reforgeItem.ResetPrefix();
                    owner.GetType().GetField("quoteReady",Flags).SetValue(owner,false);
                    NativeReforgeChecks.SampleWorld(input,true);Call(owner,"Update");
                    float oldScale=Main.UIScale;int oldWidth=(int)Terraria.GameInput.PlayerInput.OriginalScreenSize.X;
                    if(change==0)NativeReforgeChecks.Sample(input,false);
                    else
                    {
                        if(change==1)Main.UIScale=oldScale+0.5f;
                        if(change==2)typeof(Terraria.GameInput.PlayerInput).GetField("_originalScreenWidth",Flags).SetValue(null,oldWidth+10);
                        if(change==3)Main.reforgeItem.Prefix(62);
                        NativeReforgeChecks.SampleWorld(input,true);Call(owner,"Update");
                        Main.UIScale=oldScale;typeof(Terraria.GameInput.PlayerInput).GetField("_originalScreenWidth",Flags).SetValue(null,oldWidth);Main.reforgeItem.ResetPrefix();
                    }
                    long before=NativeReforgeChecks.Total(p);
                    Call(owner,"Observe",true,120,310,15,(long)Main.reforgeItem.value/3);Call(owner,"Update");
                    Require(!(bool)Get(owner,"owned") && before==NativeReforgeChecks.Total(p),"pending press cannot survive release or a changed-then-restored geometry/prefix: "+change);
                }
                foreach(int change in Enumerable.Range(0,5))
                {
                    NativeReforgeChecks.Sample(input,false);Call(owner,"Update");Main.reforgeItem.ResetPrefix();
                    NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true,Main.reforgeItem.GetRollablePrefixes().Select(id=>Lang.prefix[id].Value).Distinct()));
                    owner.GetType().GetField("quoteReady",Flags).SetValue(owner,false);
                    NativeReforgeChecks.SampleWorld(input,true);Call(owner,"Update");
                    string language=Language.ActiveCulture.Name;
                    if(change==0)Main.reforgeItem=Main.reforgeItem.Clone();
                    if(change==1){Main.npc[1].SetDefaults(107);Main.npc[1].active=true;p.SetTalkNPC(1);}
                    if(change==2)NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true,new[]{Lang.prefix[62].Value}));
                    if(change==3)LanguageManager.Instance.SetLanguage(language=="zh-Hans"?"en-US":"zh-Hans");
                    if(change==4)Main.reforgeItem.Prefix(62);
                    long before=NativeReforgeChecks.Total(p);
                    Call(owner,"Observe",true,120,310,15,(long)Main.reforgeItem.value/3);
                    Require(!(bool)Call(owner,"NativePayment",p,(long)Main.reforgeItem.value/3,-1),"late press identity change cannot leak a native debit: "+change);
                    NativeReforgeChecks.SampleWorld(input,true);Main.mouseLeftRelease=false;Call(owner,"Update");
                    Require(before==NativeReforgeChecks.Total(p),"late quote cannot adopt changed item/NPC/list/language/prefix: "+change);
                    p.SetTalkNPC(0);LanguageManager.Instance.SetLanguage(language);
                }
                NativeReforgeChecks.Sample(input,false,200,600);Call(owner,"Update");Main.reforgeItem.ResetPrefix();
                NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true,Main.reforgeItem.GetRollablePrefixes().Select(id=>Lang.prefix[id].Value).Distinct()));
                NativeReforgeChecks.SampleWorld(input,true,200,600);Call(owner,"Update");Call(owner,"Observe",false,120,310,15,(long)Main.reforgeItem.value/3);
                long outsideMoney=NativeReforgeChecks.Total(p);
                NativeReforgeChecks.SampleWorld(input,true);Main.mouseLeftRelease=false;Call(owner,"Observe",true,120,310,15,(long)Main.reforgeItem.value/3);Call(owner,"Update");
                Require(outsideMoney==NativeReforgeChecks.Total(p),"pressing outside then sliding onto the button cannot start automation");
                for(seed=0;seed<100;seed++){Main.rand=new UnifiedRandom(seed);var probe=new Item();probe.SetDefaults(53);probe.Prefix(-2,out top);if(!top && probe.prefix>0){chosen=probe.prefix;break;}}
                Require(chosen>0,"real prefix generator supplies repeatable non-top-tier result");
                Main.reforgeItem.ResetPrefix();Main.reforgeItem.Prefix(chosen);
                int other=Main.reforgeItem.GetRollablePrefixes().First(id=>id!=chosen);
                NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true,new[]{Lang.prefix[other].Value}));
                NativeReforgeChecks.Sample(input,false);Call(owner,"Update");
                for(int i=0;i<3;i++)
                {
                    long fee=(long)Main.reforgeItem.value*Main.reforgeItem.stack/3,before=NativeReforgeChecks.Total(p);
                    Call(owner,"Observe",true,120,310,15,fee);Main.rand=new UnifiedRandom(seed);typeof(Main).GetField("reforgeCooldown",Flags).SetValue(null,0);
                    NativeReforgeChecks.SampleWorld(input,true);Call(owner,"Update");
                    Require(Main.reforgeItem.prefix==chosen && before-NativeReforgeChecks.Total(p)==fee && !(bool)Get(owner,"Executing"),"same-prefix result is a new paid native roll with real bank change");
                }
                int topSeed=0,topPrefix=0;
                for(;topSeed<512;topSeed++){Main.rand=new UnifiedRandom(topSeed);var probe=new Item();probe.SetDefaults(53);probe.Prefix(-2,out top);if(top){topPrefix=probe.prefix;break;}}
                Require(topPrefix>0,"real native generator supplies a top-tier result");
                int notTop=Main.reforgeItem.GetRollablePrefixes().First(id=>id!=topPrefix);
                NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true,new[]{Lang.prefix[notTop].Value}));
                NativeReforgeChecks.Sample(input,false);Call(owner,"Update");Main.reforgeItem.ResetPrefix();
                typeof(Main).GetField("reforgeCooldown",Flags).SetValue(null,0);
                for(int i=0;i<3;i++)
                {
                    long fee=(long)Main.reforgeItem.value/3,before=NativeReforgeChecks.Total(p);
                    Call(owner,"Observe",true,120,310,15,fee);Main.rand=new UnifiedRandom(topSeed);
                    NativeReforgeChecks.SampleWorld(input,true);Main.mouseLeftRelease=i==0;Call(owner,"Update");
                    Require(Main.reforgeItem.prefix==topPrefix && before-NativeReforgeChecks.Total(p)==fee,"top-tier non-target result never pauses the next paid automatic Update: "+i);
                    Require((int)typeof(Main).GetField("reforgeCooldown",Flags).GetValue(null)==60,"automatic loop does not reset vanilla top-tier cooldown");
                }
                foreach(int boundary in Enumerable.Range(0,4))
                {
                    NativeReforgeChecks.Sample(input,false);Call(owner,"Update");Main.reforgeItem.ResetPrefix();
                    NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true,new[]{Lang.prefix[other].Value}));
                    Press(owner,input,seed);long before=NativeReforgeChecks.Total(p);
                    if(boundary==0)Main.reforgeItem=Main.reforgeItem.Clone();
                    if(boundary==1){Main.npc[1].SetDefaults(107);Main.npc[1].active=true;p.SetTalkNPC(1);}
                    if(boundary==2)NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true,new[]{Lang.prefix[chosen].Value}));
                    if(boundary==3)Main.InReforgeMenu=false;
                    for(int i=0;i<3;i++){Call(owner,"Observe",true,120,310,15,(long)Main.reforgeItem.value/3);NativeReforgeChecks.SampleWorld(input,true);Call(owner,"Update");}
                    Require(before==NativeReforgeChecks.Total(p),"item/NPC/list/menu change revokes existing hold: "+boundary);
                    p.SetTalkNPC(0);Main.InReforgeMenu=true;
                }
                NativeReforgeChecks.Sample(input,false);Call(owner,"Update");Main.reforgeItem.ResetPrefix();
                NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true,new[]{Lang.prefix[other].Value}));
                foreach(var item in p.inventory)item.TurnToAir();for(int a=0;a<4;a++)foreach(var item in NativeCoinChecks.Bank(p,a).item)item.TurnToAir();
                Press(owner,input);Require(NativeReforgeChecks.Total(p)==0 && Main.reforgeItem.prefix==0 && (bool)Get(owner,"tail"),"insufficient funds stop current hold without a free roll");
                p.inventory[50]=NativeCoinChecks.Coin(74,1);
                Call(owner,"Observe",true,120,310,15,(long)Main.reforgeItem.value/3);
                NativeReforgeChecks.SampleWorld(input,true);Call(owner,"Update");
                Require(NativeReforgeChecks.Total(p)==1000000 && Main.reforgeItem.prefix==0,"native refusal cannot retry on the same hold after replenishment");
                string culture=Language.ActiveCulture.Name;LanguageManager.Instance.SetLanguage("zh-Hans");
                try
                {
                    NativeProcessingUiChecks.Save(settings,new ProcessingOptions(false,new[]{Lang.prefix[56].Value,"unknown-v1"}));
                    var legacy=(ProcessingOptions)Get(targets,"Current");
                    Require(legacy.Prefixes.Contains(56) && legacy.Prefixes.Contains(93) && legacy.Names.SequenceEqual(new[]{"unknown-v1"}),"legacy homonyms expand to both IDs and unknown text survives");
                    Call(targets,"Toggle",56);Call(targets,"Toggle",97);Call(targets,"Toggle",93);Call(targets,"Toggle",93);
                    NativeQuickItemChecks.Until(()=>{settings.Poll();return !settings.Busy;});
                    LanguageManager.Instance.SetLanguage("en-US");
                    var ids=(ProcessingOptions)Get(targets,"Current");
                    Require(settings.Ready && ids.Prefixes.OrderBy(i=>i).SequenceEqual(new[]{93,97}) && ids.Names.Single()=="unknown-v1","rapid toggles reduce to the last full selection across language changes");
                }
                finally{LanguageManager.Instance.SetLanguage(culture);}
            }
            finally{Main.rand=saved;}
            NativeReforgeChecks.Sample(input,false);Call(owner,"Update");Main.InReforgeMenu=false;Main.playerInventory=false;p.SetTalkNPC(-1);NativeProcessingUiChecks.Save(settings,new ProcessingOptions());
            Console.WriteLine("PASS G08 reforge boundaries: whole compatible targets, repeated same-prefix paid rolls, bank change, insufficient money, identity revocations, legacy names and rapid ID toggles.");
        }
        private static void SharedTargets(object context,object host,object input)
        {
            var owner=Get(host,"Reforge");var targets=Get(owner,"Targets");var settings=((ProcessingSettings[])Get(host,"Settings"))[2];var p=Main.LocalPlayer;
            var melee=new Item();melee.SetDefaults(Terraria.ID.ItemID.NightsEdge);var ranged=new Item();ranged.SetDefaults(Terraria.ID.ItemID.Minishark);
            var a=melee.GetRollablePrefixes().Select(id=>(int)id).ToArray();var b=ranged.GetRollablePrefixes().Select(id=>(int)id).ToArray();
            var saved=Main.rand;
            try
            {
                int[] types={melee.type,ranged.type};var allowed=new[]{a.Except(b).ToArray(),b.Except(a).ToArray()};var seeds=new int[2];var ids=new int[2];
                for(int index=0;index<2;index++)
                {
                    for(int seed=0;seed<4096;seed++)
                    {var probe=new Item();probe.SetDefaults(types[index]);Main.rand=new UnifiedRandom(seed);bool top;probe.Prefix(-2,out top);if(allowed[index].Contains(probe.prefix)){seeds[index]=seed;ids[index]=probe.prefix;break;}}
                    Require(ids[index]>0,"native roll supplies a target exclusive to each weapon category");
                }
                string[] names=ids.Select(id=>Lang.prefix[id].Value).ToArray();NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true,names));p.bank.item[0]=NativeCoinChecks.Coin(74,10);
                for(int index=0;index<2;index++)
                {
                    NativeReforgeChecks.Sample(input,false);Call(owner,"Update");Main.reforgeItem=new Item();Main.reforgeItem.SetDefaults(types[index]);
                    long fee=(long)Main.reforgeItem.value*Main.reforgeItem.stack/3,before=NativeReforgeChecks.Total(p);Press(owner,input,seeds[index]);
                    Require(before-NativeReforgeChecks.Total(p)==fee && Main.reforgeItem.prefix==ids[index],"mixed list pays once through native BuyItem and stops on this weapon's reachable target");
                    long stopped=NativeReforgeChecks.Total(p);NativeReforgeChecks.SampleWorld(input,true);Call(owner,"Update");
                    Require(NativeReforgeChecks.Total(p)==stopped && settings.Value.Names.SequenceEqual(names),"hit stop and switching weapons never modify the shared list");
                }
                NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true,new[]{names[1]}));Main.reforgeItem=new Item();Main.reforgeItem.SetDefaults(types[0]);
                long empty=NativeReforgeChecks.Total(p),singleFee=(long)Main.reforgeItem.value/3;Press(owner,input,seeds[0]);
                Require(empty-NativeReforgeChecks.Total(p)==singleFee && Main.reforgeItem.prefix==ids[0] && settings.Value.Names.SequenceEqual(new[]{names[1]}),"unreachable target pays once at the native quote and retains the list");
                empty=NativeReforgeChecks.Total(p);
                Main.reforgeItem=new Item();Main.reforgeItem.SetDefaults(types[1]);
                long switchFee=(long)Main.reforgeItem.value*Main.reforgeItem.stack/3;Press(owner,input,seeds[1]);
                Require(empty-NativeReforgeChecks.Total(p)==switchFee && Main.reforgeItem.prefix==ids[1] && settings.Value.Names.SequenceEqual(new[]{names[1]}),"the same saved target becomes usable after switching items and stops on a native paid hit");
                // A former single-ID preference must also stop on the other
                // Legendary, without rewriting the saved target on read.
                foreach(int target in new[]{81,84})
                {
                    int other=target==81?84:81;
                    NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true,null,new[]{other}));
                    Main.reforgeItem=new Item();Main.reforgeItem.SetDefaults(target==81?Terraria.ID.ItemID.NightsEdge:Terraria.ID.ItemID.Terrarian);
                    int seed=0;
                    for(;seed<4096;seed++)
                    {
                        var probe=Main.reforgeItem.Clone();Main.rand=new UnifiedRandom(seed);
                        probe.Prefix(-2,out _);if(probe.prefix==target)break;
                    }
                    Require(seed<4096,"native Legendary fixture found "+target);
                    long before=NativeReforgeChecks.Total(p),cost=(long)Main.reforgeItem.value/3;
                    Press(owner,input,seed);
                    Require(Main.reforgeItem.prefix==target && before-NativeReforgeChecks.Total(p)==cost,"one paid Legendary roll "+target);
                    Call(owner,"Observe",true,120,310,15,(long)Main.reforgeItem.value/3);
                    NativeReforgeChecks.SampleWorld(input,true);Call(owner,"Update");
                    Require(before-NativeReforgeChecks.Total(p)==cost && settings.Value.Prefixes.Single()==other &&
                        !(bool)Call(owner,"NativePayment",p,cost,-1),"either singleton stops on the opposite real Legendary and keeps the original preference");
                }
                Console.WriteLine("PASS Reforge shared targets: mixed weapons, native debit/roll/hit stop, unreachable paid roll, both Legendary variants and unchanged list.");
            }
            finally{Main.rand=saved;NativeReforgeChecks.Sample(input,false);Call(owner,"Update");NativeProcessingUiChecks.Save(settings,new ProcessingOptions());}
        }
        private static void Press(object owner,object input,int? seed=null)
        {
            NativeReforgeChecks.Sample(input,false);Call(owner,"Update");Call(owner,"Observe",true,120,310,15,(long)Main.reforgeItem.value*Main.reforgeItem.stack/3);
            if(seed.HasValue)Main.rand=new UnifiedRandom(seed.Value);typeof(Main).GetField("reforgeCooldown",Flags).SetValue(null,0);
            NativeReforgeChecks.SampleWorld(input,true);Call(owner,"Update");
        }
    }
}
