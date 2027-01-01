using System;
using System.Collections;
using System.Linq;
using System.Reflection;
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
        // Real selection, activation, local order, native hand, world match
        // and ordinary profile outlet. No task registry or model fixture.
        private static void CompanionConstruction(object context, object host, object tools, object input)
        {
            var owner = Reset(context,host,tools,input);
            // The CPU fixture skips the game's particle pool bootstrap.
            // A real QuickMount may emit gore even with audio disabled.
            for (int i=0;i<Main.gore.Length;i++) if (Main.gore[i]==null) Main.gore[i]=new Gore();
            var crew = Get(context,"Companions");
            var profiles = Get(crew,"profiles");
            var map = (RedRegionMap)Get(host,"redMap");
            var zones = crew.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionZones",true);
            bool CanEdit() => (bool)AccessTools.Property(zones,"CanEdit").GetValue(null);
            bool Forbid(bool value) => (bool)AccessTools.Method(zones,"SetForbidBuild").Invoke(null,new object[] { value });
            var window = Get(Get(context,"Shell"),"CompanionUi");
            var screen = new Vector2(1280,900);
            var shell = Get(context,"Shell");
            var renderer = Get(shell,"renderer");
            Call(renderer,"RefreshResources");
            Call(renderer,"Prepare",Get(shell,"State"),screen.X,screen.Y,1f);
            void Layout() => Call(window,"PrepareLayout",Matrix.Identity,screen);
            object Control(string key)
            {
                var items = ((IEnumerable)Get(window,"controls")).Cast<object>();
                var found = items.SingleOrDefault(item=>((string)Get(item,"Key")).StartsWith(key + "/",StringComparison.Ordinal));
                Require(found != null, "missing " + key + " visible=" + Get(window,"Visible") + " page=" + Get(window,"page") +
                    " owner=" + owner.position + " count=" + Get(Get(window,"construction"),"Count") +
                    " controls="+string.Join(",",items.Select(row=>Get(row,"Key").ToString().Split('/')[0])));
                return found;
            }
            void Click(string key)
            {
                Layout();
                var point = NativeToolsUiChecks.Point(Get(Control(key),"Rect"));
                foreach (bool left in new[] { false,true,false })
                {
                    NativeToolsUiChecks.Mouse(point,left);
                    Call(window,"ProcessLayoutInput",true,new KeyboardState(),point,Matrix.Identity,screen,true,0);
                }
                Layout();
            }
            object Choice() { Layout(); return Get(window,"construction"); }
            object Submit(object choice) => Call(crew,"ChangeConstruction",choice);
            var nearby = Get(window,"nearbySites");
            var red = new RedRegionMap();
            var siteType = host.GetType().GetNestedType("CompanionSite",BindingFlags.NonPublic);
            object Site(RedRegion region) => Activator.CreateInstance(siteType,BindingFlags.Instance | BindingFlags.NonPublic,null,
                new object[] { host,null,region,0f },null);
            bool Near(object site,Rectangle bounds) => (bool)Call(site,"Near",bounds,48);
            red.Replace(Enumerable.Range(30,21).Select(y=>new BlueprintSpan(y,30,y==50?51:31)).ToArray());
            var elbow = Site(red.Regions.Single());
            Require(Near(elbow,new Rectangle(34*16,31*16,16,16)) && !Near(elbow,new Rectangle(34*16+1,31*16,16,16)) &&
                !Near(elbow,new Rectangle(43*16,36*16,16,32)), "exact three-tile inclusive radius excludes the L-shaped hole");
            Until(context,input,()=> (bool)Get(host,"RedSceneReady") && (bool)Get(profiles,"Ready") && CanEdit());
            var oldSpawn = new Point(Main.spawnTileX,Main.spawnTileY);
            var originalPosition = owner.position;
            Main.spawnTileX=40; Main.spawnTileY=41;
            Terraria.GameContent.Creative.CreativePowerManager.Initialize();
            new Harmony("JueMingR.Tests.QuickItemOutlets").Unpatch(AccessTools.Method(typeof(Player),"Spawn"),
                HarmonyPatchType.Prefix,"JueMingR.Tests.QuickItemOutlets");
            Guid Join(string name)
            {
                Require((bool)Call(crew,"Create",name),"create construction profile");
                var id = (Guid)Get(crew,"LastCreatedId");
                Until(context,input,()=> (bool)Call(profiles,"IsSaved",id));
                Require((bool)Call(crew,"Join",id),"join construction profile " + GetOptional(crew,"Feedback"));
                return id;
            }
            var first = Join("施工甲");
            var second = Join("施工乙");
            var body = (Player)Call(crew,"GetBody",first);
            var other = (Player)Call(crew,"GetBody",second);
            var actor = Call(crew,"Owned",body);
            var helper = Call(crew,"Owned",other);
            CompanionProfile Profile() => ((IEnumerable)Get(crew,"Profiles")).Cast<CompanionProfile>().Single(row => row.Id == first);
            void Open()
            {
                NativeToolsUiChecks.Mouse(Vector2.Zero,false);
                Call(window,"Toggle",Get(Get(Get(Get(context,"Shell"),"State"),"Layout"),"Viewport"));
                Call(window,"SelectProfile",first);
                Call(window,"SelectPage",4);
                Layout();
            }
            int demolitionHands = 0;
            object lastDemolitionHand = null;
            void Tick()
            {
                Step(context,input);
                var hand = GetOptional(actor,"TaskWorldHand");
                if (hand != null && hand != lastDemolitionHand && (string)Get(hand,"Operation") == "mine")
                { lastDemolitionHand = hand; demolitionHands++; }
                int rangeX=Player.tileRangeX, rangeY=Player.tileRangeY;
                body.Update(body.whoAmI);
                Require(Player.tileRangeX==rangeX && Player.tileRangeY==rangeY,"worker returns the owner's exact native reach");
                other.Update(other.whoAmI);
            }
            void Finish(string label)
            {
                for (int n=0;n<950 && GetOptional(actor,"TaskWork")!=null;n++) Tick();
                Require(GetOptional(actor,"TaskWork")==null && GetOptional(actor,"TaskWorldHand")==null &&
                    GetOptional(actor,"TaskTravel")==null && Profile().Behavior.Follow,label+" releases hand, navigation and resumes following");
            }
            try
            {
                for (int i=0;i<10;i++) Tick();
                var before = Profile().Behavior;
                before.Follow=false;
                Require((bool)Call(crew,"SetBehavior",first,before),"standby before the local dispatch");
                NativeToolsChecks.Tile(43,42,TileID.Stone);
                Main.tile[43,42].wire(true); Main.tile[43,42].actuator(true);
                NativeQuickItemChecks.Sample(input,Array.Empty<Keys>()); Call(host,"ToggleRed");
                Call(host,"AcceptRedPointer",true,false,43,42,200,160);
                Call(host,"AcceptRedPointer",false,true,43,42,200,160);
                Call(host,"CommitRed");
                var region = map.Regions.Single();
                Open();
                Require(!(bool)Get(Control("construction-start"),"Enabled"),"default world prohibition prevents a local start");
                Call(window,"Close");
                Require(Forbid(false),"explicit world authorization");
                Until(context,input,CanEdit);
                Open();
                var stale = Choice();
                int queries = (int)Get(nearby,"Queries");
                int layouts = (int)Get(window,"LayoutBuilds");
                for (int i=0;i<120;i++) Layout();
                Require((int)Get(nearby,"Queries")==queries && (int)Get(window,"LayoutBuilds")==layouts,
                    "stable action page reuses its actual nearby set and row");
                owner.position.X -= 100;
                Require(Submit(stale)!=null && GetOptional(actor,"TaskWork")==null,"moving the owner invalidates a pending start");
                owner.position = originalPosition;
                Click("construction-start");
                var stop = Choice();
                Require(GetOptional(actor,"TaskWork")!=null && !(bool)Call(crew,"SetManualFollow",Profile().OwnerId,first,true),
                    "local job reserves an independent actor without exposing a model command");
                Click("profile:"+second);
                Require((int)Get(Choice(),"Others")==1 && (bool)Get(Control("construction-start"),"Enabled"),
                    "another worker can join the same red component");
                Click("construction-start");
                Click("construction-stop");
                Click("profile:"+first);
                Click("construction-stop");
                Require(Profile().Behavior.Follow,"stopping restores follow even from standby");
                string stopped=(string)Get(window,"constructionResult");
                Require(stopped.Contains("已停止施工") && stopped==(string)Call(crew,"ConstructionResult",Profile()),
                    "the action page retains this worker's outcome after the order releases");
                Require((Guid)Get(Choice(),"Previous")== (Guid)Get(stop,"Job") &&
                    (string)Get(Control("construction-start"),"Text")=="继续拆除" && Submit(stale)!=null,
                    "stopped red work is only a manual continuation, not a reusable start click");
                body.inventory[0].SetDefaults(ItemID.PlatinumPickaxe);
                other.inventory[8].SetDefaults(ItemID.WireCutter);
                foreach (var tool in other.inventory) if (tool.pick > 0) tool.TurnToAir();
                other.Bottom = owner.Bottom + new Vector2(18*16,0);
                other.velocity = Vector2.Zero;
                Click("construction-start");
                Require(Submit(stop)!=null && GetOptional(actor,"TaskWork")!=null,"the old stop cannot retire a later order");
                Click("profile:"+second);
                Click("construction-start");
                Require(GetOptional(helper,"TaskWork")!=null && Vector2.Distance(owner.Bottom,other.Bottom)<=32,
                    "one click recalls a distant helper through the ordinary native teleport before work");
                owner.position.X += 240;
                Require((Guid)Get(Choice(),"Job")!=Guid.Empty,"distance no longer gates the active order");
                Call(window,"Close");
                object Order(object worker) => Get(Get(Get(Get(worker,"TaskWork"),"Current"),"State"),"Order");
                var miner = Order(actor);
                var cutter = Order(helper);
                bool witnessedPick = false, witnessedCutter = false;
                for (int n=0;n<950 && (GetOptional(actor,"TaskWork")!=null || GetOptional(helper,"TaskWork")!=null);n++)
                {
                    long Reads(object order) => (long)(GetOptional(order,"Inspected") ?? 0L);
                    long firstReads = Reads(miner), secondReads = Reads(cutter);
                    Tick();
                    Require(Reads(miner)-firstReads<=96 && Reads(cutter)-secondReads<=96, "bounded red planning per worker");
                    var a = GetOptional(actor,"TaskWorldHand");
                    var b = GetOptional(helper,"TaskWorldHand");
                    Require(a==null || b==null,"only one active hand may claim this cell");
                    if (a!=null) witnessedPick |= (string)Get(a,"Operation")=="mine";
                    if (b!=null) witnessedCutter |= (string)Get(b,"Operation")=="cut_wire";
                    if (GetOptional(actor,"TaskWork")!=null) Require(body.Center.X < owner.Center.X - 96, "miner stays at the site");
                    if (GetOptional(helper,"TaskWork")!=null) Require(other.Center.X < owner.Center.X - 96, "recalled helper stays at the site");
                }
                Require(witnessedPick && witnessedCutter && GetOptional(helper,"TaskWork")==null && GetOptional(helper,"TaskWorldHand")==null &&
                    ((IEnumerable)Get(crew,"Profiles")).Cast<CompanionProfile>().Single(row=>row.Id==second).Behavior.Follow,
                    "each worker used its own tool before following again, pick="+witnessedPick+" cutter="+witnessedCutter);
                Finish("red");
                Require(!Main.tile[43,42].active() && !Main.tile[43,42].wire() && !Main.tile[43,42].actuator() &&
                    (bool)Call(host,"RedCompleted",region),"native companion pick and cutter finish the entire red area after closing");
                owner.position = originalPosition;
                body.Bottom = other.Bottom = owner.Bottom;
                body.velocity = other.velocity = Vector2.Zero;
                // Exercise real PickTile through the actor update. On grass
                // and moss a first strike can change type without clearing
                // the cell. Reacquire that cell under the same instruction.
                body.inventory[0].SetDefaults(ItemID.CopperPickaxe);
                void OrderPick(int type)
                {
                    NativeToolsChecks.Tile(43,42,type);
                    if (map.At(43,42)==null)
                    {
                        NativeQuickItemChecks.Sample(input,Array.Empty<Keys>()); Call(host,"ToggleRed");
                        Call(host,"AcceptRedPointer",true,false,43,42,200,160);
                        Call(host,"AcceptRedPointer",false,true,43,42,200,160);
                        Call(host,"CommitRed");
                    }
                    body.Bottom = other.Bottom = owner.Bottom;
                    body.velocity = other.velocity = Vector2.Zero;
                    Open(); Click("construction-start"); Call(window,"Close");
                    Require(GetOptional(actor,"TaskWork")!=null,"single-cell order admitted for "+type);
                }
                foreach (var cover in new[] { TileID.Grass, TileID.GreenMoss })
                {
                    int beforeHands = demolitionHands;
                    OrderPick(cover);
                    var target = map.At(43,42);
                    var cursor = Get(Get(Get(actor,"TaskWork"),"Current"),"State");
                    bool stripped = false;
                    for (int n=0;n<950 && GetOptional(actor,"TaskWork")!=null;n++)
                    {
                        Tick();
                        var current = Main.tile[43,42];
                        if (!current.active() || current.type!=(cover==TileID.Grass ? TileID.Dirt : TileID.Stone)) continue;
                        stripped = true;
                        Require(!(bool)Call(host,"RedCompleted",target) && (int)Get(cursor,"Moves")==0,
                            "the exposed substrate alone earns no removal");
                    }
                    Require(stripped && !Main.tile[43,42].active() && (bool)Call(host,"RedCompleted",target) &&
                        demolitionHands==beforeHands+2 && GetOptional(actor,"TaskWork")==null,
                        $"one dispatch strips and mines {cover}: stripped={stripped} active={Main.tile[43,42].active()} type={Main.tile[43,42].type} hands={demolitionHands-beforeHands}");
                }
                OrderPick(TileID.Grass);
                for (int n=0;n<120 && Main.tile[43,42].type==TileID.Grass;n++) Tick();
                Require(Main.tile[43,42].active() && Main.tile[43,42].type==TileID.Dirt && Forbid(true),
                    "revoke permission between stripping and excavation");
                Until(context,input,CanEdit);
                for (int n=0;n<240 && (GetOptional(actor,"TaskWork")!=null || GetOptional(actor,"TaskWorldHand")!=null);n++) Tick();
                Require(GetOptional(actor,"TaskWork")==null && GetOptional(actor,"TaskWorldHand")==null &&
                    Main.tile[43,42].active() && Main.tile[43,42].type==TileID.Dirt && Forbid(false),
                    "the stripped substrate still needs current build permission");
                Until(context,input,CanEdit);
                OrderPick(TileID.Stone);
                for (int n=0;n<120;n++)
                {
                    Tick();
                    if (GetOptional(actor,"TaskWorldHand") is object swing && (bool)Get(swing,"Submitted")) break;
                }
                Require(Main.tile[43,42].active() && GetOptional(actor,"TaskWorldHand")!=null,
                    "ordinary rock survives a first native strike");
                Main.tile[43,42].type=TileID.Dirt;
                Finish("foreign change");
                Require(Main.tile[43,42].active() && Main.tile[43,42].type==TileID.Dirt,
                    "an unrelated body change during animation does not count as a pick transformation");
                OrderPick(TileID.Dirt);
                Finish("fresh dirt order");
                Require(!Main.tile[43,42].active(),"a new instruction can still clear the authorised cell");
                Console.WriteLine("PASS companion native pick strips grass and moss then clears substrate; revoked and foreign changes remain");
                void RedOrder(int left,int top,int right,int bottom)
                {
                    // An unsmashable natural wall keeps the previous red
                    // region alive. Painting the same cell would erase it.
                    if (map.At(left,top)==null)
                    {
                        NativeQuickItemChecks.Sample(input,Array.Empty<Keys>()); Call(host,"ToggleRed");
                        Call(host,"AcceptRedPointer",true,false,left,top,200,160);
                        Call(host,"AcceptRedPointer",false,true,right,bottom,200,160);
                        Call(host,"CommitRed");
                    }
                    Open(); Click("construction-start"); Call(window,"Close");
                    Require(GetOptional(actor,"TaskWork")!=null,"red work admitted");
                }
                body.Bottom = other.Bottom = owner.Bottom;
                body.velocity = other.velocity = Vector2.Zero;
                body.inventory[7].SetDefaults(ItemID.SolarFlarePickaxe);
                body.inventory[8].SetDefaults(ItemID.LunarHamaxeSolar);
                int selected = body.selectedItem;
                for (int x=43;x<=48;x++)
                {
                    NativeToolsChecks.Tile(x,42,(x&1)==0 ? TileID.Mud : TileID.Dirt);
                    Main.tile[x,42].wall = WallID.DirtUnsafe;
                }
                RedOrder(43,42,48,42);
                var sweep = Order(actor);
                var picks = new System.Collections.Generic.List<int>();
                var wallsHit = new System.Collections.Generic.List<int>();
                for (int n=0;n<360 && GetOptional(actor,"TaskWork")!=null;n++)
                {
                    long beforeScan = (long)(GetOptional(sweep,"Inspected") ?? 0L);
                    Tick();
                    Require((long)(GetOptional(sweep,"Inspected") ?? 0L)-beforeScan<=96,"hand continuation shares red scan allowance");
                    for (int x=43;x<=48;x++)
                    {
                        if (!Main.tile[x,42].active() && x-43 == picks.Count) picks.Add(n);
                        if (Main.tile[x,42].wall == 0 && x-43 == wallsHit.Count) wallsHit.Add(n);
                    }
                    Require(wallsHit.Count==0 || picks.Count==6,"continuous foreground before walls");
                }
                Finish("continuous demolition");
                Console.WriteLine("COMPANION red solar pick="+string.Join(",",picks)+" hamaxe="+string.Join(",",wallsHit));
                Require(picks.Count==6 && wallsHit.Count==6 && body.selectedItem==selected &&
                    picks.Select((t,i)=>t-picks[0]==i*6).All(v=>v) && wallsHit.Select((t,i)=>t-wallsHit[0]==i*3).All(v=>v),
                    "a faster later pick and a single hammer swing use every native opportunity and restore selection");
                body.inventory[7].TurnToAir();
                body.inventory[8].TurnToAir();
                // The miner can legitimately pick up the previous stone.
                // Keep a single known source for the blue debit assertion.
                foreach (var piece in body.inventory) if (piece.type==ItemID.StoneBlock) piece.TurnToAir();
                body.inventory[9].SetDefaults(ItemID.StoneBlock); body.inventory[9].stack=3;
                Place(context,host,input,Asset(host,new CaptureCell { Layers=CaptureLayer.Tile, TileType=TileID.GoldBrick },
                    new CaptureCell { X=1, Layers=CaptureLayer.Tile, TileType=TileID.Stone },
                    new CaptureCell { X=2, Layers=CaptureLayer.Tile, TileType=TileID.GoldBrick }),42,42);
                Open();
                Click("construction-start");
                Click("profile:"+second);
                Require((int)Get(Choice(),"Others")==1 && !(bool)Get(Control("construction-start"),"Enabled"),
                    "a second worker cannot take an occupied blue placement");
                Call(window,"Close");
                Finish("blue");
                Require(!Main.tile[42,42].active() && Main.tile[43,42].active() && Main.tile[43,42].type==TileID.Stone &&
                    body.inventory[9].stack==2 && Scene(host).Length==1 && !(bool)Get(host,"AutoBuildEnabled") &&
                    !(bool)Get(host,"AutoDemolishEnabled"),"a missing first material yields to the next exact companion debit " +
                    $"first={Main.tile[42,42].active()} second={Main.tile[43,42].active()}/{Main.tile[43,42].type} remaining={body.inventory[9].stack} " +
                    $"scene={Scene(host).Length} owner={owner.Bottom} worker={body.Bottom} helper={other.Bottom}");
                Require(((IDictionary)Get(crew,"taskLedger")).Count==0,"ordinary dispatch added no historical chat job");
                CheckWorkResume(crew,actor,body,Profile,Open,Choice,Control,Submit,Click,Tick,Finish,window);
                Call(host,"ClearProjection");
                void Dispatch(string label)
                {
                    body.Bottom = other.Bottom = owner.Bottom;
                    body.velocity = other.velocity = Vector2.Zero;
                    Open();
                    Click("construction-start");
                    Require(GetOptional(actor,"TaskWork")!=null,label+" admitted");
                    Call(window,"Close");
                    Finish(label);
                }
                void ProtectHole(bool enabled)
                {
                    Until(context,input,CanEdit);
                    var draft = AccessTools.Method(zones,"BeginEdit").Invoke(null,null);
                    var kind = Enum.Parse(zones.Assembly.GetType(zones.Namespace+".ZoneKind",true),"Build");
                    Require((bool)Call(draft,"Paint",44,40,44,40,kind,!enabled) &&
                        (bool)AccessTools.Method(zones,"Confirm").Invoke(null,new[] { draft }),"commit wall-hole permission");
                    Until(context,input,CanEdit);
                }
                var walls = body.inventory[10];
                walls.SetDefaults(ItemID.StoneWall);
                walls.stack = 8;
                int wall = walls.createWall;
                foreach (var neighbor in new[] { new Point(42,40),new Point(45,40),new Point(44,39),new Point(44,41) })
                    WorldGen.PlaceWall(neighbor.X,neighbor.Y,wall);
                ProtectHole(true);
                Place(context,host,input,Asset(host,
                    new CaptureCell { X=1,Y=1,Layers=CaptureLayer.Wall,WallType=(ushort)wall },
                    new CaptureCell { Layers=CaptureLayer.Wall,WallType=(ushort)wall }),42,39);
                Dispatch("protected automatic wall fill");
                Require(Main.tile[43,40].wall==0 && Main.tile[44,40].wall==0 && Main.tile[42,39].wall==wall && walls.stack==7,
                    $"no side fill or extra debit in forbidden hole but another wall progressed: {Main.tile[43,40].wall}/{Main.tile[44,40].wall}/{Main.tile[42,39].wall} stack={walls.stack}");
                ProtectHole(false);
                Dispatch("released automatic wall fill");
                Require(Main.tile[43,40].wall==wall && Main.tile[44,40].wall==wall && walls.stack==5,
                    "removing the zone restores the genuine two-wall native debit");
                Console.WriteLine("PASS companion wall side fill forbidden then allowed; other target and 1+2 native wall debits");

                Call(host,"ClearProjection");
                SubstitutionCatalog(context,host,input);
                Call(host,"SetSameTypeReplacement",false);
                Call(host,"SetRemoveConflicts",true);
                int priorHands = demolitionHands;
                var wood = SubstitutionItem(ItemID.WoodPlatform);
                var platform = Asset(host,new CaptureCell { Layers=CaptureLayer.Tile,TileType=TileID.Platforms,FrameY=(short)(18*wood.placeStyle) });
                void Offer(int slot,int type)
                {
                    body.inventory[slot].SetDefaults(type);
                    body.inventory[slot].stack=3;
                }
                void PlatformScene()
                {
                    Main.tile[43,42].ClearEverything();
                    Place(context,host,input,platform,43,42);
                }
                Offer(12,ItemID.BonePlatform);
                PlatformScene();
                Dispatch("wrong style only");
                Require(!Main.tile[43,42].active() && body.inventory[12].stack==3 && demolitionHands==priorHands,
                    "same createTile alone never authorizes a wrong platform or a demolition loop");
                Offer(13,ItemID.WoodPlatform);
                Dispatch("exact style later");
                Require(Main.tile[43,42].active() && Main.tile[43,42].type==TileID.Platforms && Main.tile[43,42].frameY==18*wood.placeStyle &&
                    body.inventory[12].stack==3 && body.inventory[13].stack==2 && demolitionHands==priorHands,
                    "a later exact platform is selected, consumed once and retained");
                Call(host,"ClearProjection");
                body.inventory[13].TurnToAir();
                Call(host,"SetSameTypeReplacement",true);
                Call(host,"SetReplacementCategories",0);
                PlatformScene();
                Dispatch("disabled platform category");
                Require(!Main.tile[43,42].active() && body.inventory[12].stack==3,"disabled category rejects the otherwise valid alternative");
                Call(host,"SetReplacementCategories",4095);
                Offer(12,ItemID.CloudPlatform);
                Dispatch("excluded platform");
                Require(!Main.tile[43,42].active() && body.inventory[12].stack==3,"explicitly excluded variant does not enter through createTile");
                Offer(13,ItemID.BonePlatform);
                Dispatch("approved platform");
                Require(Main.tile[43,42].active() && Main.tile[43,42].type==TileID.Platforms &&
                    Main.tile[43,42].frameY==18*SubstitutionItem(ItemID.BonePlatform).placeStyle && body.inventory[13].stack==2 &&
                    body.inventory[12].stack==3 && demolitionHands==priorHands,"only a permitted substitute is placed and retained");
                Call(host,"ClearProjection");
                Main.tile[43,42].ClearEverything();
                Require(WorldGen.PlaceObject(60,42,TileID.Chairs,true,0,direction:-1),"native source chair");
                var library=(LibraryState)Get(host,"Library");
                var chair=NativeBlueprintWorldMatchChecks.CaptureCompletionAsset(context,host,input,library,()=>Step(context,input),60,41,1,2,"施工椅子");
                Require(OpenCapturedAppearance(library,chair).Objects.Any(o=>o.Type==TileID.Chairs && o.Reliable && o.Id>0),
                    "chair uses actual positive object metadata");
                Offer(14,ItemID.GlassChair);
                var glass = SubstitutionItem(ItemID.GlassChair);
                // Vanilla chair styles include extra vertical spacing.
                // Compare against a second native placement, not a guessed stride.
                Require(WorldGen.PlaceObject(63,42,glass.createTile,true,glass.placeStyle,direction:-1),"native reference glass chair");
                Place(context,host,input,chair,43,41);
                Dispatch("glass chair");
                Require(Main.tile[43,41].active() && Main.tile[43,42].active() && Main.tile[43,42].type==glass.createTile &&
                    Main.tile[43,41].frameY==Main.tile[63,41].frameY && Main.tile[43,42].frameY==Main.tile[63,42].frameY &&
                    Main.tile[43,41].frameX==Main.tile[60,41].frameX && Main.tile[43,42].frameX==Main.tile[60,42].frameX &&
                    body.inventory[14].stack==2 && demolitionHands==priorHands && Scene(host).Length==0,
                    $"whole glass chair with source direction and one debit, no later removal: {Main.tile[43,41].frameX}/{Main.tile[43,41].frameY} expected={Main.tile[60,41].frameX}/{Main.tile[63,41].frameY} stack={body.inventory[14].stack} scene={Scene(host).Length}");
                Console.WriteLine("PASS companion exact, missing, excluded, disabled and permitted variants; positive glass chair and no replace loop");
                for (int x=45;x<65;x++) NativeToolsChecks.Tile(x,60,TileID.Stone);
                owner.Bottom = other.Bottom = new Vector2(52*16+8,60*16);
                body.Bottom = new Vector2(55*16+8,60*16);
                owner.velocity = body.velocity = other.velocity = Vector2.Zero;
                RedOrder(55,60,55,60);
                // Reverse of the reach-accessory case below. An owner with
                // longer range cannot lend it to a worker's native ItemCheck.
                // Exercise the actual scope finalizer with a pending error.
                void ShortWorker()
                {
                    var hooks=crew.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionHooks",true);
                    var type=hooks.GetNestedType("Scope",BindingFlags.NonPublic);
                    IDisposable Scope(bool exact) => (IDisposable)Activator.CreateInstance(type,
                        BindingFlags.NonPublic|BindingFlags.Instance,null,new object[]{actor,body.Center,false,false,false,exact,false},null);
                    int x=Player.tileRangeX, y=Player.tileRangeY;
                    int longX=Player.DefaultTileRangeX+3, longY=Player.DefaultTileRangeY+2;
                    bool Reaches() => body.IsInTileInteractionRange(55,64,Terraria.DataStructures.TileReachCheckSettings.Simple);
                    try
                    {
                        Player.tileRangeX=longX; Player.tileRangeY=longY;
                        using (Scope(false))
                        {
                            Require(Reaches(),"unrelated scopes leave the entering range untouched");
                            var inner=Scope(true);
                            try { Require(!Reaches(),"the worker cannot borrow the owner's long reach"); }
                            finally
                            {
                                var failure=new InvalidOperationException();
                                Require(ReferenceEquals(failure,AccessTools.Method(hooks,"ScopeFinal").Invoke(null,new object[]{failure,inner})),
                                    "the native finalizer returns the original exception");
                            }
                            Require(Player.tileRangeX==longX && Player.tileRangeY==longY,"the exact outer reach is restored even on failure");
                        }
                    }
                    finally { Player.tileRangeX=x; Player.tileRangeY=y; }
                }
                ShortWorker();
                Require((bool)AccessTools.Method(crew.GetType(),"ProtectsConstructionFooting").Invoke(null,
                    new object[] { new BlueprintProjectionBounds(55,60,1,1) }),"worker footing is reserved for the full dispatch");
                for (int n=0;n<360 && GetOptional(actor,"TaskWork")!=null;n++)
                {
                    Tick();
                    if (!Main.tile[55,60].active())
                        Require(body.Hitbox.Right<=55*16 || body.Hitbox.Left>=56*16,"stand aside before clearing own support");
                }
                Console.WriteLine($"COMPANION side target={Main.tile[55,60].active()} feet={body.Bottom}");
                Require(!Main.tile[55,60].active() && body.Bottom.Y==60*16 && GetOptional(actor,"TaskWork")==null,
                    "safe lateral relocation clears the original support without dropping or chasing the new one");
                // Clearing either neighbour first cuts the level route to the
                // safe bank. Check the first real break and the whole strip.
                NativeToolsChecks.Tile(55,60,TileID.Stone);
                body.Bottom=new Vector2(55*16+8,60*16);
                body.velocity=Vector2.Zero;
                body.inventory[7].SetDefaults(ItemID.SolarFlarePickaxe);
                RedOrder(53,60,57,60);
                int Remaining() => Enumerable.Range(53,5).Count(x=>Main.tile[x,60].active());
                bool ClearOfStrip() => body.Hitbox.Right<=53*16 || body.Hitbox.Left>=58*16;
                var strip=Order(actor);
                for (int n=0;n<950 && GetOptional(actor,"TaskWork")!=null;n++)
                {
                    var beforeStep=body.position;
                    long reads=(long)Get(strip,"Inspected");
                    Tick();
                    Require((long)Get(strip,"Inspected")-reads<=96 && Vector2.Distance(beforeStep,body.position)<32f &&
                        body.Bottom.Y==60*16 && (Remaining()==5 || ClearOfStrip()),"walk off the intact strip before breaking it");
                }
                Require(Remaining()==0 && map.At(53,60)==null && ClearOfStrip() && Main.tile[52,60].active() &&
                    Main.tile[58,60].active() && GetOptional(actor,"TaskWork")==null && GetOptional(actor,"TaskWorldHand")==null &&
                    GetOptional(actor,"TaskTravel")==null && Profile().Behavior.Follow,"clear five red supports and leave both banks intact");
                Console.WriteLine("PASS companion stepped off five red floor tiles before breaking the first; both banks intact");
                // Replay only the network seam on the real step just placed
                // below. Keep the local order's original watcher live as the
                // independent check of a same-reference replacement.
                void CheckTemporaryEcho(object order,object mobility,int y)
                {
                    var original=Get(order,"Exit");
                    var pending=Activator.CreateInstance(original.GetType(),true);
                    var result=Get(mobility,"Result");
                    var started=Get(mobility,"Started");
                    byte[] placement={11,0,MessageID.TileManipulation,1,59,0,(byte)y,0,(byte)TileID.Platforms,0,0};
                    byte[] hit={11,0,MessageID.TileManipulation,0,59,0,(byte)y,0,1,0,0};
                    void Echo(byte[] packet) => Call(crew,"ObserveStepEcho",packet,2,packet.Length-2);
                    try
                    {
                        Set(order,"Exit",pending);
                        Set(pending,"Offered",true);
                        Set(pending,"StepCell",new Point(59,y));
                        Set(pending,"Backdrop",Main.tile[59,y].wall);
                        Set(mobility,"Result",Enum.Parse(result.GetType(),"Started"));
                        Set(mobility,"Started",Main.GameUpdateCount);
                        AccessTools.Method(crew.GetType(),"ObserveStepPrediction").Invoke(null,new[]{actor,placement});
                        var watch=Get(pending,"Watch");
                        Require((bool)Get(watch,"Current") && !(bool)Get(pending,"Confirmed"),"identity captured before accepted send");
                        AccessTools.Method(crew.GetType(),"ObserveStepSend").Invoke(null,new[]{actor,placement});
                        Echo(hit);
                        Echo(placement);
                        Require((bool)Get(mobility,"ConstructionEcho") && !(bool)Get(pending,"Invalid") && (bool)Get(watch,"Current"),
                            "the first matching receipt and a failed hit keep the original proof");
                        Tile placed=Main.tile[59,y];
                        WorldGen.KillTile(59,y,noItem:true);
                        Require(!placed.active() && WorldGen.PlaceTile(59,y,TileID.Platforms,forced:true) &&
                            ReferenceEquals(placed,Main.tile[59,y]) && placed.active() && placed.type==TileID.Platforms,
                            "real removal and placement reuse the same Tile instance");
                        Require(!(bool)Get(watch,"Current"),"same-reference replacement revokes the exact original prediction");
                        Echo(placement);
                        Require((bool)Get(pending,"Invalid"),"a second placement is foreign even before ObserveMobility");
                        Call(crew,"RememberTemporaryStep",actor);
                        Require(ReferenceEquals(watch,Get(pending,"Watch")) && !(bool)Call(crew,"SameTemporaryStep",pending),
                            "delayed confirmation cannot transfer ownership to a replacement");
                    }
                    finally
                    {
                        (GetOptional(pending,"Watch") as IDisposable)?.Dispose();
                        Set(order,"Exit",original);
                        Set(mobility,"Result",result);
                        Set(mobility,"Started",started);
                        Set(mobility,"ConstructionSent",false);
                        Set(mobility,"ConstructionEcho",false);
                    }
                }
                // The same eight-tile bank is a normal jump under the
                // fixture's low gravity. Below the space band it takes a step.
                void Escape(int floor, bool needsStep, bool soil=false, bool replace=false, bool weak=false, bool sameReference=false, bool prolonged=false, bool pause=false, bool outside=false)
                {
                    // The preceding real recovery drops an ordinary
                    // platform. It must not augment this trial's stack.
                    bool Material(int type) => type==ItemID.WoodPlatform || type==ItemID.StoneBlock || type==ItemID.DirtBlock;
                    foreach (var drop in Main.item) if (drop != null && Material(drop.type)) drop.TurnToAir();
                    foreach (var piece in body.inventory) if (Material(piece.type) || piece.pick>0) piece.TurnToAir();
                    int top = floor-8;
                    if (Main.tile[59,top+4].active()) WorldGen.KillTile(59,top+4,noItem:true);
                    for (int x=8;x<112;x++)
                    {
                        NativeToolsChecks.Tile(x,floor,TileID.Stone);
                        if (x>=60) for (int y=top;y<floor;y++) NativeToolsChecks.Tile(x,y,TileID.Stone);
                    }
                    NativeToolsChecks.Tile(59,top+2,weak ? TileID.Mud : TileID.Dirt);
                    if (soil) for (int x=52;x<=66;x++) for (int y=top-4;y<=floor+1;y++) Main.tile[x,y].wall=WallID.DirtUnsafe;
                    var grip = body.armor[3];
                    if (weak) body.armor[3] = new Item(ItemID.ExtendoGrip);
                    body.inventory[7].SetDefaults(weak ? ItemID.PlatinumPickaxe : ItemID.SolarFlarePickaxe);
                    body.inventory[8].SetDefaults(weak ? ItemID.StoneBlock : ItemID.WoodPlatform);
                    body.inventory[8].stack=4;
                    body.Bottom = new Vector2(56*16+8,floor*16);
                    owner.Bottom = other.Bottom = new Vector2(61*16+8,top*16);
                    owner.velocity = body.velocity = other.velocity = Vector2.Zero;
                    // Include the intended exit cell. With the narrow
                    // selection the exact same placement is forbidden.
                    RedOrder(59,top+2,59,top+(outside ? 2 : 4));
                    var returning = Order(actor);
                    int firstStep=-1, topAt=-1, recovered=-1, peak=0;
                    bool mountedStep=false, unbrokenHit=false, aged=false, freshRecovery=false;
                    bool ReturnFailed(uint elapsed) => (bool)AccessTools.Method(crew.GetType(),"TravelFailed").Invoke(
                        null,new object[]{actor,returning,unchecked(Main.GameUpdateCount-elapsed),600u});
                    var nav=Get(Get(actor,"Behavior"),"Navigator");
                    var mob=Get(actor,"Mobility");
                    for (int n=0;n<900 && GetOptional(actor,"TaskWork")!=null;n++)
                    {
                        Tick();
                        if (body.velocity.Y < 0 && GetOptional(actor,"TaskWork") != null &&
                            GetOptional(returning,"Exit") is object withdrawal && (bool)Get(withdrawal,"Returning") &&
                            !(bool)Get(withdrawal,"Recovering"))
                            Require(GetOptional(actor,"TaskTravel") is object travel &&
                                (Vector2)Get(travel,"Feet") == (Vector2)Get(withdrawal,"Landing") &&
                                !(bool)Get(travel,"FollowOwner") && !(bool)Get(travel,"AirWork") &&
                                !(bool)Get(travel,"BoardForWork"), "an airborne withdrawal retains its own landing, outside hand range travel");
                        peak=Math.Max(peak,(int)Get(nav,"ConstructionCells"));
                        var placed = Main.tile[59,top+4];
                        if (placed.active() && placed.type==(weak ? TileID.Stone : TileID.Platforms) && firstStep<0)
                        {
                            Require(body.inventory[8].stack==3,"one real foothold debit, remaining="+body.inventory[8].stack);
                            firstStep=n;
                            if (sameReference) CheckTemporaryEcho(returning,mob,top+4);
                            else if (replace) Main.tile[59,top+4]=(Tile)placed.Clone();
                            else
                            {
                                WorldGen.KillTile(60,top+4,fail:true);
                                WorldGen.KillTile(59,top+4,fail:true);
                                Require(placed.active() && Main.tile[60,top+4].active(),"failed hits preserve both cells");
                            }
                        }
                        if (weak && firstStep>=0 && placed.active() && body.hitTile.data.Any(h=>h.X==59 && h.Y==top+4 &&
                            h.type==1 && h.damage>0 && h.damage<100)) unbrokenHit=true;
                        if (firstStep>=0 && Math.Abs(body.Bottom.Y-(top+4)*16)<.01f && Math.Abs(body.velocity.Y)<.01f)
                            mountedStep = true;
                        // Exercise the return clock at a real, still
                        // advancing step. Age only its start, never the
                        // navigation receipt, flight or world clock.
                        if (prolonged && GetOptional(returning,"Exit") is object progress)
                        {
                            if (!aged && mountedStep && (bool)Get(progress,"Returning") &&
                                !(bool)Get(progress,"Recovering") && GetOptional(actor,"TaskTravel") is object journey &&
                                (long)Get(Get(returning,"Journey"),"sequence")>0 &&
                                ReferenceEquals(GetOptional(Get(returning,"Journey"),"current"),journey))
                            {
                                Require(!ReturnFailed(3599) && ReturnFailed(3600),
                                    "even real progress cannot extend the total return deadline");
                                var state=Get(Get(Get(actor,"TaskWork"),"Current"),"State");
                                uint beforePause=(uint)Get(Get(returning,"Journey"),"advanced");
                                uint started=(uint)Get(progress,"Started");
                                AccessTools.Method(crew.GetType(),"PausePlanning").Invoke(null,new[]{state,journey});
                                Require((uint)Get(progress,"Started")==unchecked(started+1) &&
                                    (uint)Get(Get(returning,"Journey"),"advanced")==unchecked(beforePause+1),
                                    "pause the active return budget and its own progress clock");
                                if (pause) n+=PauseConstructionTravel(crew,actor,returning,progress,Tick);
                                Set(progress,"Started",unchecked(Main.GameUpdateCount-601u));
                                aged=true;
                            }
                            if ((bool)Get(progress,"Recovering") && Main.GameUpdateCount-(uint)Get(progress,"Started")<600)
                                freshRecovery=true;
                        }
                        if (topAt<0 && body.Bottom.Y<=top*16+1 && body.Bottom.X>60*16 && Math.Abs(body.velocity.Y)<.01f) topAt=n;
                        if (firstStep>=0 && !placed.active() && recovered<0) recovered=n;
                        Require(firstStep<0 || !Main.tile[59,top+2].active(),"temporary exit follows the final removal");
                        Require(recovered<0 || topAt>=0 && n>topAt,"never dismantle a needed escape step");
                        if ((int)Get(nav,"routeJobId")>=0) System.Threading.Thread.Sleep(1);
                    }
                    if (prolonged) Require(aged && freshRecovery,
                        "a progressing return beyond 600 frames still lands and starts independent step recovery");
                    var exit = Get(returning,"Exit");
                    Console.WriteLine($"COMPANION exit floor={floor} soil={soil} replaced={replace} reused={sameReference} weakHit={unbrokenHit} placed={firstStep} landing={topAt} removed={recovered} feet={body.Bottom} " +
                        $"stack={body.inventory[8].stack} nav={Get(nav,"QueryStatus")} peak={peak} offered={Get(exit,"Offered")} " +
                        $"invalid={Get(exit,"Invalid")} action={Get(mob,"Action")} result={Get(mob,"Result")}");
                    Finish("step recovery");
                    if (prolonged) Require(GetOptional(actor,"TaskTravel")==null &&
                        !ReturnFailed(599) && ReturnFailed(600),"a missing journey cannot claim past return progress");
                    body.armor[3] = grip;
                    if (needsStep) Require(!((IDictionary)Get(Get(host,"projectionChanges"),"watches")).Contains(
                        Get(Get(exit,"Watch"),"id")),"order end retires the one-cell watch");
                    Require(!weak || unbrokenHit,"the real weaker pick needed a further hit to recover stone");
                    if (soil) Require(Main.tile[59,top+4].wall==WallID.DirtUnsafe && Main.tile[59,top+2].wall==WallID.DirtUnsafe,
                        "a temporary foothold leaves the sealed natural backdrop intact");
                    Require((map.At(59,top+2)!=null)==soil,"only the unsmashable wall keeps the red order available");
                    Require((outside ? topAt<0 : topAt>=0) && Main.tile[59,top+4].active()==replace && Main.tile[60,top+4].active() &&
                        !Main.tile[59,top+2].active() && peak<=5+4*11*18 && (needsStep ?
                        firstStep>=0 && mountedStep && topAt>firstStep && (replace ? recovered<0 && (bool)Get(exit,"Invalid") : recovered>topAt) :
                        firstStep<0 && body.inventory[8].stack==4),"natural escape first, otherwise one temporary exit and own step recovered");
                }
                Escape(60,false);
                Escape(79,false,outside:true);
                Escape(79,true);
                Escape(79,true,prolonged:true);
                Escape(79,true,prolonged:true,pause:true);
                Escape(79,true,weak:true);
                Escape(79,true,true);
                Escape(79,true,true,true);
                Escape(79,true,true,true,sameReference:true);
                Require((bool)Call(host,"RetireRedRegion",map.At(59,73)),"release the isolated sealed-wall region");
                object StartSite()
                {
                    Open();
                    Click("construction-start");
                    Call(window,"Close");
                    return Order(actor);
                }
                bool Following() => Profile().Behavior.Follow;
                ConstructionTracks(context,host,input,actor,owner,body,other,StartSite,Following);
                ConstructionFill(context,host,input,actor,owner,body,other,StartSite,Following);
                ConstructionHouse(context,host,input,actor,owner,body,other,StartSite,Following);
                ConstructionWands(context,host,input,actor,owner,body,other,StartSite,Following);
                ConstructionNativeHands(context,host,input,actor,owner,body,other,StartSite,Following);
                ConstructionAccess(context,host,input,actor,owner,body,other,StartSite,Following);
                ConstructionAir(context,host,input,actor,owner,body,other,StartSite,Following);
                void StopOrder()
                {
                    Open();
                    Require((bool)Get(Control("construction-stop"),"Enabled"),"live construction order can be stopped");
                    Click("construction-stop");
                    Call(window,"Close");
                }
                ConstructionTool(context,host,input,actor,owner,body,other,StartSite,Following);
                ConstructionLift(context,host,input,actor,owner,body,other,StartSite,Following,StopOrder);
                ConstructionPassage(context,host,input,actor,owner,body,other,StartSite,Following);
                ConstructionReturn(context,host,input,actor,owner,body,other,StartSite,Following);
                ConstructionOrder(context,host,input,actor,owner,body,other,StartSite,Following);
                ConstructionScaffold(context,host,input,actor,owner,body,other,StartSite,Following,StopOrder);
                ConstructionStations(context,host,input,actor,owner,body,other,StartSite,Following);
                ConstructionHook(context,host,input,actor,owner,body,other,StartSite,Following,StopOrder);
                ConstructionEdge(context,host,input,actor,owner,body,other,StartSite,Following);
                ConstructionFrontier(context,host,input,actor,owner,body,other,StartSite,Following);
            }
            finally
            {
                Call(window,"Close");
                Call(crew,"Recall",first); Call(crew,"Recall",second);
                owner.position = originalPosition;
                Main.spawnTileX=oldSpawn.X; Main.spawnTileY=oldSpawn.Y;
                if (CanEdit()) Forbid(true);
                Call(host,"SetRemoveConflicts",false); Call(host,"SetSameTypeReplacement",false); Call(host,"SetReplacementCategories",4095);
                Call(host,"ClearProjection");
            }
        }
    }
}
