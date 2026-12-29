using System;
using System.Linq;
using JueMingR.Features.Processing;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.ObjectData;
using HarmonyLib;
using System.Reflection;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeExtractionChecks
    {
        private static bool mismatchedTarget;
        internal static void Run(object context,object host,object input)
        {
            TileObjectData.Initialize();var p=Main.LocalPlayer;
            foreach(var item in p.inventory)item.TurnToAir();
            p.inventory[10].SetDefaults(424);p.inventory[10].stack=5;p.position=new Vector2(640,640);p.mouseInterface=false;p.itemTime=p.itemAnimation=0;
            Main.playerInventory=false;Main.mouseItem.TurnToAir();p.selectedItemState.Select(0);p.selectedItemState.Update();
            Machine(42,40,219);
            Call(host,"Set",1,true);NativeQuickItemChecks.Until(()=>{Call(host,"Poll");return (bool)Call(host,"Value",1);});
            int before=Main.item.Count(w=>w!=null && w.active);
            Frame(context,input);
            object owner=Get(host,"Extraction");int held=p.selectedItem,material=p.inventory[10].stack,products=Main.item.Count(w=>w!=null && w.active);
            Require((bool)Get(owner,"Active") && held==10,"extraction group 1 starts through real native selection/use");
            NativeProcessingChecks.EmptyOuterUpdate(host,input);NativeProcessingChecks.EmptyOuterUpdate(host,input);
            Require((bool)Get(owner,"Active") && p.selectedItem==held && p.selectedItemState.HasActiveOverride && p.inventory[10].stack==material && Main.item.Count(w=>w!=null && w.active)==products,"extraction group 1: true empty epochs retain active selected-item lease without consume/product/return");
            const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance;
            var foreground=input.GetType().GetField("foregroundWindow",flags);object originalForeground=foreground.GetValue(input);
            try
            {
                foreground.SetValue(input,(Func<IntPtr>)(()=>new IntPtr(2)));FocusHelper.IsSelectedApplication=false;
                NativeProcessingChecks.EmptyOuterUpdate(host,input,false);NativeProcessingChecks.EmptyOuterUpdate(host,input,false);
                Require((bool)Get(owner,"Active") && p.selectedItem==held && p.selectedItemState.HasActiveOverride && p.inventory[10].stack==material && Main.item.Count(w=>w!=null && w.active)==products,"extraction group 1: existing background contract retains intent in true empty epochs without consumption");
            }
            finally{foreground.SetValue(input,originalForeground);FocusHelper.IsSelectedApplication=true;}
            for(int frame=0;frame<110 && p.inventory[10].stack>0;frame++)Frame(context,input);
            Require(p.inventory[10].IsAir || p.inventory[10].stack==0,"real ItemCheck consumes extraction material without a mouse hold; remaining="+p.inventory[10].stack+" error="+GetOptional(host,"Error"));
            Require(Main.item.Count(w=>w!=null && w.active)>before,"native extraction creates actual local world products");
            Call(host,"Set",1,false);NativeQuickItemChecks.Until(()=>{Call(host,"Poll");return (bool)Call(host,"Controls",1);});
            for(int frame=0;frame<35;frame++)Frame(context,input);
            Require(p.selectedItem==0 && !p.controlUseItem && !Main.mouseLeft,"extraction restores its selection and input");
            Require(GetOptional(host,"Error")==null,"normal depletion and delayed native Air cleanup are confirmed, not an unknown result");
            NativeExtractionPickupChecks.Run(context,host,input);
            Configured(context,host,input);
            Matrix(context,host,input);
            StableMachine(context,host,input);
            NativeExtractionBoundaryChecks.Run(context,host,input);
            EmptyCancellation(context,host,input);
            NativeExtractionTradeChecks.Run(context,host,input);
            InterruptedStack(context,host,input);
            Console.WriteLine("PASS G08 extraction: actual native ItemCheck, material consumption, world products and own input return.");
        }
        private static int productCalls;
        private static void ChangeDuringDrop(Player __instance)
        {
            if(++productCalls==1)__instance.inventory[10].stack++;
        }
        private static void InterruptedStack(object context,object host,object input)
        {
            var p=Main.LocalPlayer;
            foreach(var item in p.inventory)item.TurnToAir();
            p.position=new Vector2(640,640);p.inventory[10]=new Item();p.inventory[10].SetDefaults(424);p.inventory[10].stack=5;
            p.selectedItemState.Select(0);p.selectedItemState.Update();p.itemAnimation=p.itemTime=0;Machine(42,40,219);
            var audit=new Harmony("JueMingR.Tests.ExtractionMismatch");
            var drop=typeof(Player).GetMethod("DropItemFromExtractinator",BindingFlags.Instance|BindingFlags.NonPublic);
            productCalls=0;audit.Patch(drop,postfix:new HarmonyMethod(typeof(NativeExtractionChecks),nameof(ChangeDuringDrop)));
            try
            {
                NativeExtractionBoundaryChecks.Enable(host,true);
                for(int i=0;i<100;i++)Frame(context,input);
                var ownership=(JueMingR.Platform.Items.ItemOperationOwnership)Get(Get(host,"Items"),"Ownership");
                Require(productCalls==1 && p.inventory[10].stack==5 && !ownership.IsProtected(10),"mismatched real product stops only that stack after animation");
                Item first=p.inventory[10];p.inventory[11]=first;p.inventory[10]=new Item();p.inventory[10].SetDefaults(424);p.inventory[10].stack=2;
                for(int i=0;i<100;i++)Frame(context,input);
                Require(first.stack==5 && p.inventory[10].IsAir && productCalls==3 && !ownership.IsProtected(10),"moved source stays skipped while same-slot replacement extracts normally");
            }
            finally{audit.Unpatch(drop,HarmonyPatchType.All,audit.Id);NativeExtractionBoundaryChecks.Enable(host,false);}
        }
        private static void EmptyCancellation(object context,object host,object input)
        {
            var p=Main.LocalPlayer;foreach(var item in p.inventory)item.TurnToAir();p.position=new Vector2(640,640);p.inventory[10].SetDefaults(424);p.inventory[10].stack=10;
            p.selectedItemState.Select(0);p.selectedItemState.Update();p.itemAnimation=p.itemTime=0;Machine(42,40,219);NativeExtractionBoundaryChecks.Enable(host,true);
            Frame(context,input);Require((bool)Get(Get(host,"Extraction"),"Active"),"extraction group 2 has active lease");
            p.inventory[5].SetDefaults(3507);p.selectedItemState.Select(5);int remaining=p.inventory[10].stack;
            NativeProcessingChecks.EmptyOuterUpdate(host,input);
            NativeExtractionBoundaryChecks.Enable(host,false);for(int i=0;i<40;i++)Frame(context,input);
            Require(p.selectedItem==5 && p.inventory[10].stack==remaining,"extraction group 2: real new selection in an empty epoch cancels without reclaiming it or consuming material");
            p.selectedItemState.Select(0);p.selectedItemState.Update();
        }
        private static void StableMachine(object context,object host,object input)
        {
            var p=Main.LocalPlayer;foreach(var item in p.inventory)item.TurnToAir();p.position=new Vector2(640,640);p.inventory[10].SetDefaults(424);p.inventory[10].stack=100;Machine(42,40,219);
            var field=host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Processing.ExtractionMachine").GetField("Searches",BindingFlags.Static|BindingFlags.NonPublic);
            long before=(long)field.GetValue(null);Call(host,"Set",1,true);NativeQuickItemChecks.Until(()=>{Call(host,"Poll");return (bool)Call(host,"Value",1);});
            for(int i=0;i<180;i++)Frame(context,input);
            Require(p.inventory[10].stack<95,"stable machine has real repeated consumes");
            Require((long)field.GetValue(null)-before<=1,"stable reachable machine is reused instead of repeated full-area searches");
            Call(host,"Set",1,false);NativeQuickItemChecks.Until(()=>{Call(host,"Poll");return (bool)Call(host,"Controls",1);});for(int i=0;i<40;i++)Frame(context,input);
            before=(long)field.GetValue(null);foreach(var item in p.inventory)item.TurnToAir();Call(host,"Set",1,true);NativeQuickItemChecks.Until(()=>{Call(host,"Poll");return (bool)Call(host,"Value",1);});
            for(int i=0;i<180;i++)Frame(context,input);Require(before==(long)field.GetValue(null),"no material does zero machine searches");
            p.inventory[10].SetDefaults(424);p.inventory[10].stack=100;for(int y=40;y<43;y++)for(int x=42;x<45;x++)Main.tile[x,y].active(false);
            before=(long)field.GetValue(null);for(int i=0;i<180;i++)Frame(context,input);
            Require((long)field.GetValue(null)-before<=30 && p.inventory[10].stack==100,"known missing machine probes at most once per six updates without native consumption");
            Call(host,"Set",1,false);NativeQuickItemChecks.Until(()=>{Call(host,"Poll");return (bool)Call(host,"Controls",1);});
            before=(long)field.GetValue(null);for(int i=0;i<600;i++)Frame(context,input);Require(before==(long)field.GetValue(null),"disabled extraction does no machine work even with materials present");
        }
        private static void Configured(object context,object host,object input)
        {
            var setting=((ProcessingSettings[])Get(host,"Settings"))[1];var p=Main.LocalPlayer;
            foreach(var item in p.inventory)item.TurnToAir();
            p.position=new Vector2(640,640);p.selectedItemState.Select(0);p.selectedItemState.Update();
            p.itemAnimation=p.itemTime=0;Machine(42,40,219);
            p.inventory[0].SetDefaults(173);p.inventory[0].stack=10;
            p.inventory[10].SetDefaults(4090);p.inventory[10].stack=10;
            NativeProcessingUiChecks.Save(setting,new ProcessingOptions(true));
            for(int i=0;i<50 && p.inventory[10].stack==10;i++)Frame(context,input);
            Require(p.inventory[0].stack==10 && p.inventory[10].stack==9 && (bool)Get(Get(host,"Extraction"),"Active"),
                "default skips selected obsidian and handles allowed shell piles of the same native mode");
            // Commit before any subsequent game step so the busy guard alone
            // cannot make the final authorization test pass.
            NativeProcessingUiChecks.Save(setting,new ProcessingOptions(true,materials:1));
            for(int i=0;i<70;i++)Frame(context,input);
            Require(p.inventory[0].stack==10 && p.inventory[10].stack==9 && p.selectedItem==0 && !(bool)Get(Get(host,"Extraction"),"Active"),
                "removed group invalidates an in-progress extraction and returns selection");
            NativeProcessingUiChecks.Save(setting,new ProcessingOptions(true,materials:0));
            p.inventory[11].SetDefaults(424);p.inventory[11].stack=3;
            for(int i=0;i<80;i++)Frame(context,input);
            Require(p.inventory[11].stack==3 && !(bool)Get(Get(host,"Extraction"),"Active"),"empty list permits no automatic use");
            Call(host,"Set",1,false);NativeQuickItemChecks.Until(()=>{Call(host,"Poll");return !setting.Busy;});
            Require(setting.Ready && !setting.Value.Enabled && setting.Value.Materials==0,"main switch preserves empty list");
        }
        private static void Matrix(object context,object host,object input)
        {
            var p=Main.LocalPlayer;var extraction=Get(host,"Extraction");
            var setting=((ProcessingSettings[])Get(host,"Settings"))[1];
            NativeProcessingUiChecks.Save(setting,new ProcessingOptions(false,materials:ProcessingOptions.AllMaterials));
            int[] materials=Enumerable.Range(1,Terraria.ID.ItemID.Count-1).Where(t=>Terraria.ID.ItemID.Sets.ExtractinatorMode[t]>=0).ToArray();
            Require(materials.Length==16 && materials.Select(t=>Terraria.ID.ItemID.Sets.ExtractinatorMode[t]).Distinct().Count()==7,"native .8 auto input is exactly 16 types / 7 modes");
            var audit=new Harmony("JueMingR.Tests.ExtractionTarget");
            var drop=typeof(Player).GetMethod("DropItemFromExtractinator",BindingFlags.Instance|BindingFlags.NonPublic);
            audit.Patch(drop,prefix:new HarmonyMethod(typeof(NativeExtractionChecks),nameof(CheckTarget)));
            try
            {
                foreach(int machine in new[]{219,642})foreach(int material in materials)
                {
                    foreach(var item in p.inventory)item.TurnToAir();p.inventory[10].SetDefaults(material);p.inventory[10].stack=2;p.position=new Vector2(640,640);
                    p.selectedItemState.Select(0);p.selectedItemState.Update();p.itemAnimation=p.itemTime=0;Machine(42,40,machine);
                    Call(host,"Set",1,true);NativeQuickItemChecks.Until(()=>{Call(host,"Poll");return (bool)Call(host,"Value",1);});
                    Frame(context,input);p.position=new Vector2(688,640); // Next use selects another legal part; no stale product position.
                    for(int f=0;f<140 && !p.inventory[10].IsAir && p.inventory[10].stack>0;f++)Frame(context,input);
                    Require(p.inventory[10].IsAir || p.inventory[10].stack==0,"full native material consumed: "+material+" machine="+machine);
                    Require(!mismatchedTarget,"drop mouse position follows current nearest machine part");
                    Call(host,"Set",1,false);NativeQuickItemChecks.Until(()=>{Call(host,"Poll");return (bool)Call(host,"Controls",1);});for(int f=0;f<40;f++)Frame(context,input);
                    Require(!(bool)Get(extraction,"Active") && GetOptional(extraction,"Failure")==null,"completed extraction retires own selection/lease");
                }
            }
            finally{audit.Unpatch(drop,HarmonyPatchType.All,audit.Id);}
            NativeProcessingUiChecks.Save(setting,new ProcessingOptions());
            Console.WriteLine("PASS G08 extraction matrix: all 16 native inputs on both machines, movement changes nearest part without stale output target.");
        }
        private static void CheckTarget()
        {var world=Main.ReverseGravitySupport(Main.MouseScreen)+Main.screenPosition;if(Math.Abs(world.X-(Player.tileTargetX*16+8))>1 || Math.Abs(world.Y-(Player.tileTargetY*16+8))>1)mismatchedTarget=true;}
        internal static void Frame(object context,object input)
        {NativeQuickItemChecks.Sample(input,new Keys[0]);Call(Get(context,"Shell"),"ProcessInput");NativeQuickItemChecks.NativeFrame(Main.LocalPlayer);Call(context,"UpdateRuntime");}
        internal static void Machine(int left,int top,int type)
        {for(int y=0;y<3;y++)for(int x=0;x<3;x++){var t=Main.tile[left+x,top+y];t.active(true);t.type=(ushort)type;t.frameX=(short)(18*x);t.frameY=(short)(18*y);}}
    }
}
