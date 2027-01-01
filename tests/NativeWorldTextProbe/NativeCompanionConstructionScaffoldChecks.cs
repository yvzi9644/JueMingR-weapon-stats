using System;
using System.Linq;
using HarmonyLib;
using JueMingR.Features.Blueprint;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeBlueprintBuildChecks
    {
        // Same natural faces, reach, starting feet and tool, varying only
        // the material. No prefilled step or injected key during the climb.
        private static void ConstructionScaffold(object context,object host,object input,object actor,
            Player owner,Player body,Player other,Func<object> dispatch,Func<bool> following,Action stop)
        {
            const int floor=96,left=90,height=14,y=floor-height;
            var crew=Get(context,"Companions");
            var nav=Get(Get(actor,"Behavior"),"Navigator");
            var profile=(CompanionProfile)Get(actor,"Profile");
            var mobility=Get(actor,"Mobility");
            var map=(RedRegionMap)Get(host,"redMap");
            var original=Main.item;
            var zoneField=AccessTools.Field(crew.GetType().Assembly.GetType(crew.GetType().Namespace+".CompanionZones",true),"current");
            var zones=zoneField.GetValue(null);
            void Tick()
            {
                Step(context,input);
                body.Update(body.whoAmI);
                other.Update(other.whoAmI);
                if ((int)Get(nav,"routeJobId")>=0) System.Threading.Thread.Sleep(1);
            }
            void Run(bool blue,int type,string mode="")
            {
                int x=left+(blue ? 5 : 4);
                string name=(blue ? "build" : "remove")+" "+type+" "+mode;
                bool shared=mode=="owner-near" || mode=="owner-on";
                int held=mode=="owner-near" ? left+1 : x;
                bool cancelled=mode=="before" || mode=="after";
                bool unavailable=type==0 || mode=="reserved" || mode=="favorite" || mode=="wire" || mode=="forbidden";
                Call(host,"ClearProjection");
                foreach (var region in map.Regions.ToArray()) Call(host,"RetireRedRegion",region);
                Main.item=Enumerable.Range(0,original.Length).Select(i=>new WorldItem{whoAmI=i}).ToArray();
                body.hitTile=new HitTile();
                body.itemTime=body.itemAnimation=body.toolTime=0;
                body.controlUseItem=body.channel=false;
                body.RemoveAllGrapplingHooks();
                if (body.mount.Active) body.mount.Dismount(body);
                foreach (var item in body.inventory.Concat(body.armor).Concat(body.miscEquips)) item.TurnToAir();
                body.inventory[0].SetDefaults(mode=="tool" ? ItemID.GoldPickaxe : ItemID.IronPickaxe);
                if (mode=="flight") body.armor[3].SetDefaults(ItemID.LongRainbowTrailWings);
                if (mode=="choice")
                {
                    body.inventory[3]=new Item(ItemID.StoneBlock){stack=26};
                    body.inventory[4]=new Item(ItemID.Rope){stack=26};
                    body.inventory[5]=new Item(ItemID.DirtBlock){stack=26};
                }
                int initial=mode=="reserved" ? 2 : mode=="surplus" ? 3 : 26;
                if (type>0)
                {
                    body.inventory[1].SetDefaults(type);
                    body.inventory[1].stack=initial;
                    body.inventory[1].favorited=mode=="favorite";
                }
                if (blue && mode!="reserved" && mode!="surplus") body.inventory[2].SetDefaults(ItemID.DirtBlock);
                for (int a=44;a<146;a++)
                for (int b=48;b<110;b++)
                {
                    Main.tile[a,b].ClearEverything();
                    if (b>=floor || a==left && b>=floor-24 || a==left+5 && b>=floor-11 ||
                        a==(blue ? x+1 : x) && b==y) NativeToolsChecks.Tile(a,b,TileID.Stone);
                }
                if (shared) NativeToolsChecks.Tile(held,y,TileID.Stone);
                if (mode=="stairs")
                    for (int h=4;h<=8;h+=4) NativeToolsChecks.Tile(left+1,floor-h,TileID.Platforms);
                if (mode=="tool") NativeToolsChecks.Tile(x,y,TileID.Obsidian);
                // Both strips can now be visited. Keep the no-spend
                // control closed on both, including a distant launch.
                if (mode=="wire")
                    for (int col=left+1;col<left+5;col++)
                    {
                        Main.tile[col,floor-5].wire(true);
                        Main.tile[col+6,floor-5].wire(true);
                    }
                if (mode=="forbidden")
                    NativeCompanionVerticalFollowChecks.PublishZone(crew,left+1,floor-4,left+10,floor-4,"Interact",false);
                Require((bool)Call(crew,"SetBehavior",profile.Id,new CompanionBehavior
                    {Follow=false,AttackEnabled=false,HealthRecoveryEnabled=false,AutoTeleportEnabled=false}),"scaffold standby");
                body.Bottom=new Vector2((left+3)*16,floor*16);
                owner.Bottom=shared ? new Vector2((held+.75f)*16,y*16) : new Vector2((left+6.5f)*16,floor*16);
                other.Bottom=new Vector2((left-10)*16,floor*16);
                foreach (var p in new[]{body,owner,other})
                {
                    p.velocity=Vector2.Zero;
                    p.fallStart=p.fallStart2=(int)(p.position.Y/16);
                }
                Call(nav,"ResetPosition");
                Call(mobility,"Reset",Get(actor,"Generation"));
                NativeQuickItemChecks.Sample(input,Array.Empty<Keys>());
                for (int i=0;i<5;i++) Tick();
                if (blue)
                    Place(context,host,input,Asset(host,
                        new CaptureCell{Layers=CaptureLayer.Tile,TileType=TileID.Dirt},
                        new CaptureCell{X=1,Y=0,Layers=CaptureLayer.Tile,TileType=TileID.Stone},
                        new CaptureCell{X=1,Y=height,Layers=CaptureLayer.Tile,TileType=TileID.Stone}),x,y);
                else
                {
                    Call(host,"ToggleRed");
                    Call(host,"AcceptRedPointer",true,false,left+1,y,200,160);
                    Call(host,"AcceptRedPointer",false,true,x,floor-1,200,160);
                    Call(host,"CommitRed");
                }
                var order=dispatch();
                var site=Get(order,"Site");
                bool Allowed(int a,int b)=>(bool)Call(host,"ScaffoldSiteAllowed",site,a,b,false,null);
                Require(Allowed(left+1,y+2) && !Allowed(left,y+2) && !Allowed(x+1,y) && !Allowed(left+1,y-1) &&
                    !Allowed(left+1,floor+1) && (!blue || !Allowed(x,y+1) && Allowed(x+5,y) && !Allowed(x+6,y)),
                    "actual red selection or just the two four-wide blue side bands");
                var job=Get(actor,"TaskWork");
                int ticks=0,peak=0,first=0,changed=0;
                bool used=false,intervened=false,protectedStep=false;
                var priorOwner=owner.Bottom;
                float wings=body.wingTime;
                bool flew=false;
                Point replaced=default;
                object plan=null;
                int N(string key)=>plan==null ? 0 : (int)Get(plan,key);
                int Reads(string key)
                {
#if DEBUG
                    return N(key);
#else
                    return 0;
#endif
                }
                bool Target()=>Main.tile[x,y].active()==blue && (!blue || Main.tile[x,y].type==TileID.Dirt);
                int startingLife=body.statLife;
                bool WireSiteIntact()
                {
                    // Two four-wide empty strips separated by the two
                    // blueprint columns. Neither strip may actually change.
                    for (int start=left+1;start<=left+7;start+=6)
                    for (int col=start;col<start+4;col++)
                    for (int row=y;row<floor;row++)
                    {
                        var tile=Main.tile[col,row];
                        if (tile.active() || tile.wire()!=(row==floor-5) || tile.actuator()) return false;
                    }
                    return !Main.tile[x,y].active() && body.statLife==startingLife && body.Bottom.X<x*16 &&
                        body.inventory[1].type==type && body.inventory[1].stack==initial &&
                        body.inventory[2].type==ItemID.DirtBlock && body.inventory[2].stack==1;
                }
                while (GetOptional(actor,"TaskWork")!=null && ++ticks<3000)
                {
                    Tick();
                    if (shared) Require(owner.Bottom==priorOwner && Main.tile[held,y].active() &&
                        Main.tile[held,y].type==TileID.Stone && body.statLife==startingLife,
                        "the occupied block survives every swing "+name);
                    if (mode=="wire") Require(WireSiteIntact(),"blocked approach preserves wires, health and both stacks");
                    flew|=body.wingTime<wings;
                    wings=body.wingTime;
                    plan=GetOptional(order,"Scaffold");
                    if (Target() && changed==0) changed=ticks;
                    if (plan==null) continue;
                    // In the plain red shaft only our own supports remain
                    // once the one formal target is gone. Waiting for the
                    // region to verify empty before picking them is futile.
                    if (!blue && mode=="" && changed!=0 && (bool)Get(plan,"Using"))
                        Require(GetOptional(order,"Verifying")==null,name+" goes straight to support recovery");
                    var cells=GetOptional(plan,"Cells") as Array;
                    if (cells==null) continue;
                    int actual=0;
                    foreach (object cell in cells)
                    {
                        var p=(Point)Get(cell,"StepCell");
                        // An unreachable launch can be proposed on the far
                        // blue strip. This case still requires zero edits.
                        bool far=blue && mode=="wire" && p.X>=left+7 && p.X<=left+10;
                        Require((p.X>left && p.X<=left+4 || far) && p.Y>=y && p.Y<floor,
                            "all requested cells inside the authorized aperture");
                        var tile=Main.tile[p.X,p.Y];
                        if (!tile.active()) continue;
                        if (mode=="taken" && p==replaced) continue;
                        actual++;
                        Require(tile.type==(type==ItemID.Rope ? TileID.Rope : type==ItemID.WoodPlatform ?
                            TileID.Platforms : type==ItemID.DirtBlock ? TileID.Dirt : TileID.Stone),"exact temporary tile");
                        if (changed==0 && (type==ItemID.Rope ? body.pulley :
                            body.Bottom.Y==p.Y*16 && Math.Abs(body.Bottom.X-p.X*16-8)<18)) used=true;
                    }
                    if (actual>peak)
                    {
                        if (first==0) first=ticks;
                        peak=actual;
                        Require(body.inventory[1].stack==initial-peak,"real debits precede use");
                        if (peak==1 && (mode=="ceiling" || mode=="passage"))
                        {
                            // Beyond the second platform's immediate neighbours,
                            // but inside the climber's actual headroom.
                            const int row=floor-10;
                            if (mode=="passage")
                                NativeCompanionVerticalFollowChecks.PublishZone(crew,left+1,row,left+4,row,"Move",false);
                            else
                                for (int i=left+1;i<=left+4;i++) NativeToolsChecks.Tile(i,row,TileID.Stone);
                            intervened=true;
                        }
                        if (mode=="withdraw" && peak==1)
                        {
                            body.inventory[2].TurnToAir();
                            intervened=true;
                        }
                        if (mode=="tool" && peak==1)
                        {
                            body.inventory[0].SetDefaults(ItemID.CopperPickaxe);
                            intervened=true;
                        }
                        if (type==ItemID.WoodPlatform && mode=="" && !blue && peak==1)
                            ScaffoldReceipts(crew,actor,order,plan,cells.GetValue(0));
                        if (mode=="taken" && peak==1)
                        {
                            replaced=(Point)Get(cells.GetValue(1),"StepCell");
                            Require(WorldGen.PlaceTile(replaced.X,replaced.Y,TileID.Platforms,forced:true),
                                "a different player takes the empty second site before our next hand");
                            intervened=true;
                        }
                    }
                    if (mode=="held" && changed>0 && !protectedStep)
                    {
                        var p=(Point)Get(cells.GetValue(1),"StepCell");
                        if (!intervened)
                        {
                            owner.Bottom=new Vector2(p.X*16+8,p.Y*16);
                            intervened=true;
                        }
                        Require(Main.tile[p.X,p.Y].active(),"wait for the occupied platform");
                        if (GetOptional(plan,"Removing") is Func<bool> guard)
                        {
                            Require(!(bool)guard(),"owner standing on the upper link blocks its removal");
                            owner.Bottom=priorOwner;
                            CheckScaffoldStep(crew,other,p,guard);
                            protectedStep=true;
                        }
                    }
                    if (mode=="replace" && !intervened && N("Confirmed")>=2 && changed!=0)
                    {
                        var cell=cells.GetValue(1);
                        replaced=(Point)Get(cell,"StepCell");
                        var tile=Main.tile[replaced.X,replaced.Y];
                        WorldGen.KillTile(replaced.X,replaced.Y,fail:true);
                        Require((bool)Get(Get(cell,"Watch"),"Current"),"unbroken strike keeps the proof");
                        WorldGen.KillTile(replaced.X,replaced.Y,noItem:true);
                        Require(!tile.active() && WorldGen.PlaceTile(replaced.X,replaced.Y,TileID.Platforms,forced:true) &&
                            ReferenceEquals(tile,Main.tile[replaced.X,replaced.Y]) && !(bool)Get(Get(cell,"Watch"),"Current"),
                            "same-frame same-reference replacement invalidates only that proof");
                        intervened=true;
                    }
                    if (cancelled && actual==(mode=="before" ? 1 : 2) && !intervened)
                    {
                        stop();
                        intervened=true;
                    }
                }
                string outcome=(string)Get(job,"State");
                string report=(string)Call(crew,"ConstructionResult",profile);
                Console.WriteLine($"SCAFFOLD {name} ticks={ticks} state={outcome} peak={peak} used={used} changed={changed} "+
                    $"placed={N("Placed")} confirmed={N("Confirmed")} removed={N("Removed")} reads={Reads("Reads")} peakReads={Reads("PeakReads")} feet={body.Bottom/16}");
                Require(ticks<3000 && following() && !body.dead && GetOptional(actor,"TaskWork")==null,name+" returns control");
                if (mode=="held") Require(protectedStep,"release of the upper platform was evidence-based");
                if (plan!=null && GetOptional(plan,"Cells") is Array finished)
                    foreach (var cell in finished) Require(GetOptional(cell,"Watch")==null,name+" releases every cell watch");
                int reads=Reads("Reads");
                for (int i=0;i<38;i++) Tick();
                Require(reads==Reads("Reads") && GetOptional(actor,"TaskWorldHand")==null,name+" idle and cooldown cost");
                if (mode=="ceiling" || mode=="passage")
                {
                    Require(intervened && peak==1 && N("Placed")==1 && N("Confirmed")==1 && N("Removed")==1 &&
                        !Target() && outcome=="partial" && (bool)Get(plan,"Home"),
                        name+" stops further spending after the shaft closes and retrieves the first link");
                    if (mode=="passage") zoneField.SetValue(null,zones);
                    else for (int i=left+1;i<=left+4;i++)
                        Require(Main.tile[i,floor-10].active(),"the new ceiling remains untouched");
                    return;
                }
                if (mode=="taken" || mode=="withdraw" || mode=="tool")
                {
                    Require(intervened && peak==1 && N("Removed")==1 && outcome=="partial" &&
                        (mode=="taken" ? Main.tile[replaced.X,replaced.Y].active() : !Target()),
                        "changed conditions stop additional spending and protect foreign work "+name);
                    return;
                }
                if (mode=="flight" || mode=="stairs")
                {
                    Require(peak==0 && Target() && outcome=="succeeded" && body.inventory[1].stack==initial &&
                        (mode=="flight" ? flew : Main.tile[left+1,floor-4].active() && Main.tile[left+1,floor-8].active()),
                        "usable existing routes take priority "+name);
                    return;
                }
                if (shared)
                {
                    Require(outcome=="partial" && Math.Abs(body.Bottom.Y-floor*16)<.5f &&
                        N("Placed")==peak && N("Confirmed")==peak && N("Removed")==peak,
                        "protecting one support still requires a complete retreat "+name);
                    if (held==x) Require(!Target() && peak==0 && body.inventory[1].stack==initial,
                        "no spending to remove a held support");
                    else Require(Target() && used && peak>0 && changed>first && (bool)Get(plan,"Home"),
                        "one occupied block does not veto an independent lift");
                    for (int col=left+1;col<=x;col++)
                    for (int row=y;row<floor;row++)
                        Require(Main.tile[col,row].active()==(col==held && row==y),name+" only the held block remains");
                    return;
                }
                if (unavailable)
                {
                    if (mode=="wire") Require(outcome=="partial" && changed==0 && N("Placed")==0 &&
                        N("Confirmed")==0 && N("Removed")==0 && WireSiteIntact() &&
                        Math.Abs(body.Bottom.Y-floor*16)<.5f && Reads("PeakReads")<1000,
                        "blocked approach ends on the lower bank without a single debit");
                    Require(peak==0 && !Target() && (type==0 || body.inventory[1].stack==initial),
                        "no spending without available surplus "+name);
                    if (mode=="forbidden") zoneField.SetValue(null,zones);
                    return;
                }
                if (cancelled)
                {
                    Require(intervened && outcome=="cancelled" && !Target() && body.inventory[1].stack==initial-peak &&
                        N("Removed")==0 && report.Contains("未确认"),name+" no next hand after stop");
                    return;
                }
                Require(first>0 && changed>first && peak>=2 && used && Target() && N("Confirmed")==peak,
                    name+" autonomous full-order evidence");
#if DEBUG
                Require(Reads("PeakReads")>0 && Reads("PeakReads")<1000,name+" bounded local geometry per update");
#endif
                if (mode=="replace")
                {
                    Require(intervened && Main.tile[replaced.X,replaced.Y].active() && outcome=="partial" &&
                        N("Removed")==peak-1 && report.Contains("("+replaced.X+","+replaced.Y+")"),"replacement survives ordinary red rescans");
                    return;
                }
                Require(outcome=="succeeded" && N("Removed")==peak && (bool)Get(plan,"Home") &&
                    report.Contains("已从脚手架撤回") && report.Contains("已拆除 "+peak+" 格脚手架"),name+" returns and accounts for every support");
                for (int a=left+1;a<=left+4;a++)
                for (int b=y;b<floor;b++) Require(!Main.tile[a,b].active(),name+" shaft physically empty");
            }
            try
            {
                ConstructionAscent(context,host,input,actor,owner,body,other,dispatch,following);
                foreach (bool blue in new[]{false,true})
                {
                    Run(blue,0);
                    Run(blue,ItemID.WoodPlatform);
                    Run(blue,ItemID.StoneBlock);
                    Run(blue,ItemID.Rope);
                }
                Run(true,ItemID.DirtBlock,"reserved");
                Run(false,ItemID.WoodPlatform,"favorite");
                Run(false,ItemID.WoodPlatform,"before");
                Run(false,ItemID.WoodPlatform,"after");
                Run(false,ItemID.WoodPlatform,"replace");
                Run(true,ItemID.WoodPlatform,"withdraw");
                Run(false,ItemID.WoodPlatform,"tool");
                Run(true,ItemID.DirtBlock,"surplus");
                Run(false,ItemID.WoodPlatform,"choice");
                Run(true,ItemID.WoodPlatform,"flight");
                Run(true,ItemID.WoodPlatform,"stairs");
                Run(true,ItemID.WoodPlatform,"wire");
                Run(true,ItemID.Rope,"forbidden");
                Run(false,ItemID.WoodPlatform,"taken");
                Run(false,ItemID.WoodPlatform,"held");
                Run(false,ItemID.WoodPlatform,"owner-near");
                Run(false,ItemID.WoodPlatform,"owner-on");
                Run(true,ItemID.WoodPlatform,"passage");
                Run(true,ItemID.WoodPlatform,"ceiling");
                Run(true,ItemID.StoneBlock,"ceiling");
                Run(true,ItemID.Rope,"passage");
            }
            finally
            {
                Main.item=original;
                zoneField.SetValue(null,zones);
                Call(host,"ClearProjection");
                foreach (var region in map.Regions.ToArray()) Call(host,"RetireRedRegion",region);
            }
        }

        // A real recovery hand is ready. Overlay the other crew's footing
        // and one attached index during these synchronous permission reads
        // only. No injected input ever advances a body or performs a pick.
        private static void CheckScaffoldStep(object crew,Player other,Point p,Func<bool> guard)
        {
            var bounds=new BlueprintProjectionBounds(p.X,p.Y,1,1);
            var check=AccessTools.Method(crew.GetType(),"CheckReservedFooting");
            bool Blocked(Func<bool> request)=>(bool)check.Invoke(null,new object[]{bounds,null,null,request,null});
            Require(guard() && !Blocked(guard) && Blocked(null) && Blocked(()=>true),
                "only the exact live mining hand passes the reservation");
            int index=Array.FindIndex(Main.projectile,item=>item!=null && !item.active);
            Require(index>=0 && index<Main.maxProjectiles,"unused test grapple");
            var original=Main.projectile[index];
            var feet=other.Bottom;
            int first=other.grappling[0],count=other.grapCount;
            try
            {
                other.Bottom=new Vector2(p.X*16+8,p.Y*16);
                Require(!guard() && Blocked(guard),"idle crew support is protected");
                other.Bottom=feet;
                var hook=new Projectile{whoAmI=index,active=true,owner=other.whoAmI,aiStyle=7};
                hook.ai[0]=2;
                hook.Center=new Vector2(p.X*16+8,p.Y*16+8);
                Main.projectile[index]=hook;
                other.grapCount=1;
                other.grappling[0]=index;
                Require(Blocked(guard),"a second actor's hook delays the exact recovery hand");
                Call(crew,"RememberAttachedHooks",other);
                other.grapCount=0;
                other.grappling[0]=-1;
                Require(Blocked(guard),"an attached hook survives scratch reset");
                hook.active=false;
                Require(!Blocked(guard),"the released hook no longer blocks the return");
            }
            finally
            {
                Main.projectile[index]=original;
                other.grapCount=count;
                other.grappling[0]=first;
                other.Bottom=feet;
            }
            Console.WriteLine("PASS scaffold exact recovery guard, owner, idle crew, grapple held and released");
        }

        // Replay only packet acceptance and primary-stream order, in the
        // same tick as a real placement. Do not credit the replay to that
        // local hand or alter the original continuous observation.
        private static void ScaffoldReceipts(object crew,object actor,object order,object plan,object cell)
        {
            var hand=Get(actor,"TaskWorldHand");
            var position=(Point)Get(cell,"StepCell");
            var pending=crew.GetType().Assembly.GetType(crew.GetType().Namespace+".CompanionPendingSteps",true);
            bool Pending()=>(bool)AccessTools.Method(pending,"Contains").Invoke(null,new object[]{position.X,position.Y});
            var box=new Rectangle(position.X,position.Y,1,1);
            void Sync()=>AccessTools.Method(pending,"ReconcileArea").Invoke(null,new object[]{box});
            byte[] packet={11,0,MessageID.TileManipulation,1,(byte)position.X,0,(byte)position.Y,0,(byte)TileID.Platforms,0,0};
            void Echo(byte[] message)=>Call(crew,"ObserveStepEcho",message,2,message.Length-2);
            var sent=Get(hand,"SentToWorld");
            var echo=Get(hand,"TileEcho");
            foreach (var trial in new[]{"accepted","dropped","conflict"})
            {
                var shadow=Activator.CreateInstance(plan.GetType(),true);
                var candidate=Activator.CreateInstance(cell.GetType(),true);
                var cells=Array.CreateInstance(cell.GetType(),1);
                cells.SetValue(candidate,0);
                Set(shadow,"State",Get(plan,"State"));
                Set(shadow,"Cells",cells);
                Set(candidate,"StepCell",position);
                Set(order,"Scaffold",shadow);
                try
                {
                    AccessTools.Method(crew.GetType(),"ObserveStepPrediction").Invoke(null,new[]{actor,packet});
                    Require(Pending() && (bool)Get(Get(candidate,"Watch"),"Current") && !(bool)Get(candidate,"Confirmed"),
                        "predictions are isolated before queue acceptance");
                    if (trial=="dropped")
                    {
                        Sync();
                        Require(!Pending() && !(bool)Get(candidate,"Echo"),"area images restore terrain only");
                        Echo(packet);
                        Require((bool)Get(candidate,"Invalid") && !(bool)Get(candidate,"Echo"),"a rejected send cannot be revived");
                        continue;
                    }
                    Call(crew,"ObserveTaskWorldSend",actor,packet);
                    Call(crew,"ObserveTaskWorldTile",position.X,position.Y);
                    Require((bool)Get(hand,"SentToWorld") && !(bool)Get(hand,"TileEcho"),"same position alone grants no receipt");
                    if (trial=="conflict")
                    {
                        var foreign=(byte[])packet.Clone();
                        foreign[10]=1;
                        Echo(foreign);
                        Echo(packet);
                        Require((bool)Get(candidate,"Invalid") && !(bool)Get(candidate,"Echo"),"a conflicting placement wins over a late echo");
                        continue;
                    }
                    Echo(packet);
                    Require(!Pending() && (bool)Get(candidate,"Echo") && (bool)Get(hand,"TileEcho") &&
                        !(bool)Get(candidate,"Invalid") && !(bool)Get(candidate,"Confirmed"),"one exact echo, still subject to debit and identity");
                    Echo(packet);
                    Require((bool)Get(candidate,"Invalid"),"duplicate placement cannot replace the same instance");
                }
                finally
                {
                    Sync();
                    (GetOptional(candidate,"Watch") as IDisposable)?.Dispose();
                    Set(order,"Scaffold",plan);
                    Set(hand,"SentToWorld",sent);
                    Set(hand,"TileEcho",echo);
                }
            }
            Console.WriteLine("PASS scaffold receipts accepted, duplicate, dropped, area image, conflicting and late packets");
        }
    }
}
