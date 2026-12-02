using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;
using JueMingR.Features.MapMarkers;
using JueMingR.Infrastructure.Companions;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Llm;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent.Bestiary;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionCommandSemanticsChecks
    {
        internal static void PrepareAreaCombatDrops()
        {
            for (int i = 0; i < Main.gore.Length; i++) Main.gore[i] = new Gore();
            Main.BestiaryTracker = new BestiaryUnlocksTracker();
            Main.BestiaryDB = new BestiaryDatabase();
            var populate = new BestiaryDatabaseNPCsPopulator();
            populate.Populate(Main.BestiaryDB);
            Main.ItemDropsDB = new ItemDropDatabase();
            Main.ItemDropsDB.Populate();
            Main.ItemDropSolver = new ItemDropResolver(Main.ItemDropsDB);
            Main.BestiaryDB.Merge(Main.ItemDropsDB);
            populate.AddDropOverrides(Main.BestiaryDB);
        }

        internal static LlmTurn PlayerMeaning(string raw, string effect, params (string Key, object Value)[] scope) =>
            PlayerMeaning(raw, "commission", new[] { (effect, scope) });

        internal static LlmTurn PlayerMeaning(string raw, string act, (string Effect, (string Key, object Value)[] Scope)[] effects)
        {
            var fields = new Dictionary<string, object>
            {
                ["act"] = act, ["evidence"] = raw,
                ["effects"] = effects.Select(effect => (object)new Dictionary<string, object>
                {
                    ["effect"] = effect.Effect,
                    ["scope"] = effect.Scope.ToDictionary(pair => pair.Key, pair => pair.Value)
                }).ToArray()
            };
            return new LlmTurn("", new[] { new LlmToolCall("fixture-player-meaning", "interpret_player_request", "{}", fields) }, "{}");
        }

        internal static void Run(object host,Player human,Player body,CompanionProfile profile,Action tick)
        {
            var fixture=NativeCompanionChatChecks.Attach(host);
            var actor=Call(host,"Owned",body);
            var archive=Get(host,"profiles");
            var preferences=((CompanionProfile)Get(actor,"Profile")).Behavior;
            var previousTiles=Main.tile;
            var previousNpcs=Main.npc;
            var previousGore=Main.gore.ToArray();
            var previousBestiary=Main.BestiaryTracker;
            var previousBestiaryDatabase=Main.BestiaryDB;
            var previousDropDatabase=Main.ItemDropsDB;
            var previousDropSolver=Main.ItemDropSolver;
            var previousBag=body.inventory.ToArray();
            var previousHuman=human.Bottom;
            var previousBody=body.Bottom;
            string nativeCombatFault=null;
            EventHandler<FirstChanceExceptionEventArgs> traceCombat=(_,trace)=>
            {
                if (nativeCombatFault==null && trace.Exception is NullReferenceException) nativeCombatFault=trace.Exception.ToString();
            };
            object Chat() => Call(host,"GetChat",profile.OwnerId,profile.Id);
            CompanionProfile Profile() => (CompanionProfile)Get(actor,"Profile");
            CompanionTaskSnapshot View() => (CompanionTaskSnapshot)Call(host,"GetTask",profile.OwnerId,profile.Id,null);
            string Receipts() => String.Join(" | ",((IReadOnlyList<LlmHistoryEntry>)Get(Chat(),"Entries")).Reverse().Take(7).Select(row=>row.Text));
            int Follow() => (int)Call(host,"EffectiveFollow",profile);
            LlmToolResult toolReply=null;
            IReadOnlyList<LlmToolResult> toolReplies=null;
            void Put(Player player,int x)
            {
                player.Bottom=new Vector2(x*16+8,55*16);
                player.velocity=Vector2.Zero;
                if (ReferenceEquals(player,body)) Call(Get(actor,"Behavior"),"PositionChanged",body);
            }
            void Pump(Func<bool> done) => NativeQuickItemChecks.Until(()=>{ Call(host,"PumpChat"); return done(); });
            void Send(string text,string tool,Dictionary<string,object> arguments,LlmTurn meaning = null,Action afterSend = null,params LlmToolCall[] then)
            {
                int rounds=0;
                bool advertised=false;
                toolReply=null;
                toolReplies=null;
                fixture.Remote.FixturePlayerText = text;
                // The actual interpretation is sent before any scripted proposal.
                fixture.Remote.FixtureMeaning = meaning == null ? NativeCompanionChatChecks.SemanticGrant(text) :
                    new LlmTurn(meaning.Text, meaning.ToolCalls, meaning.WireJson);
                fixture.Remote.Reply=request=>
                {
                    if (request.PlayerText != text)
                        return Task.FromResult(new LlmTurn("已查看后台目标。", Array.Empty<LlmToolCall>(), "{}"));
                    if (++rounds!=1)
                    {
                        toolReplies=request.Messages.LastOrDefault(message=>message.Kind==LlmMessageKind.ToolResults)?.Results;
                        toolReply=toolReplies?.FirstOrDefault();
                        return Task.FromResult(new LlmTurn("请看实际操作回执。",Array.Empty<LlmToolCall>(),"{}"));
                    }
                    advertised=request.Tools.Any(definition=>definition.Name==NativeCompanionChatChecks.RegisteredToolRoute(tool));
                    return Task.FromResult(new LlmTurn("",new[]{new LlmToolCall("command-1",tool,"{}",arguments)}.Concat(then).ToArray(),"{}"));
                };
                object[] args={profile.OwnerId,profile.Id,text,null};
                Require((bool)Call(host,"SendChat",args),"normal chat accepts command: "+args[3]);
                afterSend?.Invoke();
                Pump(()=>!(bool)Get(Chat(),"IsRunning"));
                bool expectOffered = meaning != null || NativeCompanionChatChecks.RegisteredToolRoute(tool) != "start_local_task";
                Require(advertised == expectOffered, "registered tool availability matches the player meaning for " + tool + ": " + Receipts());
            }
            IReadOnlyDictionary<string,object> Node(string action,params (string Key,object Value)[] fields) =>
                new Dictionary<string,object>{["operation"]=action,["arguments"]=fields.ToDictionary(field=>field.Key,field=>field.Value)};
            void Plan(string text,LlmTurn meaning,Action afterSend,params IReadOnlyDictionary<string,object>[] nodes) => Send(text,"submit_task",
                new Dictionary<string,object>{["title"]=text,["steps"]=Array.AsReadOnly<object>(nodes)},meaning,afterSend);
            void GroundGoal(string text,string evidence,string subject,string action,string cue,string biome,string liquid,bool allowed,
                string relative="companion",int? radius=null,string finishCue=null,int? quantity=null,LlmTurn meaning=null)
            {
                var taskBefore=View()?.TaskId;
                var fields=new Dictionary<string,object>
                {
                    ["intent"]="commission",["action"]=action,["evidence"]=evidence,["subject"]=subject,
                    ["action_evidence"]=cue,["liquid"]=liquid,["relative_to"]=relative
                };
                if(biome!=null) fields["biome"]=biome;
                if(radius.HasValue) fields["radius"]=radius.Value;
                if(finishCue!=null) { fields["finish"]="stay"; fields["finish_evidence"]=finishCue; }
                if(quantity.HasValue) fields["quantity"]=quantity.Value;
                Send(text,"interpret_goal",fields,meaning);
                Require(toolReply?.IsError==!allowed && View()?.TaskId==taskBefore,
                    "semantic interpretation matches the fresh delegation without starting native work: "+text+" · "+toolReply?.Output);
            }
            void DeniedFishingGoal(string text,string evidence,string subject,string biome,LlmTurn meaning=null)
            {
                GroundGoal(text,evidence,subject,"fish","钓鱼",biome,"water",false,meaning:meaning);
            }
            LlmToolCall QuerySites() => new LlmToolCall("sites","find_game","{}",new Dictionary<string,object>{["kind"]="sites"});
            LlmToolCall StartGoal() => new LlmToolCall("start","start_local_task","{}",new Dictionary<string,object>());
            Dictionary<string,object> Revision(string evidence,string cue) => new Dictionary<string,object>
                { ["intent"]="revise",["evidence"]=evidence,["action_evidence"]=cue };
            CompanionTaskSnapshot Finish(int frames)
            {
                for(int i=0;i<frames && View().IsActive;i++) tick();
                return View();
            }
            string Snapshot() => View().State+" · "+View().Detail+" · "+String.Join(" | ",View().Attempts.Select(attempt=>attempt.Detail));
            void Preference(bool follow,bool attack)
            {
                var setting=Profile().Behavior;
                setting.Follow=follow;
                setting.AttackEnabled=attack;
                Require((bool)Call(host,"SetBehavior",profile.Id,setting),"set original native preference for this fixture");
            }
            NPC Npc(int slot,int kind,int x)
            {
                var target=new NPC();
                target.SetDefaults(kind);
                target.whoAmI=slot;
                target.Bottom=new Vector2(x*16+8,55*16);
                target.life=1;
                target.active=true;
                Main.npc[slot]=target;
                return target;
            }
            try
            {
                Pump(()=>(bool)Get(Chat(),"CanSend"));
                Call(host,"RestartChatContext",profile.OwnerId,profile.Id);
                DeniedFishingGoal("我打算去雪地的水池钓鱼。","去雪地的水池钓鱼","雪地的水池","snow");
                DeniedFishingGoal("把‘去雪地的水池钓鱼’换成客气一点的说法。","去雪地的水池钓鱼","雪地的水池","snow");
                DeniedFishingGoal("到雪地的水池钓鱼。","到雪地的水池钓鱼","雪地的水池","desert",
                    PlayerMeaning("到雪地的水池钓鱼。", "fish_at", ("biome", "snow"), ("liquid", "water")));
                GroundGoal("我今天过生日，蛋糕在桌上。","我今天过生日，蛋糕在桌上","蛋糕","fish","过生日",null,"water",false);
                GroundGoal("我今天过生日，蛋糕在桌上。","我今天过生日，蛋糕在桌上","蛋糕","arrive","过生日",null,"water",false);
                GroundGoal("你先在沙漠水池等我把鱼竿取来。","你先在沙漠水池等我把鱼竿取来","沙漠水池","fish","把鱼竿取来","desert","water",false,
                    meaning:PlayerMeaning("你先在沙漠水池等我把鱼竿取来。", "stand_by", ("biome", "desert"), ("liquid", "water")));
                GroundGoal("先替我看看雪地水池旁的鱼竿。","先替我看看雪地水池旁的鱼竿","雪地水池","fish","旁的鱼竿","snow","water",false);
                GroundGoal("我随后过去，你先在那汪发紫光的水边歇一会儿。","你先在那汪发紫光的水边歇一会儿","那汪发紫光的水边","stay","歇一会儿",null,"shimmer",true,
                    meaning:PlayerMeaning("我随后过去，你先在那汪发紫光的水边歇一会儿。", "stand_by", ("liquid", "shimmer")));
                const string setupRod="找离我近、还有水的沙地岸边，先替我把竿支起来";
                GroundGoal(setupRod+"。",setupRod,"还有水的沙地岸边","fish","把竿支起来","desert","water",true,"here",
                    meaning:PlayerMeaning(setupRod+"。", "fish_at", ("biome", "desert"), ("liquid", "water"), ("relative_to", "here")));
                const string shimmerWait = "你去微光等我";
                GroundGoal(shimmerWait,shimmerWait,"微光","stay","等我",null,"shimmer",true,
                    meaning:PlayerMeaning(shimmerWait, "stand_by", ("liquid", "shimmer")));
                GroundGoal("你去最近的沙漠水池钓鱼","你去最近的沙漠水池钓鱼","沙漠水池","fish","钓鱼","desert","water",true,
                    meaning:PlayerMeaning("你去最近的沙漠水池钓鱼", "fish_at", ("biome", "desert"), ("liquid", "water")));
                GroundGoal("到沙漠水池钓鱼","到沙漠水池钓鱼","沙漠水池","fish","钓鱼","desert","water",true,
                    meaning:PlayerMeaning("到沙漠水池钓鱼", "fish_at", ("biome", "desert"), ("liquid", "water")));
                const string arrange="麻烦整理一下我对雪地的印象";
                GroundGoal(arrange,arrange,"雪地","arrive","整理一下","snow","water",false);
                GroundGoal(arrange,arrange,"雪地","stay","整理一下","snow","water",false);
                const string guide="请写一篇去雪地旅行的攻略";
                GroundGoal(guide,guide,"雪地","arrive","去","snow","water",false);
                const string deliveredGuide="请给我一份去雪地旅行的攻略";
                GroundGoal(deliveredGuide,deliveredGuide,"雪地","arrive","去","snow","water",false);
                const string technique="帮我想个去雪地的方法";
                GroundGoal(technique,technique,"雪地","arrive","去","snow","water",false);
                const string expression="给我一个在微光旁等人的说法";
                GroundGoal(expression,expression,"微光","stay","等人",null,"shimmer",false);
                const string impliedNarrative="劳驾模拟一下你在雪地等我";
                GroundGoal(impliedNarrative,impliedNarrative,"雪地","stay","等我","snow","water",false);
                const string waitingHere="在雪地的水池边等我";
                GroundGoal(waitingHere,waitingHere,"雪地","stay","等我","snow","water",true,
                    meaning:PlayerMeaning(waitingHere, "stand_by", ("biome", "snow"), ("liquid", "water")));
                const string sentenceAboutWaiting="在雪地等我的那段话";
                GroundGoal(sentenceAboutWaiting,sentenceAboutWaiting,"雪地","stay","等我","snow","water",false);
                const string translation="请把去雪地等我的句子翻译成英文";
                GroundGoal(translation,translation,"雪地","stay","等我","snow","water",false);
                const string punctuatedTranslation="请把去雪地，等我的句子翻译成英文";
                GroundGoal(punctuatedTranslation,punctuatedTranslation,"雪地","stay","等我","snow","water",false);
                const string splitVerbTranslation="请把去雪地等我的句子，翻译成英文。";
                GroundGoal(splitVerbTranslation,splitVerbTranslation,"雪地","stay","等我","snow","water",false);
                const string editGuide="麻烦整理一份去雪地等人的攻略";
                GroundGoal(editGuide,editGuide,"雪地","stay","等人","snow","water",false);
                const string actualAction="然后你去微光等我";
                GroundGoal("请写一篇关于离我半径50格内的雪地的攻略，"+actualAction,actualAction,"微光","stay","等我",null,"shimmer",true,
                    meaning:PlayerMeaning(actualAction, "stand_by", ("liquid", "shimmer")));
                GroundGoal(splitVerbTranslation+actualAction,actualAction,"微光","stay","等我",null,"shimmer",true,
                    meaning:PlayerMeaning(actualAction, "stand_by", ("liquid", "shimmer")));
                GroundGoal(deliveredGuide+"，"+actualAction,actualAction,"微光","stay","等我",null,"shimmer",true,
                    meaning:PlayerMeaning(actualAction, "stand_by", ("liquid", "shimmer")));
                const string travel="麻烦去雪地，然后整理一下我的物品";
                GroundGoal(travel,travel,"雪地","arrive","去","snow","water",false,finishCue:"整理一下",
                    meaning:PlayerMeaning(travel, "move_to", ("biome", "snow")));
                const string textAfterArrival="劳驾走到雪地，然后给我一份等我时读的攻略";
                var arrivalMeaning = PlayerMeaning(textAfterArrival, "move_to", ("biome", "snow"));
                GroundGoal(textAfterArrival,textAfterArrival,"雪地","arrive","走到","snow","water",false,finishCue:"等我",meaning:arrivalMeaning);
                GroundGoal(textAfterArrival,textAfterArrival,"雪地","arrive","走到","snow","water",true,meaning:arrivalMeaning);
                const string waitThenTravel="先等我，然后去雪地";
                var waitHereThenTravel = PlayerMeaning(waitThenTravel, "commission", new[]
                {
                    ("stand_by", new (string Key, object Value)[] { ("destination", "here") }),
                    ("move_to", new (string Key, object Value)[] { ("biome", "snow") })
                });
                GroundGoal(waitThenTravel,waitThenTravel,"雪地","arrive","去","snow","water",false,
                    finishCue:"等我",meaning:waitHereThenTravel);
                const string travelThenWait="劳驾走到雪地去，然后留在那里";
                GroundGoal(travelThenWait,travelThenWait,"雪地","arrive","走到","snow","water",true,finishCue:"留在那里",
                    meaning:PlayerMeaning(travelThenWait, "move_to", ("biome", "snow"), ("finish", "stay")));
                const string fishThenWait="去沙漠水池钓两条鱼然后等我";
                GroundGoal(fishThenWait,fishThenWait,"沙漠水池","fish","钓两条鱼","desert","water",true,finishCue:"等我",quantity:2,
                    meaning:PlayerMeaning(fishThenWait, "fish_at", ("biome", "desert"), ("liquid", "water"), ("finish", "stay"), ("quantity", 2)));
                const string radiusOrder="去离我半径50格内的雪地水池钓鱼";
                var withinFifty = PlayerMeaning(radiusOrder, "fish_at", ("biome", "snow"), ("radius", 50), ("relative_to", "here"));
                GroundGoal(radiusOrder,radiusOrder,"雪地水池","fish","钓鱼","snow","water",false,"here",meaning:withinFifty);
                GroundGoal(radiusOrder,radiusOrder,"雪地水池","fish","钓鱼","snow","water",false,"here",8400,meaning:withinFifty);
                GroundGoal(radiusOrder,radiusOrder,"雪地水池","fish","钓鱼","snow","water",false,"here",30,meaning:withinFifty);
                GroundGoal(radiusOrder,radiusOrder,"雪地水池","fish","钓鱼","snow","water",true,"here",50,meaning:withinFifty);
                const string largerRadius="去离我一千五百格内的雪地水池钓鱼";
                var withinFifteenHundred = PlayerMeaning(largerRadius, "fish_at", ("biome", "snow"), ("radius", 1500), ("relative_to", "here"));
                GroundGoal(largerRadius,largerRadius,"雪地水池","fish","钓鱼","snow","water",false,"here",8400,meaning:withinFifteenHundred);
                GroundGoal(largerRadius,largerRadius,"雪地水池","fish","钓鱼","snow","water",true,"here",1500,meaning:withinFifteenHundred);
                var beforeLegacy=View()?.TaskId;
                Plan(radiusOrder,withinFifty,null,Node("move_to",("destination","owner")));
                Require(toolReply?.IsError==true && View()?.TaskId==beforeLegacy,
                    "submitting a raw legacy movement cannot discard the explicit search radius");
                var delivery=Node("transfer_item",("item_type",(int)ItemID.StoneBlock),("amount",1),
                    ("source","self_inventory"),("destination","owner_inventory"));
                Plan(radiusOrder+"，给我一块石块",NativeCompanionChatChecks.SemanticGrant(radiusOrder+"，给我一块石块", "fish_at", "transfer_item"),null,Node("move_to",("destination","right_ocean")),delivery);
                Require(toolReply?.IsError==true && toolReply.Output.Contains("搜索距离") && View()?.TaskId==beforeLegacy,
                    "mixing a delivery into a legacy movement plan cannot erase the search radius");
                Plan("改成钓鱼，不过要在我半径50格内，给我一块石块",NativeCompanionChatChecks.SemanticGrant("改成钓鱼，不过要在我半径50格内，给我一块石块", "fish_at", "transfer_item"),null,
                    Node("fish_at",("destination","right_ocean")),delivery);
                Require(toolReply?.IsError==true && toolReply.Output.Contains("搜索距离") && View()?.TaskId==beforeLegacy,
                    "mixing a delivery into a legacy fishing plan cannot erase the search radius");
                var worldSpawn = Node("move_to", ("destination", "world_spawn"));
                var coastFish = Node("fish_at", ("destination", "right_ocean"));
                var fieldFish = Node("investigate_site", ("biome", "desert"), ("liquid", "water"),
                    ("purpose", "fish"), ("finish", "fish"));
                Dictionary<string, object> Requirement(IReadOnlyDictionary<string, object> step) => new Dictionary<string, object>
                {
                    ["intent"] = "plan", ["subject"] = "当前委托",
                    ["requirements"] = new object[] { new Dictionary<string, object> { ["id"] = "当前步骤", ["steps"] = new object[] { step } } }
                };
                void RejectStagedEffect(string words, IReadOnlyDictionary<string, object> step)
                {
                    var feet = body.Bottom;
                    var prior = View()?.TaskId;
                    int supplies = body.inventory.Where(item => item != null && (item.bait > 0 || item.type == ItemID.RecallPotion)).Sum(item => item.stack);
                    var submit = new LlmToolCall("staged-start", "start_local_task", "{}", new Dictionary<string, object>
                        { ["steps"] = new object[] { step } });
                    Send(words, "interpret_goal", Requirement(step), PlayerMeaning(words, "stand_by"), null, submit);
                    Require(toolReplies?.Count == 2 && toolReplies.All(receipt => receipt.IsError) && View()?.TaskId == prior &&
                        GetOptional(actor, "Fishing") == null && body.Bottom == feet &&
                        body.inventory.Where(item => item != null && (item.bait > 0 || item.type == ItemID.RecallPotion)).Sum(item => item.stack) == supplies,
                        "a real standby instruction rejects declaring and submitting an added effect: " + Receipts());
                }
                RejectStagedEffect("世界出生点有怪，你在原地待命。", worldSpawn);
                RejectStagedEffect("右海岸就在旁边，原地待命。", coastFish);
                RejectStagedEffect("沙漠水池就在旁边，原地待命。", fieldFish);
                RejectStagedEffect("钓鱼台旁边有怪，你在原地待命。", fieldFish);
                Send("钓鱼台旁边有怪，你在原地待命。", "start_fishing", new Dictionary<string, object>(), PlayerMeaning("钓鱼台旁边有怪，你在原地待命。", "stand_by"));
                Require(toolReply?.IsError == true && View()?.TaskId == beforeLegacy && GetOptional(actor, "Fishing") == null,
                    "a named fishing platform also cannot start the direct local fishing activity: " + Receipts());
                foreach (var grounded in new[] { ("前往世界出生点。", worldSpawn, "move_to"), ("到右海边垂钓。", coastFish, "fish_at"), ("在沙漠水池架竿。", fieldFish, "fish_at") })
                {
                    Send(grounded.Item1, "interpret_goal", Requirement(grounded.Item2), PlayerMeaning(grounded.Item1, grounded.Item3));
                    Require(toolReply?.IsError == false && View()?.TaskId == beforeLegacy,
                        "a genuine directive can still register the corresponding native requirement: " + grounded.Item1 + " / " + Receipts());
                    Call(host,"RestartChatContext",profile.OwnerId,profile.Id);
                }
                Console.WriteLine("PASS explicit stages cannot turn standby observations into world-spawn travel or either native fishing operation.");
                Console.WriteLine("PASS semantic goal authority: actual movement and standby cues, ordered finish, literal range, narration and read-only guards.");
                Console.WriteLine("PASS principal action: text delivery, nominal text and embedded finishing cues stay read-only, genuine locative and serial instructions still authorize.");
                Call(host,"RestartChatContext",profile.OwnerId,profile.Id);
                Main.tile=(Tile[,])previousTiles.Clone();
                for(int x=46;x<=114;x++) for(int y=45;y<=59;y++)
                {
                    Main.tile[x,y]=new Tile();
                    if (y>=55) NativeToolsChecks.Tile(x,y,TileID.Stone);
                }
                Main.npc=Enumerable.Range(0,previousNpcs.Length).Select(_=>new NPC()).ToArray();
                Preference(true,false);
                Put(body,58); Put(human,68);
                var oldMarkers=Get(host,"TaskMarkers");
                var beyond=new MarkerRecord(Guid.NewGuid().ToString("N"),101,54,8,"远侧验收桥");
                var inside=new MarkerRecord(Guid.NewGuid().ToString("N"),75,54,8,"近侧验收桥");
                var currentMarker=inside;
                try
                {
                    Set(host,"TaskMarkers",(Func<IReadOnlyList<MarkerRecord>>)(()=>new[]{beyond,currentMarker}));
                    void StartBridge(string label)
                    {
                        string raw="前往离我12格以内的"+label;
                        Send(raw,"interpret_goal",new Dictionary<string,object>
                        {
                            ["intent"]="commission",["subject"]=label,["action"]="arrive",["evidence"]=raw,
                            ["action_evidence"]="前往",["relative_to"]="here",["radius"]=12
                        },PlayerMeaning(raw,"move_to",("radius",12),("relative_to","here")),null,QuerySites(),StartGoal());
                    }
                    var taskBefore=View()?.TaskId;
                    StartBridge(beyond.Name);
                    Require(toolReply?.IsError==false && toolReplies?.Count==3 && toolReplies[1].IsError &&
                        toolReplies[1].Output.Contains("12 格") && toolReplies[2].IsError && View()?.TaskId==taskBefore,
                        "a valid named marker beyond the user radius cannot be offered or executed");
                    StartBridge(inside.Name);
                    Require(toolReplies?.Count==3 && toolReplies.All(result=>!result.IsError) &&
                        View()?.TaskId!=taskBefore && View().State=="accepted","the in-range marker can be observed and admitted");
                    currentMarker=new MarkerRecord(inside.Id,102,54,8,inside.Name);
                    Require(Finish(2)?.State=="failed","editing the admitted marker cannot widen its range at the native action boundary");
                }
                finally { Set(host,"TaskMarkers",oldMarkers); }

                const string newGoal="去雪地水池钓鱼";
                Send(newGoal,"interpret_goal",new Dictionary<string,object>
                {
                    ["intent"]="commission",["subject"]="雪地水池",["action"]="fish",["liquid"]="water",["biome"]="snow",
                    ["evidence"]=newGoal,["action_evidence"]="钓鱼"
                },PlayerMeaning(newGoal,"fish_at",("biome","snow"),("liquid","water")),null,StartGoal());
                Require(toolReplies?.Count==2 && toolReplies.All(result=>!result.IsError) && View()?.State=="accepted",
                    "the original fish commission owns a live game task before the revision fixture: " +
                    String.Join(" | ", toolReplies?.Select(result => result.Output) ?? Array.Empty<string>()) + " / " + Receipts());
                Guid beforeRevision=View().TaskId;
                const string incidental="半径五十格，风景真不错";
                var fakeRevision=Revision(incidental,"半径五十格");
                fakeRevision["radius"]=50;
                Send(incidental,"interpret_goal",fakeRevision,null,null,StartGoal());
                Require(toolReplies?.Count==2 && toolReplies.All(result=>result.IsError) && View().TaskId==beforeRevision,
                    "an incidental radius does not change or restart the active game task");
                const string actualRevision="改成离我近的";
                var activeRevision=Revision(actualRevision,"改成");
                activeRevision["relative_to"]="here";
                Send(actualRevision,"interpret_goal",activeRevision,PlayerMeaning(actualRevision, "revise", new[]
                {
                    ("fish_at", new (string Key, object Value)[] { ("relative_to", "here") })
                }),null,StartGoal());
                Require(toolReplies?.Count==2 && toolReplies.All(result=>!result.IsError) && View().TaskId!=beforeRevision &&
                    View().State=="accepted","an affirmative change can replace the still-active commission");
                Guid stopped=View().TaskId;
                Call(host,"StopTask",profile.OwnerId,profile.Id,stopped);
                Send(actualRevision,"interpret_goal",activeRevision,null,null,StartGoal());
                Require(toolReplies?.Count==2 && toolReplies.All(result=>result.IsError) && View().TaskId==stopped && View().State=="cancelled",
                    "an otherwise valid revision cannot restart a stopped task");
                Send("刚才那件事怎么样了？","interpret_goal",new Dictionary<string,object>{["intent"]="status"});
                Require(toolReply?.Output.Contains("已停止")==true && View().TaskId==stopped,
                    "status can still read the stopped task without renewing its authority");
                Console.WriteLine("PASS constrained named-site admission and active revision, with stopped task remaining read-only.");
                Plan("到这里。",PlayerMeaning("到这里。","move_to",("destination","here")),()=>Put(human,93),Node("move_to",("destination","here")));
                Require(View()?.State=="accepted" && Follow()==0 && Profile().Behavior.Follow,"accepted travel immediately masks saved Follow on: "+Receipts());
                Require(Finish(300).State=="succeeded" && Follow()==1 && Math.Abs(body.Bottom.X-(68*16+8))<24,
                    "native travel arrived at the original location before saved Follow on resumes: "+Snapshot()+" · "+body.Bottom);

                Preference(false,false);
                Put(body,58); Put(human,68);
                Plan("到这里。",PlayerMeaning("到这里。","move_to",("destination","here")),()=>Put(human,93),Node("move_to",("destination","here")));
                Require(Finish(300).State=="succeeded" && Follow()==0 && !Profile().Behavior.Follow,"saved Follow off is restored: "+Snapshot());
                var held=body.Bottom;
                for(int i=0;i<25;i++) tick();
                Require(Vector2.DistanceSquared(held,body.Bottom)<24*24,"restored standby stays near actual task finish");

                Put(body,58); Put(human,68);
                const string arriveThenReturn = "到这里，完成后回来跟我。";
                var arriveThenReturnMeaning = PlayerMeaning(arriveThenReturn, "commission", new[]
                {
                    ("move_to", new (string Key, object Value)[] { ("destination", "here") }),
                    ("move_to", new (string Key, object Value)[] { ("destination", "owner") }),
                    ("follow_owner", Array.Empty<(string Key, object Value)>())
                });
                Plan(arriveThenReturn,arriveThenReturnMeaning,()=>Put(human,78),Node("move_to",("destination","here")),
                    Node("move_to",("destination","owner")),Node("follow_owner"));
                Require(Finish(460).State=="succeeded" && Math.Abs(body.Bottom.X-human.Bottom.X)<32 && Follow()==1 &&
                    !Profile().Behavior.Follow,"explicit return actually reaches the moved owner and live follow does not rewrite saved off: "+Snapshot());
                Put(body,58); Put(human,83);
                Plan("到这里。",PlayerMeaning("到这里。","move_to",("destination","here")),null,Node("move_to",("destination","here")));
                Require((bool)Call(host,"SetManualFollow",profile.OwnerId,profile.Id,false) && View().State=="cancelled" && Follow()==0,
                    "manual follow owns the setting again even if old stored off is the same value");
                Console.WriteLine("PASS original movement reaches send-time point, restores both saved Follow values, returns to moved owner and yields to manual control.");

                Put(body,58); Put(human,58);
                NativeToolsChecks.Tile(61,54,TileID.Copper);
                body.inventory[36]=new Item(ItemID.CobaltDrill);
                var identity=new CompanionTaskIdentity(profile.OwnerId,profile.Id,(long)Get(host,"session"),(long)Get(actor,"Generation"),Profile().DataEpoch);
                var observed=(CompanionTaskOutcome)Call(host,"TryGetTaskObservation",identity,"observe_tiles",
                    new Dictionary<string,object>{["radius"]=4,["tile_type"]=(int)TileID.Copper},Call(host,"CaptureTaskSendAnchor",human));
                Require(observed.Value!=null,"actual query witnessed the single copper tile for the drill");
                Plan("用钴钻头挖掉这块铜矿。",PlayerMeaning("用钴钻头挖掉这块铜矿。","world_use",("action","mine"),("item_type",(int)ItemID.CobaltDrill)),null,Node("world_use",("action","mine"),("target",observed.Value),("item_type",(int)ItemID.CobaltDrill)));
                Require(Finish(350).State=="succeeded" && !Main.tile[61,54].active(),
                    "original channel tool breaks the intended observed tile: "+Snapshot()+" · "+body.Bottom);
                Console.WriteLine("PASS original Cobalt Drill channels through normal task and actually breaks the witnessed tile.");

                Put(body,58); Put(human,58);
                string slush = Lang.GetItemNameValue(ItemID.SlushBlock);
                NativeToolsChecks.Tile(58,55,TileID.Slush);
                NativeToolsChecks.Tile(59,55,TileID.Slush);
                NativeToolsChecks.Tile(59,56,TileID.Slush);
                NativeToolsChecks.Tile(61,55,TileID.Slush);
                var clearFootprint = Node("mine_area", ("destination","companion"), ("mode","break"), ("extent","all"),
                    ("tile_type",(int)TileID.Slush), ("material_evidence",slush), ("scope_evidence","站立点下面"),
                    ("effect_evidence","清干净"));
                Guid beforeSlush = View().TaskId;
                Plan("怎么把站立点下面的" + slush + "清干净？", null, null, clearFootprint);
                Require(toolReply?.IsError == true && View().TaskId == beforeSlush && Main.tile[58,55].active(),
                    "a question containing the same typed material and location does not authorize terrain edits");
                var ungrounded = ((Dictionary<string,object>)clearFootprint["arguments"]).ToDictionary(row => row.Key, row => row.Value);
                ungrounded["effect_evidence"] = "待命";
                string factAndWait = "站立点下面有" + slush + "，原地待命。";
                Send(factAndWait, "start_local_task", new Dictionary<string,object> { ["operation"] = "mine_area", ["arguments"] = ungrounded }, PlayerMeaning(factAndWait,"stand_by"));
                Require(toolReply?.IsError == true && View().TaskId == beforeSlush,
                    "a slush observation with a separate standby directive cannot authorize break/all");
                ungrounded.Remove("effect_evidence");
                var speculativeMine = new Dictionary<string,object> { ["operation"] = "mine_area", ["arguments"] = ungrounded };
                Send(factAndWait, "interpret_goal", new Dictionary<string,object>
                {
                    ["intent"] = "plan", ["subject"] = "破格",
                    ["requirements"] = new object[] { new Dictionary<string,object> { ["id"] = "清理", ["steps"] = new[] { speculativeMine } } }
                }, PlayerMeaning(factAndWait, "stand_by"));
                Require(toolReply?.IsError == true && View().TaskId == beforeSlush,
                    "plan registration cannot turn a reported slush tile into an authorized effect");
                Plan("站立点下面的" + slush + "别清干净，先原地待命。", PlayerMeaning("先原地待命。","stand_by"), null, clearFootprint);
                Require(toolReply?.IsError == true && View().TaskId == beforeSlush && Main.tile[58,55].active(),
                    "an explicit negative containing the whole action is still a veto");
                var wrongObject = ((Dictionary<string,object>)clearFootprint["arguments"]).ToDictionary(row => row.Key, row => row.Value);
                wrongObject["effect_evidence"] = "全部挖";
                string referenceOnly = "把站立点下面的" + slush + "旁边的石块全部挖掉。";
                Send(referenceOnly, "start_local_task", new Dictionary<string,object> { ["operation"] = "mine_area", ["arguments"] = wrongObject }, PlayerMeaning(referenceOnly, "mine_area", ("tile_type", (int)TileID.Stone)));
                Require(toolReply?.IsError == true && View().TaskId == beforeSlush && Main.tile[58,55].active(),
                    "an admitted action on stone cannot be applied to nearby Slush used only as a landmark");
                Plan(referenceOnly, PlayerMeaning(referenceOnly, "mine_area", ("tile_type", (int)TileID.Stone)), null, Node("mine_area", wrongObject.Select(pair => (pair.Key, pair.Value)).ToArray()));
                Require(toolReply?.IsError == true && View().TaskId == beforeSlush && Main.tile[58,55].active(),
                    "plan registration cannot substitute the landmark material for the direct object either");
                Plan("请将站立点下面的" + slush + "清干净。", PlayerMeaning("请将站立点下面的" + slush + "清干净。", "mine_area", ("tile_type", (int)TileID.Slush), ("extent", "all")), () => Put(body,61), clearFootprint);
                Require(toolReply?.IsError == false, "grounded action admits the original footprint before settling: " + Receipts());
                tick();
                WorldGen.KillTile(58,56,noItem:true);
                WorldGen.SquareTileFrame(58,55);
                var fall = Main.projectile.FirstOrDefault(projectile => projectile.active && projectile.type == ProjectileID.SlushBall &&
                    projectile.Center.ToTileCoordinates().X == 58);
                Require(fall != null && !Main.tile[58,55].active(), "original tile framing released authorized slush as a native projectile");
                bool settledSlush = false;
                for (int wait = 0; wait < 520 && View().IsActive; wait++)
                {
                    tick();
                    settledSlush |= Main.tile[58,56].active() && Main.tile[58,56].type == TileID.Slush;
                }
                Require(settledSlush && !fall.active && View().State == "succeeded" &&
                    !Main.tile[58,55].active() && !Main.tile[58,56].active() && !Main.tile[59,55].active() && !Main.tile[59,56].active() &&
                    Main.tile[61,55].active() && Main.tile[61,55].type == TileID.Slush &&
                    View().Attempts.Single().Completed == 3,
                    "native settled slush stays authorized only in the frozen footprint and counts only after real break: " +
                    Snapshot() + " / " + Receipts());
                NativeToolsChecks.Tile(58,55,TileID.Stone);
                NativeToolsChecks.Tile(58,56,TileID.Stone);
                NativeToolsChecks.Tile(59,55,TileID.Stone);
                NativeToolsChecks.Tile(59,56,TileID.Stone);
                NativeToolsChecks.Tile(61,55,TileID.Stone);

                Put(body,58);
                NativeToolsChecks.Tile(58,55,TileID.Slush);
                var directFootprint = ((Dictionary<string,object>)clearFootprint["arguments"]).ToDictionary(row => row.Key, row => row.Value);
                directFootprint["effect_evidence"] = "挖干净";
                Send("请在站立点下面挖干净" + slush + "。", "start_local_task", new Dictionary<string,object>
                    { ["operation"] = "mine_area", ["arguments"] = directFootprint }, PlayerMeaning("请在站立点下面挖干净" + slush + "。", "mine_area", ("tile_type", (int)TileID.Slush), ("extent", "all")), () => Put(body,60));
                Require(toolReply?.IsError == false, "the same footprint may receive primary world evidence");
                tick();
                var projectileKey = new ProjectileKey(255, 798, 7);
                var dimensions = new Projectile();
                dimensions.SetDefaults(ProjectileID.SlushBall);
                Vector2 initialCenter = new Vector2(58 * 16 + 8,55 * 16 + 8);
                var oldSections = Main.sectionManager;
                int oldNet = Main.netMode;
                try
                {
                    Main.sectionManager = new WorldSections(2, 2);
                    Main.sectionManager.SetSectionLoaded(0, 0);
                    Main.netMode = 1;
                    var decoder = new MessageBuffer { whoAmI = 256 };
                    void Read(byte kind, Action<BinaryWriter> packet)
                    {
                        using (var wire = new MemoryStream())
                        using (var writer = new BinaryWriter(wire))
                        {
                            writer.Write(kind);
                            packet(writer);
                            writer.Flush();
                            byte[] data = wire.ToArray();
                            Buffer.BlockCopy(data, 0, decoder.readBuffer, 0, data.Length);
                            decoder.ResetReader();
                            decoder.GetData(0, data.Length, out _);
                        }
                    }
                    void TileMessage(byte action, short y, short type) => Read(MessageID.TileManipulation, wire =>
                    { wire.Write(action); wire.Write((short)58); wire.Write(y); wire.Write(type); wire.Write((byte)0); });
                    void ProjectileFrame(Vector2 center, float velocityY) => Read(MessageID.SyncProjectile, wire =>
                    {
                        wire.Write((int)projectileKey);
                        wire.Write(center.X - dimensions.width / 2f);
                        wire.Write(center.Y - dimensions.height / 2f);
                        wire.Write(0f); wire.Write(velocityY); wire.Write((short)ProjectileID.SlushBall); wire.Write((byte)0);
                    });

                    // WorldGen spawns and publishes the first 27 before
                    // changing vertical velocity or broadcasting the cleared cell.
                    ProjectileFrame(initialCenter, 2.5f);
                    Require(projectileKey.TryGetActive(out var original) && original.velocity.Y == 2.5f,
                        "primary native decoder accepts the actual server birth shape");
                    Read(MessageID.AreaTileChange, wire =>
                    {
                        wire.Write((short)58); wire.Write((short)55);
                        wire.Write((byte)1); wire.Write((byte)1); wire.Write((byte)0);
                        // The server's one-cell square carries the emptied tile's three flag bytes.
                        wire.Write((byte)0); wire.Write((byte)0); wire.Write((byte)0);
                    });
                    ProjectileFrame(initialCenter + new Vector2(0, 2), 0.5f);
                    Main.tile[58,56].ClearEverything();
                    TileMessage(1,56,(short)TileID.Slush);
                    Read(MessageID.KillProjectile, wire =>
                    {
                        wire.Write((int)projectileKey);
                        wire.Write(initialCenter.X - dimensions.width / 2f);
                        wire.Write(56 * 16 + 8 - dimensions.height / 2f);
                    });
                    Require(!Main.tile[58,55].active() && Main.tile[58,56].active() &&
                        Main.tile[58,56].type == TileID.Slush && !projectileKey.TryGetActive(out _),
                        "original primary terrain and terminal packets establish the settled tile and retired key");
                }
                finally { Main.netMode = oldNet; Main.sectionManager = oldSections; }
                Require(Finish(460).State == "succeeded" && !Main.tile[58,56].active() && View().Attempts.Single().Completed == 1,
                    "the authorized original guest evidence reaches the same excavation task without expanding the footprint: " + Snapshot());
                VerifyGuestMiningProduct(host, actor);
                NativeToolsChecks.Tile(58,55,TileID.Stone);
                NativeToolsChecks.Tile(58,56,TileID.Stone);
                Console.WriteLine("PASS original primary guest decode retains the server's 27 birth, cleared source, 17 placement and same-key 29 retirement.");

                Put(body,58);
                NativeToolsChecks.Tile(59,55,TileID.Slush);
                var hold = Node("stand_by");
                var stages = new object[]
                {
                    new Dictionary<string,object> { ["id"] = "稍等", ["steps"] = new object[] { hold } },
                    new Dictionary<string,object> { ["id"] = "清理", ["steps"] = new object[] { clearFootprint } }
                };
                var ground = new LlmToolCall("stage-goal", "interpret_goal", "{}", new Dictionary<string,object>
                { ["intent"] = "plan", ["subject"] = "等候和清理", ["requirements"] = stages });
                LlmToolCall Submit(string id, IReadOnlyDictionary<string,object> step) =>
                    new LlmToolCall(id, "start_local_task", "{}", new Dictionary<string,object> { ["steps"] = new object[] { step } });
                IReadOnlyDictionary<string,object> ChooseMiningMethod(int? radius)
                {
                    var fields = ((Dictionary<string,object>)clearFootprint["arguments"]).ToDictionary(row => row.Key, row => row.Value);
                    fields["item_type"] = (int)ItemID.CobaltDrill;
                    if (radius.HasValue) fields["radius"] = radius.Value;
                    return new Dictionary<string,object> { ["operation"] = "mine_area", ["arguments"] = fields };
                }
                LlmToolResult[] backgroundReceipts = null;
                fixture.Remote.Reply = request =>
                {
                    if (request.Messages.Last().Kind != LlmMessageKind.ToolResults)
                        return Task.FromResult(new LlmTurn("", request.PlayerText != null ? new[] { ground, Submit("hold", hold) } :
                            new[] { Submit("would-expand", ChooseMiningMethod(9)), Submit("same-footprint-drill", ChooseMiningMethod(null)) }, "{}"));
                    if (request.PlayerText == null) backgroundReceipts = request.Messages.Last().Results.ToArray();
                    return Task.FromResult(new LlmTurn("已查看游戏回执。", Array.Empty<LlmToolCall>(), "{}"));
                };
                var stagedArgs = new object[] { profile.OwnerId, profile.Id, "先原地等一下，再把站立点下面的" + slush + "清干净。", null };
                fixture.Remote.FixturePlayerText = (string)stagedArgs[2];
                fixture.Remote.FixtureMeaning = NativeCompanionChatChecks.SemanticGrant((string)stagedArgs[2], "stand_by", "mine_area");
                Require((bool)Call(host, "SendChat", stagedArgs), "admit an ordered local whole-area goal");
                Pump(() => !(bool)Get(Chat(), "IsRunning"));
                var firstStage = View();
                NativeQuickItemChecks.Until(() =>
                {
                    tick();
                    return backgroundReceipts != null && !View().IsActive && View().TaskId != firstStage.TaskId;
                });
                Require(backgroundReceipts[0].IsError && !backgroundReceipts[1].IsError && View().GoalId == firstStage.GoalId &&
                    View().State == "succeeded" && !Main.tile[59,55].active() && View().Attempts.Single().Completed == 1,
                    "a later stage can switch to a real native drill but cannot expand the authorized footprint: " + Snapshot());
                NativeToolsChecks.Tile(59,55,TileID.Stone);
                Console.WriteLine("PASS anchored full slush with native layered breaks, out-of-scope protection and same-effect staged drill substitution.");

                Put(body,58); Put(human,58);
                body.inventory[38]=new Item(ItemID.StoneBlock){stack=2};
                int Stones()=>body.inventory.Where(item=>item?.type==ItemID.StoneBlock).Sum(item=>item.stack);
                int priorStones=Stones();
                var markerA=new MarkerRecord(Guid.NewGuid().ToString("N"),60,54,8,"放置地点甲");
                var markerB=new MarkerRecord(Guid.NewGuid().ToString("N"),61,54,8,"放置地点乙");
                var priorMarkers=Get(host,"TaskMarkers");
                var priorSelection=Get(host,"TaskSelectedMarker");
                var chosen=markerA;
                try
                {
                    var aliases=host.GetType().Assembly.GetType("JueMingR.TerrariaHost.ItemBrowser.NativeItemAliases",true);
                    var pendingName=aliases.GetMethod("IsPending",BindingFlags.Static|BindingFlags.NonPublic);
                    NativeQuickItemChecks.Until(()=>!(bool)pendingName.Invoke(null,new object[]{"石块"}));
                    Set(host,"TaskMarkers",(Func<IReadOnlyList<MarkerRecord>>)(()=>new[]{markerA,markerB}));
                    Set(host,"TaskSelectedMarker",(Func<string>)(()=>chosen.Id));
                    string TileAt(int x)
                    {
                        var known=(CompanionTaskOutcome)Call(host,"TryGetTaskObservation",identity,"observe_tiles",new Dictionary<string,object>
                        { ["radius"]=4,["empty"]=true,["offset"]=3*9+x-58+4 },Call(host,"CaptureTaskSendAnchor",human));
                        string row=known.Detail.Split('；').First(entry=>entry.StartsWith("("+x+",54)",StringComparison.Ordinal));
                        return row.Substring(row.LastIndexOf("· ",StringComparison.Ordinal)+2).Split(' ')[0];
                    }
                    var beforePlacement=View().TaskId;
                    Plan("在指定位置放一块石块。",PlayerMeaning("在指定位置放一块石块。","world_use",("action","place_tile"),("item_type",(int)ItemID.StoneBlock)),()=>chosen=markerB,
                        Node("world_use",("action","place_tile"),("target",TileAt(61)),("item_type",(int)ItemID.StoneBlock)));
                    Require(View().TaskId==beforePlacement && toolReply?.IsError==true && toolReply.Output.Contains("指定位置") &&
                        !Main.tile[61,54].active() && Stones()==priorStones,
                        "a valid observed tile at the newer marker cannot replace the player's send-time target: "+Receipts());
                    chosen=markerA;
                    Plan("在指定位置放一块石块。",PlayerMeaning("在指定位置放一块石块。","world_use",("action","place_tile"),("item_type",(int)ItemID.StoneBlock)),()=>chosen=markerB,
                        Node("world_use",("action","place_tile"),("target",TileAt(60)),("item_type",(int)ItemID.StoneBlock)));
                    Require(View().State=="accepted" && Finish(350).State=="succeeded" && Main.tile[60,54].active() &&
                        Main.tile[60,54].type==TileID.Stone && !Main.tile[61,54].active() && Stones()==priorStones-1,
                        "normal exact placement text consumes one real stone only at the send-time marker: "+Snapshot()+" · "+Receipts()+
                        " · tool="+toolReply?.Output+" · tiles="+Main.tile[60,54].active()+"/"+Main.tile[61,54].active()+" · stones="+Stones()+"/"+priorStones);
                }
                finally
                {
                    Set(host,"TaskMarkers",priorMarkers);
                    Set(host,"TaskSelectedMarker",priorSelection);
                    // The next fixture needs its original open projectile path.
                    Main.tile[60,54]=new Tile();
                }
                Console.WriteLine("PASS original chat placement stays bound to the send-time marker and debits one item once.");

                Preference(false,true);
                Call(host,"RestartChatContext",profile.OwnerId,profile.Id);
                var other=((IReadOnlyList<CompanionProfile>)Get(archive,"Profiles")).First(candidate=>candidate.Id!=profile.Id);
                Send("以后关掉你的自动攻击", "set_companion_setting",new Dictionary<string,object>{["setting"]="自动攻击",["value"]=0},PlayerMeaning("以后关掉你的自动攻击","set_companion_setting"));
                NativeQuickItemChecks.Until(()=>{ tick(); return (bool)Call(archive,"IsSaved",profile.Id) && Receipts().Contains("设置已写入队友档案"); });
                NativeQuickItemChecks.Until(()=>{ tick(); return (bool)Call(archive,"IsSaved",other.Id); });
                var manager=Get(archive,"manager");
                var fileArchive=Get(manager,"archive");
                string archiveRoot=(string)Get(fileArchive,"root");
                // The probe has an isolated user folder per run. Keep the
                // secondary snapshot path short for the native .NET Framework.
                string readback=Path.Combine(Terraria.Program.SavePath,"rb");
                string copyRoot=Path.Combine(readback,"JueMingRData","companions");
                string ownerPath=Path.Combine("characters",profile.OwnerId.ToString("N"));
                Directory.CreateDirectory(Path.Combine(copyRoot,"owners"));
                Directory.CreateDirectory(Path.Combine(copyRoot,ownerPath));
                foreach(string source in Directory.GetFiles(Path.Combine(archiveRoot,"owners"),"*.bin"))
                    File.Copy(source,Path.Combine(copyRoot,"owners",Path.GetFileName(source)));
                foreach(Guid id in new[]{profile.Id,other.Id})
                {
                    string relative=Path.Combine(ownerPath,id.ToString("N")+".bin");
                    File.Copy(Path.Combine(archiveRoot,relative),Path.Combine(copyRoot,relative));
                }
                using (var reader=new FileCompanionArchive(readback))
                {
                    var reload=reader.LoadOwner((string)Get(manager,"ownerKey"));
                    Require(!reload.Profiles.Single(value=>value.Id==profile.Id).Behavior.AttackEnabled && !Profile().Behavior.AttackEnabled &&
                        reload.Profiles.Single(value=>value.Id==other.Id).Behavior.AttackEnabled==other.Behavior.AttackEnabled &&
                        !reload.Profiles.Single(value=>value.Id==profile.Id).Behavior.Follow,
                        "fresh real archive preserves auto attack off and the other actor and unrelated Follow settings");
                }
                Console.WriteLine("PASS raw persistent automatic-attack directive updates the real saved actor only, read by a fresh archive.");

                for(int i=0;i<50;i++) body.inventory[i]=new Item();
                // The CPU base fixture has no NPC death presentation state.
                // Native kill, drops, damage, and Bestiary registration still run.
                PrepareAreaCombatDrops();
                body.inventory[0]=new Item(ItemID.Flymeal);
                body.inventory[49]=new Item(4767); // Vanilla Guide to Critter Companionship is a carried item.
                Put(body,58); Put(human,58);
                tick();
                Require(body.dontHurtCritters,"actual accessory grants native critter protection");
                var enemy=Npc(0,NPCID.BlueSlime,59);
                var friendly=Npc(1,NPCID.Guide,60);
                var protectedCritter=Npc(2,NPCID.Bunny,62);
                var outside=Npc(3,NPCID.BlueSlime,110);
                AppDomain.CurrentDomain.FirstChanceException+=traceCombat;
                Call(host,"RestartChatContext",profile.OwnerId,profile.Id);
                var previousTask=View().TaskId;
                Plan("那你把我附近半径50格的怪杀了，包括友好生物",PlayerMeaning("那你把我附近半径50格的怪杀了，包括友好生物","clear_area",("radius",50),("include_friendly",true)),null,Node("clear_area",("radius",51),("include_friendly",true)));
                Require(View().TaskId==previousTask && toolReply?.IsError==true && toolReply.Output.Contains("此次请求未提交"),
                    "model cannot expand the raw 50-tile authorization");
                Plan("那你把我附近半径50格的怪杀了，包括友好生物",PlayerMeaning("那你把我附近半径50格的怪杀了，包括友好生物","clear_area",("radius",50),("include_friendly",true)),()=>Put(human,109),Node("clear_area",("radius",50),("include_friendly",true)));
                Require(View()?.State=="accepted","exact screenshot command accepts one area task: "+Receipts());
                var cleared=Finish(1050);
                Require(cleared.State=="succeeded" && cleared.Attempts.Last().Completed==2 && enemy.life<=0 && friendly.life<=0 &&
                    protectedCritter.life==1 && outside.life==1 && cleared.Attempts.Last().Detail.Contains("原版保护或无合法武器 1"),
                    "actual bounded circle kills old-anchor enemy and native Flymeal-eligible friendly only: "+Snapshot()+" · "+body.Bottom+
                    " life="+enemy.life+","+friendly.life+","+protectedCritter.life+","+outside.life+
                    " · body fault="+GetOptional(actor,"TerminalFailure")+" · native fault="+nativeCombatFault);
                for(int i=0;i<90 && (body.itemAnimation>0 || !body.releaseUseItem);i++) tick();
                Require(body.itemAnimation==0 && body.releaseUseItem && GetOptional(actor,"TaskCombat")==null,
                    "accepted vanilla swing has settled without a follow-up attack");
                var late=Npc(4,NPCID.BlueSlime,60);
                for(int i=0;i<35;i++) tick();
                Require(late.life==1,"finished clear does not continue hunting later arrivals");
                Plan("守住我周围 50 格",PlayerMeaning("守住我周围 50 格","guard",("destination","owner"),("leash_tiles",50)),null,Node("guard",("destination","owner"),("leash_tiles",50)));
                var guardResult=Finish(120);
                var guard=GetOptional(actor,"TaskCombat");
                Require(guardResult.State=="succeeded" && guard!=null && (bool)Get(guard,"GuardOwner") && (float)Get(guard,"Radius")==800f,
                    "guard installs a distinct continuing owner-centered activity with the requested range: "+Snapshot());
                Send("停止任务。","stop_task",new Dictionary<string,object>(),PlayerMeaning("停止任务。","stop_task"));
                Require(View().State=="cancelled" && GetOptional(actor,"TaskCombat")==null,"explicit stop retires continuing guard");
                Console.WriteLine("PASS real radius-50 screenshot command, native hostile and friendly defeats, protected and outside spared, later arrival and guard stop.");

                for(int i=0;i<5;i++) Main.npc[i]=new NPC();
                body.inventory[0]=new Item();
                int eggSlot=Enumerable.Range(0,10).First(slot=>(bool)Call(host,"AttackSourceAvailable",actor,slot));
                body.inventory[eggSlot]=new Item(ItemID.RottenEgg){stack=6};
                Put(body,58); Put(human,58);
                var eggTarget=Npc(0,NPCID.Merchant,61);
                var eggProtected=Npc(1,NPCID.Bunny,63);
                Require((bool)Call(host,"HasFriendlyAreaWeapon",actor,eggTarget),"a real available Rotten Egg source and native Merchant target are eligible");
                Plan("那你把我附近半径50格的怪杀了，包括友好生物",PlayerMeaning("那你把我附近半径50格的怪杀了，包括友好生物","clear_area",("radius",50),("include_friendly",true)),null,Node("clear_area",("radius",50),("include_friendly",true)));
                Require(Finish(680).State=="succeeded" && eggTarget.life<=0 && eggProtected.life==1 && body.inventory[eggSlot].stack<6,
                    "native Rotten Egg projectile actually damages allowed friendly only and consumes a real item: "+Snapshot()+" · items="+body.inventory[eggSlot].stack);
                Console.WriteLine("PASS actual Rotten Egg projectile and resource debit, original protected critter remains unharmed.");
            }
            finally
            {
                AppDomain.CurrentDomain.FirstChanceException-=traceCombat;
                Call(host,"StopTask",profile.OwnerId,profile.Id,null);
                Call(host,"SetBehavior",profile.Id,preferences);
                fixture.Restore();
                Main.npc=previousNpcs;
                Array.Copy(previousGore,Main.gore,previousGore.Length);
                Main.BestiaryTracker=previousBestiary;
                Main.BestiaryDB=previousBestiaryDatabase;
                Main.ItemDropsDB=previousDropDatabase;
                Main.ItemDropSolver=previousDropSolver;
                Main.tile=previousTiles;
                Array.Copy(previousBag,body.inventory,previousBag.Length);
                human.Bottom=previousHuman;
                body.Bottom=previousBody;
                body.velocity=Vector2.Zero;
                Call(Get(actor,"Behavior"),"PositionChanged",body);
            }
        }

        private static void VerifyGuestMiningProduct(object host, object actor)
        {
            const short existingSlot = 380, birthSlot = 381, privateSlot = 382;
            int oldNet = Main.netMode;
            var personal = (Dictionary<int, WorldItem>)Get(actor, "PersonalItems");
            var oldExisting = Main.item[existingSlot];
            var oldBirth = Main.item[birthSlot];
            var oldHand = GetOptional(actor, "TaskWorldHand");
            personal.TryGetValue(privateSlot, out var oldPrivate);
            var hand = Activator.CreateInstance(host.GetType().GetNestedType("TaskWorldHand", BindingFlags.NonPublic), true);
            var center = new Vector2(58 * 16 + 8, 55 * 16 + 8);
            var dimensions = new WorldItem(new Item(ItemID.CobaltOre));
            var primary = new MessageBuffer { whoAmI = 256 };
            try
            {
                Main.netMode = 1;
                Main.item[existingSlot] = new WorldItem { whoAmI = existingSlot };
                Main.item[birthSlot] = new WorldItem { whoAmI = birthSlot };
                personal.Remove(privateSlot);
                ReadPrimary(ItemFrame(MessageID.SyncItem, existingSlot));
                Set(hand, "Operation", "mine");
                Set(hand, "Point", new Point(58, 55));
                Set(hand, "ProductType", (int)ItemID.CobaltOre);
                Set(hand, "SentToWorld", true);
                Set(actor, "TaskWorldHand", hand);
                // Decode sync of the pre-existing ore, then a birth in a new
                // slot at the same exact tile center. Only the latter qualifies.
                ReadPrimary(ItemFrame(MessageID.SyncItem, existingSlot));
                Require(Main.item[existingSlot].active && GetOptional(hand, "ProductDrop") == null,
                    "updating a previous guest ore at the source tile does not create a mining receipt");
                ReadPrimary(ItemFrame(MessageID.SyncItem, birthSlot));
                Require(Main.item[birthSlot].active && ReferenceEquals(Main.item[birthSlot], GetOptional(hand, "ProductDrop")),
                    "a newly decoded server item at the source tile becomes the exact guest pickup witness");
                Call(host, "DecodePersonalItem", actor, ItemFrame(MessageID.SpawnInstancedItem, privateSlot));
                Require(personal[privateSlot].active && (bool)Get(hand, "ProductAmbiguous"),
                    "a competing personal drop is native evidence of ambiguity, not a new collection grant");
                Console.WriteLine("PASS primary 21 and personal 90 bind true new mining items and reject a pre-existing or competing object.");
            }
            finally
            {
                Set(actor, "TaskWorldHand", oldHand);
                Main.item[existingSlot] = oldExisting;
                Main.item[birthSlot] = oldBirth;
                if (oldPrivate == null) personal.Remove(privateSlot);
                else personal[privateSlot] = oldPrivate;
                Main.netMode = oldNet;
            }

            byte[] ItemFrame(byte type, short slot)
            {
                using (var channel = new MemoryStream())
                using (var wire = new BinaryWriter(channel))
                {
                    wire.Write(type); wire.Write(slot);
                    wire.Write(center.X - dimensions.width / 2f); wire.Write(center.Y - dimensions.height / 2f);
                    wire.Write(-1f); wire.Write(-2f); wire.Write((short)1); wire.Write((byte)0); wire.Write((byte)0);
                    wire.Write((short)ItemID.CobaltOre);
                    wire.Flush();
                    return channel.ToArray();
                }
            }

            void ReadPrimary(byte[] packet)
            {
                Buffer.BlockCopy(packet, 0, primary.readBuffer, 0, packet.Length);
                primary.ResetReader();
                primary.GetData(0, packet.Length, out _);
            }
        }
    }
}
