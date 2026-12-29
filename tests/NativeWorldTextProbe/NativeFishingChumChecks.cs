using System;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using JueMingR.Features.Fishing;
using static NativeWorldTextProbe.NativeInformationChecks;
using static NativeWorldTextProbe.NativeFishingChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeFishingChumChecks
    {
        private const BindingFlags Flags = BindingFlags.Static | BindingFlags.NonPublic;

        internal static void Run(object context, object host, object tools, object input)
        {
            RunStack(context,host,tools,input,1);
            RunStack(context,host,tools,input,2);
        }

        private static void RunStack(object context,object host,object tools,object input,int startStack)
        {
            var type = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Fishing.FishingChum", true);
            var helper = Main.instance.ChumBucketProjectileHelper;
            var original = Main.rand;
            bool originalInventory=Main.playerInventory;
            try
            {
                Main.rand = new Terraria.Utilities.UnifiedRandom(537);
                for (int i=0;i<Main.gore.Length;i++) if (Main.gore[i]==null) Main.gore[i]=new Gore();
                Save(host, new FishingOptions());
                var p = NativeToolExecutionChecks.Reset(context, tools, input, ItemID.WoodFishingPole, 0, 0);
                Main.playerInventory=false;
                foreach (var armor in p.armor) armor.TurnToAir();
                p.armor[3].SetDefaults(ItemID.HighTestFishingLine);
                p.inventory[54].SetDefaults(ItemID.Worm);
                p.inventory[54].stack = 100;
                p.inventory[15].SetDefaults(ItemID.ChumBucket);
                p.inventory[15].stack=startStack;
                for (int x = 44; x < 74; x++)
                for (int y = 42; y < 61; y++)
                {
                    Main.tile[x,y].ClearEverything();
                    if (y >= 44 && y < 60) Main.tile[x,y].liquid = 255;
                    if (y == 60) NativeToolsChecks.Tile(x,y,1);
                }
                var target = new Point(53,44);
                var plan = type.GetMethod("TryPlan", Flags);
                Func<bool> available = () => (bool)plan.Invoke(null, new object[]{p,15,target,Vector2.Zero});
                Require(available(), "a bucket can reach the near shore of a pond even if the actual bobber is further away");
                for (int y = 12; y < 43; y++) NativeToolsChecks.Tile(43,y,1);
                Require(!available(), "a blocked throwing arc cannot authorize a bucket");
                for (int y = 12; y < 43; y++) Main.tile[43,y].ClearEverything();
                var known = Main.tile[60,50];
                Main.tile[60,50] = null;
                try { Require(!available(), "unknown column does not become a dry boundary"); }
                finally { Main.tile[60,50] = known; }
                helper.AddChumLocation(new Vector2(66*16,49*16));
                helper.OnPreUpdateAllProjectiles();
                Require(!available(), "an effect in another wet column of this pond prevents a second throw");
                helper.OnPreUpdateAllProjectiles();
                Require(available(), "native absence after expiry allows planning again");
                var world=Main.ActiveWorldFileData;
                int selected=p.selectedItem;
                var partner=new Player {position=p.position};
                partner.inventory[15]=new Item(ItemID.ChumBucket);
                partner.selectedItemState.Select(15);
                p.selectedItemState.Select(15);
                p.selectedItemState.Update();
                Require(p.selectedItem==15 && partner.selectedItem==15,"both players actually selected their bucket");
                bool Commit(Player owner)=>(bool)type.GetMethod("TryCommit",Flags).Invoke(null,new object[]{owner,15,target,Vector2.Zero});
                try
                {
                    Require(Commit(p) && !Commit(partner),"one shared flight occupies an otherwise empty pond");
                    Call(host,"OnSessionEnded");
                    Call(host,"OnSessionStarted");
                    Require(!Commit(partner),"a human feature restart on the same pond cannot grant a second flight");
                    Main.ActiveWorldFileData=new Terraria.IO.WorldFileData(System.IO.Path.Combine(Terraria.Program.SavePath,"other-pond.wld"),false);
                    Require(Commit(partner) && !Commit(p) && p.inventory[15].stack==startStack && partner.inventory[15].stack==1,
                        "the same location in a different world accepts only the first actor, without debiting before ItemCheck");
                }
                finally
                {
                    Main.ActiveWorldFileData=world;
                    p.selectedItemState.Select(selected);
                    p.selectedItemState.Update();
                }
                Require(available(),"a reservation never crosses the qualifying world boundary");
                long probes = Counter(type,"Probes"), steps = Counter(type,"Steps");
                Save(host, new FishingOptions(auto:true));
                var bobber = CastToWaiting(context,input);
                var session = Get(host,"Session");
                long token = (long)Get(session,"Token");
                for (int i=0;i<60;i++) Advance(context,input);
                Require(Counter(type,"Probes")==probes && Counter(type,"Steps")==steps,
                    "disabled option does no pond or trajectory work");
                Save(host,new FishingOptions(auto:true,chum:true));
                Require(p.inventory[15].stack==startStack && !Main.projectile.Any(q=>q.active && q.type==ProjectileID.ChumBucket),
                    "enabling while the line is live spends nothing");
                // An open inventory only admits a held hotbar selection. It
                // cannot borrow slot 15, even though the original rod is legal.
                Main.playerInventory=true;
                int firstKey=(int)bobber.key;
                bobber.ai[1]=-180;bobber.localAI[1]=ItemID.Bass;bobber.localAI[2]=ItemID.Worm;
                for (int i=0;i<180;i++)
                {
                    Advance(context,input);
                    bobber=Main.projectile.FirstOrDefault(q=>q.active && q.bobber && (int)q.key!=firstKey && q.wet);
                    if (bobber!=null && Get(session,"Phase").ToString()=="Waiting" && bobber.Center.Y>=704) break;
                }
                Require(bobber!=null && (long)Get(session,"Token")==token && Main.playerInventory &&
                    p.inventory[15].stack==startStack && Counter(type,"Probes")==probes &&
                    p.inventory.Any(item=>item.type==ItemID.Bass),
                    "inventory-open catch continues without selecting a non-hotbar bucket");
                Main.playerInventory=false;
                int priorFish=p.inventory.Where(item=>item.type==ItemID.Bass).Sum(item=>item.stack);
                int oldKey = (int)bobber.key;
                bobber.ai[1]=-180;bobber.localAI[1]=ItemID.Bass;bobber.localAI[2]=ItemID.Worm;
                bool observedFlight = false, wet = false;
                bool sawNeutral=false;
                for (int i=0;i<240;i++)
                {
                    Advance(context,input);
                    var bucket = Main.projectile.SingleOrDefault(q=>q.active && q.type==ProjectileID.ChumBucket);
                    if (bucket==null)
                    {
                        sawNeutral |= p.releaseUseItem && !p.controlUseItem;
                        continue;
                    }
                    if (!observedFlight)
                    {
                        observedFlight = true;
                        Require(sawNeutral && !p.releaseUseItem && p.selectedItem==15 && p.selectedItemState.HasBufferedChange,
                            "native neutral before use; the buffered rod return does not synthesize release after use");
                        Require(p.inventory.Where(item=>item.type==ItemID.Bass).Sum(item=>item.stack)==priorFish+1 && p.inventory[15].stack==startStack-1 &&
                            !Main.projectile.Any(q=>q.active && q.bobber && (int)q.key==oldKey),
                            "real native delivery and old line retirement precede the last bucket debit");
                        p.inventory[16].SetDefaults(ItemID.ChumBucket);
                        Require(!(bool)plan.Invoke(null,new object[]{p,16,new Point(59,44),Vector2.Zero}),
                            "a second nearby cast cannot reserve the shared pond in flight");
                    }
                    wet |= bucket.wet;
                    if (wet && p.selectedItem==0 && Main.projectile.Any(q=>q.active && q.bobber && q.wet) &&
                        Get(session,"Phase").ToString()=="Waiting") break;
                }
                Require(observedFlight && wet && p.selectedItem==0 && (long)Get(session,"Token")==token &&
                    Get(session,"Phase").ToString()=="Waiting" && p.inventory[16].stack==1 &&
                    Main.projectile.Count(q=>q.active && q.bobber && q.owner==p.whoAmI && q.wet)==1,
                    "one native throw wets, restores rod and casts once in the same session. "+Get(session,"Phase")+
                    " observed="+observedFlight+" wet="+wet+" session="+Get(session,"Token")+" original="+token+" next="+p.inventory[16].stack);
                Require(Counter(type,"Probes")-probes==3 && Counter(type,"Steps")-steps<=2*9*120,
                    "one plan and one final check plus one same-pond refusal, no per-frame arc work");
                Console.WriteLine("PASS native chum eligibility, one debit after catch, same-pond exclusion, same-session return and bounded work. Stack="+startStack);
            }
            finally
            {
                Save(host,new FishingOptions());
                type.GetMethod("Clear",Flags).Invoke(null,null);
                helper.OnPreUpdateAllProjectiles();helper.OnPreUpdateAllProjectiles();
                Main.rand = original;
                Main.playerInventory=originalInventory;
            }
        }

        private static long Counter(Type type,string name) => (long)type.GetProperty(name,Flags).GetValue(null);
        private static void Advance(object context,object input)
        {
            // The CPU fixture calls Player/Projectile.Update directly, outside
            // Main's usual swap of the previous and pending effect dictionaries.
            Main.instance.ChumBucketProjectileHelper.OnPreUpdateAllProjectiles();
            Step(context,input,new Vector2(300,640),false,1);
        }
    }
}
