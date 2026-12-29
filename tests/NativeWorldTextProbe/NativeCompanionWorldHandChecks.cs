using System;
using System.Linq;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameInput;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionWorldHandChecks
    {
        // Use the real press mapper, per-body hand and native ItemCheck. The
        // world has a stone floor at row 60. Keep human slot 58 untouched.
        internal static void Run(object context,Guid id,Player body)
        {
            var host=Get(context,"Companions");
            var input=Get(context,"Input");
            var actor=Call(host,"Owned",body);
            var gesture=host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionItemGesture");
            var human=Main.LocalPlayer;
            var mirror=human.inventory[58];
            var cursor=Main.mouseItem;
            var position=body.position;
            var screen=Main.screenPosition;
            bool open=Main.playerInventory,hover=human.mouseInterface;
            int oldX=Main.mouseX,oldY=Main.mouseY;
            var zones=HarmonyLib.AccessTools.Field(host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionZones",true),"current");
            var oldZones=zones.GetValue(null);
            try
            {
                // This isolated body has no loaded world-zone document. Give
                // it a real, empty map instead of the unavailable-world veto.
                zones.SetValue(null,HarmonyLib.AccessTools.Method(oldZones.GetType(),"Empty")
                    .Invoke(null,new object[]{Main.maxTilesX,Main.maxTilesY}));
                Main.screenPosition=Vector2.Zero;
                Main.playerInventory=true;
                human.mouseInterface=false;
                body.position=new Vector2(55*16,60*16-body.height);
                body.releaseUseItem=true;
                Step(host,input,actor,body,0,58);
                SwapForms(host,input,actor,body,id,gesture);
                WorldPermissions(host,input,actor,body,id,gesture,zones);
                body.inventory[12]=new Item(ItemID.StoneBlock){stack=9};
                Require((bool)Call(host,"ItemGesture",id,false,CompanionInventoryArea.Inventory,12,Enum.Parse(gesture,"Left")),
                    "real source enters the AI cursor before a world action");
                Step(host,input,actor,body,0,58);
                SlotPress(host,input,actor,body);
                Step(host,input,actor,body,1,58);
                var map=zones.GetValue(null);
                Require((bool)Get(map,"ForbidBuild") && !Main.tile[58,59].active() && body.inventory[12].stack==9 &&
                    ((string)Get(host,"Feedback")).Contains("禁止队友拆建"),
                    "the default world building restriction blocks even an in-range manual placement");
                Step(host,input,actor,body,0,58);
                var none=Get(map,"Visible");
                zones.SetValue(null,Call(map,"With",1L,false,none,none,default(Color)));
                Step(host,input,actor,body,1,85);
                Require(!Main.tile[85,59].active() && body.inventory[12].stack==9 &&
                    !PlayerInput.Triggers.Current.MouseLeft && !Main.mouseLeft,"out of reach does not debit or leak into human use");
                Step(host,input,actor,body,1,58);
                Require(Main.tile[58,59].active() && Main.tile[58,59].type==TileID.Stone &&
                    body.inventory[12].stack==8 && ((Item)Get(host,"CursorItem")).stack==8,
                    "moving held aim into reach places one real block and refreshes only the actual debit: " +
                    $"tile={Main.tile[58,59].active()}/{Main.tile[58,59].type}, stack={body.inventory[12].stack}/{((Item)Get(host,"CursorItem")).stack}, " +
                    $"hand={GetOptional(actor,"ManualHand")}, sel={body.selectedItem}, use={body.controlUseItem}/{body.releaseUseItem}/{body.itemAnimation}, " +
                    $"admit={Get(input,"CanStartActions")}/{Get(input,"CanRunAutomaticActions")}, reach={Call(host,"ActorTileReachReady",body)}");
                for(int i=0;i<40;i++)Step(host,input,actor,body,0,58);
                Require(body.selectedItem==0 && body.inventory[12].stack==8,"released hand returns without another placement");

                Call(host,"CancelItemGesture");
                SplitBucket(host,input,actor,body,id,gesture);
                Require((bool)Call(host,"ItemGesture",id,false,CompanionInventoryArea.Inventory,12,Enum.Parse(gesture,"Right")),
                    "one real unit reserved for drop");
                AirborneStorage(host,input,actor,body);
                Main.tile[85,59].active(true);Main.tile[85,59].type=TileID.Containers;
                Step(host,input,actor,body,2,85);
                Require(PlayerInput.Triggers.Current.MouseRight && (bool)Call(host,"OpeningHeldContainer",human),
                    "unreachable chest keeps its native right click");
                Step(host,input,actor,body,2,57);
                Require(body.inventory[12].stack==8,"leaving chest while held cannot become a drop");
                Step(host,input,actor,body,0,57);
                Step(host,input,actor,body,2,57);
                var birth=Main.item.FirstOrDefault(w=>w.active && w.type==ItemID.StoneBlock && w.stack==1 &&
                    Vector2.DistanceSquared(w.Center,body.Center)<32*32);
                Require(body.inventory[12].stack==7 && birth!=null && !(bool)Get(host,"HasItemGesture"),
                    "AI origin, native birth and one split-stack debit");
                birth?.TurnToAir();
                Step(host,input,actor,body,0,57);
                SafeBow(host,input,actor,body,id,gesture);
                DropReceipts(host,input,actor,body,id,gesture,Get(Get(context,"Shell"),"CompanionUi"));
                Require(ReferenceEquals(human,Main.LocalPlayer) && ReferenceEquals(Main.mouseItem,cursor) &&
                    ReferenceEquals(human.inventory[58],mirror) && mirror.stack==3,"native identity and real cursor untouched");
                Console.WriteLine("PASS companion native use, reach, chest priority, source debit and world drop.");
            }
            finally
            {
                NativeQuickGestureChecks.Sample(input,0);
                Call(host,"RouteHeldInput",input,true);
                Call(host,"ReleaseManualHand",actor);
                Call(host,"CancelItemGesture");
                Main.tile[58,59].ClearEverything();Main.tile[85,59].ClearEverything();
                body.inventory[12]=new Item();
                body.itemAnimation=body.itemTime=body.reuseDelay=0;body.JustDroppedAnItem=false;
                body.controlUseItem=body.controlUseTile=false;
                body.position=position;
                Main.screenPosition=screen;Main.mouseX=oldX;Main.mouseY=oldY;
                human.mouseInterface=hover;Main.playerInventory=open;
                zones.SetValue(null,oldZones);
            }
        }

        private static void DropReceipts(object host,object input,object actor,Player body,Guid id,Type gesture,object ui)
        {
            int mode=Main.netMode,state=Netplay.Connection.State;
            var socket=Netplay.Connection.Socket;
            var buffer=NetMessage.buffer[256];
            var previous=GetOptional(actor,"Connection");
            var type=host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionConnection",true);
            var tcp=(IDisposable)HarmonyLib.AccessTools.Constructor(type,new[]{typeof(string),typeof(int)})
                .Invoke(new object[]{"isolated",0});
            int drops=0;
            void Receive(byte[] frame)
            {
                if(frame[2]!=21)return;
                drops++;
                Call(Get(actor,"Connection"),"Disconnect","isolated relay failure");
                throw new InvalidOperationException("relay failed after receiving 21");
            }
            var relay=(IDisposable)HarmonyLib.AccessTools.Constructor(type,new[]{typeof(Action<byte[]>),typeof(Action)})
                .Invoke(new object[]{new Action<byte[]>(Receive),new Action(()=>{})});
            var primary=new CombatSocket();
            try
            {
                // Neither transport starts a worker or opens a real socket.
                Netplay.Connection.Socket=primary;
                NetMessage.buffer[256]=new MessageBuffer{whoAmI=256};
                Main.netMode=1;Netplay.Connection.State=10;
                int count=body.inventory[12].stack;
                Set(tcp,"outgoingBytes",4*1024*1024);
                Set(actor,"Connection",tcp);
                Require((bool)Call(host,"ItemGesture",id,false,CompanionInventoryArea.Inventory,12,Enum.Parse(gesture,"Right")),
                    "reserve a real stone against a full TCP queue");
                Step(host,input,actor,body,2,57);
                Require(body.inventory[12].stack==count && !(bool)Get(host,"HasItemGesture") &&
                    ((string)Get(host,"Feedback")).Contains("请求未发出"),"TCP rejection before enqueue retains the whole source");
                Step(host,input,actor,body,0,57);
                Set(actor,"Connection",relay);
                Require((bool)Call(host,"ItemGesture",id,false,CompanionInventoryArea.Inventory,12,Enum.Parse(gesture,"Right")),
                    "reserve again after proven rejection");
                Step(host,input,actor,body,2,57);
                Step(host,input,actor,body,2,57);
                Step(host,input,actor,body,0,57);
                Require(drops==1 && body.inventory[12].stack==count-1 && !(bool)Get(host,"HasItemGesture") &&
                    primary.Packets.All(f=>f[2]!=21) && (bool)Get(relay,"Finished"),
                    $"one ambiguous 21 commits once: drops={drops}, count={body.inventory[12].stack}, feedback={Get(host,"Feedback")}");
                // The research case left this profile's notification unread.
                // Simulate coincident storage uncertainty and let the actual
                // terminal close overwrite ordinary transient feedback.
                Call(ui,"Close");
                Call(host,"NotifyFishUnconfirmed",actor);
                Call(host,"ValidateItemGesture");
                Call(host,"FinishCompanionItemDrain",actor);
                Require((bool)Get(actor,"Closing") && (string)Get(host,"Feedback")=="isolated relay failure",
                    "the terminal connection error is still visible after draining");
                Call(ui,"ToggleCore",true);
                Call(ui,"RefreshNotice");
                var ticket=Get(ui,"fishNotice");
                string message=(string)Get(ticket,"Message");
                Require((Guid)Get(ticket,"Profile")==id && (bool)Call(ui,"CanDisplayFishNotice") &&
                    message.Contains("丢弃未确认") && message.Contains("同队共享未确认") && message.Contains("存鱼未确认"),
                    "reopening after actual close offers the named drop, research and storage warning: "+message);
                Call(host,"FishNoticeDisplayed",ticket);
                Call(ui,"Close");
                Require(Call(host,"PendingFishNotice")==null,"the merged result is retired after display");
            }
            finally
            {
                Main.netMode=mode;Netplay.Connection.State=state;
                Netplay.Connection.Socket=socket;NetMessage.buffer[256]=buffer;
                Set(actor,"Connection",previous);tcp.Dispose();relay.Dispose();
            }
        }

        private static void AirborneStorage(object host,object input,object actor,Player body)
        {
            var player=Main.LocalPlayer;
            var position=player.position;
            int smart=Main.SmartInteractProj,block=Player.BlockInteractionWithProjectiles,oldThrow=player.noThrow;
            bool prior=player.lastMouseInterface,release=Main.mouseRightRelease;
            bool interactable=Main.HasInteractableObjectThatIsNotATile,attempt=player.tileInteractAttempted,
                happened=player.tileInteractionHappened,useTile=player.releaseUseTile;
            int split=Main.stackSplit;
            try
            {
                player.position=body.position;
                player.lastMouseInterface=false;
                Player.BlockInteractionWithProjectiles=0;
                foreach(int type in new[]{(int)ProjectileID.FlyingPiggyBank,ProjectileID.ChesterPet,ProjectileID.VoidLens})
                {
                    int slot=Projectile.NewProjectile(player.GetProjectileSource_Item(player.HeldItem),
                        body.Center,Vector2.Zero,type,0,0,player.whoAmI);
                    var proj=Main.projectile[slot];
                    try
                    {
                        proj.Center=new Vector2(57*16+8,59*16+8);
                        bool viaSmart=type==ProjectileID.ChesterPet;
                        Main.SmartInteractProj=viaSmart?slot:-1;
                        Main.mouseRightRelease=true;
                        player.noThrow=0;
                        Step(host,input,actor,body,2,viaSmart?65:57);
                        Require((bool)Call(host,"OpeningHeldContainer",player) && Main.mouseRight &&
                            PlayerInput.Triggers.Current.MouseRight,"native portal keeps its opening press "+type);
                        bool vault=type==ProjectileID.VoidLens;
                        HarmonyLib.AccessTools.Method(typeof(Main),vault?"TryInteractingWithVoidLens":"TryInteractingWithMoneyTrough")
                            .Invoke(null,new object[]{proj});
                        Require(player.chest==(vault?-5:-2) && body.inventory[12].stack==8 &&
                            (bool)Get(host,"HasItemGesture"),"human opens native portal without AI dropping the held stone "+type);
                        player.chest=-1;
                        player.piggyBankProjTracker.Clear();player.voidLensChest.Clear();
                        Step(host,input,actor,body,0,57);
                    }
                    finally {proj.active=false;}
                }
            }
            finally
            {
                player.position=position;player.lastMouseInterface=prior;player.noThrow=oldThrow;
                Main.HasInteractableObjectThatIsNotATile=interactable;Main.stackSplit=split;
                player.tileInteractAttempted=attempt;player.tileInteractionHappened=happened;player.releaseUseTile=useTile;
                Main.SmartInteractProj=smart;Main.mouseRightRelease=release;Player.BlockInteractionWithProjectiles=block;
            }
        }

        private static void SwapForms(object host,object input,object actor,Player body,Guid id,Type gesture)
        {
            var original=body.inventory[13];
            int drops=Main.item.Count(i=>i.active);
            try
            {
                foreach(var forms in new[]{
                    new[]{(int)ItemID.Shellphone,ItemID.ShellphoneOcean,ItemID.ShellphoneHell},
                    new[]{(int)ItemID.VoidLens,ItemID.ClosedVoidBag,ItemID.VoidLens},
                    new[]{(int)ItemID.RubblemakerSmall,ItemID.RubblemakerMedium,ItemID.RubblemakerLarge}})
                {
                    var source=body.inventory[13]=new Item(forms[0]);
                    Require(!source.favorited && (bool)Call(host,"ItemGesture",id,false,CompanionInventoryArea.Inventory,
                        13,Enum.Parse(gesture,"Left")),"reserve an unfavorited native mode item");
                    for(int n=1;n<forms.Length;n++)
                    {
                        Step(host,input,actor,body,2,58);
                        Step(host,input,actor,body,2,58);
                        Step(host,input,actor,body,0,58);
                        Require(source.type==forms[n] && ReferenceEquals(source,body.inventory[13]) && source.stack==1 &&
                            body.selectedItem==0 && (bool)Get(host,"HasItemGesture") &&
                            ((Item)Get(host,"CursorItem")).type==forms[n] && Main.item.Count(i=>i.active)==drops,
                            $"one native swap per right press, no drop or primary use, source={forms[0]} expected={forms[n]} actual={source.type}");
                    }
                    Call(host,"CancelItemGesture");
                }
            }
            finally { body.inventory[13]=original; }
        }

        private static void WorldPermissions(object host,object input,object actor,Player body,Guid id,Type gesture,
            System.Reflection.FieldInfo zones)
        {
            var defaults=zones.GetValue(null);
            var none=Get(defaults,"Visible");
            var unlocked=Call(defaults,"With",1L,false,none,none,default(Color));
            var position=body.position;
            var original=body.inventory[13];
            var tile=Main.tile[58,59];
            var drops=Main.item.Where(i=>i.active).ToArray();
            void Hold(int type,int count=1)
            {
                body.inventory[13]=new Item(type){stack=count};
                Require((bool)Call(host,"ItemGesture",id,false,CompanionInventoryArea.Inventory,13,Enum.Parse(gesture,"Left")),
                    "reserve a real manual item "+type);
            }
            void Release()
            {
                for(int i=0;i<45;i++)Step(host,input,actor,body,0,58);
                Call(host,"CancelItemGesture");
            }
            object Restricted(int x,int y,string kind) => Call(unlocked,"Change",new Rectangle(x,y,1,1),
                Enum.Parse(none.GetType(),kind),false,0,0,0);
            try
            {
                Hold(ItemID.RodOfHarmony);
                // The cursor is outside the zone. The left edge of the
                // destination body overlaps the single forbidden tile.
                zones.SetValue(null,Restricted(66,58,"Move"));
                Step(host,input,actor,body,1,67);
                Require(body.position==position,"body overlap with a move-only zone vetoes the rod");
                Step(host,input,actor,body,0,67);
                zones.SetValue(null,defaults);
                Step(host,input,actor,body,1,67);
                Require(Vector2.DistanceSquared(body.Bottom,new Vector2(67*16+8,59*16+8))<1,
                    $"default no-building rule allows native rod movement outside building reach, got {body.Bottom}");
                Release();
                body.position=position;

                var actuator=Main.tile[58,59]=new Tile {type=TileID.Stone};
                actuator.active(true);actuator.actuator(true);
                Hold(ItemID.ActuationRod);
                zones.SetValue(null,Restricted(58,59,"Interact"));
                Step(host,input,actor,body,1,58);
                Require(!actuator.inActive(),"interaction-only prohibition leaves the actuator unchanged");
                Step(host,input,actor,body,0,58);
                zones.SetValue(null,defaults);
                Step(host,input,actor,body,1,58);
                Require(actuator.inActive(),"authorized native actuation is not building");
                Release();

                var machine=Main.tile[58,59]=new Tile {type=TileID.Extractinator,frameX=18,frameY=36};
                machine.active(true);
                Hold(ItemID.SiltBlock,3);
                zones.SetValue(null,Restricted(58,59,"Interact"));
                Step(host,input,actor,body,1,58);
                Require(body.inventory[13].stack==3,"interaction-only prohibition preserves the whole silt stack");
                Step(host,input,actor,body,0,58);
                zones.SetValue(null,defaults);
                Step(host,input,actor,body,1,57);
                Require(!Main.tile[57,59].active() && body.inventory[13].stack==3,
                    "silt still needs building permission at a non-machine tile");
                Step(host,input,actor,body,1,58);
                Require(body.inventory[13].stack==2 && ((Item)Get(host,"CursorItem")).stack==2 &&
                    machine.type==TileID.Extractinator && Main.item.Any(i=>i.active && !drops.Contains(i)),
                    "feeding the same silt to the native machine consumes one and creates a real product");
                Release();
            }
            finally
            {
                zones.SetValue(null,defaults); body.position=position; body.inventory[13]=original;
                Main.tile[58,59]=tile;
                foreach(var drop in Main.item)if(drop.active && !drops.Contains(drop))drop.TurnToAir();
            }
        }

        private static void SplitBucket(object host,object input,object actor,Player body,Guid id,Type gesture)
        {
            var bucket=body.inventory[13];
            var target=Main.tile[57,59];
            try
            {
                Main.tile[57,59]=new Tile();
                body.inventory[13]=new Item(ItemID.WaterBucket){stack=3};
                Require((bool)Call(host,"ItemGesture",id,false,CompanionInventoryArea.Inventory,13,Enum.Parse(gesture,"Right")),
                    "reserve one real water bucket");
                Step(host,input,actor,body,1,57);
                Require(Main.tile[57,59].liquid>0 && body.inventory[13].type==ItemID.WaterBucket &&
                    body.inventory[13].stack==2 && body.inventory.Where(i=>i.type==ItemID.EmptyBucket).Sum(i=>i.stack)==1 &&
                    !(bool)Get(host,"HasItemGesture"),"split bucket preserves both untouched siblings and the actual empty bucket");
                for(int i=0;i<40;i++)Step(host,input,actor,body,0,57);
            }
            finally
            {
                body.inventory[13]=bucket;
                foreach(var item in body.inventory)if(item.type==ItemID.EmptyBucket)item.TurnToAir();
                Main.tile[57,59]=target;
            }
        }

        private static void SlotPress(object host,object input,object actor,Player body)
        {
            var matrix=Main.UIScaleMatrix;
            var scale=PlayerInput.RawMouseScale;
            var field=HarmonyLib.AccessTools.Field(typeof(Main),"_uiScaleMatrix");
            bool visible=(bool)Get(input,"CompanionWindowVisible");
            try
            {
                field.SetValue(null,Matrix.CreateScale(2f));
                PlayerInput.RawMouseScale=Vector2.One;
                Set(input,"CompanionWindowVisible",true);
                Call(input,"BeginSlots");
                Call(input,"RecordSlot",new Vector2(90,90),42f,42f);
                Call(input,"EndSlots",true);
                Step(host,input,actor,body,2,58);
                Require(Main.mouseRight && !PlayerInput.Triggers.Current.MouseRight && body.inventory[12].stack==9,
                    "rapid move onto a scaled native slot leaves the press in Draw and never drops in Update");
                Call(input,"BeginSlots");Call(input,"EndSlots",true);
                Step(host,input,actor,body,2,58);
                Require(body.inventory[12].stack==9,"moving out while held cannot turn a slot press into a world command");
                Step(host,input,actor,body,0,58);
            }
            finally
            {
                Set(input,"CompanionWindowVisible",visible);
                Call(input,"EndSlots",false);
                field.SetValue(null,matrix);
                PlayerInput.RawMouseScale=scale;
            }
        }

        private static void SafeBow(object host,object input,object actor,Player body,Guid id,Type gesture)
        {
            var saved=new Tile[2,2];
            var cursor=body.inventory[58];
            var original=body.inventory[0];
            var ammo=body.inventory[54];
            var safe=body.bank2.item[12];
            for(int x=0;x<2;x++)for(int y=0;y<2;y++)
            {
                saved[x,y]=Main.tile[53+x,58+y];
                var tile=new Tile { type=TileID.Safes,frameX=(short)(18*x),frameY=(short)(18*y) };
                tile.active(true); Main.tile[53+x,58+y]=tile;
            }
            try
            {
                Require((bool)Call(host,"OpenStorage",id,CompanionInventoryArea.Safe),"AI opens its own nearby safe");
                body.inventory[0]=new Item(ItemID.DirtBlock){stack=4};
                body.inventory[54]=new Item(ItemID.WoodenArrow){stack=10};
                body.bank2.item[12]=new Item(ItemID.WoodenBow);
                Require((bool)Call(host,"ItemGesture",id,false,CompanionInventoryArea.Safe,12,Enum.Parse(gesture,"Left")),
                    "held weapon from outside main inventory");
                // DropSelectedItem starts its own ten-frame animation. A
                // press during that animation must not queue a later shot.
                Require(body.JustDroppedAnItem && body.itemAnimation>0,"drop retains its native cooldown");
                Step(host,input,actor,body,1,65);
                for(int i=0;i<12;i++)Step(host,input,actor,body,0,65);
                Require(!body.JustDroppedAnItem && body.itemAnimation==0 && body.inventory[54].stack==10,
                    "busy press yields and never fires after the native drop tail");
                Step(host,input,actor,body,1,65);
                var arrow=Main.projectile.FirstOrDefault(p=>p?.active==true && p.owner==body.whoAmI &&
                    p.type==ProjectileID.WoodenArrowFriendly && p.velocity.X>0);
                Require(arrow!=null && body.inventory[54].stack==9 && body.inventory[0].stack==4 &&
                    body.bank2.item[12].type==ItemID.WoodenBow && body.selectedItem==0 &&
                    !body.selectedItemState.HasBufferedChange && ReferenceEquals(cursor,body.inventory[58]),
                    "real native ItemCheck uses bank bow, actor ammunition and chosen world aim without a buffered switch: " +
                    $"arrow={arrow}, ammo={body.inventory[54].stack}, original={body.inventory[0].stack}, bow={body.bank2.item[12].type}, " +
                    $"selected={body.selectedItem}/{body.selectedItemState.HasBufferedChange}, cursor={ReferenceEquals(cursor,body.inventory[58])}, " +
                    $"hand={GetOptional(actor,"ManualHand")}, use={body.controlUseItem}/{body.releaseUseItem}/{body.itemAnimation}/{body.itemTime}, " +
                    $"feedback={Get(host,"Feedback")}, source={Call(host,"AttackSourceAvailable",actor,54)}, ready={Get(input,"CanStartActions")}/{Get(input,"CanRunAutomaticActions")}");
                arrow.active=false;
                for(int i=0;i<45;i++)Step(host,input,actor,body,0,65);
                Require(body.inventory[54].stack==9,"release does not fire twice");
                Call(host,"CancelItemGesture");
                body.bank2.item[12]=new Item(ItemID.MonkStaffT3);
                var empty=body.inventory[1];
                Require((bool)Call(host,"ItemGesture",id,false,CompanionInventoryArea.Safe,12,Enum.Parse(gesture,"Left")),
                    "a second held weapon uses its own native alternate");
                Step(host,input,actor,body,2,65);
                var alternate=Main.projectile.FirstOrDefault(p=>p?.active==true && p.owner==body.whoAmI &&
                    p.type==ProjectileID.MonkStaffT3_Alt && p.velocity.X>0);
                Require(alternate!=null && body.bank2.item[12].type==ItemID.MonkStaffT3 &&
                    body.inventory[0].stack==4 && ReferenceEquals(body.inventory[1],empty) && empty.IsAir &&
                    body.selectedItem==0 && !body.selectedItemState.HasBufferedChange,
                    "right click over open world uses the bank staff alternate, not a drop or primary shot");
                alternate.active=false;
                for(int i=0;i<45;i++)Step(host,input,actor,body,0,65);
            }
            finally
            {
                Call(host,"ReleaseManualHand",actor);
                Call(host,"CancelItemGesture");
                Call(host,"SetItemStorage",id,CompanionInventoryArea.Inventory);
                body.inventory[0]=original;body.inventory[54]=ammo;body.bank2.item[12]=safe;
                for(int x=0;x<2;x++)for(int y=0;y<2;y++)Main.tile[53+x,58+y]=saved[x,y];
            }
        }

        private static void Step(object host,object input,object actor,Player body,int buttons,int x)
        {
            NativeQuickGestureChecks.Sample(input,buttons);
            Main.mouseX=x*16+8;Main.mouseY=59*16+8;
            Call(host,"RouteHeldInput",input,true);
            NativeQuickItemChecks.BeginWorldStep();
            body.controlUseItem=body.controlUseTile=false;
            if((bool)Call(host,"StageManualHand",actor,false))Call(host,"ApplyManualHand",actor);
            body.ItemCheck();
            Require(Main.mouseX==x*16+8 && Main.mouseY==59*16+8,"AI scope restores world coordinates");
        }
    }
}
