using System;
using System.IO;
using System.Linq;
using System.Reflection;
using JueMingR.Features.Processing;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameInput;
using Terraria.UI.Gamepad;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeProcessingVisualChecks
    {
        internal static void Run(object context,ProbeGraphics graphics,string output)
        {
            Directory.CreateDirectory(output);Terraria.Localization.LanguageManager.Instance.SetLanguage("zh-Hans");Main.InitializeItemAnimations();
            var shell=Get(context,"Shell");var state=Get(shell,"State");var ui=Get(shell,"ReforgeUi");var renderer=Get(shell,"renderer");
            var settings=((ProcessingSettings[])Get(Get(context,"Processing"),"Settings"))[2];
            NativeProcessingUiChecks.Save(settings,new ProcessingOptions(false,Lang.prefix.Skip(1).Select(p=>p.Value).Where(s=>!string.IsNullOrEmpty(s)).Distinct()));
            Call(state,"Navigate",1);Call(state,"RestoreVisible");Call(renderer,"RefreshResources");
            foreach(var size in new[]{new[]{960,760,100},new[]{1280,720,150},new[]{960,440,100}})
            {
                float scale=size[2]/100f;var matrix=Matrix.CreateScale(scale);var screen=new Vector2(size[0],size[1]);
                Call(state,"ScrollTo",0f);Call(renderer,"Prepare",state,(float)size[0],(float)size[1],scale);
                // Use the real complete page owner. Preparing reforge again at
                // the recovery footer would change both its origin and height.
                Call(shell,"PrepareMisc",true,matrix,screen,true);
                Action draw=()=>{Call(renderer,"Draw",state,matrix,false,false);Call(ui,"Draw",Get(shell,"drawKeyboard"));Call(Get(shell,"MiningUi"),"Draw",Get(shell,"drawKeyboard"));Call(Get(shell,"MiscUi"),"Draw",Get(shell,"drawKeyboard"),true);Call(Get(shell,"RecoveryUi"),"Draw",Get(shell,"drawKeyboard"),true);};
                graphics.Image(Path.Combine(output,"processing-misc-"+size[0]+"-"+size[1]+"-"+size[2]+".png"),draw,matrix,size[0],size[1]);
                if(size[1]==440)
                {Call(state,"ScrollTo",80f);Call(shell,"PrepareMisc",true,matrix,screen,true);graphics.Image(Path.Combine(output,"processing-misc-short-scrolled.png"),draw,matrix,size[0],size[1]);}
            }
            Call(state,"Navigate",0);var items=Get(shell,"items");Call(renderer,"Prepare",state,960f,760f,1f);Call(items,"Prepare",true,Matrix.Identity,new Vector2(960,760));
            graphics.LoadItemTextures(((System.Collections.IEnumerable)Get(items,"controls")).Cast<object>().Select(p=>(int)Get(p,"Type")).Where(t=>t>0));
            graphics.Image(Path.Combine(output,"processing-items.png"),()=>{Call(renderer,"Draw",state,Matrix.Identity,false,false);Call(items,"Draw",Get(shell,"drawKeyboard"));},Matrix.Identity,960,760);
            var row=((Array)Get(Get(items,"ProcessingPanel"),"rows")).GetValue(1);
            var config=((System.Collections.IEnumerable)row).Cast<object>().Single(e=>Get(e,"Kind").ToString()=="Button" && (string)Get(e,"Text")=="配置");
            Call(state,"ScrollTo",Math.Max(0,(float)Get(Get(config,"Rect"),"Y")-12));
            var screenSize=new Vector2(960,760);
            Call(items,"Prepare",true,Matrix.Identity,screenSize);
            var entry=NativeToolsUiChecks.Controls(items).Single(c=>Get(c,"Command").ToString()=="ConfigureExtraction");
            var point=NativeToolsUiChecks.Point(Get(entry,"Rect"));
            foreach(bool down in new[]{false,true,false})
            {
                NativeToolsUiChecks.Mouse(point,down);
                Call(items,"ProcessInput",true,new Microsoft.Xna.Framework.Input.KeyboardState(),point,true,true,false);
            }
            var popup=Get(shell,"CaptureUi");
            Call(items,"Prepare",true,Matrix.Identity,screenSize);Call(shell,"PrepareExtractionWindow",Matrix.Identity,screenSize,true);
            Require((bool)Get(popup,"Visible") && (bool)Get(popup,"Extraction"),"real extraction button opens its grid");
            graphics.Image(Path.Combine(output,"processing-materials.png"),()=>{Call(renderer,"Draw",state,Matrix.Identity,false,false);Call(items,"Draw",Get(shell,"drawKeyboard"));Call(popup,"Draw");},Matrix.Identity,960,760);
            var extraction=((ProcessingSettings[])Get(Get(context,"Processing"),"Settings"))[1];
            int old=extraction.Value.Materials;
            var cells=(Array)Get(popup,"cells");
            for(int i=0;i<9;i++)
            {
                point=NativeToolsUiChecks.Point(cells.GetValue(i));
                foreach(bool down in new[]{false,true,false})
                {
                    NativeToolsUiChecks.Mouse(point,down);
                    Call(popup,"Process",true,new Microsoft.Xna.Framework.Input.KeyboardState(),point,Matrix.Identity,screenSize,true);
                }
                NativeQuickItemChecks.Until(()=>{extraction.Poll();return !extraction.Busy;});
                Require(extraction.Value.Materials==(old^((1<<(i+1))-1)),"one material group per click "+i);
                Call(shell,"PrepareExtractionWindow",Matrix.Identity,screenSize,true);
            }
            Call(popup,"Close");NativeProcessingUiChecks.Save(extraction,new ProcessingOptions(extraction.Value.Enabled,materials:old));
            Call(state,"Close");Call(ui,"Suspend");Call(items,"Suspend");
            NativeSpelunkerChecks.Run(context,graphics);
            NativeReforgeOuterChecks.Run(context,graphics,output);
            Console.WriteLine("PASS G08 graphics: real F5 Chinese controls at normal/150/short viewports and complete original DrawInventory reforge seam.");
        }
    }
    internal static class NativeReforgeOuterChecks
    {
        private const BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
        internal static void Run(object context,ProbeGraphics graphics,string output)
        {
            NativeProcessingFlowChecks.InitializeShop();var p=Main.LocalPlayer;
            typeof(Main).GetField("_achievementAdvisor",Flags).SetValue(Main.instance,new Terraria.UI.AchievementAdvisor());
            typeof(Terraria.GameContent.Creative.CreativeUI).GetField("_initialized",Flags).SetValue(Main.CreativeMenu,true);
            foreach(int id in Enumerable.Range(0,58).Concat(Enumerable.Range(180,10)).Concat(Enumerable.Range(300,11)))
                if(!UILinkPointNavigator.Points.ContainsKey(id))UILinkPointNavigator.Points.Add(id,new UILinkPoint(id,true,-1,-1,-1,-1));
            foreach(int id in new[]{3,4,7,9,12,13,15,21})graphics.LoadTexture("InventoryBack"+id,"Images/Inventory_Back"+id);
            graphics.LoadTexture("InventoryTickOn","Images/Inventory_Tick_On");graphics.LoadTexture("Trash","Images/Trash");graphics.LoadTexture("Extra","Images/Extra_54",54);
            graphics.LoadTexture("HbLock","Images/Lock_1",1);
            foreach(int id in new[]{3,4,8})graphics.LoadTexture("EquipPage","Images/UI/DisplaySlots_"+id,id);
            graphics.LoadTexture("BestiaryMenuButton","Images/UI/Bestiary");graphics.LoadTexture("EmoteMenuButton","Images/UI/Emotes");
            for(int id=0;id<2;id++)graphics.LoadTexture("Reforge","Images/UI/Reforge_"+id,id);
            graphics.LoadTexture("ChestStack","Images/UI/ChestStack_0",0);graphics.LoadTexture("InventorySort","Images/UI/Sort_0",0);
            for(int id=0;id<4;id++)graphics.LoadTexture("Coin","Images/Coin_"+id,id);graphics.LoadItemTextures(new[]{53,71,72,73,74});
            foreach(var item in p.inventory.Concat(p.miscEquips).Concat(p.miscDyes))item.TurnToAir();for(int a=0;a<4;a++)foreach(var item in NativeCoinChecks.Bank(p,a).item)item.TurnToAir();
            Array.Clear(p.buffType,0,p.buffType.Length);p.unlockedSuperCart=false;p.hideMisc[0]=p.hideMisc[1]=false;p.hbLocked=false;p.difficulty=0;p.trashItem.TurnToAir();
            Main.EquipPage=Main.EquipPageSelected=2;Main.mapEnabled=false;Main.PipsUseGrid=false;Main.teamBasedSpawnsSeed=false;Main.playerInventory=Main.InReforgeMenu=true;Main.InGuideCraftMenu=false;Main.SetNPCShopIndex(0);p.chest=-1;
            Main.npc[0].SetDefaults(107);Main.npc[0].active=true;Main.npc[0].homeless=true;p.SetTalkNPC(0);p.currentShoppingSettings.PriceAdjustment=1f;p.discountAvailable=false;
            Main.reforgeItem=new Item();Main.reforgeItem.SetDefaults(53);Main.mouseItem.TurnToAir();p.inventory[50]=NativeCoinChecks.Coin(74,10);
            typeof(Main).GetField("reforgeCooldown",Flags).SetValue(null,0); // Isolated initial state only; production never resets native cooldown.
            var host=Get(context,"Processing");var owner=Get(host,"Reforge");var input=Get(context,"Input");var settings=((ProcessingSettings[])Get(host,"Settings"))[2];
            NativeGoblinChecks.Run(context,graphics,output,settings);
            NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true,Main.reforgeItem.GetRollablePrefixes().Select(id=>Lang.prefix[id].Value).Distinct()));
            Main.screenWidth=960;Main.screenHeight=760;Main.UIScale=1;typeof(PlayerInput).GetField("_originalScreenWidth",Flags).SetValue(null,960);typeof(PlayerInput).GetField("_originalScreenHeight",Flags).SetValue(null,760);
            NativeReforgeChecks.Sample(input,false);Call(owner,"Update");
            owner.GetType().GetField("quoteReady",Flags).SetValue(owner,false);
            long before=NativeReforgeChecks.Total(p);
            NativeReforgeChecks.SampleWorld(input,true);Call(owner,"Update");
            NativeProcessingChecks.EmptyOuterUpdate(host,input);NativeProcessingChecks.EmptyOuterUpdate(host,input);Draw(graphics);Draw(graphics);
            Require((bool)Get(owner,"quoteReady") && before==NativeReforgeChecks.Total(p),"first actual pressed Draw after skipped rendering supplies its late quote without leaking a native debit");
            long fee=(long)Get(owner,"quote");
            NativeReforgeChecks.SampleWorld(input,true);Main.mouseLeftRelease=false;Call(owner,"Update");Draw(graphics);Draw(graphics);
            Require(before-NativeReforgeChecks.Total(p)==fee && Main.reforgeItem.prefix!=0,"actual draw tails cannot charge after one auto-hit update");
            NativeReforgeChecks.Sample(input,false,200,600);Call(owner,"Update");Draw(graphics);Draw(graphics); // Native hover exit ends any top-tier cooldown.
            NativeReforgeChecks.Sample(input,false);Call(owner,"Update");
            owner.GetType().GetField("quoteReady",Flags).SetValue(owner,false);
            before=NativeReforgeChecks.Total(p);fee=(long)Main.reforgeItem.value/3;NativeReforgeChecks.Sample(input,true);Call(owner,"Update");
            NativeProcessingChecks.EmptyOuterUpdate(host,input);NativeProcessingChecks.EmptyOuterUpdate(host,input);Draw(graphics);Draw(graphics);
            Require(before-NativeReforgeChecks.Total(p)==fee,"already-matched fresh press pays exactly once through complete original DrawInventory; delta="+(before-NativeReforgeChecks.Total(p))+" fee="+fee+" cooldown="+typeof(Main).GetField("reforgeCooldown",Flags).GetValue(null)+" quote="+Get(owner,"quoteReady")+" manual="+Get(owner,"manual"));
            graphics.Image(Path.Combine(output,"processing-native-reforge.png"),()=>Call(Main.instance,"DrawInventory"),Main.UIScaleMatrix,960,760);
            SingleClicks(owner,input,p,settings,graphics);
            ContinuousTopTier(host,owner,input,p,settings,graphics);
            NativeReforgeChecks.Sample(input,false,200,600);Call(owner,"Update");Draw(graphics);Draw(graphics);
            Main.reforgeItem.ResetPrefix();Main.screenWidth=1920;Main.screenHeight=1080;PlayerInput.CacheOriginalScreenDimensions();Main.UIScale=1.5f;
            NativeReforgeChecks.Sample(input,false,180,465);Call(owner,"Update");Draw(graphics);
            before=NativeReforgeChecks.Total(p);fee=(long)Get(owner,"quote");PlayerInput.SetZoom_Unscaled();
            NativeReforgeChecks.SampleWorld(input,true,180,465);Call(owner,"Update");
            Require(before-NativeReforgeChecks.Total(p)==fee,"150% first automatic payment happens in Update, before ordinary Draw fallback");Draw(graphics);
            Require(before-NativeReforgeChecks.Total(p)==fee && Main.reforgeItem.prefix!=0,"physical pointer and native UI quote remain valid across 150% Draw to unscaled Update");
            NativeReforgeChecks.Sample(input,false);Call(owner,"Update");Main.InReforgeMenu=false;p.SetTalkNPC(-1);Main.playerInventory=false;
        }
        private static void SingleClicks(object owner,object input,Player p,ProcessingSettings settings,ProbeGraphics graphics)
        {
            // Use the original DrawInventory release/cooldown gate, not a
            // direct call to the payment adapter. Each case gets a fresh click.
            foreach(var ids in new[]{Array.Empty<int>(),new[]{81,84}})
            {
                NativeReforgeChecks.Sample(input,false,200,600);Call(owner,"Update");Draw(graphics);
                NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true,prefixes:ids));
                Main.reforgeItem.ResetPrefix();
                NativeReforgeChecks.Sample(input,false);Call(owner,"Update");Draw(graphics);
                long before=NativeReforgeChecks.Total(p),fee=(long)Get(owner,"quote");
                bool savedPaused=Main.gamePaused;
                try
                {
                    Main.gamePaused=ids.Length!=0;
                    if(Main.gamePaused)NativeReforgeChecks.Sample(input,true);
                    else NativeReforgeChecks.SampleWorld(input,true);
                    Call(owner,"Update");
                    Require(before==NativeReforgeChecks.Total(p) && Main.reforgeItem.prefix==0,"empty intersection never auto-pays before Draw");
                    Draw(graphics);
                    int prefix=Main.reforgeItem.prefix;
                    Require(prefix!=0 && before-NativeReforgeChecks.Total(p)==fee,"the native hammer still rolls once at the displayed quote");
                    Draw(graphics);Main.gamePaused=false;NativeReforgeChecks.SampleWorld(input,true);Main.mouseLeftRelease=false;Call(owner,"Update");Draw(graphics);
                    Require(before-NativeReforgeChecks.Total(p)==fee && Main.reforgeItem.prefix==prefix,"repeated Draw and held Update cannot repeat a manual roll");
                }
                finally {Main.gamePaused=savedPaused;}
            }
        }
        private static void ContinuousTopTier(object host,object owner,object input,Player p,ProcessingSettings settings,ProbeGraphics graphics)
        {
            var saved=Main.rand;int seed=0,prefix=0;
            try
            {
                for(;seed<512;seed++)
                {
                    Main.rand=new Terraria.Utilities.UnifiedRandom(seed);var probe=new Item();probe.SetDefaults(53);bool top;
                    probe.Prefix(-2,out top);if(top){prefix=probe.prefix;break;}
                }
                Require(prefix>0,"native top-tier prefix seed available for full Draw loop");
                NativeReforgeChecks.Sample(input,false);Call(owner,"Update");Main.reforgeItem.ResetPrefix();
                NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true,new[]{Lang.prefix[Main.reforgeItem.GetRollablePrefixes().First(id=>id!=prefix)].Value}));
                typeof(Main).GetField("reforgeCooldown",Flags).SetValue(null,0); // Initial fixture only, never between rolls.
                Draw(graphics);
                for(int i=0;i<3;i++)
                {
                    long before=NativeReforgeChecks.Total(p),fee=(long)Get(owner,"quote");Main.rand=new Terraria.Utilities.UnifiedRandom(seed);
                    NativeReforgeChecks.SampleWorld(input,true);Main.mouseLeftRelease=i==0;Call(owner,"Update");Draw(graphics);Draw(graphics);
                    Require(before-NativeReforgeChecks.Total(p)==fee && Main.reforgeItem.prefix==prefix,"full native Draw/Update top-tier loop pays once per held Update: "+i);
                    Require((int)typeof(Main).GetField("reforgeCooldown",Flags).GetValue(null)==60,"top-tier automatic loop leaves native cooldown intact through repeated Draws");
                }
                NativeReforgeChecks.Sample(input,false);Call(owner,"Update");
                NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true,new[]{Lang.prefix[prefix].Value}));Draw(graphics);
                long manualMoney=NativeReforgeChecks.Total(p);NativeReforgeChecks.Sample(input,true);Call(owner,"Update");Draw(graphics);Draw(graphics);
                Require(manualMoney==NativeReforgeChecks.Total(p),"already-matched manual exception still obeys original top-tier cooldown");
                NativeReforgeChecks.Sample(input,false,200,600);Call(owner,"Update");Draw(graphics);Draw(graphics);
                NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true,Main.reforgeItem.GetRollablePrefixes().Select(id=>Lang.prefix[id].Value).Distinct()));
            }
            finally{Main.rand=saved;}
        }
        private static void Draw(ProbeGraphics graphics){Main.mouseX=PlayerInput.MouseInfo.X;Main.mouseY=PlayerInput.MouseInfo.Y;typeof(PlayerInput).GetMethod("CacheOriginalInput",Flags).Invoke(null,null);PlayerInput.SetZoom_UI();graphics.Pixels(()=>Call(Main.instance,"DrawInventory"),Main.UIScaleMatrix);}
    }
}
