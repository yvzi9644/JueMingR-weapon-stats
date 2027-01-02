using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using JueMingR.Features.Blueprint;
using JueMingR.Features.MapMarkers;
using JueMingR.Platform.Companions;
using JueMingR.Platform.WorldTargets;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionTasksChecks
    {
        internal static void Run(object context, object host, object input, Player human, Player first, Player second, Action tick)
        {
            var firstActor = Call(host, "Owned", first);
            var secondActor = Call(host, "Owned", second);
            var a = (CompanionProfile)Get(firstActor, "Profile");
            var b = (CompanionProfile)Get(secondActor, "Profile");
            long world = (long)Get(host,"session");
            CompanionTaskIdentity Identity(object actor, CompanionProfile profile) => new CompanionTaskIdentity(
                profile.OwnerId, profile.Id, world, (long)Get(actor, "Generation"), profile.DataEpoch);
            var aid = Identity(firstActor,a);
            var bid = Identity(secondActor,b);
            var humanBefore = human.Bottom;
            var bodyBefore = first.Bottom;
            var secondBefore = second.Bottom;
            var tileBefore = Main.tile;
            var rodBefore = first.inventory[0];
            var workSupplies = first.inventory.Skip(43).Take(6).ToArray();
            var before = (CompanionBehavior)((CompanionProfile)Get(firstActor,"Profile")).Behavior;
            var zones = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionZones", true);
            bool restoreBuild = false;
            void SetBuildRestriction(bool forbid)
            {
                var pump = AccessTools.Method(zones, "Pump");
                object[] args = { Get(host, "zoneGameDirectory") };
                void Ready() => NativeQuickItemChecks.Until(() =>
                {
                    pump.Invoke(null, args);
                    return (bool)AccessTools.Property(zones, "CanEdit").GetValue(null);
                });
                Ready();
                Require((bool)AccessTools.Method(zones, "SetForbidBuild").Invoke(null, new object[] { forbid }),
                    "the isolated world accepts an explicit construction permission change");
                Ready();
                Require((bool)Get(AccessTools.Property(zones, "Current").GetValue(null), "ForbidBuild") == forbid,
                    "the action rules actually commit before any construction input");
            }
            CompanionTaskStep Node(string name, params (string Key, object Value)[] arguments) =>
                new CompanionTaskStep(name, arguments.ToDictionary(pair => pair.Key, pair => pair.Value));
            CompanionTaskSnapshot View(CompanionProfile profile) => (CompanionTaskSnapshot)Call(host,"GetTask",profile.OwnerId,profile.Id,null);
            CompanionTaskSnapshot Start(CompanionTaskIdentity identity, string name, object anchor, params CompanionTaskStep[] steps) =>
                (CompanionTaskSnapshot)Call(host,"SubmitTask",identity,name,steps,anchor,Guid.NewGuid());
            object Capture(Player player) => Call(host,"CaptureTaskSendAnchor",player);
            void Finish(CompanionProfile profile, int ticks = 240)
            {
                for (int frame = 0; frame < ticks && View(profile).IsActive; frame++) tick();
            }
            string MotionEvidence()
            {
                var navigator = Get(Get(firstActor,"Behavior"),"Navigator");
                return " feet " + first.Bottom + " velocity " + first.velocity + " target " + Get(navigator,"lastGoal") +
                    " route " + Get(navigator,"QueryStatus") + " support " + Get(navigator,"Supported") +
                    " committed " + Get(navigator,"ActionCommitted") + " no progress " + Get(navigator,"NoProgressFrames") +
                    " controls " + first.controlLeft + "/" + first.controlRight + " acceleration " + first.runAcceleration;
            }
            try
            {
                if ((bool)Call(host,"IsFishing",a.OwnerId,a.Id)) Call(host,"SetFishing",a.OwnerId,a.Id,false);
                if ((bool)Call(host,"IsFishing",b.OwnerId,b.Id)) Call(host,"SetFishing",b.OwnerId,b.Id,false);
                var manual = before.Clone();
                manual.Follow = false;
                manual.AttackEnabled = false;
                Call(host, "SetBehavior", a.Id, manual);
                Main.tile = (Tile[,])tileBefore.Clone();
                // Native Player.BordersMovement clamps the body's left edge
                // at 40 tiles. Keep this whole physical route inside it.
                for (int x = 53; x <= 84; x++)
                    for (int y = 46; y <= 56; y++)
                    {
                        Main.tile[x,y] = new Tile();
                        if (y == 55) NativeToolsChecks.Tile(x,y,TileID.Stone);
                    }
                first.Bottom = new Vector2(62*16+8,55*16);
                second.Bottom = new Vector2(58*16+8,55*16);
                human.Bottom = new Vector2(71*16+8,55*16);
                first.velocity = second.velocity = Vector2.Zero;
                Call(Get(firstActor,"Behavior"), "PositionChanged", first);
                Call(Get(secondActor,"Behavior"), "PositionChanged", second);
                first.inventory[0] = new Item(ItemID.WoodFishingPole);
                NativeCompanionServiceTaskChecks.Run(host,human,first,tick);
                NativeCompanionResourceTaskChecks.Run(context,host,human,first,tick);
                NativeCompanionWorldMemoryChecks.Run(host,human,first,second,tick);
                var frozen = Capture(human);
                var nearest = human.Bottom;
                var job = Start(aid,"去发送点",frozen,Node("move_to",("destination","here")),Node("follow_owner"));
                Require(job.State == "accepted" && job.StepCount == 2,"discovery is distinct from task admission");
                var independent = Start(bid, "第二个队友待命", Capture(human),Node("stand_by"));
                Require(independent.TaskId != job.TaskId,"parallel profiles have distinct runtime task ids");
                human.Bottom = new Vector2(80*16+8,55*16);
                for (int i=0;i<8 && View(a).Attempts.Count == 0;i++) tick();
                Require(View(a).IsActive && View(a).Attempts.Count == 1,
                    "the native pump actually begins the first step before replacing its successor: " + View(a).Detail);
                var oldPoint = first.Bottom;
                var paused = (CompanionTaskSnapshot)Call(host,"PauseTask",aid,job.TaskId,true);
                Require(paused.State == "paused","accepted work can pause independently of model reply");
                for (int i=0;i<30;i++) tick();
                Require(first.Bottom.X < oldPoint.X + 12 && View(b).State == "succeeded","paused actor holds while other body completes");
                NativeCompanionChatUiChecks.CheckTaskControls(context,host,a,b);
                var conditional = new CompanionTaskStep("stand_by",null,2,new CompanionTaskCondition("has_item",
                    new Dictionary<string,object> { ["item_type"] = (int)ItemID.WoodFishingPole, ["quantity"] = 1 }));
                var replaced = (CompanionTaskSnapshot)Call(host,"ReplaceTaskTail",aid,job.TaskId,
                    new[] { conditional },Capture(human));
                Require(replaced.TaskId == job.TaskId && replaced.StepCount == 2,
                    "edit preserves the accepted walk and replaces its unstarted follow step: " + replaced.State +
                    "/" + replaced.Detail + " (steps " + replaced.StepCount + ")");
                Call(host,"PauseTask",aid,job.TaskId,false);
                Finish(a);
                var done = View(a);
                Require(done.State == "succeeded" && Math.Abs(first.Bottom.X - nearest.X) <= 20 &&
                    Math.Abs(first.Bottom.X - human.Bottom.X) >= 100 && done.Attempts.Count == 3 &&
                    done.Attempts[1].Iteration == 0 && done.Attempts[2].Iteration == 1,
                    "native locomotion reaches the frozen send point and then executes conditional repeats on separate steps; " +
                    done.State + "/" + done.Detail + " feet " + first.Bottom + " wanted " + nearest);
                Require(Call(host, "GetTask", b.OwnerId,b.Id,job.TaskId) == null,
                    "a different selected profile cannot read the first profile's job receipt");
                var stop = (CompanionTaskSnapshot)Call(host,"StopTask",a.OwnerId,a.Id,job.TaskId);
                Require(stop.State == "cancelled" && View(b).TaskId == independent.TaskId,
                    "explicit stop releases only the intended continuous control");
                var notEnough = new CompanionTaskStep("follow_owner",null,condition:new CompanionTaskCondition("has_item",
                    new Dictionary<string,object> { ["item_type"] = (int)ItemID.WoodFishingPole, ["quantity"] = 9999 }));
                var skipped = Start(aid,"缺料则不行动",Capture(human),notEnough);
                Finish(a,12);
                Require(View(a).TaskId == skipped.TaskId && View(a).State == "skipped" &&
                    View(a).Attempts.Count == 1 && View(a).Attempts[0].State == "skipped" && GetOptional(firstActor,"TaskTravel") == null,
                    "a false known condition leaves a skip receipt, with no actual follow or success claim: " + View(a).Detail);
                var tripOrigin = first.Bottom;
                human.Bottom = new Vector2(64*16+8,55*16);
                var trip = Start(aid,"往返",Capture(human),Node("move_to",("destination","here")),
                    Node("move_to",("destination","departure")));
                human.Bottom = new Vector2(81*16+8,55*16);
                Finish(a,400);
                var returned = View(a);
                Require(returned.TaskId == trip.TaskId && returned.State == "succeeded" &&
                    returned.Attempts.Count == 2 && returned.Attempts[0].Detail.Contains("发送点") &&
                    returned.Attempts[1].Detail.Contains("出发点") && Vector2.Distance(first.Bottom,tripOrigin) < 22f,
                    "round trip uses distinct actual outbound and original companion return positions: " + returned.Detail + MotionEvidence());
                var markerA = new MarkerRecord(Guid.NewGuid().ToString("N"),64,55,8,"出发地标甲");
                var markerB = new MarkerRecord(Guid.NewGuid().ToString("N"),80,55,8,"出发地标乙");
                var previousMarkers = Get(host,"TaskMarkers");
                var previousSelection = Get(host,"TaskSelectedMarker");
                var selected = markerA;
                try
                {
                    Set(host,"TaskMarkers",(Func<IReadOnlyList<MarkerRecord>>)(()=>new[] { markerA,markerB }));
                    Set(host,"TaskSelectedMarker",(Func<string>)(()=>selected.Id));
                    var sent = Capture(human);
                    selected = markerB;
                    var marked = Start(aid,"去发送时定位的标记",sent,Node("move_to",("destination","selected")));
                    Finish(a);
                    Require(View(a).TaskId == marked.TaskId && View(a).State == "succeeded" &&
                        View(a).Attempts.Single().Value == "marker:"+markerA.Id && Math.Abs(first.Bottom.X-(64*16+8))<=20,
                        "after moving the map selection to B, native movement follows the captured A reference");
                }
                finally { Set(host,"TaskMarkers",previousMarkers); Set(host,"TaskSelectedMarker",previousSelection); }
                CheckPreviousReceipts(host,aid,a,human,first,Capture(human),tick);
                first.inventory[47] = new Item(ItemID.CopperPickaxe);
                first.inventory[48] = new Item(ItemID.StoneBlock) { stack = 3 };
                human.Bottom = first.Bottom;
                int px = (int)(first.Bottom.X/16) + 2, py = 54;
                var workAnchor = Capture(human);
                string Target(bool empty)
                {
                    int dx = px - (int)(human.Bottom.X / 16), dy = py - (int)(human.Bottom.Y / 16);
                    var args = new Dictionary<string,object>
                    {
                        ["around"] = "here", ["radius"] = 3, ["empty"] = empty, ["offset"] = (dy+3)*7+dx+3
                    };
                    var report = (CompanionTaskOutcome)Call(host,"TryGetTaskObservation",aid,"observe_tiles",args,workAnchor);
                    string row = report.Detail.Split('；').FirstOrDefault(record => record.StartsWith("(" + px + "," + py + ")"));
                    Require(row != null,"the planned test target is an actual known tile: " + report.Detail);
                    return row.Substring(row.LastIndexOf("· ",StringComparison.Ordinal) + 2).Split(' ')[0];
                }
                // Construction now defaults off. Exercise both dispositions on
                // the same selected tile without bypassing native admission.
                var refused = Start(aid,"禁止放置",workAnchor,Node("world_use",("target",Target(true)),
                    ("action","place_tile"),("item_type",(int)ItemID.StoneBlock)));
                for (int n = 0; n < 60 && View(a).State != "blocked"; n++) tick();
                Require(View(a).TaskId == refused.TaskId && View(a).State == "blocked" &&
                    !Main.tile[px,py].active() && first.inventory[48].stack == 3,
                    "default construction block protects both tile and materials: " + View(a).Detail);
                Call(host, "StopTask", a.OwnerId, a.Id, (Guid?)refused.TaskId);
                SetBuildRestriction(false);
                restoreBuild = true;
                var place = Start(aid,"放一块石头",workAnchor,Node("world_use",("target",Target(true)),
                    ("action","place_tile"),("item_type",(int)ItemID.StoneBlock)));
                Finish(a,240);
                Require(View(a).TaskId == place.TaskId && View(a).State == "succeeded" &&
                    Main.tile[px,py].active() && Main.tile[px,py].type == TileID.Stone && first.inventory[48].stack == 2,
                    "task stages a real native placement and observes one debit at the exact selected tile: " + View(a).Detail);
                first.inventory[43] = new Item(ItemID.Paintbrush);
                first.inventory[44] = new Item(ItemID.RedPaint) { stack = 3 };
                first.inventory[45] = new Item(ItemID.Wrench);
                first.inventory[46] = new Item(ItemID.Wire) { stack = 3 };
                int red = first.inventory[44].paint;
                var artwork = Start(aid,"油漆和布线",workAnchor,
                    Node("world_use",("target",Target(false)),("action","paint_tile"),("paint",red)),
                    Node("world_use",("target",Target(false)),("action","place_wire"),("item_type",(int)ItemID.Wrench)));
                Finish(a,360);
                Require(View(a).TaskId == artwork.TaskId && View(a).State == "succeeded" &&
                    Main.tile[px,py].color() == red && Main.tile[px,py].wire() &&
                    first.inventory[44].stack == 2 && first.inventory[46].stack == 2,
                    "native paint and wire work only through their own selected material and debit once: " + View(a).Detail);
                var mine = Start(aid,"挖指定石头",workAnchor,Node("world_use",("target",Target(false)),
                    ("action","mine"),("item_type",(int)ItemID.CopperPickaxe)));
                Finish(a,360);
                Require(View(a).TaskId == mine.TaskId && View(a).State == "succeeded" && !Main.tile[px,py].active(),
                    "native tool input removes the same observed tile after real mining cooldown: " + View(a).Detail);
                CheckNativeCritter(host,aid,a,first,human,second,workAnchor,tick);
                var blueprint = Get(context,"Blueprint");
                var library = (LibraryState)Get(blueprint,"Library");
                CheckProjectionVersionRefusal(host,blueprint,input,library,aid,a,first,px,py,workAnchor,tick);
                var chair = new Item(ItemID.WoodenChair);
                int bx = (int)(first.Bottom.X/16) - 2;
                first.inventory[48] = new Item(ItemID.WoodenChair) { stack = 2 };
                Require(WorldGen.PlaceObject(58,54,chair.createTile,true,chair.placeStyle,direction:1),
                    "fixture creates a genuine two-cell chair with native frames");
                var blueprintEntry = NativeBlueprintWorldMatchChecks.CaptureCompletionAsset(context,blueprint,input,library,tick,
                    58,53,1,2,"队友任务施工原版椅子");
                var chairInstance = NativeBlueprintWorldMatchChecks.Place(blueprint,input,blueprintEntry,bx,53,tick);
                Require(((CaptureSummary)Get(chairInstance,"Summary")).TargetVersion==typeof(Main).Assembly.GetName().Version.ToString(),
                    "the re-opened chair was captured on the running original client");
                var projected = (CompanionTaskOutcome)Call(host,"TryGetTaskObservation",aid,"observe_blueprints",
                    new Dictionary<string,object>(),workAnchor);
                Require(projected.State == "succeeded" && projected.Value != null,"the task reads a genuine fixed projection: " + projected.Detail);
                var construction = Start(aid,"从蓝图施工椅子",workAnchor,Node("build_projection",("reference",projected.Value)));
                NativeQuickItemChecks.Until(() => { tick(); return !View(a).IsActive; });
                Require(View(a).TaskId == construction.TaskId && View(a).State == "succeeded" &&
                    Main.tile[bx,53].active() && Main.tile[bx,54].active() && Main.tile[bx,53].type == chair.createTile &&
                    Main.tile[bx,54].type == chair.createTile && first.inventory[48].stack == 1 && (bool)Get(chairInstance,"CompletedByWorldMatch"),
                    "the same fixed instance retires by world proof after the whole original chair and one actual item debit: " + View(a).Detail + "/" +
                    String.Join("/",View(a).Attempts.Select(attempt=>attempt.Detail)) + " stack=" + first.inventory[48].stack +
                    " target=" + Main.tile[bx,53] + "/" + Main.tile[bx,54] + " source=" + Main.tile[58,53] + "/" + Main.tile[58,54]);
                CheckProjectionFinalProof(host,blueprint,input,library,aid,a,first,workAnchor,tick);
                CheckGuestProjectionAuthority(context,host,blueprint,input,library,aid,a,first,workAnchor,SetBuildRestriction);
                var stale = new CompanionTaskIdentity(a.OwnerId,a.Id,world,aid.Activation+1,a.DataEpoch);
                Require(Start(stale,"失效身份",frozen,Node("stand_by")).State == "rejected",
                    "an obsolete activation cannot start a task");
                int npcSlot=Main.maxNPCs-2;
                var oldNpc=Main.npc[npcSlot];
                try
                {
                    var oldTarget=new NPC(); oldTarget.SetDefaults(NPCID.BlueSlime); oldTarget.whoAmI=npcSlot;
                    oldTarget.active=true; oldTarget.Center=first.Center+new Vector2(30,0);
                    Main.npc[npcSlot]=oldTarget;
                    var observed=(CompanionTaskOutcome)Call(host,"TryGetTaskObservation",aid,"observe_npcs",
                        new Dictionary<string,object> { ["filter"]=oldTarget.FullName },workAnchor);
                    Require(observed.Value!=null,"real NPC observation supplies a reference");
                    var replacement=new NPC(); replacement.SetDefaults(NPCID.BlueSlime); replacement.whoAmI=npcSlot;
                    Require(replacement.generation==oldTarget.generation,"fixture exercises a reused byte instead of only a different generation");
                    replacement.active=true; replacement.Center=oldTarget.Center;
                    Main.npc[npcSlot]=replacement;
                    var resolved=Call(host,"ReadTaskNpc",observed.Value);
                    var obsolete=Start(aid,"旧草地目标",workAnchor,Node("attack_npc",("target",observed.Value)));
                    Finish(a,4);
                    var receipt=View(a);
                    Require(receipt.TaskId==obsolete.TaskId && receipt.State=="failed" && replacement.life==replacement.lifeMax,
                        "same original slot and wrapped generation cannot authorize the replacement NPC; resolution="+
                        (resolved==null?"none":ReferenceEquals(resolved,replacement)?"replacement":"other")+"; admitted="+obsolete.State+
                        "; observed="+receipt.State+"/"+receipt.Detail+"; same task="+(receipt.TaskId==obsolete.TaskId)+
                        "; life="+replacement.life+"/"+replacement.lifeMax);
                }
                finally { Main.npc[npcSlot]=oldNpc; }
                NativeCompanionChatUiChecks.CheckTaskControls(context,host,a,b,stagedOnly:true);
                Console.WriteLine("PASS companion tasks: native send-time walk and return, condition, repeat, replacement, pause, two-body identity, placement, paint, wire, mining and projected furniture.");
            }
            finally
            {
                Call(host,"StopTask",a.OwnerId,a.Id,null);
                Call(host,"StopTask",b.OwnerId,b.Id,null);
                Call(host,"SetBehavior",a.Id,before);
                human.Bottom = humanBefore; first.Bottom = bodyBefore; second.Bottom = secondBefore;
                Call(Get(firstActor,"Behavior"), "PositionChanged", first);
                Call(Get(secondActor,"Behavior"), "PositionChanged", second);
                first.inventory[0] = rodBefore;
                for(int slot=0;slot<workSupplies.Length;slot++) first.inventory[43+slot] = workSupplies[slot];
                Call(Get(context,"Blueprint"),"ClearProjection");
                Main.tile = tileBefore;
                if (restoreBuild) SetBuildRestriction(true);
            }
        }

        private static void CheckPreviousReceipts(object host, CompanionTaskIdentity identity, CompanionProfile profile,
            Player human, Player body, object anchor, Action tick)
        {
            var actorItems = body.inventory.ToArray();
            var ownerItems = human.inventory.ToArray();
            int selectedSlot = body.selectedItem;
            int ProductCount(Player player) => player.inventory.Where(item=>item?.type==ItemID.Torch).Sum(item=>item.stack);
            CompanionTaskStep Transfer(object amount) => new CompanionTaskStep("transfer_item",new Dictionary<string,object>
            {
                ["item_type"]=(int)ItemID.Torch,["amount"]=amount,["source"]="self_inventory",["destination"]="owner_inventory"
            });
            CompanionTaskSnapshot Run(params CompanionTaskStep[] steps)
            {
                var job = (CompanionTaskSnapshot)Call(host,"SubmitTask",identity,"紧邻步骤回执",steps,anchor,Guid.NewGuid());
                for (int i=0; i<24 && job.IsActive; i++)
                { tick(); job=(CompanionTaskSnapshot)Call(host,"GetTask",profile.OwnerId,profile.Id,job.TaskId); }
                return job;
            }
            try
            {
                body.inventory[46]=new Item(ItemID.StoneBlock);
                body.selectedItemState.Select(46);
                body.inventory[47]=new Item(ItemID.Wood) { stack=3 };
                body.inventory[48]=new Item(ItemID.Gel) { stack=3 };
                for(int slot=0;slot<human.inventory.Length;slot++)
                    if(human.inventory[slot]?.type==ItemID.Torch) human.inventory[slot]=new Item();
                int prior=ProductCount(human);
                var craft = new CompanionTaskStep("craft_item",new Dictionary<string,object>
                    { ["item_type"]=(int)ItemID.Torch,["amount"]=3 });
                var blank = new CompanionTaskStep("stand_by",null);
                var skip = new CompanionTaskStep("stand_by",null,condition:new CompanionTaskCondition("has_item",
                    new Dictionary<string,object> { ["item_type"]=(int)ItemID.Torch,["quantity"]=9999 }));
                var missing=Run(craft,blank,Transfer("$previous"));
                Require(missing.State=="failed" && missing.Attempts.Count==2 && missing.Attempts[0].Value=="3" &&
                    missing.Attempts[1].Value==null && ProductCount(human)==prior,
                    "an adjacent valueless receipt cannot fall back to an earlier numeric receipt: " + missing.Detail);
                var skipped=Run(craft,skip,Transfer("$previous"));
                Require(skipped.State=="failed" && skipped.Attempts.Count==2 && skipped.Attempts[1].State=="skipped" &&
                    ProductCount(human)==prior,"an adjacent skipped step cannot authorize use of an earlier number: " + skipped.Detail);
                var explicitStep=Run(craft,blank,Transfer("$step.0"));
                Require(explicitStep.State=="succeeded" && ProductCount(human)==prior+3,
                    "explicit step reference still uses the selected step's real numeric receipt: " + explicitStep.Detail);
            }
            finally
            {
                Array.Copy(actorItems,body.inventory,actorItems.Length);
                Array.Copy(ownerItems,human.inventory,ownerItems.Length);
                body.selectedItemState.Select(selectedSlot);
            }
        }

        private static void CheckProjectionVersionRefusal(object host, object blueprint, object input, LibraryState library,
            CompanionTaskIdentity identity, CompanionProfile profile, Player body, int x, int y, object anchor, Action tick)
        {
            // This exact cell and supply already worked via a real placement
            // above. Only the saved root's unsupported version prevents use.
            var stock=body.inventory[48]; int count=stock.stack;
            Require(!Main.tile[x,y].active() && Main.tile[x,y+1].active() && stock.type==ItemID.StoneBlock && count>0,
                "foreign projection could otherwise spend a real material on a known empty supported cell");
            var summary=new CaptureSummary { Width=1, Height=1, TargetVersion="1.4.5.7" };
            var window=new BlueprintProjectionWindow(new BlueprintProjectionIdentity(Guid.NewGuid(),Guid.NewGuid(),"foreign-task-fixture",1,1),
                1,summary,new BlueprintProjectionBounds(0,0,1,1),new[] { new CaptureCell { Layers=CaptureLayer.Tile,TileType=TileID.Stone } },
                Array.Empty<CaptureObject>());
            try
            {
                var entry=NativeBlueprintProjectionVisualChecks.Save(library,window);
                var instance=NativeBlueprintWorldMatchChecks.Place(blueprint,input,entry,x,y,tick);
                var observed=(CompanionTaskOutcome)Call(host,"TryGetTaskObservation",identity,"observe_blueprints",
                    new Dictionary<string,object>(),anchor);
                Require(observed.State=="succeeded" && observed.Value!=null,"the incompatible root remains a real visible projection");
                var step=new CompanionTaskStep("build_projection",new Dictionary<string,object> { ["reference"]=observed.Value });
                long projectionGeneration=(long)Get(blueprint,"projectionGeneration");
                var job=(CompanionTaskSnapshot)Call(host,"SubmitTask",identity,"尝试施工旧版蓝图",new[] { step },anchor,Guid.NewGuid());
                Require(job.State=="accepted","foreign-version negative uses the actual task admission/pump");
                var actor=Call(host,"Owned",body);
                for(int i=0;i<12 && job.IsActive;i++)
                {
                    tick();
                    Require(GetOptional(actor,"TaskWorldHand")==null,"incompatible blueprint never stages a native hand");
                    job=(CompanionTaskSnapshot)Call(host,"GetTask",profile.OwnerId,profile.Id,job.TaskId);
                }
                var attempt=job.Attempts.SingleOrDefault();
                Require(job.State=="failed" && attempt?.Reason=="blueprint-version-mismatch" && attempt.Completed==0 && !attempt.Issued &&
                    (long)Get(blueprint,"projectionGeneration")==projectionGeneration && !Main.tile[x,y].active() &&
                    ReferenceEquals(body.inventory[48],stock) && stock.stack==count && !(bool)Get(instance,"CompletedByWorldMatch"),
                    "version refusal occurs before opening a work page, changing the world, or consuming the same real stack: "+job.Detail);
                Console.WriteLine("PASS incompatible companion blueprint rejected before a raw read or native use.");
            }
            finally
            {
                Call(host,"StopTask",profile.OwnerId,profile.Id,null);
                Call(blueprint,"ClearProjection");
            }
        }

        private static void CheckProjectionFinalProof(object host, object blueprint, object input, LibraryState library,
            CompanionTaskIdentity identity, CompanionProfile profile, Player body, object anchor, Action tick)
        {
            const int left=10, right=74, row=54;
            var first=Main.tile[left,row]; var footing=Main.tile[left,row+1]; var last=Main.tile[right,row];
            var supply=body.inventory[48];
            try
            {
                Main.tile[left,row]=new Tile(); NativeToolsChecks.Tile(left,row,TileID.Stone);
                Main.tile[left,row+1]=new Tile(); NativeToolsChecks.Tile(left,row+1,TileID.Stone);
                Main.tile[right,row]=new Tile();
                body.inventory[48]=new Item(ItemID.StoneBlock) { stack=3 };
                var entry=NativeBlueprintBudgetChecks.Save(library,new[]
                {
                    new CaptureCell { X=0,Layers=CaptureLayer.Tile,TileType=TileID.Stone },
                    new CaptureCell { X=64,Layers=CaptureLayer.Tile,TileType=TileID.Stone }
                },65,1);
                var instance=NativeBlueprintWorldMatchChecks.Place(blueprint,input,entry,left,row,tick);
                var observed=(CompanionTaskOutcome)Call(host,"TryGetTaskObservation",identity,"observe_blueprints",
                    new Dictionary<string,object>(),anchor);
                Require(observed.Value!=null,"two-region projection has one live fixed reference: " + observed.Detail);
                var step=new CompanionTaskStep("build_projection",new Dictionary<string,object> { ["reference"]=observed.Value });
                var job=(CompanionTaskSnapshot)Call(host,"SubmitTask",identity,"两个区块验证",new[] { step },anchor,Guid.NewGuid());
                var actor=Call(host,"Owned",body);
                Require(job.State=="accepted","two-region construction admitted: " + job.Detail);
                NativeQuickItemChecks.Until(()=>
                {
                    tick();
                    var live=GetOptional(actor,"TaskWork");
                    var execution=live==null?null:GetOptional(live,"Current");
                    var state=execution==null?null:GetOptional(execution,"State");
                    return state!=null && (int)Get(state,"PageX")==64;
                });
                WorldGen.KillTile(left,row,noItem:true);
                Require(!Main.tile[left,row].active(),"one previously checked tile was actually removed from the world");
                CompanionTaskSnapshot View() => (CompanionTaskSnapshot)Call(host,"GetTask",profile.OwnerId,profile.Id,job.TaskId);
                NativeQuickItemChecks.Until(()=> { tick(); return !View().IsActive || View().Detail.Contains("蓝图有差异"); });
                Require(View().State=="waiting" && Main.tile[right,row].active() && !(bool)Get(instance,"CompletedByWorldMatch"),
                    "later placement cannot complete while the earlier world tile differs: " + View().Detail);
                WorldGen.PlaceTile(left,row,TileID.Stone,mute:true);
                Require(Main.tile[left,row].active(),"native world mutation restored the earlier target");
                NativeQuickItemChecks.Until(()=> { tick(); return !View().IsActive; });
                Require(View().State=="succeeded" && (bool)Get(instance,"CompletedByWorldMatch"),
                    "the shared native matcher confirms both regions on the original task: " + View().Detail);
                Console.WriteLine("PASS two-region companion construction waits for a changed earlier region and closes on the shared current proof.");
            }
            finally
            {
                Call(host,"StopTask",profile.OwnerId,profile.Id,null);
                Call(blueprint,"ClearProjection");
                Main.tile[left,row]=first; Main.tile[left,row+1]=footing; Main.tile[right,row]=last;
                body.inventory[48]=supply;
            }
        }

        private static void CheckGuestProjectionAuthority(object context,object host,object blueprint,object input,LibraryState library,
            CompanionTaskIdentity identity,CompanionProfile profile,Player body,object anchor,Action<bool> setBuildRestriction)
        {
            const int left=67,row=54,paintX=74,paintSlot=54,brushSlot=43;
            var actor=Call(host,"Owned",body); var priorActorSocket=GetOptional(actor,"Connection");
            var socket=Netplay.Connection.Socket; var buffer=NetMessage.buffer[256];
            int mode=Main.netMode,state=Netplay.Connection.State; bool terminating=Netplay.Connection.PendingTermination;
            var sections=Main.sectionManager; var tiles=Main.tile; var feet=body.Bottom; var velocity=body.velocity;
            var stock=body.inventory[48];var originalPaint=body.inventory[paintSlot];var originalBrush=body.inventory[brushSlot];
            var packets=new List<byte[]>();
            string[] slotMirrorFields={"SyncType","SyncStack","SyncPrefix","SyncFavorite"};
            var slotMirror=slotMirrorFields.Select(name=>GetOptional(actor,name)).ToArray();
            var sessionProbe=Get(Get(Get(context,"Runtime"),"SharedRuntime"),"sessionProbe");
            var sessionWitness=Get(sessionProbe,"token");
            ulong stepToken=(ulong)Get(context,"updateTick");
            var connectionType=host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionConnection",true);
            var relay=(IDisposable)Activator.CreateInstance(connectionType,BindingFlags.Instance|BindingFlags.NonPublic,null,
                new object[]{(Action<byte[]>)packets.Add,(Action)(()=>{})},null);
            var send=AccessTools.Method(typeof(NetMessage),"SendPacket");
            var outlets=new Harmony("JueMingR.Tests.QuickItemOutlets");
            var block=Harmony.GetPatchInfo(send)?.Prefixes.SingleOrDefault(p=>p.owner==outlets.Id);
            var parked=new List<(Entity entity,Vector2 position,Vector2 velocity)>();
            try
            {
                // Both transports end in memory. Unblock only the fixture's
                // final network outlet so the production companion relay is
                // exercised by the original ItemCheck and packet serializer.
                if(block!=null)outlets.Unpatch(send,block.PatchMethod);
                var primary=new MessageBuffer{whoAmI=256};
                NetMessage.buffer[256]=primary; Netplay.Connection.Socket=new CombatSocket();
                Netplay.Connection.State=10; Netplay.Connection.PendingTermination=false;
                Set(actor,"Connection",relay);
                // The earlier fish relay seeded a two-slot network mirror,
                // then restored the actor's full slot list. A fresh guest
                // transport must let native Publish/RecordActorPacket build
                // its mirror for that full list, not index the old two slots.
                foreach(string name in slotMirrorFields)Set(actor,name,null);
                Main.tile=(Tile[,])tiles.Clone();
                for(int x=left-3;x<=paintX+2;x++) for(int y=row-2;y<=row+1;y++)
                {Main.tile[x,y]=new Tile();if(y==row+1)NativeToolsChecks.Tile(x,y,TileID.Stone);}
                Main.sectionManager=new WorldSections(1,1);Main.sectionManager.SetAllSectionsLoaded();Main.netMode=1;
                setBuildRestriction(false); // A new guest connection starts with its own restriction.
                body.Bottom=new Vector2((left-2)*16+8,(row+1)*16);body.velocity=Vector2.Zero;
                var hooks=host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionHooks",true);
                var enter=hooks.GetMethod("Enter",BindingFlags.Static|BindingFlags.NonPublic);
                var lane=new Rectangle(left*16,row*16,3*16,16);
                bool IntersectsLane(Entity entity) => lane.Intersects(new Rectangle((int)entity.position.X,(int)entity.position.Y,entity.width,entity.height));
                void Park(Entity entity,string label)
                {
                    parked.Add((entity,entity.position,entity.velocity));
                    var before=entity.position;
                    entity.Bottom=new Vector2((left-7)*16+8,(row+1)*16);entity.velocity=Vector2.Zero;
                    Console.WriteLine("Guest Blueprint fixture: moved blocking "+label+" from "+before+" to "+entity.position+" for the three-tile lane.");
                }
                // The real ItemCheck reads the actor's native NPC view. Move
                // only live collision boxes in its lane to the existing floor
                // outside the targets; keep Collision.EmptyTile unpatched.
                using((IDisposable)enter.Invoke(null,new object[]{actor,body.Center,false,false}))
                {
                    foreach(var player in Main.player.Take(255))
                        if(player.active && !player.dead && !player.ghost && IntersectsLane(player))
                        {
                            Require(!ReferenceEquals(body,player),"the builder's explicit stance is outside the target lane");
                            Park(player,"player slot "+player.whoAmI);
                        }
                    foreach(var npc in Main.npc.Take(Main.maxNPCs))
                        if(npc.active && IntersectsLane(npc))Park(npc,"NPC slot "+npc.whoAmI+" type "+npc.type);
                    Require(Enumerable.Range(left,3).All(x=>Collision.EmptyTile(x,row) && WorldGen.SolidTile(x,row+1)),
                        "the native actor view has an empty and supported three-cell placement lane");
                }
                var entry=NativeBlueprintBudgetChecks.Save(library,Enumerable.Range(0,3)
                    .Select(x=>new CaptureCell{X=x,Layers=CaptureLayer.Tile,TileType=TileID.Stone}).ToArray(),3,1);
                void Step()
                {
                    // Sample neutral input without ticking the human shell:
                    // its other world views can observe this synthetic guest
                    // socket through the shared session probe.
                    NativeQuickItemChecks.Sample(input,Array.Empty<Microsoft.Xna.Framework.Input.Keys>());
                    NativeQuickItemChecks.BeginWorldStep();
                    Call(host,"PumpTask",actor);
                    body.Update(body.whoAmI);
                    Call(blueprint,"Poll");Call(blueprint,"Update",stepToken++);
                }
                CompanionTaskSnapshot View(Guid id) =>
                    (CompanionTaskSnapshot)Call(host,"GetTask",profile.OwnerId,profile.Id,id);
                void Decode(byte[] image,int skip)
                {
                    Buffer.BlockCopy(image,skip,primary.readBuffer,0,image.Length-skip);
                    primary.ResetReader();primary.GetData(0,image.Length-skip,out int kind);
                    Require(kind==image[skip],"actual primary decoder applies the original packet shape");
                }
                void TileImage(int x,bool stone,byte paint=0)
                {
                    using(var data=new MemoryStream())using(var writer=new BinaryWriter(data))
                    {
                        writer.Write((byte)MessageID.AreaTileChange);writer.Write((short)x);writer.Write((short)row);
                        writer.Write((byte)1);writer.Write((byte)1);writer.Write((byte)0); // bounds and TileChangeType
                        writer.Write((byte)(stone?1:0));writer.Write((byte)(paint==0?0:4));writer.Write((byte)0);
                        if(paint!=0)writer.Write(paint); // original packet's explicit paint field precedes type
                        if(stone)writer.Write((ushort)TileID.Stone);
                        Decode(data.ToArray(),0);
                    }
                }
                void VisibleUnconfirmed(object instance,int offset=0)
                {
                    var renderer=Get(instance,"Renderer");
                    var query=AccessTools.Method(renderer.GetType(),"TryGetMatch");
                    bool visible=false;
                    NativeQuickItemChecks.Until(()=>
                    {
                        Call(blueprint,"UpdateProjectionWindow",new WorldTargetView(left-4,row-4,16,10,0));Step();
                        object[] args={offset,0,default(BlueprintWorldMatchResult)};
                        var hasProof=(bool)query.Invoke(renderer,args);
                        var result=(BlueprintWorldMatchResult)args[2];
                        return visible=hasProof && (result.UnknownBits&1)!=0 && (result.MatchBits&1)==0;
                    });
                    Require(visible && !(bool)Get(instance,"CompletedByWorldMatch"),"the predicted final cell is still drawn and cannot retire its original instance");
                }
                (object instance,Guid id) StartPrediction(LibraryEntry asset,int x)
                {
                    body.Bottom=new Vector2((x-2)*16+8,(row+1)*16);body.velocity=Vector2.Zero;
                    Call(Get(actor,"Behavior"),"PositionChanged",body);
                    var instance=NativeBlueprintWorldMatchChecks.Place(blueprint,input,asset,x,row,Step);
                    var observed=(CompanionTaskOutcome)Call(host,"TryGetTaskObservation",identity,"observe_blueprints",new Dictionary<string,object>(),anchor);
                    var exact=(BlueprintProjectionIdentity)Get(instance,"Identity");
                    string reference="blueprint:"+exact.AssetId.ToString("N")+":"+exact.ProjectionGeneration;
                    var fixedScene=((System.Collections.IEnumerable)Get(blueprint,"ProjectionScene")).Cast<object>().ToArray();
                    Require(observed.State=="succeeded" && fixedScene.Contains(instance) &&
                        (fixedScene.Length==1?observed.Value==reference:observed.Detail.Split('；').Any(line=>line.EndsWith(" → "+reference,StringComparison.Ordinal))),
                        "fixed guest fixture exposes the same real instance to construction: "+observed.State+"/"+observed.Detail+
                        "; actor="+GetOptional(actor,"TerminalFailure"));
                    var node=new CompanionTaskStep("build_projection",new Dictionary<string,object>{{"reference",reference}});
                    var job=(CompanionTaskSnapshot)Call(host,"SubmitTask",identity,"联机蓝图施工",new[]{node},anchor,Guid.NewGuid());
                    Require(job.State=="accepted","guest Blueprint task is admitted rather than globally disabled: "+job.Detail);
                    packets.Clear();return (instance,job.TaskId);
                }
                byte[][] StoneRequests() => packets.Where(p=>p.Length>=11 && p[2]==17 && p[3]==1 &&
                    BitConverter.ToInt16(p,6)==row && BitConverter.ToInt16(p,4)>=left && BitConverter.ToInt16(p,4)<left+3).ToArray();
                body.inventory[48]=new Item(ItemID.StoneBlock){stack=5};
                var rowTask=StartPrediction(entry,left);
                NativeQuickItemChecks.Until(()=>{Step();return StoneRequests().Length>=3 || !View(rowTask.id).IsActive;});
                var echoes=StoneRequests();
                Require(echoes.Select(p=>(int)BitConverter.ToInt16(p,4)).SequenceEqual(new[]{left,left+1,left+2}) &&
                    Enumerable.Range(left,3).All(x=>Main.tile[x,row].active() && Main.tile[x,row].type==TileID.Stone) &&
                    body.inventory[48].stack==2 && View(rowTask.id).IsActive,
                    "original ItemCheck places and debits each adjacent tile exactly once without an authoritative response: "+View(rowTask.id).Detail+
                    "; 17 targets="+String.Join(",",echoes.Select(p=>BitConverter.ToInt16(p,4)))+"; stack="+body.inventory[48].stack+
                    "; tiles="+String.Join(",",Enumerable.Range(left,3).Select(x=>Main.tile[x,row].active()+"/"+Main.tile[x,row].type)));
                foreach(byte[] echo in echoes)Decode(echo,2);
                TileImage(left+4,false); // An unrelated real image cannot confirm this coordinate.
                NativeQuickItemChecks.Until(()=>{Step();return View(rowTask.id).Detail.Contains("核对整个蓝图") || !View(rowTask.id).IsActive;});
                VisibleUnconfirmed(rowTask.instance,2);
                Require(View(rowTask.id).IsActive && View(rowTask.id).Attempts.All(p=>p.Completed==0),
                    "the cursor finishes its local work without signing any unconfirmed use or the whole goal as success");
                TileImage(left,true);TileImage(left+1,true);
                // The decoder actually clears it, then a weak echo writes
                // the optimistic cell again before the task/matcher can run.
                TileImage(left+2,false);
                Require(!Main.tile[left+2,row].active(),"negative 20 genuinely restores the server's empty cell");
                Decode(echoes[2],2);
                Require(Main.tile[left+2,row].active(),"the following weak 17 exercises the predicted value again");
                VisibleUnconfirmed(rowTask.instance,2);
                for(int i=0;i<1801;i++)NativeQuickItemChecks.BeginWorldStep();
                Step();
                Require(View(rowTask.id).State=="unconfirmed" && GetOptional(actor,"TaskWorldHand")==null &&
                    !(bool)Get(rowTask.instance,"CompletedByWorldMatch") && StoneRequests().Length==3 && body.inventory[48].stack==2,
                    "the single final deadline cannot join the negative image to its following echo, replay a use or restore stock: "+View(rowTask.id).Detail);

                // A separate projection can still use the same real actor.
                // Its nonzero local paint makes omission vs explicit presence
                // distinguishable even when the post-decode bytes are equal.
                NativeToolsChecks.Tile(paintX,row,TileID.Stone);
                body.inventory[brushSlot]=new Item(ItemID.Paintbrush);
                body.inventory[paintSlot]=new Item(ItemID.RedPaint){stack=3};
                byte red=(byte)body.inventory[paintSlot].paint;
                var painted=NativeBlueprintBudgetChecks.Save(library,new[]{new CaptureCell{Layers=CaptureLayer.Tile,TileType=TileID.Stone,TilePaint=red}},1,1);
                var paintTask=StartPrediction(painted,paintX);
                NativeQuickItemChecks.Until(()=>{Step();return Main.tile[paintX,row].color()==red || !View(paintTask.id).IsActive;});
                Require(packets.Any(p=>p.Length>=9 && p[2]==63 && BitConverter.ToInt16(p,3)==paintX && BitConverter.ToInt16(p,5)==row) &&
                    body.inventory[paintSlot].stack==2 && View(paintTask.id).IsActive,
                    "another projection places its real paint while older terrain is still unconfirmed: "+View(paintTask.id).Detail);
                TileImage(paintX,true);
                Require(Main.tile[paintX,row].color()==red,"omitted paint leaves the optimistic native color unchanged");
                VisibleUnconfirmed(paintTask.instance);
                TileImage(paintX,true,red);
                NativeQuickItemChecks.Until(()=>{Step();return !View(paintTask.id).IsActive;});
                Require(View(paintTask.id).State=="succeeded" && (bool)Get(paintTask.instance,"CompletedByWorldMatch") &&
                    !(bool)Get(rowTask.instance,"CompletedByWorldMatch") && body.inventory[paintSlot].stack==2,
                    "explicit equal nonzero paint closes only the same authoritative instance");
                TileImage(left+2,true);
                NativeQuickItemChecks.Until(()=>{Step();return (bool)Get(rowTask.instance,"CompletedByWorldMatch");});
                Require(View(rowTask.id).State=="unconfirmed","late genuine world completion cannot re-sign the old terminated task");
                Console.WriteLine("PASS guest Blueprint: sequential real adjacent debits, rejection plus weak replay, independent paint field presence and late same-instance completion.");
            }
            finally
            {
                Call(host,"StopTask",profile.OwnerId,profile.Id,null);
                Call(host,"RetireWorldHand",actor);
                Call(blueprint,"ClearProjection");
                Main.netMode=mode;Netplay.Connection.Socket=socket;Netplay.Connection.State=state;Netplay.Connection.PendingTermination=terminating;
                NetMessage.buffer[256]=buffer;Main.sectionManager=sections;Main.tile=tiles;Set(actor,"Connection",priorActorSocket);relay.Dispose();
                for(int i=0;i<slotMirrorFields.Length;i++)Set(actor,slotMirrorFields[i],slotMirror[i]);
                body.inventory[48]=stock;body.inventory[paintSlot]=originalPaint;body.inventory[brushSlot]=originalBrush;
                foreach(var saved in parked){saved.entity.position=saved.position;saved.entity.velocity=saved.velocity;}
                body.Bottom=feet;body.velocity=velocity;Call(Get(actor,"Behavior"),"PositionChanged",body);
                Set(context,"updateTick",stepToken);
                if(block!=null)outlets.Patch(send,prefix:new HarmonyMethod(block.PatchMethod));
            }
            Require(ReferenceEquals(Get(sessionProbe,"token"),sessionWitness),
                "isolated guest ItemCheck must not publish a new session witness for the enclosing single-player fixture");
        }

        private static void CheckNativeCritter(object host,CompanionTaskIdentity identity,CompanionProfile profile,Player body,
            Player human,Player sibling,object anchor,Action tick)
        {
            int slot=Main.maxNPCs-2;
            var oldTarget=Main.npc[slot];
            var oldBystander=Main.npc[slot-1];
            var oldDrops=Main.item;
            var stock=body.inventory.ToArray();
            var humanFeet=human.Bottom;
            var humanVelocity=human.velocity;
            var siblingFeet=sibling.Bottom;
            var siblingVelocity=sibling.velocity;
            var siblingActor=Call(host,"Owned",sibling);
            try
            {
                // This scenario proves native catch and receipt by one body.
                // Keep competing pickup bodies outside the test area; the
                // two original NPC hitboxes deliberately still overlap.
                float awayX=(body.Center.X>=68*16+8 ? 54 : 83)*16+8;
                human.Bottom=sibling.Bottom=new Vector2(awayX,55*16);
                human.velocity=sibling.velocity=Vector2.Zero;
                Call(Get(siblingActor,"Behavior"),"PositionChanged",sibling);
                Main.item=new WorldItem[oldDrops.Length];
                for(int i=0;i<Main.item.Length;i++) Main.item[i]=new WorldItem { whoAmI=i };
                var bunny=new NPC(); bunny.SetDefaults(NPCID.Bunny); bunny.whoAmI=slot;
                bunny.Center=body.Center+new Vector2(12,-1); bunny.active=true;
                Main.npc[slot]=bunny;
                var squirrel=new NPC(); squirrel.SetDefaults(NPCID.Squirrel); squirrel.whoAmI=slot-1;
                squirrel.Center=bunny.Center; squirrel.active=true;
                Main.npc[slot-1]=squirrel;
                body.inventory[47]=new Item(ItemID.BugNet);
                var observed=(CompanionTaskOutcome)Call(host,"TryGetTaskObservation",identity,"observe_npcs",
                    new Dictionary<string,object> { ["filter"]=bunny.FullName },anchor);
                Require(observed.Value!=null,"native critter observation selects the particular nearby bunny");
                int Quantity()=>body.inventory.Where(item=>item?.type==bunny.catchItem).Sum(item=>item.stack);
                int prior=Quantity();
                var step=new CompanionTaskStep("catch_critter",new Dictionary<string,object> { ["target"]=observed.Value });
                var job=(CompanionTaskSnapshot)Call(host,"SubmitTask",identity,"捕捉指定兔子",new[] { step },anchor,Guid.NewGuid());
                for(int frame=0;frame<420 && job.IsActive;frame++)
                {
                    tick();
                    for(int i=0;i<Main.item.Length;i++) if (Main.item[i].active) Main.item[i].UpdateItem(i);
                    job=(CompanionTaskSnapshot)Call(host,"GetTask",profile.OwnerId,profile.Id,job.TaskId);
                }
                var actor=Call(host,"Owned",body);
                var hand=actor==null?null:GetOptional(actor,"TaskWorldHand");
                Require(job.State=="succeeded" && !bunny.active && squirrel.active && Quantity()==prior+1,
                    "only the authorized critter is actually netted and picked up: " + job.State + "/" + job.Detail +
                    " bunny=" + bunny.active + " squirrel=" + squirrel.active + " quantity=" + Quantity() +
                    " selected=" + body.selectedItem + " held=" + body.HeldItem.type + " animation=" + body.itemAnimation +
                    " itemTime=" + body.itemTime + " use=" + body.controlUseItem + "/" + body.releaseUseItem +
                    " centers=" + body.Center + "/" + bunny.Center + " pulses=" + (hand==null ? "released" : GetOptional(hand,"Pulses")));
                Console.WriteLine("PASS native bug-net target and inventory receipt with overlapping uncaught bystander.");
            }
            finally
            {
                Call(host,"StopTask",profile.OwnerId,profile.Id,null);
                Main.npc[slot]=oldTarget; Main.npc[slot-1]=oldBystander;
                Main.item=oldDrops;
                human.Bottom=humanFeet; human.velocity=humanVelocity;
                sibling.Bottom=siblingFeet; sibling.velocity=siblingVelocity;
                Call(Get(siblingActor,"Behavior"),"PositionChanged",sibling);
                Array.Copy(stock,body.inventory,stock.Length);
            }
        }
    }
}
