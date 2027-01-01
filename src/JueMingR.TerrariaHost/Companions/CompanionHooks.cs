using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using JueMingR.TerrariaHost.Combat;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameInput;
using Terraria.GameContent;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal static partial class CompanionHooks
    {
        internal static readonly Harmony Harmony=new Harmony("JueMingR.Companions");
        private static HostCompanions host;
        private static bool installed;
        [ThreadStatic] internal static Player Spawning;
        [ThreadStatic] private static Scope current;
        [ThreadStatic] private static PlayerStep playerStep;
        [ThreadStatic] private static HostCompanions.TaskExecution extractionProductOwner;
        internal static HostCompanions.Actor CurrentActor => current?.Actor;
        internal static HostCompanions ConstructionHost => host;
        internal static HostCompanions.Actor SupplyActor(Player player) => host?.Owned(player);
        private static readonly MethodInfo enemyDamage=AccessTools.Method(typeof(Projectile),"Damage_EVP");
        private static readonly Func<Projectile, bool> canDamage=(Func<Projectile, bool>)Delegate.CreateDelegate(typeof(Func<Projectile, bool>),
            AccessTools.Method(typeof(Projectile),"Damage_CanDealDamage"));
        private static readonly MethodInfo hurtTile=AccessTools.Method(typeof(Player),"GetHurtTile"),touchDamage=AccessTools.Method(typeof(Player),"ApplyTouchDamage"),shimmer=AccessTools.Method(typeof(Player),"TryToShimmerUnstuck");
        internal static void Install(HostCompanions value)
        {
            host=value;
            if(installed)return;
            Patch(typeof(Player),"Update",nameof(PlayerBefore),nameof(PlayerAfter),nameof(PlayerFinal),nameof(UpdateGates),new[]{typeof(int)});
            Patch(typeof(Main),"UpdateWorld_NPCs",postfix:nameof(NpcWorldAfter));
            Patch(typeof(Main),"UpdateWorld_Items",postfix:nameof(PersonalItemsAfter));
            Patch(typeof(Main),"DrawPlayerChatBubbles",postfix:nameof(CompanionNamesAfter));
            Patch(typeof(Player),"ItemCheck",nameof(UseBefore),finalizer:nameof(ScopeFinal));
            Patch(typeof(Player),nameof(Player.ItemCheck_ManageRightClickFeatures),nameof(AllowAlternate));
            Patch(typeof(Player),nameof(Player.AnimatePlayerAndGetItemFrame),postfix:nameof(CompanionSwingFrame));
            InstallAchievements();
            InstallResearch();
            InstallHeldSlots();
            Patch(typeof(Player),"PlaceThing",nameof(PlaceBefore),nameof(PlaceAfter),args:new[]{typeof(bool),typeof(Player.ItemCheckContext).MakeByRefType()});
            Patch(typeof(Player),"ItemCheck_UseWiringTools",nameof(WiringBefore));
            Patch(typeof(Player),"UpdatePlacementPreview",nameof(PreviewBefore));
            Harmony.Patch(AccessTools.PropertyGetter(typeof(PlayerInput),"ShouldFastUseItem"),postfix:Hook(nameof(FastUse)));
            Patch(typeof(PlayerInput),"TryEndingFastUse",nameof(EndFastUse));
            Patch(typeof(Main),"LocalPlayerHasPendingInventoryActions",nameof(PendingInventory));
            Patch(typeof(Player),"Hurt",nameof(UseBefore),finalizer:nameof(ScopeFinal),transpiler:nameof(PaladinDamageReceiver));
            Patch(typeof(Player),"CheckDrowning",nameof(UseBefore),finalizer:nameof(ScopeFinal));
            Patch(typeof(Player),"UpdateLifeRegen",nameof(UseBefore),finalizer:nameof(ScopeFinal));
            Patch(typeof(Player),"UpdateBuffs",nameof(UseBefore),finalizer:nameof(ScopeFinal));
            Patch(typeof(Player),"UpdateLuck",nameof(UseBefore),finalizer:nameof(ScopeFinal));
            Patch(typeof(Terraria.DataStructures.MinionRespawner),"CollectMinionsFor",nameof(CollectMinions));
            Patch(typeof(Player),"KillMe",nameof(DeathBefore),finalizer:nameof(DeathFinal));
            Patch(typeof(Player),"KillMeForGood",nameof(PermanentDeath));
            Patch(typeof(Player),"Spawn",nameof(ItemRecallBefore),postfix:nameof(OwnerSpawnAfter),transpiler:nameof(SpawnLocals));
            Patch(typeof(Player),nameof(Player.Teleport),nameof(ActorTeleportBefore),nameof(ActorTeleportAfter),transpiler:nameof(TeleportPresentation));
            Patch(typeof(Player),nameof(Player.UpdateSceneMetrics),nameof(ActorSceneMetricsBefore));
            Patch(typeof(Player),nameof(Player.UpdateBiomes),nameof(ActorBiomesBefore),finalizer:nameof(ActorBiomesAfter));
            Patch(typeof(Player),"PickupItem",nameof(UseBefore),finalizer:nameof(ScopeFinal));
            Harmony.Patch(AccessTools.Method(typeof(Player), "PickupItem", new[] { typeof(WorldItem) }),
                prefix: new HarmonyMethod(typeof(WorldProductPickup), nameof(WorldProductPickup.Before)),
                postfix: new HarmonyMethod(typeof(WorldProductPickup), nameof(WorldProductPickup.After)));
            Patch(typeof(Player),"GrabItems",nameof(UseBefore),finalizer:nameof(ScopeFinal));
            Patch(typeof(Player), nameof(Player.IsStackingItems), nameof(CompanionIsStackingItems));
            Patch(typeof(Player),"GetItem_FillIntoOccupiedSlot",nameof(CompanionStoragePickupSlot));
            Patch(typeof(Player),"GetItem_FillEmptyInventorySlot",nameof(BeforeEmptyPickup),finalizer:nameof(AfterEmptyPickup));
            Patch(typeof(Player),"GetItem_FillEmptyInventorySlot_VoidBag",nameof(BeforeVoidPickup),finalizer:nameof(AfterEmptyPickup));
            Patch(typeof(Player), nameof(Player.DoCoins), nameof(CompanionCoinSource), transpiler: nameof(CompanionCoinDestinations));
            Patch(typeof(Player),"PurgeDD2EnergyCrystals",transpiler:nameof(TrackEnergyPurge));
            Patch(typeof(WorldItem),"UpdateItem",postfix:nameof(ItemOwner));
            Patch(typeof(WorldItem), nameof(WorldItem.TryCombiningIntoNearbyItems), nameof(BeforeExtractionMerge), nameof(AfterExtractionMerge));
            Patch(typeof(Item), nameof(Item.NewItem), postfix: nameof(WorldProductBirth), args: new[] { typeof(IEntitySource), typeof(Vector2),
                typeof(int), typeof(int), typeof(int), typeof(NewItemOwnership), typeof(Vector2?), typeof(Item.NewItemModifier), typeof(bool) });
            Patch(typeof(Player), "DropItemFromExtractinator", nameof(BeginExtractionProduct), finalizer: nameof(EndExtractionProduct),
                args: new[] { typeof(int), typeof(int) });
            Patch(typeof(Projectile),"AI",nameof(ProjectileBefore),finalizer:nameof(ScopeFinal),transpiler:nameof(DeferSharedProjectileHeal));
            Patch(typeof(Projectile), nameof(Projectile.NewProjectile), postfix: nameof(FishingProjectileSource), args: new[] {
                typeof(IEntitySource), typeof(float), typeof(float), typeof(float), typeof(float), typeof(int), typeof(int),
                typeof(float), typeof(int), typeof(float), typeof(float), typeof(float), typeof(NewProjectileModifier) });
            Patch(typeof(Projectile),"Update",transpiler:nameof(ProjectileSyncTail),args:new[]{typeof(int)});
            Patch(typeof(Projectile),"AI_075",transpiler:nameof(DrillTileGate));
            Patch(typeof(Projectile),"Damage",nameof(ProjectileBefore),nameof(ProjectileDamageAfter),nameof(ScopeFinal));
            Patch(typeof(Projectile),"Kill",nameof(ProjectileBefore),nameof(AttackProjectileEnded),nameof(ScopeFinal));
            Harmony.Patch(AccessTools.Method(typeof(Projectile), "Kill", Type.EmptyTypes),
                prefix: new HarmonyMethod(typeof(MineSlushLanding), nameof(MineSlushLanding.Before)),
                postfix: new HarmonyMethod(typeof(MineSlushLanding), nameof(MineSlushLanding.After)));
            // 1.4.6 can reclaim a projectile without Kill effects. Its own
            // packet 29 still needs the leased actor's native owner scope.
            var despawn = AccessTools.Method(typeof(Projectile), "Despawn", Type.EmptyTypes);
            if (despawn != null && !despawn.IsStatic && despawn.ReturnType == typeof(void))
                Harmony.Patch(despawn, prefix: Hook(nameof(ProjectileBefore)), postfix: Hook(nameof(AttackProjectileEnded)), finalizer: Hook(nameof(ScopeFinal)));
            Patch(typeof(NetMessage),"SendPacketToServer",nameof(Send));
            Patch(typeof(MessageBuffer),"GetData",nameof(Packet),nameof(PacketAfter));
            Patch(typeof(NPC),"GetPendingDamage",nameof(ObservationPending));
            InstallWorldNpcQueries();
            Patch(typeof(NPC),"ResetNPCSlotData",nameof(ObservationSlotReset),args:new[]{typeof(int)});
            Patch(typeof(NPC),"NewNPCInstanceInSlot",nameof(NpcBirthBefore),finalizer:nameof(NpcBirthFinal));
            Patch(typeof(Projectile),"ResetNPCSlotData",nameof(PrimaryProjectileSlotReset),transpiler:nameof(NpcStaticImmunityWrites),args:new[]{typeof(int)});
            Patch(typeof(Player),"ResetNPCSlotData",nameof(PrimaryPlayerSlotReset),args:new[]{typeof(int)});
            Patch(typeof(Projectile),"ResetStaticImmunityMatching",transpiler:nameof(NpcStaticImmunityWrites));
            Patch(typeof(NPC),"HitEffect",nameof(ObservationVisual));
            Patch(typeof(NPC),"TransformVisuals",nameof(ObservationVisual));
            Patch(typeof(NPC),"OnSpawn",nameof(ObservationVisual));
            Patch(typeof(CombatText),"NewText",nameof(ObservationVisual),args:new[]{typeof(Rectangle),typeof(Color),typeof(int),typeof(bool),typeof(bool)});
            Patch(typeof(WorldGen),"saveToonWhilePlaying",nameof(Save));
            // The item hook invalidates the shared runtime and calls
            // OnSessionEnded synchronously. Settle before it retires the role.
            var leaving = Hook(nameof(Leaving));
            leaving.before = new[] { "JueMingR.Items" };
            Harmony.Patch(AccessTools.Method(typeof(WorldGen), "SaveAndQuit", new[] { typeof(Action) }), prefix: leaving);

            Patch(typeof(NPC),"PushPendingDamage",postfix:nameof(PredictionPending));
            Patch(typeof(Projectile),"Damage_PVE_Inner",nameof(ProjectilePredictionBefore),finalizer:nameof(PredictionFinal),transpiler:nameof(NpcStaticImmunityWrites));
            Patch(typeof(Player),"ProcessHitAgainstNPC",nameof(MeleePredictionBefore),finalizer:nameof(PredictionFinal),transpiler:nameof(PredictionTarget));
            Patch(typeof(Player),"ApplyDamageToNPC",nameof(DirectPredictionBefore),finalizer:nameof(PredictionFinal),args:new[]{typeof(NPC),typeof(int),typeof(float),typeof(int),typeof(bool),typeof(PlayerNPCHitSource)});
            Patch(typeof(NPC), nameof(NPC.StrikeNPC), postfix: nameof(AttackStrikeAfter),
                args: new[] { typeof(int), typeof(float), typeof(int), typeof(bool), typeof(bool), typeof(int) });
            F5.CompanionCreationHooks.Install(Harmony);
            F5.CompanionPetPreviewHooks.Install(Harmony);
            InstallFurnitureHooks();
            InstallMobilityHooks();
            CompanionSupplyHooks.Install(value);
            InstallFishing();
            InstallTaskCritters();
            installed=true;
        }
        private static void Patch(Type t,string method,string prefix=null,string postfix=null,string finalizer=null,string transpiler=null,Type[] args=null)
        {
            var m=args==null?AccessTools.Method(t,method):AccessTools.Method(t,method,args);if(m==null)throw new MissingMethodException(t.FullName,method);
            StartupHooks.Patch(Harmony,m,Hook(prefix),Hook(postfix),Hook(transpiler),Hook(finalizer));
        }
        private static HarmonyMethod Hook(string name){return name==null?null:new HarmonyMethod(typeof(CompanionHooks),name);}
        internal static void Uninstall(){UninstallFishing();CompanionSupplyHooks.Uninstall();Harmony.UnpatchAll(Harmony.Id);installed=false;host=null;}
        internal static void ProjectileBorn(Player player,Projectile projectile){host?.ProjectileBorn(player,projectile);}
        private static void CompanionSwingFrame(Player __instance, float mountOffset, Item sItem, Rectangle __result)
        {
            var actor = current?.Actor;
            if (actor != null && ReferenceEquals(actor.Body, __instance) && CompanionItemRules.ContactSwing(sItem))
                actor.Behavior.Swing.Observe(sItem, __result, mountOffset);
        }
        internal static bool ProjectileCanDealDamage(Projectile projectile) => canDamage(projectile);
        private static void WorldProductBirth(IEntitySource __0, int __result)
        {
            if (Main.netMode != 0 || (uint)__result >= (uint)Main.maxItems) return;
            if (current?.ManualDrop==true && Main.item[__result].active) current.DropAccepted=true;
            if (extractionProductOwner != null) host?.ObserveExtractionProductBirth(extractionProductOwner, Main.item[__result]);
            if (current?.Actor is HostCompanions.Actor actor && __0 is EntitySource_TileBreak source)
                host?.ObserveWorldProductBirth(actor, source.TileCoords, Main.item[__result]);
        }

        private static void BeginExtractionProduct(Player __instance, out HostCompanions.TaskExecution __state)
        {
            __state = extractionProductOwner;
            extractionProductOwner = host?.TaskExtractionProductOwner(__instance);
        }

        private static Exception EndExtractionProduct(HostCompanions.TaskExecution __state, Exception __exception)
        {
            extractionProductOwner = __state;
            return __exception;
        }

        private static void BeforeExtractionMerge(WorldItem __instance, out int __state) =>
            __state = host?.ObservedExtractionStack(__instance) ?? 0;

        private static void AfterExtractionMerge(WorldItem __instance, int __state)
        {
            if (__state > 0 && __instance.stack != __state) host?.DiscardExtractionAttribution(__instance);
        }

        private static class WorldProductPickup
        {
            internal static void Before(Player __instance, WorldItem __0, out int __state) =>
                __state = host?.WorldProductPickupBefore(__instance, __0) ?? -1;

            internal static void After(Player __instance, WorldItem __0, int __state, bool __runOriginal)
            {
                if (__runOriginal && __state >= 0) host?.ObserveWorldProductPickup(__instance, __0, __state);
            }
        }

        private static void FishingProjectileSource(IEntitySource __0, int __result)
        {
            if (host == null || (uint)__result >= (uint)Main.maxProjectiles) return;
            var projectile = Main.projectile[__result];
            if (current?.Actor is HostCompanions.Actor actor && __0 is EntitySource_ItemUse weaponUse && ReferenceEquals(weaponUse.Entity, actor.Body))
                host.AttackProjectileBorn(actor, projectile, weaponUse.Item);
            else if (current?.Actor is HostCompanions.Actor parentActor && __0 is EntitySource_Parent parent && parent.Entity is Projectile parentShot)
                host.AttackProjectileChild(parentActor, parentShot, projectile);
            if (Main.netMode == 0 && projectile.type == ProjectileID.SlushBall && __0 is EntitySource_TileBreak source)
                host.ObserveMineSlushBirth(projectile, source);
            if (host.WantsFishingBackground) CompanionThreatField.RecordShotSource(projectile, __0);
        }

        private static class MineSlushLanding
        {
            // Projectile.Kill can settle this original falling tile into an
            // empty cell, shift up from a half brick, or drop an item instead.
            // Compare the exact cell around the native call before granting a new target.
            internal static void Before(Projectile __instance, out (int Key, Point? EmptyCell)? __state)
            {
                __state = null;
                if (Main.netMode != 0 || !__instance.active || __instance.type != ProjectileID.SlushBall ||
                    host?.HasMineSlushInFlight((int)__instance.key) != true) return;
                int x = (int)(__instance.position.X + __instance.width / 2) / 16;
                int y = (int)(__instance.position.Y + __instance.height / 2) / 16;
                Point? empty = null;
                if (CompanionNativeContact.Loaded(x, y))
                {
                    var tile = Main.tile[x, y];
                    if (tile.nactive() && tile.halfBrick() && __instance.velocity.Y > 0f &&
                        Math.Abs(__instance.velocity.Y) > Math.Abs(__instance.velocity.X)) y--;
                    if (CompanionNativeContact.Loaded(x, y) && !Main.tile[x, y].active()) empty = new Point(x, y);
                }
                __state = ((int)__instance.key, empty);
            }

            internal static void After((int Key, Point? EmptyCell)? __state)
            {
                if (!__state.HasValue) return;
                var state = __state.Value;
                Point? placed = null;
                if (state.EmptyCell is Point point && Main.tile[point.X, point.Y].active() &&
                    Main.tile[point.X, point.Y].type == TileID.Slush) placed = point;
                host?.ObserveMineSlushLanding(state.Key, placed);
            }
        }
        internal static Scope Enter(HostCompanions.Actor actor,Vector2 point,bool inventory=false,bool suppressSend=false)
        {return new Scope(actor,point,inventory,false,suppressSend:suppressSend);}
        // NewNPCInstanceInSlot must still allocate the decoded instance and
        // preserve its generation. Only its global human-world slot cleanup is
        // omitted for this exact observation23 decode; real births stay native.
        private static bool ObservationSlotReset(int npcIndex)
        {return !(host?.DecodingObservationSlot(npcIndex)??false);}
        internal static Scope EnterWithPersonalItems(HostCompanions.Actor actor){return new Scope(actor,actor.Aim,false,true);}
        internal sealed class Scope : IDisposable
        {
            internal readonly HostCompanions.Actor Actor;private readonly Scope previous;
            internal bool PacketAccepted;
            internal bool ManualDrop, DropAttempted, DropAccepted;
            internal HostCompanions.ManualUse Manual;
            internal CompanionConnection SpawnAcceptedBy;
            internal CompanionConnection FishStorageConnection;
            internal int FishStorageSourceCount, FishStorageSourcesAccepted;
            internal bool FishStorageMayHaveSent;
            internal readonly bool SuppressSend;
            internal readonly bool TileInteractionReady;
            private readonly int oldPlayer,x,y,tileX,tileY;private readonly bool map;private readonly Item mouse;private bool ended;
            private readonly int life,mana;private readonly bool inventory;private readonly ulong resources;
            private readonly NPC[] npcTable;
            private readonly uint[,] staticHits;
            private readonly IDisposable personalView;
            private readonly bool exactWorldUse, autoPaint, autoActuator;
            private readonly bool smartMouse, smartPad;
            private int paintSlot = -1, firstPaint;
            private int? priorCycle;
            private int priorSeed;
            private Point priorTarget;
            private readonly bool constructionReach;
            private readonly int rangeX, rangeY;
            private readonly BiomeScope scene;
            internal int HumanIndex => previous == null ? oldPlayer : previous.HumanIndex;
            internal List<ShieldImpact> HumanShieldHits;
            internal Scope Root => previous == null ? this : previous.Root;
            private static ulong Resources(Player p){unchecked{ulong value=1469598103934665603;for(int i=0;i<p.inventory.Length;i++){var item=p.inventory[i];value=(value^(uint)(item.type*31+item.stack))*1099511628211;}return value;}}
            internal Scope(HostCompanions.Actor actor,Vector2 aim,bool inventory,bool personalItems,bool rawCursor=false,bool exactWorldUse=false,bool suppressSend=false)
            {
                this.inventory=inventory;life=actor.Body.statLife;mana=actor.Body.statMana;if(inventory)resources=Resources(actor.Body);
                staticHits=host.EnterObservedNpcHitState(Main.npc);npcTable=host.EnterNpcObservation();
                Actor=actor;previous=current;current=this;oldPlayer=Main.myPlayer;x=Main.mouseX;y=Main.mouseY;tileX=Player.tileTargetX;tileY=Player.tileTargetY;map=Main.mapFullscreen;mouse=Main.mouseItem;
                SuppressSend = suppressSend || previous?.SuppressSend == true;
                // Map input belongs to the human. Native actor consumers (for
                // example flails) see their own non-map input, while finally
                // restores the exact entering human or outer-scope value.
                Main.mapFullscreen=false;
                Main.myPlayer=actor.Body.whoAmI;Main.mouseX=(int)(aim.X-Main.screenPosition.X);Main.mouseY=(int)(!rawCursor && actor.Body.gravDir<0?Main.screenHeight-aim.Y+Main.screenPosition.Y:aim.Y-Main.screenPosition.Y);
                Player.tileTargetX=(int)(aim.X/16);Player.tileTargetY=(int)(aim.Y/16);
                // Mouse aim remains the real combat/prism point. An unknown
                // tile is not empty and cannot authorize native tile work;
                // retain its exact coordinate instead of moving the action.
                int tx=Player.tileTargetX,ty=Player.tileTargetY;
                TileInteractionReady=Main.tile!=null && tx>=0 && ty>=0 && tx<Main.tile.GetLength(0) && ty<Main.tile.GetLength(1) && Main.tile[tx,ty]!=null &&
                    (Main.netMode!=1 || Main.sectionManager!=null && Main.sectionManager.TileLoaded(tx,ty));
                if(personalItems)personalView=host.EnterPersonalItems(actor);
                // Scoped native effects (for example campfires, banners and
                // candles) must see the same actor as the borrowed player ID.
                scene=new BiomeScope(actor.Environment.Scene);
                this.exactWorldUse = exactWorldUse;
                if (exactWorldUse)
                {
                    autoPaint = actor.Body.autoPaint; autoActuator = actor.Body.autoActuator;
                    // Blueprint layers and direct tile actions have exact
                    // resource intent. Native builder accessory side effects
                    // must not consume other paint, wire, or actuators.
                    actor.Body.autoPaint = actor.Body.autoActuator = false;
                    // SpinSmartPlatform otherwise inherits the human's input
                    // and can slope existing neighbors outside the order.
                    smartMouse = Main.SmartCursorWanted_Mouse;
                    smartPad = Main.SmartCursorWanted_GamePad;
                    Main.SmartCursorWanted_Mouse = Main.SmartCursorWanted_GamePad = false;
                    // The native mining leaf reads Simple's static ranges
                    // even though this ItemCheck belongs to a remote body.
                    // Use the very same actor reach as the construction gate.
                    if (host.Constructing(actor.Profile.Id))
                    {
                        var reach = host.ActorTileReach(actor.Body);
                        constructionReach = true;
                        rangeX = Player.tileRangeX; rangeY = Player.tileRangeY;
                        reach.GetRanges(out Player.tileRangeX,out Player.tileRangeY);
                    }
                }
            }
            // Vanilla paints with its first stack. Both real, movable stacks
            // have been checked at the hand. Lend the priority slot for this
            // ItemCheck only, then return the same objects with native debits
            // (including an exhausted stack) intact, before observing changes.
            internal void SelectMaterial(HostCompanions.TaskWorldHand hand)
            {
                // ModifyFlexibleWandPlacementInfo also writes a per-cursor
                // seed and last target. Keep all three with their owner.
                if (hand.PlacementCycle is int cycle)
                {
                    priorCycle = Player.FlexibleWandCycleOffset;
                    priorSeed = Player.FlexibleWandRandomSeed;
                    priorTarget = Player.FlexibleWandLastPosition;
                    Player.FlexibleWandCycleOffset = cycle;
                }
                if (hand.FirstPaintSlot < 0 || hand.FirstPaintSlot == hand.AuxiliarySlot) return;
                firstPaint = hand.FirstPaintSlot;
                paintSlot = hand.AuxiliarySlot;
                SwapPaint();
            }
            private void SwapPaint()
            {
                var items = Actor.Body.inventory;
                var displaced = items[firstPaint];
                items[firstPaint] = items[paintSlot];
                items[paintSlot] = displaced;
            }
            public void Dispose()
            {
                if(ended)return;ended=true;
                try
                {
                    if (paintSlot >= 0) SwapPaint();
                    if(life!=Actor.Body.statLife || mana!=Actor.Body.statMana || inventory && resources!=Resources(Actor.Body))Actor.Dirty=true;
                }
                finally
                {
                    // Resource observation must not strand the temporary actor
                    // identity on failure. PlayerFinal repairs NPC/tile state,
                    // but cannot restore this scope's mouse or Send routing.
                    // Nested scopes return to their exact prior owner even if
                    // observation/cleanup fails; the exception still propagates.
                    try{try{personalView?.Dispose();}finally{try{host.LeaveNpcObservation(npcTable);}finally{host.LeaveObservedNpcHitState(staticHits);}}}
                    finally
                    {
                        if (constructionReach) { Player.tileRangeX = rangeX; Player.tileRangeY = rangeY; }
                        if (priorCycle.HasValue)
                        {
                            Player.FlexibleWandCycleOffset = priorCycle.Value;
                            Player.FlexibleWandRandomSeed = priorSeed;
                            Player.FlexibleWandLastPosition = priorTarget;
                        }
                        if (exactWorldUse)
                        {
                            Actor.Body.autoPaint = autoPaint; Actor.Body.autoActuator = autoActuator;
                            Main.SmartCursorWanted_Mouse = smartMouse; Main.SmartCursorWanted_GamePad = smartPad;
                        }
                        scene.Dispose();
                        Main.myPlayer=oldPlayer;Main.mouseX=x;Main.mouseY=y;Player.tileTargetX=tileX;Player.tileTargetY=tileY;Main.mapFullscreen=map;Main.mouseItem=mouse;current=previous;
                        ApplyHumanShieldHits(HumanShieldHits);
                    }
                }
            }
        }
        private sealed class PlayerStep
        {
            internal HostCompanions.Actor Actor;
            internal int X,Y;
            internal NPC[] Npcs;
            internal uint[,] StaticHits;
            internal PlayerStep Previous;
            internal Scope EntryScope;
            internal List<ShieldImpact> HumanShieldHits;
            internal PlayerStep Root => Previous == null ? this : Previous.Root;
        }
        private static bool PlayerBefore(Player __instance,ref PlayerStep __state)
        {
            if (__instance.grapCount>0) host?.RememberAttachedHooks(__instance);
            var a=host?.Owned(__instance);if(a==null)return true;
            if(!a.Ready || a.Closing || a.Faulted)return false;
            if(a.LastUpdate==Main.GameUpdateCount)return false;
            __state=new PlayerStep{Actor=a,X=Player.tileTargetX,Y=Player.tileTargetY,StaticHits=host.EnterObservedNpcHitState(Main.npc),Previous=playerStep,EntryScope=current};__state.Npcs=host.EnterNpcObservation();
            playerStep=__state;
            a.LastUpdate=Main.GameUpdateCount;
            a.Mobility.WingRunSampled=false;
            host.RefreshActorEnvironment(a);
            if (!a.DrainingActions) PurgeCompanionEnergy(__instance);
            host.Control(a);
            return true;
        }
        private static void PlayerAfter(Player __instance,PlayerStep __state)
        {var a=host?.Owned(__instance);if(__state!=null && a!=null && a.Ready && !a.Closing){
            // The native player pass precedes spawning and NPC AI. Refresh
            // again at the actual destination if native movement crossed out.
            host.RefreshActorEnvironment(a);
            host.AfterBody(a);}}
        private static void NpcWorldAfter(){host?.AdvanceNpcObservation();}
        private static void PersonalItemsAfter(){host?.AdvancePersonalItems();host?.AdvanceTaskShimmerDrops();}
        private static void CompanionNamesAfter(){host?.DrawCompanionNames();host?.DrawCompanionPathLines();}
        private static Exception PlayerFinal(Exception __exception,Player __instance,PlayerStep __state)
        {
            if(__state!=null)
            {
                try{try{host.LeaveNpcObservation(__state.Npcs);}finally{host.LeaveObservedNpcHitState(__state.StaticHits);}}
                finally{Player.tileTargetX=__state.X;Player.tileTargetY=__state.Y;playerStep=__state.Previous;}
                ApplyHumanShieldHits(__state.HumanShieldHits);
            }
            if(__exception!=null){var a=host?.Owned(__instance);if(a!=null){
                HostCompanions.RetireMobilityHand(a);host.CloseFaultedBody(a,__exception);return null;}}return __exception;
        }
        private static bool AllowAlternate(Player __instance)
        {
            if(host?.OpeningHeldContainer(__instance)==true)return false;
            // Remote Update normally runs this with no local input. A held
            // alternate instead runs once inside the actor's ItemCheck scope.
            return current?.Manual!=null || host?.Owned(__instance)?.ManualHand?.Alternate!=true;
        }
        private static bool UseBefore(Player __instance,MethodBase __originalMethod,ref Scope __state)
        {
            var a=host?.Owned(__instance);
            if(a==null || !a.Ready || a.Closing || __originalMethod.Name=="UpdateBuffs" && ReferenceEquals(a,CurrentActor))return true;
            bool use=__originalMethod.Name=="ItemCheck";
            if (a.DrainingActions)
            {
                if (__originalMethod.Name == "PickupItem" || __originalMethod.Name == "GrabItems") return false;
                if (__originalMethod.Name == "UpdateBuffs") return true;
                if (use)
                {
                    // ItemCheck is callable independently of Control. Never
                    // deliver a staged press here; native timers and release
                    // for an already-started hand still use this body.
                    host.DrainCompanionInput(a);
                    __state = new Scope(a, a.Aim, __instance.itemAnimation > 0 || __instance.channel, false);
                    return true;
                }
            }
            if(use && a.ManualHand!=null && a.ManualHand.Previous>=0)
            {
                // Select while this player is still remote. Inside Scope a
                // local Select merely buffers for the next player update.
                int previous=a.Body.selectedItem;
                a.Body.selectedItemState.Select(a.ManualHand.CanSelect(a.Body)?a.ManualHand.Selected(a.Body):58);
                __state=new Scope(a,a.ManualHand.Aim,true,false,HostSkyAttack.RawCursor(a.ManualHand.Type));
                host.BeginManualUse(a,__state,previous);
                return true;
            }
            if(use && host.PrepareMobilityItem(a,out Vector2 mobilityAim))
            {
                __state=new Scope(a,mobilityAim,__instance.controlUseItem,false,
                    exactWorldUse:a.Mobility.Action==CompanionMovementActivation.PlaceStep);
                return true;
            }
            if(use && host.PrepareWorldTaskItem(a,out Vector2 taskAim))
            {
                __state=new Scope(a,taskAim,true,false,exactWorldUse:true);
                __state.SelectMaterial(a.TaskWorldHand);
                return true;
            }
            if (use && a.TaskWorldHand is HostCompanions.TaskWorldHand tail && tail.Previous >= 0 &&
                tail.Execution?.Operation == "local_construction" && (tail.Submitted || tail.InheritedSwing) &&
                __instance.selectedItem == tail.Slot && __instance.itemAnimation > 0)
            {
                // Keep an already-issued animation off the owner's cursor.
                // The release must never stage a second placement.
                __instance.controlUseItem = false;
                __state = new Scope(a,new Vector2(tail.Point.X*16+8,tail.Point.Y*16+8),true,false,exactWorldUse:true);
                return true;
            }
            if(use)
            {
                var hits=host.EnterObservedNpcHitState(Main.npc);var table=host.EnterNpcObservation();
                try{host.PrepareUse(a);}
                finally{try{host.LeaveNpcObservation(table);}finally{host.LeaveObservedNpcHitState(hits);}}
            }
            // These native sky births reread raw mouse Y in Shoot. Keep that
            // point through the actual item consumer even in reverse gravity.
            bool rawCursor=use && HostSkyAttack.RawCursor(a.Supplies.RestoreSelection >= 0 ? __instance.HeldItem.type : a.Combat.Hand.Weapon?.type??0);
            __state=new Scope(a,a.Aim,__originalMethod.Name=="PickupItem" || use &&
                (__instance.controlUseItem || __instance.itemAnimation>0 || __instance.channel),
                __originalMethod.Name=="GrabItems",rawCursor);
            return true;
        }
        private static void FastUse(ref bool __result){if(current!=null)__result=false;}
        private static bool EndFastUse(){return current==null;}
        private static bool PendingInventory(ref bool __result){if(current==null)return true;__result=false;return false;}
        // A step receives permission for PlaceThing only. Keep the existing
        // wiring gate and avoid repeating the step scan for this earlier call.
        private static bool WiringBefore(Player __instance) =>
            current == null || !ReferenceEquals(current.Actor.Body, __instance) ||
            current.Actor.Mobility.PreviousSelection < 0 && PlaceBefore(__instance);

        private static bool PlaceBefore(Player __instance)
        {
            // ItemCheck calls PlaceThing even while idle with a plain weapon;
            // Extractinator reads tile.active before checking the use action.
            // A supply button has no chosen world tile. Even a dual-purpose
            // held item must not activate furniture under its aim or place
            // wire. The independent shoot, self-use and timer paths stay native.
            if(current==null || !ReferenceEquals(current.Actor.Body,__instance))return true;
            var hand=current.Actor.Supplies;
            return !current.Actor.DrainingActions && current.TileInteractionReady && current.Manual?.Place!=false &&
                HostCompanions.AllowConstructionPlace(__instance) &&
                hand.HeldOnce==null && hand.RestoreSelection<0 &&
                (current.Actor.Mobility.PreviousSelection<0 || host.AllowStepPlacement(current.Actor));
        }
        private static void PlaceAfter(Player __instance, bool __runOriginal)
        {
            if (!__runOriginal || current==null || Main.netMode!=0 || !ReferenceEquals(current.Actor.Body,__instance)) return;
            if (current.Actor.Mobility.Action == CompanionMovementActivation.PlaceStep)
                HostCompanions.CaptureTemporaryStep(current.Actor,null);
            HostCompanions.CaptureScaffold(current.Actor,null);
        }
        private static bool PreviewBefore(Player __instance)
        {
            // Native placement preview is the human cursor's shared UI state,
            // not permission granted by borrowing an actor's item identity.
            // Its Framing path can materialize unknown footprint/anchor cells.
            // Actual known-cell actions retain the original PlaceThing checks.
            return current==null || !ReferenceEquals(current.Actor.Body,__instance);
        }
        private static bool DrillTileWork(Projectile projectile)
        {
            return current==null || projectile.type!=Terraria.ID.ProjectileID.LaserDrill ||
                !ReferenceEquals(host?.ProjectileActor(projectile),current.Actor) ||
                !current.Actor.DrainingActions && current.TileInteractionReady;
        }
        private static IEnumerable<CodeInstruction> DrillTileGate(IEnumerable<CodeInstruction> instructions)
        {
            var code=instructions.ToList();var tile=AccessTools.Field(typeof(Main),"tile");var tx=AccessTools.Field(typeof(Player),"tileTargetX");var ty=AccessTools.Field(typeof(Player),"tileTargetY");
            var reads=Enumerable.Range(0,code.Count-2).Where(i=>code[i].LoadsField(tile) && code[i+1].LoadsField(tx) && code[i+2].LoadsField(ty)).ToArray();
            if(reads.Length!=1)throw new InvalidOperationException("companion-drill ABI: expected one target tile read");
            int read=reads[0],gate=-1;Label end=default(Label);var localAI=AccessTools.Field(typeof(Projectile),"localAI");
            for(int i=Math.Max(0,read-48);i+5<read;i++)
            {
                if(code[i].opcode!=OpCodes.Ldarg_0 || !code[i+1].LoadsField(localAI) || code[i+2].opcode!=OpCodes.Ldc_I4_1 || code[i+3].opcode!=OpCodes.Ldelem_R4 ||
                    code[i+4].opcode!=OpCodes.Ldc_R4 || !Equals(code[i+4].operand,0f) || (code[i+5].opcode!=OpCodes.Bne_Un && code[i+5].opcode!=OpCodes.Bne_Un_S))continue;
                var target=(Label)code[i+5].operand;int after=code.FindIndex(read+1,c=>c.labels.Contains(target));
                if(after<0 || gate>=0)throw new InvalidOperationException("companion-drill ABI: ambiguous tile work boundary");
                gate=i+6;end=target;
            }
            if(gate<0)throw new InvalidOperationException("companion-drill ABI: localAI tile work branch missing");
            // Skip only the known 445 tile/steering block. Native channel-end,
            // cooldown and the common position/timeLeft/heldProj/item-time tail
            // still execute; never synthesize that tail or renew life ourselves.
            var load=new CodeInstruction(OpCodes.Ldarg_0);load.labels.AddRange(code[gate].labels);code[gate].labels.Clear();
            load.blocks.AddRange(code[gate].blocks);code[gate].blocks.Clear();
            code.InsertRange(gate,new[]{load,new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(CompanionHooks),nameof(DrillTileWork))),new CodeInstruction(OpCodes.Brfalse,end)});
            return code;
        }
        private static Exception ScopeFinal(Exception __exception,Scope __state)
        {
            if(__state==null)return __exception;
            // Commit the observed native delta under the real owner context,
            // including an exception after consumption. Never replay a use.
            try { __state.Dispose(); }
            finally { if(__state.Manual!=null) host.FinishManualUse(__state.Actor,__state.Manual); }
            return __exception;
        }
        // KillMeForGood otherwise deletes Main.playerPathName and clears the human
        // ActivePlayerFileData even inside an AI identity scope. Match the exact
        // owned body, leave native drops/penalty intact, and retire its own archive.
        private static bool PermanentDeath(Player __instance)
        {var a=host?.Owned(__instance);if(a==null)return true;a.PermanentDeathPending=true;return false;}
        private static void DeathBefore(Player __instance,ref Scope __state)
        {
            var a=host?.Owned(__instance);
            if(a==null || !a.Ready || a.Closing || __instance.creativeGodMode || __instance.dead)return;
            host.BeforeCompanionCraftDeath(a);
            host.CancelUnsentFishStorage(a);
            host.BeforeFishingDeath(a);
            __state=Enter(a,a.Aim);
            host.PublishSlotsBeforeDeath(a);
        }
        private static bool CollectMinions(Terraria.DataStructures.MinionRespawner __instance,Player player)
        {
            var a=host?.Owned(player);
            if(a==null || ReferenceEquals(__instance,a.Minions))return true;
            // Vanilla's static respawner remains the human's death record.
            // Dispatch the actual Collect call, including its native Clear,
            // into this activation's temporary record instead of swapping it.
            a.Minions.CollectMinionsFor(player);return false;
        }
        private static Exception DeathFinal(Exception __exception,Player __instance,Scope __state)
        {try{if(__state!=null)host.ObserveDeath(__state.Actor);}finally{__state?.Dispose();}return __exception;}
        private static void ProjectileBefore(Projectile __instance,ref Scope __state)
        {if(host==null || !host.HasActors)return;var a=host.ProjectileActor(__instance);if(a!=null && a.Ready && !a.Closing)__state=Enter(a,host.ProjectileAim(a,__instance));}
        private static void AttackProjectileEnded(Projectile __instance)
        { if (!__instance.active) host?.EndAttackProjectile(__instance); }
        private static void ProjectileDamageAfter(Projectile __instance)
        {
            if(host==null || !host.HasActors || !__instance.active || !__instance.hostile || __instance.damage<=0 || !ProjectileCanDealDamage(__instance))return;
            var hitbox=__instance.Damage_GetHitbox();
            foreach(var a in host.ActiveActors)
            {
                if(!a.Ready || a.Closing || !a.Body.active || a.Body.dead || !__instance.Colliding(hitbox,a.Body.Hitbox))continue;
                using(Enter(a,a.Aim))enemyDamage.Invoke(__instance,new object[]{hitbox});
            }
        }
        private static int ProjectileSyncOwner(Projectile p)
        {
            var a=host?.ProjectileActor(p);
            return a!=null && a.Ready && !a.Closing?p.owner:Main.myPlayer;
        }
        private static void ProjectileSyncSend(int msgType,int remoteClient,int ignoreClient,Terraria.Localization.NetworkText text,int number,float number2,float number3,float number4,int number5,int number6,int number7)
        {
            var p=number>=0 && number<Main.projectile.Length?Main.projectile[number]:null;
            var a=p==null?null:host?.ProjectileActor(p);
            // Only the real native Update tail's original SendData call owns
            // this lease. AI/Damage scopes have already ended; do not replay
            // the native netSpam/extraUpdates/flag transitions ourselves.
            if(msgType==27 && a!=null && a.Ready && !a.Closing)
            {using(Enter(a,host.ProjectileAim(a,p)))NetMessage.SendData(msgType,remoteClient,ignoreClient,text,number,number2,number3,number4,number5,number6,number7);}
            else NetMessage.SendData(msgType,remoteClient,ignoreClient,text,number,number2,number3,number4,number5,number6,number7);
        }
        private static IEnumerable<CodeInstruction> ProjectileSyncTail(IEnumerable<CodeInstruction> input)
        {
            var code=input.ToList();var owner=AccessTools.Field(typeof(Main),"myPlayer");var update=AccessTools.Field(typeof(Projectile),"netUpdate2");
            var send=AccessTools.Method(typeof(NetMessage),"SendData");int gates=0,sends=0;
            for(int i=code.Count-1;i>=0;i--)
            {
                if(code[i].Calls(send)){code[i].operand=AccessTools.Method(typeof(CompanionHooks),nameof(ProjectileSyncSend));sends++;}
                if(!code[i].LoadsField(owner))continue;
                bool tail=false;for(int j=i+1;j<Math.Min(code.Count,i+12);j++)if(code[j].LoadsField(update))tail=true;
                if(!tail)continue;
                var load=new CodeInstruction(OpCodes.Ldarg_0);load.labels.AddRange(code[i].labels);load.blocks.AddRange(code[i].blocks);
                code[i]=load;code.Insert(i+1,new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(CompanionHooks),nameof(ProjectileSyncOwner))));gates++;
            }
            if(gates!=1 || sends!=1)throw new InvalidOperationException("Companion projectile sync tail ABI: "+gates+"/"+sends);
            return code;
        }
        private static bool Send(byte[] data)
        {
            if(Main.netMode==1 && current==null && data!=null && data.Length>=3 && data[2]==38)host?.HumanPassword(data);
            if(Main.netMode==1 && current==null && data!=null && data.Length>=3 && data[2]==154)host?.PrimaryPingSent();
            if(Main.netMode==1 && current==null && data!=null && data.Length>=7 && data[2]==31)
                host?.OpeningHeldChest(BitConverter.ToInt16(data,3), BitConverter.ToInt16(data,5));

            if (current?.SuppressSend == true) return false;
            if (current?.FishStorageConnection != null && !ReferenceEquals(current.FishStorageConnection, current.Actor.Connection)) return false;
            if(Main.netMode!=1 || current==null || current.Actor.Connection==null)return true;
            int length=data[0]|data[1]<<8;var copy=new byte[length];Buffer.BlockCopy(data,0,copy,0,length);
            var connection = current.Actor.Connection;
            bool teleport = copy[2] == 65;
            bool fishDeposit = current.FishStorageSourceCount != 0 && copy[2] == 85;
            if (fishDeposit)
            {
                // Native 5s only mirror these sources. Exactly this 85 can
                // credit the world, and only after every source frame made it
                // into the same ordered connection. Relay throws are ambiguous.
                if (current.FishStorageSourcesAccepted != current.FishStorageSourceCount) return false;
                current.FishStorageMayHaveSent = true;
            }
            if (teleport) host.ObserveWormholeSend(current.Actor, copy, null);
            if (copy.Length == 4 && copy[2] == 73) host.PrepareChatItemTeleportRequest(current.Actor, copy[3]);
            if (copy[2] == 21)
            {
                if (current.ManualDrop) current.DropAttempted=true;
                host.PrepareTaskShimmerDrop(current.Actor);
            }
            // Tile placement precedes the transport call. A rejected or
            // throwing send must not make the local prediction authoritative.
            if (copy[2] == MessageID.TileManipulation || copy[2] == MessageID.PlaceObject)
                HostCompanions.ObserveStepPrediction(current.Actor, copy);
            try { current.PacketAccepted = connection.TrySend(copy); }
            catch (CompanionConnection.SendQueueFullException) when ((teleport || fishDeposit) && !connection.IsRelay)
            {
                if (teleport) host.ObserveWormholeSend(current.Actor, copy, false);
                if (fishDeposit) current.FishStorageMayHaveSent = false;
                throw;
            }
            if (current.PacketAccepted && copy[2]==MessageID.PlayerSpawn && copy.Length>3 && copy[3]==current.Actor.Body.whoAmI)
                current.SpawnAcceptedBy=connection;
            if (fishDeposit) current.FishStorageMayHaveSent = current.PacketAccepted;
            if (current.FishStorageSourceCount != 0 && copy[2] == 5 && current.PacketAccepted) current.FishStorageSourcesAccepted++;
            if (teleport) host.ObserveWormholeSend(current.Actor, copy, current.PacketAccepted);
            if(current.PacketAccepted)
            {
                if (current.ManualDrop && copy[2]==21) current.DropAccepted=true;
                host.ObserveTaskWorldSend(current.Actor,copy);
                HostCompanions.ObserveStepSend(current.Actor,copy);
                if (copy[2] == 61) host.ObserveDukeSend(current.Actor,copy);
                host.RecordActorPacket(current.Actor,copy);
            }
            return false;
        }
        private static bool Packet(MessageBuffer __instance,int start,int length,ref int messageType,out byte __state)
        {
            __state = 0;
            if (Main.netMode != 1 || host == null) return true;
            if (host.Decoding == null && length > 0)
            {
                byte kind = __instance.readBuffer[start];
                if (__instance.whoAmI == 256)
                {
                    var data = __instance.readBuffer;
                    if (kind == 3 && Netplay.Connection?.State == 1 || kind == 7 && Netplay.Connection?.State == 3)
                        __state = 1;
                    else if (kind == MessageID.SyncProjectile && length >= 23 &&
                        BitConverter.ToInt16(data, start + 21) == ProjectileID.SlushBall)
                    {
                        var key = (ProjectileKey)BitConverter.ToInt32(data, start + 1);
                        if (key.Spawner == 255 && key.Index < Main.maxProjectiles && !key.TryGet(out _)) __state = 2;
                    }
                    else if (kind == MessageID.TileManipulation && length >= 8)
                    {
                        int x = BitConverter.ToInt16(data, start + 2), y = BitConverter.ToInt16(data, start + 4);
                        if (data[start + 1] == 1 && BitConverter.ToInt16(data, start + 6) == TileID.Slush &&
                            CompanionNativeContact.Loaded(x, y) && !Main.tile[x, y].active()) __state = 4;
                        if (data[start + 1] == 14 && CompanionNativeContact.Loaded(x, y) && Main.tile[x, y].halfBrick())
                            __state = 5;
                    }
                    else if (kind == MessageID.SyncItem && length >= 25)
                    {
                        int slot = BitConverter.ToInt16(data, start + 1);
                        if ((uint)slot < (uint)Main.maxItems && Main.item[slot].IsAir) __state = 6;
                    }
                }
                if (kind == 154 && host.PrimaryPingReceived()) { messageType = 154; return false; }
            }
            if (host.AcceptPrimary(__instance.readBuffer,start,length)) return true;
            messageType = __instance.readBuffer[start];
            if (Netplay.Connection != null) Netplay.Connection.TimeOutTimer = 0;
            return false;
        }
        private static void PacketAfter(MessageBuffer __instance,int start,int length,int messageType,bool __runOriginal,byte __state)
        {
            if (!__runOriginal || Main.netMode != 1 || host == null || host.ReadingObservation || host.Decoding != null) return;
            if (messageType == 3 && __state == 1) host.HumanAccepted();
            if (messageType == 7 && __state == 1) host.HumanWorldArrived();
            if (messageType == 66 && length >= 4 && BitConverter.ToInt16(__instance.readBuffer,start+2)>0)
                host.SharedHealApplied(__instance.readBuffer[start+1]);
            if (messageType == 23 || messageType == 28 || messageType == 54 || messageType == 60) host.PrimaryNpcApplied(__instance.readBuffer,start,length);
            if (__instance.whoAmI == 256)
            {
                var data = __instance.readBuffer;
                if (messageType == MessageID.SyncProjectile && __state == 2)
                {
                    var key = (ProjectileKey)BitConverter.ToInt32(data, start + 1);
                    if (key.TryGetActive(out var projectile)) host.ObserveGuestMineSlushBirth(projectile);
                }
                if (messageType == MessageID.TileManipulation && __state == 4)
                    host.ObserveGuestMineSlushPlacement(new Point(BitConverter.ToInt16(data, start + 2),
                        BitConverter.ToInt16(data, start + 4)));
                if (messageType == MessageID.TileManipulation && __state == 5)
                    host.ObserveGuestMineSlushLeveled(new Point(BitConverter.ToInt16(data, start + 2),
                        BitConverter.ToInt16(data, start + 4)));
                if (messageType == MessageID.SyncItem && __state == 6)
                    host.ObserveGuestWorldProductBirth(Main.item[BitConverter.ToInt16(data, start + 1)]);
                if (messageType == MessageID.KillProjectile && length >= 13)
                {
                    var key = (ProjectileKey)BitConverter.ToInt32(data, start + 1);
                    if (key.Spawner == 255 && key.Index < Main.maxProjectiles &&
                        key.TryGet(out var projectile) && projectile.type == ProjectileID.SlushBall)
                        host.ObserveGuestMineSlushEnd(projectile, new Vector2(BitConverter.ToSingle(data, start + 5),
                            BitConverter.ToSingle(data, start + 9)));
                }
                if (messageType == 32) host.ObserveTaskChestPrimary(__instance.readBuffer, start, length);
                if (messageType == 33) host.OpenedHeldChest();
                if (messageType == 80 && length == 4)
                    host.ObserveTaskChestLease(__instance.readBuffer[start + 1], BitConverter.ToInt16(__instance.readBuffer, start + 2), closeFrame: true);
                if (messageType == 14 && length == 3 && __instance.readBuffer[start + 2] == 0)
                    host.ObserveTaskChestLease(__instance.readBuffer[start + 1], -1);
            }
            int tileOffset = messageType == 17 ? 2 : messageType == 48 || messageType == 59 || messageType == 63 ||
                messageType == 64 || messageType == 79 ? 1 : -1;
            if (__instance.whoAmI == 256 && ReferenceEquals(__instance, NetMessage.buffer[256]))
            {
                var data = __instance.readBuffer;
                if (messageType == MessageID.SyncItem && __state == 6 &&
                    (data[start+22] & 3) == (byte)NewItemOwnership.ReserveForLocalPlayer)
                    host.TaskBlueprint()?.ObserveDemolitionDrop(BitConverter.ToInt16(data,start+1),true);
                if (messageType == 22 && length >= 4)
                    host.TaskBlueprint()?.ObserveDemolitionDrop(BitConverter.ToInt16(data,start+1),false);
                if (messageType == 34 && length >= 10 && (data[start+1] == 1 || data[start+1] == 3 || data[start+1] == 5) ||
                    messageType == MessageID.TileManipulation && length >= 9 && data[start+1] == 20 && BitConverter.ToInt16(data,start+6) == 0)
                    host.ObserveContainerRemoval(data[start+1],BitConverter.ToInt16(data,start+2),BitConverter.ToInt16(data,start+4));
                if (messageType == MessageID.TileManipulation || messageType == MessageID.PlaceObject)
                    host.ObserveStepEcho(__instance.readBuffer, start, length);
                else if (messageType == MessageID.AreaTileChange && length >= 8)
                {
                    var bytes = __instance.readBuffer;
                    int x = BitConverter.ToInt16(bytes, start + 1), y = BitConverter.ToInt16(bytes, start + 3);
                    if (WorldGen.InWorld(x, y, 3))
                        CompanionPendingSteps.ReconcileArea(new Rectangle(x, y, bytes[start + 5], bytes[start + 6]));
                }
            }
            if (tileOffset >= 0 && length >= tileOffset + 4)
                host.ObserveTaskWorldTile(BitConverter.ToInt16(__instance.readBuffer,start+tileOffset),
                    BitConverter.ToInt16(__instance.readBuffer,start+tileOffset+2));
        }
        private static bool ObservationPending(ref int damage,ref bool phaseChange)
        {if(host==null || !host.ReadingObservation)return true;damage=0;phaseChange=false;return false;}
        private static bool ObservationVisual(){return host==null || !host.ReadingObservation;}
        private static bool CompanionIsStackingItems(Player __instance, ref bool __result)
        {
            var actor = host?.Owned(__instance);
            if (actor == null || host.LiveStorageSlots(actor) == 0) return true;
            // Vanilla clears empty lock flags while querying. A real AI chest
            // withdrawal holds just such an empty destination until its reply;
            // only its owner may release it. All other bodies keep vanilla.
            __result = true;
            return false;
        }

        private static bool BeforeEmptyPickup(Player __instance,int i,ref bool __result,out HostCompanions.FishingGearLoan __state)
        {
            __state=null;
            var actor=host?.Owned(__instance);
            if(actor==null)return true;
            if(host.TaskChestSourceHeld(actor,i)){__result=false;return false;}
            __state=PickupLoan(actor,__instance.inventory,i);
            return true;
        }

        private static void BeforeVoidPickup(Player __instance,Item[] inv,int i,out HostCompanions.FishingGearLoan __state)
        {
            var actor=host?.Owned(__instance);
            __state=actor==null?null:PickupLoan(actor,inv,i);
        }

        private static HostCompanions.FishingGearLoan PickupLoan(HostCompanions.Actor actor,Item[] array,int slot)
        {
            if(array[slot].type!=0)return null;
            foreach(var loan in actor.FishingLine.Gear.Loans)
                if(loan.DisplacedType==0 && loan.SourceSlot==slot && ReferenceEquals(loan.Source,array) &&
                    ReferenceEquals(loan.Pickup??loan.Displaced,array[slot]))return loan;
            return null;
        }

        private static Exception AfterEmptyPickup(HostCompanions.FishingGearLoan __state,Item returnItem,Exception __exception)
        {
            // This exact GetItem write precedes the text/achievement
            // tail. Never infer a native pickup from an equal replacement.
            if(__state!=null && ReferenceEquals(__state.Source[__state.SourceSlot],returnItem))
                __state.Pickup=returnItem;
            return __exception;
        }

        private static bool CompanionStoragePickupSlot(Player __instance, int i, ref bool __result)
        {
            // Both original GetItem fills can bypass the native chest lock.
            // Check the actual AI lease and let vanilla try the other slots.
            var actor = host?.Owned(__instance);
            if (actor == null || !host.TaskChestSourceHeld(actor, i)) return true;
            __result = false;
            return false;
        }
        private static bool CompanionCoinSource(Player __instance, int __0)
        {
            var actor = host?.Owned(__instance);
            return actor == null || !host.TaskChestSourceHeld(actor, __0);
        }

        private static int CompanionCoinMergeLimit(Item target, Player body, int slot) =>
            CompanionCoinSource(body, slot) ? target.maxStack : Int32.MinValue;

        private static IEnumerable<CodeInstruction> CompanionCoinDestinations(IEnumerable<CodeInstruction> input)
        {
            var code = input.ToList();
            var limit = AccessTools.Field(typeof(Item), nameof(Item.maxStack));
            int at = code.FindIndex(instruction => instruction.LoadsField(limit));
            if (at < 3 || code.FindIndex(at + 1, instruction => instruction.LoadsField(limit)) >= 0 ||
                code[at - 1].opcode != OpCodes.Ldelem_Ref || code[at - 2].opcode != OpCodes.Ldloc_0 ||
                !code[at - 3].LoadsField(AccessTools.Field(typeof(Player), nameof(Player.inventory))))
                throw new InvalidOperationException("Companion coin merge destination layout changed.");
            // Native upgrades an admitted stack in place, then scans other
            // slots and may recurse. A reserved destination is full only for
            // this merge; keep the original conversion and any legal merge.
            var body = new CodeInstruction(OpCodes.Ldarg_0);
            body.labels.AddRange(code[at].labels); body.blocks.AddRange(code[at].blocks);
            code[at] = body;
            code.InsertRange(at + 1, new[] { new CodeInstruction(OpCodes.Ldloc_0),
                CodeInstruction.Call(typeof(CompanionHooks), nameof(CompanionCoinMergeLimit)) });
            return code;
        }

        private static bool Save()
        {
            if(current==null)return true;
            // KillMe's request saves this role through its own archive. The
            // human save outlet remains fully active outside this exact scope.
            host.ObserveDeath(current.Actor);return false;
        }
        private static void Leaving(){host?.EndNativeWorld(saveAndQuit:true);}
        private static void ItemOwner(WorldItem __instance)
        {
            if(host==null || !host.HasActors || Main.netMode!=0 || !__instance.active || __instance.instanced || __instance.timeToKeepReservation>0 || __instance.shimmerTime>0 || __instance.grabDelayTime>0 && __instance.grabDelayPlayer==255)return;
            // Single-player vanilla reserves every drop for its one human.
            // Use the same native nearest/space eligibility for the additional
            // local bodies. No inventory or world stack is copied here.
            int chosen = Main.myPlayer;
            float best = Single.MaxValue;
            float pickupX = __instance.Center.X;
            var real = Main.LocalPlayer;
            if (real != null && real.active && !real.dead && host.OwnerDropSpace.CanPull(real, __instance))
                best = Distance(real);
            foreach (var actor in host.ActiveActors)
            {
                var player = actor.Body;
                if (!actor.Ready || actor.Closing || !player.active || player.dead ||
                    __instance.grabDelayTime > 0 && __instance.grabDelayPlayer == player.whoAmI) continue;
                float distance = Distance(player);
                if (!(distance < best) || !actor.DropSpace.CanPull(player, __instance)) continue;
                best = distance;
                chosen = player.whoAmI;
            }
            __instance.playerIndexTheItemIsReservedFor = chosen;

            float Distance(Player player) => Math.Abs(player.Center.X - pickupX) +
                Math.Abs(player.Center.Y - __instance.position.Y - __instance.height);
        }
        private static int OwnerForUse(Player p){return host?.Owned(p)!=null?p.whoAmI:Main.myPlayer;}
        private static void ReplaceOwner(List<CodeInstruction> code,int at)
        {
            var prior=code[at];var load=new CodeInstruction(OpCodes.Ldarg_0);load.labels.AddRange(prior.labels);load.blocks.AddRange(prior.blocks);code[at]=load;code.Insert(at+1,new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(CompanionHooks),nameof(OwnerForUse))));
        }
        private static IEnumerable<CodeInstruction> UpdateGates(IEnumerable<CodeInstruction> input)
        {
            var c=input.ToList();var field=AccessTools.Field(typeof(Main),"myPlayer");int falls=0,lavas=0,contacts=0,expiredBuffs=0;
            for(int i=c.Count-1;i>=0;i--)if(c[i].LoadsField(field))
            {
                int branch=-1;for(int j=i+1;j<Math.Min(c.Count,i+7);j++)if(c[j].opcode.FlowControl==FlowControl.Cond_Branch && c[j].operand is Label){branch=j;break;}
                if(branch<0)continue;var label=(Label)c[branch].operand;int end=c.FindIndex(branch+1,x=>x.labels.Contains(label));if(end<=branch)continue;
                bool damage=false,fall=false,lava=false,other=false,delBuff=false,buffTime=false;
                for(int j=branch+1;j<end;j++)
                {
                    var f=c[j].operand as FieldInfo;if(f!=null){fall|=f.Name=="fallStart2";lava|=f.Name=="lavaTime";buffTime|=f.Name=="buffTime";}
                    var method=c[j].operand as MethodInfo;if(method==null)continue;string name=method.Name;
                    damage|=name=="Hurt";
                    delBuff|=name=="DelBuff";
                    other|=name=="CopyInto" || name=="ResetControls" || name=="SmartCursorLookup" || name=="ItemCheck" || name=="Update_NPCCollision" || name=="InputTextSign" || name=="InputTextChest";
                }
                // These two original body-only blocks own fall and lava
                // damage. The much larger local UI/NPC block is never widened.
                if(damage && !other && (fall || lava)){ReplaceOwner(c,i);if(fall)falls++;if(lava)lavas++;}
                else if(delBuff && buffTime && !damage && !other){ReplaceOwner(c,i);expiredBuffs++;}
            }
            foreach(var instruction in c)if(instruction.Calls(AccessTools.Method(typeof(Player),"GrappleMovement"))){instruction.opcode=OpCodes.Call;instruction.operand=AccessTools.Method(typeof(CompanionHooks),nameof(ContactThenGrapple));contacts++;}
            // UpdateBuffs decrements locally; this separate original Update
            // block owns DelBuff/compaction after expiry. Neither is replayed.
            if(falls!=1 || lavas!=1 || contacts!=1 || expiredBuffs!=1)throw new InvalidOperationException("Companion native survival layout changed: fall="+falls+" lava="+lavas+" contact="+contacts+" buffs="+expiredBuffs);
            ExtendActiveBodyUpdate(c);
            ExtendMobilityUpdate(c);
            return c;
        }
        private static void ContactThenGrapple(Player p)
        {
            var a=host?.Owned(p);
            if(a!=null && a.Ready && !a.Closing && !p.dead)
                using(Enter(a,a.Aim))
                {p.Update_NPCCollision();if(!p.shimmering){var tile=(Collision.HurtTile)hurtTile.Invoke(p,null);if(tile.type>=0)touchDamage.Invoke(p,new object[]{tile.type,tile.x,tile.y});}shimmer.Invoke(p,null);if(!a.Mobility.SkipCancelledCartPull)p.GrappleMovement();}
            else p.GrappleMovement();
        }
        private static Player SpawnLocal(){return Spawning??Main.LocalPlayer;}
        private static void ActorTeleportBefore(Player __instance,out Vector2 __state) => __state=__instance.position;
        private static void ActorTeleportAfter(Player __instance,Vector2 __state,int Style,int extraInfo,bool __runOriginal)
        {
            if (!__runOriginal || !(host?.Owned(__instance) is HostCompanions.Actor actor)) return;
            if (__instance.position != __state) host.RefreshTeleportedEnvironment(actor);
            if (ReferenceEquals(CurrentActor,actor)) host.ObserveChatItemTeleport(actor,__state,Style,extraInfo);
        }
        private static void OwnerSpawnAfter(Player __instance, PlayerSpawnContext context, bool __runOriginal)
        {
            // An original recall/revival may place the owner at the very
            // same coordinates. It still starts a new observed trail segment.
            if (__runOriginal && !__instance.dead && (context == PlayerSpawnContext.RecallFromItem ||
                context == PlayerSpawnContext.ReviveFromDeath || context == PlayerSpawnContext.TeamSwap))
                host?.ObserveOwnerWarp(__instance);
        }
        private static bool ItemRecallBefore(Player __instance,PlayerSpawnContext context)
        {
            var actor=current?.Actor;
            if(context!=PlayerSpawnContext.RecallFromItem || actor==null || Spawning!=null ||
                !ReferenceEquals(actor.Body,__instance))return true;
            host.RecallFromItem(actor,current.HumanIndex);
            return false;
        }

        private static int PresentationPlayer(){return current?.HumanIndex??Main.myPlayer;}
        private static IEnumerable<CodeInstruction> TeleportPresentation(IEnumerable<CodeInstruction> instructions)
        {
            var code=instructions.ToList();
            int camera=code.FindIndex(c=>c.Calls(AccessTools.Method(typeof(Main),nameof(Main.StartCameraTransitionForPlayerTeleport))));
            var local=AccessTools.Field(typeof(Main),nameof(Main.myPlayer));
            int check=camera<0?-1:code.FindLastIndex(camera,c=>c.LoadsField(local));
            if(check<0 || code[check+1].opcode!=OpCodes.Bne_Un && code[check+1].opcode!=OpCodes.Bne_Un_S)
                throw new InvalidOperationException("Companion teleport camera receiver changed.");
            // Teleport checks local identity specifically for the camera,
            // black fade and map redraw here. Physics, spectating, pressure
            // plates and the decoder's ACK keep their native owning player.
            code[check].opcode=OpCodes.Call;code[check].operand=AccessTools.Method(typeof(CompanionHooks),nameof(PresentationPlayer));
            return code;
        }
        private static IEnumerable<CodeInstruction> SpawnLocals(IEnumerable<CodeInstruction> input)
        {var getter=AccessTools.PropertyGetter(typeof(Main),"LocalPlayer");foreach(var c in input){if(c.Calls(getter))c.operand=AccessTools.Method(typeof(CompanionHooks),nameof(SpawnLocal));yield return c;}}
        internal static bool AllowItemPacket(HostCompanions.Actor a,byte[] packet){return host!=null && host.AcceptItemPacket(a,packet);}
    }
}
