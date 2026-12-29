using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using HarmonyLib;
using JueMingR.Features.Companions;
using JueMingR.Features.Items;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Hotkeys;
using JueMingR.Platform.Items;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.ID;
using Terraria.IO;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionSharedRosterChecks
    {
        private static Guid heldProfile;
        private static ManualResetEventSlim saveEntered, allowSave;

        internal static void Run(object context)
        {
            NativeCombatAimChecks.Initialize();
            new Harmony("JueMingR.Tests.QuickItemOutlets").Unpatch(AccessTools.Method(typeof(Player), "Spawn"),
                HarmonyPatchType.Prefix, "JueMingR.Tests.QuickItemOutlets");
            Main.spawnTileX = 60; Main.spawnTileY = 58;
            Main.leftWorld = Main.topWorld = 0; Main.rightWorld = Main.maxTilesX * 16; Main.bottomWorld = Main.maxTilesY * 16;
            for (int x = 2; x < 118; x++) { Main.tile[x, 60].active(true); Main.tile[x, 60].type = TileID.Stone; }
            NativeCompanionCoreLifecycleChecks.PrepareHuman();
            var host = Get(context, "Companions");
            var profiles = Get(host, "profiles");
            var humanA = Main.ActivePlayerFileData;
            var humanB = new PlayerFileData(Path.Combine(Terraria.Program.SavePath, "other-local-character.plr"), true)
            { Player = new Player { whoAmI = Main.myPlayer, active = true, name = "另一真人" } };
            void Update() { NativeQuickItemChecks.BeginWorldStep(); Call(context, "UpdateRuntime"); }
            void Saved(Guid profileId) => NativeQuickItemChecks.Until(() => { Update(); return (bool)Call(profiles, "IsSaved", profileId); });
            CompanionProfile[] Roster() => ((IEnumerable)Get(host, "Profiles")).Cast<CompanionProfile>().ToArray();

            NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return (bool)Get(profiles, "Ready"); });
            Require((bool)Call(host, "Create", "共享交割"), "first eligible human can create a shared companion");
            var id = (Guid)Get(host, "LastCreatedId");
            Saved(id);
            var profile = Roster().Single(value => value.Id == id);
            Require((bool)Call(host, "Join", id), "first human joins the saved profile");
            Require((string)Call(host, "RenameBlock", profile) == "需要AI退出世界", "an edit opened before Join no longer has write permission");
            var body = (Player)Call(host, "GetBody", id);
            body.inventory[12].SetDefaults(ItemID.Wood); body.inventory[12].stack = 27;
            long session = (long)Get(host, "CreationSessionToken"), activation = (long)Call(host, "ActivationGeneration", id);
            var gesture = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionItemGesture", true);
            Require((bool)Call(host, "ItemGesture", id, false, CompanionInventoryArea.Inventory, 12, Enum.Parse(gesture, "Left")) &&
                (bool)Get(host, "HasItemGesture") && body.inventory[12].stack == 27, "the current human holds a reversible item draft");

            var barrier = new Harmony("JueMingR.Tests.SharedRosterSaveBoundary");
            var archive = Get(Get(profiles, "manager"), "archive");
            using (saveEntered = new ManualResetEventSlim())
            using (allowSave = new ManualResetEventSlim())
            {
                heldProfile = id;
                barrier.Patch(AccessTools.Method(archive.GetType(), "SaveExisting"), prefix: new HarmonyMethod(
                    AccessTools.Method(typeof(NativeCompanionSharedRosterChecks), nameof(BeforeSave))));
                try
                {
                    humanB.SetAsActive();
                    Require(Roster().Length == 0 && !(bool)Get(host, "HasItemGesture"),
                        "a genuine file replacement revokes the old command/draft before the next update");
                    Update();
                    Require(saveEntered.Wait(5000) && !body.active, "the original body detached and its exact save is in flight");
                    var shared = Roster().Single();
                    Require((string)Call(host, "RenameBlock", shared) == "需要AI退出世界", "recall with a save in flight still owns the activation");
                    Require(shared.OwnerId == profile.OwnerId && shared.Id == id && !ReferenceEquals(humanA.Player, humanB.Player) &&
                        (long)Get(host, "CreationSessionToken") != session &&
                        !(bool)Call(host, "WeaponSelectionCurrent", id, session, activation, profile.DataEpoch, body) &&
                        !(bool)Call(host, "Join", id) && !(bool)Call(host, "DeleteCompanion", profile.OwnerId, id, session),
                        "the second eligible human sees the same physical profile, without old permission or a second live body");
                    allowSave.Set();
                    NativeQuickItemChecks.Until(() => { Update(); return !((IDictionary)Get(host, "actors")).Contains(id); });
                    var command = Call(host, "Rename", Roster().Single(), Get(host, "CreationSessionToken"), "交割改名");
                    Require(!(bool)Call(host, "Join", id), "a pending name cannot race a new activation");
                    NativeQuickItemChecks.Until(() => { Update(); return (bool)Get(command, "Completed"); });
                    Require(GetOptional(command, "Error") == null && (bool)Call(host, "Join", id), "the second human can join after the original save and rename are confirmed");
                    var received = (Player)Call(host, "GetBody", id);
                    Require(!ReferenceEquals(received, body) && received.name == "交割改名" && received.inventory[12].type == ItemID.Wood && received.inventory[12].stack == 27,
                        "one latest native inventory survives the change of human and the abandoned transfer draft");
                    Require((bool)Call(host, "Recall", id), "second human can recall the shared companion");
                    NativeQuickItemChecks.Until(() => { Update(); return !((IDictionary)Get(host, "actors")).Contains(id); });

                    var serverFile = new PlayerFileData(Path.Combine(Terraria.Program.SavePath, "server-role.plr"), false) { Player = humanB.Player };
                    serverFile.MarkAsServerSide(); serverFile.SetAsActive(); Update();
                    Require(Roster().Length == 0 && !(bool)Call(host, "Join", id) && !(bool)Get(host, "CanCreate"),
                        "a server-controlled role gains no management from the shared roster");
                    humanA.SetAsActive(); Update();
                    var restored = Roster().Single();
                    Require(restored.Id == id && restored.OwnerId == profile.OwnerId && ((Player)Call(host, "GetBody", id)).inventory[12].stack == 27,
                        "returning to a legal human reads the same updated roster entry");
                    NativeCompanionPersistenceChecks.CheckRename(profiles, restored);
                }
                finally
                {
                    allowSave.Set();
                    barrier.UnpatchAll(barrier.Id);
                    heldProfile = Guid.Empty;
                    humanA.SetAsActive(); Update();
                }
            }
            CheckLegacyBindings(host, profiles, Get(context, "Shell"), Roster().Single());
            Console.WriteLine("PASS shared roster: original file and cloud-role handoff, pending save and old draft, unchanged profile ID and native items, server-role refusal.");
        }

        private static void CheckLegacyBindings(object host, object profiles, object shell, CompanionProfile seed)
        {
            var keys=Get(shell,"hotkeys");
            // Add pre-existing same-name files to the isolated install. Request
            // the real roster worker so the Host filters both v3 selections.
            var id = new Guid("012abc11223344556677889900112233");
            var sibling = new Guid("aabbcc11223344556677889900112233");
            string path = NativeCompanionPersistenceChecks.WriteLegacySelection(seed, id);
            string other = NativeCompanionPersistenceChecks.WriteLegacySelection(seed, sibling);
            var original = File.ReadAllBytes(path);
            var manager = (CompanionProfileManager)Get(profiles, "manager");
            void Wait(Func<bool> done) => NativeQuickItemChecks.Until(() => { manager.Pump(); return done(); });
            Call(manager, "LoadRoster");
            Wait(() => !manager.Loading);
            var before = manager.Find(id);
            const string label = "小白 · 012abc";
            string Caption(CompanionProfile target) => (string)AccessTools.Method(host.GetType(), "ProfileLabel",
                new[] { typeof(CompanionProfile) }).Invoke(host, new object[] { target });
            Require(manager.CanCreate && before.Name == "小白" && before.Behavior.MainWeapons.Length == 0 &&
                Caption(before) == label, "filtered legacy profile uses a disambiguated caption");

            var bindings = (HotkeyBindings)Get(keys, "Bindings");
            var registry = (HotkeyRegistry)Get(keys, "Registry");
            void Refresh(Guid selected) => Call(Get(keys, "CompanionSettings"), "Refresh", host, bindings, selected);
            string prefix = "companions.profile." + seed.OwnerId.ToString("N") + "." + id.ToString("N") + ".";
            string life = prefix + "life";
            Refresh(id);
            Require(HotkeyChord.TryCreate((int)Keys.F19, HotkeyModifiers.None, out var chord, out _), "F19 chord");
            Require(bindings.TrySet(life, chord, null, out long binding, out _), "bind the old duplicate's recovery key");
            Wait(() => { bindings.Poll(); return !bindings.Busy; });
            Require(bindings.CompletionSucceeded && bindings.CompletionId == binding, "original binding saved");
            Refresh(id);
            // A third character can take a generated caption literally. Reserve
            // that suffix through durable deletion, without stealing the key.
            var session = Get(host, "CreationSessionToken");
            var literal = (CompanionRename)Call(host, "Rename", manager.Find(seed.Id), session, label);
            Wait(() => literal.Completed);
            Refresh(id);
            Require(literal.Error == null && Caption(manager.Find(seed.Id)) == label &&
                Caption(before) == label + "1" && Caption(manager.Find(sibling)) == "小白 · aabbcc" &&
                registry.Find(life).Name.StartsWith(label + "1 · ", StringComparison.Ordinal) && chord.Equals(bindings.Get(life)),
                "a literal caption extends only the colliding old profile's display and bound hotkey");
            Require(manager.RequestDeletion(seed.OwnerId, seed.Id), "request deletion of the literal caption");
            Wait(() => manager.Deletions.Single().FilesRemoved);
            Refresh(id);
            Require(Caption(before) == label + "1" && registry.Find(life).Name.StartsWith(label + "1 · ", StringComparison.Ordinal),
                "the cleanup receipt still owns its literal label");
            manager.FinishDeletion(seed.OwnerId, seed.Id);
            Wait(() => manager.IsDeletionComplete(seed.Id));
            Refresh(id);
            Require(Caption(before) == label && registry.Find(life).Name.StartsWith(label + " · ", StringComparison.Ordinal),
                "finished deletion releases the short caption");
            var old = registry.Find(life);
            var recall = registry.Find(prefix + "wormhole");
            // No Pump between acceptance and the lock assertions. A fast disk
            // cannot publish a result here or change which state is exercised.
            var rename = (CompanionRename)Call(host, "Rename", before, session, label);
            Require(!old.CanConfigure && !recall.CanConfigure && !registry.Find(prefix + "fishing").CanConfigure &&
                !bindings.TrySet(life, null, null, out _, out _) && !bindings.TrySet(prefix + "wormhole", chord, null, out _, out _) &&
                !bindings.Busy && chord.Equals(bindings.Get(life)), "rename fences binding edits and clears until receipt");
            Wait(() => rename.Completed);
            var live = manager.Find(id);
            Require(rename.Error == null && live.Name == label && !old.Invoke(HotkeyContext.SinglePlayer) &&
                !recall.CanConfigure, "old callbacks refuse a renamed identity before refresh");
            NativeCompanionPersistenceChecks.VerifyLegacyRename(path, original, live);
            Refresh(id);
            Require(registry.Find(life).CanConfigure && registry.Find(prefix + "wormhole").CanConfigure &&
                registry.Find(life).Name == old.Name && !ReferenceEquals(registry.Find(life), old),
                "unchanged display text cannot keep an old name closure");
            Refresh(Guid.Empty);
            var input = new HotkeyInput();
            var sample = new bool[HotkeyChord.KeyCount];
            input.Update(sample, true); sample[(int)Keys.F19] = true; input.Update(sample, true);
            bindings.Dispatch(input, HotkeyContext.SinglePlayer, true);
            Wait(() => manager.IsSaved(id));
            Require(manager.Find(id).Behavior.HealthRecoveryEnabled != live.Behavior.HealthRecoveryEnabled &&
                manager.Find(sibling).Revision == 7 && chord.Equals(bindings.Get(life)),
                "the original F19 toggles only its GUID with the pane closed");
            var next = (CompanionRename)Call(host, "Rename", manager.Find(id), session, "白猫");
            Wait(() => next.Completed);
            Require(next.Error == null && manager.Find(id).Name == "白猫", "ordinary save retired the raw legacy source");
            CheckNotices(host,shell,manager,manager.Find(id));

            var changed = File.ReadAllBytes(other);
            changed[changed.Length - 1] ^= 1;
            File.WriteAllBytes(other, changed);
            var conflict = (CompanionRename)Call(host, "Rename", manager.Find(sibling), session, "外改");
            Wait(() => conflict.Completed);
            Refresh(sibling);
            string otherLife = life.Replace(id.ToString("N"), sibling.ToString("N"));
            Require(conflict.Error != null && manager.RenameLock(sibling) != null &&
                changed.SequenceEqual(File.ReadAllBytes(other)) && !File.Exists(other + ".bak") &&
                !registry.Find(otherLife).CanConfigure && registry.Find(life).CanConfigure,
                "external replacement is preserved and only that profile remains protected");
            Console.WriteLine("PASS v3 filtered preference, exact backup, restart, duplicate-label F19, rename locks and external change.");
        }

        private static void CheckNotices(object host, object shell, CompanionProfileManager manager, CompanionProfile current)
        {
            Guid a=Guid.NewGuid(), b=Guid.NewGuid();
            NativeCompanionPersistenceChecks.WriteLegacySelection(current,a,Guid.NewGuid());
            NativeCompanionPersistenceChecks.WriteLegacySelection(current,b,Guid.NewGuid());
            Call(manager,"LoadRoster");
            NativeQuickItemChecks.Until(()=>{manager.Pump();return !manager.Loading;});
            object Join(Guid id)
            {
                Require((bool)Call(host,"Join",id),"join the actual roster entry for "+id);
                return Call(host,"Owned",Call(host,"GetBody",id));
            }
            void Recall(Guid id)
            {
                Require((bool)Call(host,"Recall",id),"retire notice actor");
                NativeQuickItemChecks.Until(()=>{Call(host,"Update",0UL);return !(bool)Call(host,"IsJoined",id);});
            }
            Require(manager.Find(a).OwnerId!=manager.OwnerId && manager.Find(b).OwnerId!=manager.OwnerId &&
                manager.Find(a).OwnerId!=manager.Find(b).OwnerId && current.OwnerId==manager.OwnerId,"A/B and creation owner C");
            object Pending()=>Call(host,"PendingFishNotice");
            var actor=Join(a);
            var body=(Player)Get(actor,"Body");
            // Inject the sent boundary as in the wire timeout fixture. Use the
            // real archive and expiry path while the window is closed.
            var connectionType=host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionConnection",true);
            using(var stream=(IDisposable)Activator.CreateInstance(connectionType,System.Reflection.BindingFlags.Instance|
                System.Reflection.BindingFlags.NonPublic,null,new object[]{(Action<byte[]>)(_=>{}),(Action)(()=>{})},null))
            {
                int mode=Main.netMode;
                try
                {
                    Main.netMode=1;
                    Set(actor,"Connection",stream);
                    NativeCompanionCraftQuitChecks.StageFish(host,actor,body);
                    var state=Get(Get(actor,"FishingLine"),"Storage");
                    Set(state,"ReceiveRemaining",0);
                    Call(host,"ExpireFishReceipts",actor);
                    Require(!body.inventoryChestStack[45] && body.inventory[45].stack==19,"expiry frees the old physical slot");
                }
                finally { Main.netMode=mode; Set(actor,"Connection",null); }
            }
            Call(host,"CaptureActorState",actor,null,null);
            var old=Pending();
            Require(manager.Find(a).FishingDepositUnconfirmedSlots==0 && old!=null && (Guid)Get(old,"Profile")==a,
                "a historical profile's own notice survives capture and first query");
            Call(host,"NotifyFishUnconfirmed",Join(b));
            Recall(b);
            Call(host,"NotifyFishUnconfirmed",Join(current.Id));
            Call(host,"NotifyFishUnconfirmed",actor);
            Call(host,"FishNoticeDisplayed",old);
            var merged=Pending();
            Require((Guid)Get(merged,"Profile")==a && (int)Get(merged,"Count")==2,"new C, B and stale A cannot retire merged A");
            var unavailable=(HashSet<Guid>)Get(manager,"unavailable");
            unavailable.Add(a);
            try
            {
                var next=Pending();
                Require((Guid)Get(next,"Profile")==b,"a temporarily isolated profile does not hide B");
                Call(host,"FishNoticeDisplayed",next);
                Require((Guid)Get(Pending(),"Profile")==current.Id,"B can be acknowledged out of queue order");
            }
            finally { unavailable.Remove(a); }
            Require(ReferenceEquals(Pending(),merged),"A returns after temporary unavailability");
            CheckNoticeWindow(host,shell,a,actor,body);
            CheckOwnerFishing(host,a,actor,body);
            Recall(a);
            Recall(current.Id);
        }

        private static readonly List<string> lines=new List<string>();
        private static bool failPass;
        private static int creations;
        private static bool Batch(Action __2)
        {
            __2();
            if(failPass)throw new InvalidOperationException("notice-batch-end");
            return false;
        }
        private static bool Text(string __0){lines.Add(__0);return false;}
        private static bool Panel()=>false;
        private static bool Open(){creations++;return false;}

        private static void CheckNoticeWindow(object host,object shell,Guid id,object actor,Player body)
        {
            var window=Get(shell,"CompanionUi");
            var renderer=Get(window,"renderer").GetType();
            var patch=new Harmony("JueMingR.Tests.NoticeBatch");
            var screen=new Vector2(1280,660);
            var layoutRenderer=Get(shell,"renderer");
            Call(layoutRenderer,"RefreshResources");
            Call(layoutRenderer,"Prepare",Get(shell,"State"),screen.X,screen.Y,1f);
            void Prepare()=>Call(window,"PrepareLayout",Matrix.Identity,screen);
            void Show()
            {
                NativeToolsUiChecks.Mouse(Vector2.Zero,false);
                Call(window,"Toggle",Get(Get(Get(shell,"State"),"Layout"),"Viewport"));
                Set(window,"selected",id);Set(window,"page",0);Call(window,"Invalidate");Prepare();
                Set(window,"bodyOffset",Get(window,"bodyMaximum"));Call(window,"Invalidate");Prepare();
            }
            void Draw(bool popup=false){lines.Clear();Call(window,"DrawNotice",popup);}
            object Pending()=>Call(host,"PendingFishNotice");
            void Sample(Vector2 p,bool left=false,bool right=false,params Keys[] keys)
            {
                Terraria.GameInput.PlayerInput.MouseInfo=new MouseState((int)p.X,(int)p.Y,0,
                    left?ButtonState.Pressed:ButtonState.Released,ButtonState.Released,
                    right?ButtonState.Pressed:ButtonState.Released,ButtonState.Released,ButtonState.Released);
                Call(window,"ProcessLayoutInput",true,new KeyboardState(keys),p,Matrix.Identity,screen,true,0);
            }
            Vector2 Point(string key)
            {
                var rect=Get(((IEnumerable)Get(window,"controls")).Cast<object>()
                    .Single(c=>((string)Get(c,"Key")).StartsWith(key+"/",StringComparison.Ordinal)),"Rect");
                return new Vector2((float)Get(rect,"X")+(float)Get(rect,"Width")/2,(float)Get(rect,"Bottom")-9);
            }
            void Expire()
            {
                Set(window,"fishNotice",null);
                ((System.Diagnostics.Stopwatch)Get(window,"fishNoticeClock")).Reset();
                Prepare();Draw();
            }
            try
            {
                // CPU doubles replace only the graphics batch/text sinks and
                // native fancy UI. Real window dispatch and inventory remain.
                foreach(string name in new[]{"Pass","Panel","Text"})
                    patch.Patch(AccessTools.Method(renderer,name),prefix:new HarmonyMethod(typeof(NativeCompanionSharedRosterChecks),name=="Pass"?"Batch":name));
                patch.Patch(AccessTools.Method(renderer.Assembly.GetType("JueMingR.TerrariaHost.F5.CompanionCreationSession"),"Open"),
                    prefix:new HarmonyMethod(typeof(NativeCompanionSharedRosterChecks),nameof(Open)));
                creations=0;
                Call(window,"Close");Show();
                var plus=Point("create");
                Sample(plus,true);Sample(plus);
                Require(creations==1 && !(bool)Get(window,"Visible"),"uncovered plus reaches the creation entry");
                Show();
                var first=Pending();
                Draw(true);
                Require(lines.Count==0 && ReferenceEquals(first,Pending()),"hotkey popup postpones the ticket");
                failPass=true;
                try { Draw();throw new Exception("missing notice failure"); }
                catch(System.Reflection.TargetInvocationException ex) when(ex.InnerException?.Message=="notice-batch-end"){}
                finally { failPass=false; }
                Require(ReferenceEquals(first,Pending()),"failed presentation keeps the ticket");
                Call(window,"Close");Show();
                Sample(plus,true);Sample(new Vector2(80,80),true);Draw();
                Require(lines.SequenceEqual(new[]{"小白","2 次存鱼未确认，请核对背包和箱子。"}) &&
                    !ReferenceEquals(first,Pending()),"successful A batch consumes exactly its name and count");
                Expire();Expire();Sample(plus);
                Require(creations==1 && Pending()==null,"a covered press cannot survive both notices while the pointer is away");
                Call(host,"NotifyFishUnconfirmed",actor);Prepare();Draw();
                Require(lines.Last()=="存鱼未确认，请核对背包和箱子。" && Pending()==null,"a later A ticket is independently displayed");
                Sample(plus,true);Sample(plus);
                Require(creations==1,"covered plus cannot open");
                var cell=Point("slot:False:Inventory:55");
                var original=body.inventory[55]=new Item(ItemID.Worm){stack=50};
                Prepare();
                foreach(var key in new[]{Keys.LeftShift,Keys.LeftControl,Main.FavoriteKey})
                {Sample(cell,true,false,key);Sample(cell);}
                Sample(cell,true);Sample(cell);Sample(cell,false,true);
                Require(!(bool)Get(host,"HasItemGesture") && ReferenceEquals(body.inventory[55],original) &&
                    !original.favorited && original.stack==50 && Call(window,"PrepareNativeSlotHover")==null,"covered real item stays intact");
                Expire();
                for(int i=0;i<40;i++)Sample(cell,false,true);
                Require(!(bool)Get(host,"HasItemGesture"),"no synthetic repeat when the layer disappears");
                Sample(cell);Sample(cell,false,true);
                Require(((Item)Get(host,"CursorItem")).stack==1,"fresh right click after expiry");
                Call(host,"NotifyFishUnconfirmed",actor);Prepare();Draw();Expire();
                for(int i=0;i<40;i++)Sample(cell,false,true);
                Require(((Item)Get(host,"CursorItem")).stack==1,"interrupted repeat preserves only the original draft");
                Sample(cell);Call(host,"CancelItemGesture");
                var coin=Point("slot:False:Inventory:50");
                body.inventory[50]=new Item(ItemID.GoldCoin){stack=5};
                const string feedback="当前操作已经结束，请先核对这名队友的背包和个人储存，再继续下一次物品整理操作。";
                Call(window,"ShowNotice",feedback);Prepare();Draw();
                Require(lines.SequenceEqual(new[]{feedback}) && (bool)Call(Get(window,"drawnNotice"),"Contains",coin.X,coin.Y),
                    "ordinary feedback really covers the final coin row");
                Sample(coin,true);Sample(coin);
                Require(!(bool)Get(host,"HasItemGesture") && body.inventory[50].stack==5,"ordinary feedback also owns the covered press");
                Sample(cell,true);Sample(cell);
                Require((bool)Get(host,"HasItemGesture"),"a different uncovered slot still opens its draft");
                Call(host,"CancelItemGesture");Sample(plus,true);Sample(plus);
                Require(creations==2 && !((bool)Get(window,"Visible")),"fresh plus reaches creation again");
                Console.WriteLine("PASS historical A/B/C notices, failed batch, stale merge, plus and inventory hold.");
            }
            finally { failPass=false;patch.UnpatchAll(patch.Id);Call(window,"Close"); }
        }

        private sealed class OwnerStore : IItemOperationPort
        {
            internal IItemOperationPort Port;
            internal readonly List<StoreItemsRequest> Sent=new List<StoreItemsRequest>();
            public ItemOperationOwnership Ownership=>Port.Ownership;
            public ItemOperationResult Execute(SellItemRequest request)=>throw new Exception("unexpected sale");
            public ItemOperationResult Execute(DiscardItemRequest request)=>throw new Exception("unexpected discard");
            public ItemOperationResult Execute(StoreItemsRequest request)
            {
                Sent.Add(request);
                var result=Port.Execute(request);
                Console.WriteLine("Owner storage "+string.Join(",",request.Sources.Select(i=>i.Slot+"="+i.Stack))+
                    " -> "+result.State+" "+result.ConfirmedQuantity+" "+result.Reason);
                return result;
            }
        }

        private static void CheckOwnerFishing(object host,Guid id,object actor,Player body)
        {
            Terraria.UI.ItemSorting.SetupWhiteLists();
            var player=Main.LocalPlayer;
            var gesture=host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionItemGesture", true);
            bool Click(bool owner,int slot)=>(bool)Call(host,"ItemGesture",id,owner,CompanionInventoryArea.Inventory,slot,Enum.Parse(gesture,"Left"));
            Require(player.inventory[38].IsAir && player.inventory[39].IsAir && Click(false,45) && Click(true,38) &&
                body.inventory[45].IsAir && player.inventory[38].stack==19,"manual receipt of the expired companion source");
            var items=Get(host,"OwnerItems");
            var world=(IItemObservationSource)Get(items,"World");
            var port=new OwnerStore{Port=(IItemOperationPort)Get(items,"Operations")};
            var select=new ItemAutomationFeature(world,port);
            select.OnSessionStarted();
            select.SetFishingStorage(world.SessionGeneration,91,1,0,true);
            int x=(int)(player.Center.X/16)+3,y=(int)(player.Center.Y/16);
            for(int i=0;i<2;i++)for(int j=0;j<2;j++)
            {
                var tile=Main.tile[x+i,y+j];
                tile.active(true);tile.type=TileID.Containers;
                tile.frameX=(short)(18*i);tile.frameY=(short)(18*j);
            }
            Main.chest[0]=null;
            Chest.CreateWorldChest(0,x,y);
            var chest=Main.chest[0];
            chest.item[0].SetDefaults(ItemID.Damselfish);
            // Control only the catch notification. The pickup merges in the
            // native player and the request reaches real local quick-stack.
            ItemInventoryObservation Observe()
            {
                object[] args={null};
                Require((bool)Call(world,"TryObserveAcquisition",args),"owner snapshot");
                return (ItemInventoryObservation)args[0];
            }
            void Catch(ulong tick)
            {
                select.RegisterFishingAcquisitions(91,new[]{new ItemIdentity(ItemID.Damselfish,0)},Observe(),tick);
                select.Update(tick);
            }
            player.inventory[39]=new Item(ItemID.Damselfish){stack=3};
            Require(player.GetItem(new Item(ItemID.Damselfish),new GetItemSettings(NoText:true,NoSound:true)).IsAir &&
                player.inventory[38].stack==20 && player.inventory[39].stack==3,"old and independent stacks before a new fishing invitation");
            Catch(0);
            Require(port.Sent.Count==1 && port.Sent[0].Sources.Single().Slot==39 && port.Sent[0].PersonalBankSlots==(1UL<<39) &&
                player.inventory[38].stack==20 && player.inventory[39].IsAir && chest.item[0].stack==4,
                "only the three independent fish reach storage");
            player.inventory[39]=new Item(ItemID.Damselfish){stack=3};
            NativeInventoryStackingChecks.OwnerFishWire(items,player,()=>Catch(15));
            Require(port.Sent.Count==2 && port.Sent[1].PersonalBankSlots==(1UL<<39),"same selection reaches the client sender");
            port.Sent.Clear();
            select.SetFishingStorage(world.SessionGeneration,92,2,ItemID.Damselfish,true);
            select.Update(30);
            Require(port.Sent.Count==0 && player.inventory[38].stack==20,"quest selection cannot revive mixed fish");
            void Left(int slot)
            {
                Main.mouseLeft=Main.mouseLeftRelease=true;
                Terraria.UI.ItemSlot.LeftClick(player.inventory,0,slot);
                Main.mouseLeft=false;
            }
            Main.mouseRight=Main.mouseRightRelease=true;
            Main.stackSplit=Main.superFastStack=0;
            Terraria.UI.ItemSlot.RightClick(player.inventory,0,38);
            Main.mouseRight=false;
            Left(39);
            var split=Observe();
            Require(player.inventory[38].stack==19 && player.inventory[39].stack==1 && Main.mouseItem.IsAir &&
                split.Slots[38].FishingStorageBlocked && split.Slots[39].FishingStorageBlocked,
                "both physical descendants of the native right split still carry the disputed quantity");
            select.Update(40);
            Require(port.Sent.Count==0,"neither part is a quest-storage candidate");
            var parts=new[]{player.inventory[38],player.inventory[39]};
            Left(39);
            Left(38);
            Require(player.inventory[38].stack==20 && player.inventory[39].IsAir && Main.mouseItem.IsAir,
                "the owner can merge both parts without automation taking over");
            // Refill the exhausted donor before any subsequent observation.
            // The original receiver is still disputed, the reused donor is not.
            var spent=parts.Single(part=>part.IsAir);
            spent.SetDefaults(ItemID.Damselfish);
            player.inventory[39]=spent;
            select.Update(50);
            Require(port.Sent.Count==1 && port.Sent[0].Sources.Single().Slot==39 && player.inventory[39].IsAir &&
                player.inventory[38].stack==20 && chest.item[0].stack==5,"an exhausted donor refilled with fresh fish can store again");
            Require(Click(true,38)&&Click(false,44)&&player.inventory[38].IsAir&&body.inventory[44].stack==20 &&
                !(bool)Call(host,"CanStoreFishSource",actor,44),"manual return succeeds without authorizing an automatic resend");
            player.inventory[38]=new Item(ItemID.Damselfish){stack=20};
            select.Update(60);
            Require(port.Sent.Count==2 && port.Sent[1].Sources.Single().Slot==38 && player.inventory[38].IsAir &&
                chest.item[0].stack==25,"same slot, type and count are not evidence against an independent stack");
            // Deliberately publish provenance between observation and commit,
            // holding all ordinary admission fields and the item itself fixed.
            player.inventory[39]=new Item(ItemID.Damselfish){stack=2};
            var before=Observe();
            var stale=new StoreItemsRequest(world.SessionGeneration,new[]{before.Slots[39]},false,1UL<<39);
            Call(Get(world,"ReturnedFish"),"Hold",player.inventory[39]);
            var rejected=port.Port.Execute(stale);
            var after=Observe();
            Require(rejected.State==ItemOperationState.Rejected && rejected.Reason=="fishing-source-unconfirmed" &&
                !before.Slots[39].FishingStorageBlocked && after.Slots[39].FishingStorageBlocked &&
                after.Slots[39].IsCandidate && player.inventory[39].stack==2 && chest.item[0].stack==25,
                "live veto and cached observation see newly disputed fish without a reference or value change");
            select.Configure(ItemAutomationSettings.Default.WithEnabled(ItemActionKind.Stack,true));
            select.RegisterAcquisitions(new[]{after.Slots[39].Identity},after,70);
            select.Update(70);
            Require(port.Sent.Count==3 && port.Sent[2].PersonalBankSlots==0 && player.inventory[39].IsAir &&
                chest.item[0].stack==27,"ordinary pickup quick-stack retains its own invitation");
            Require(Click(false,44) && Click(true,38) && player.inventory[38].stack==20,"owner takes back the real mixed stack");
            ulong scan=70;
            NativeInventoryStackingChecks.OwnerOrdinaryStorage(items,player,chest,()=>
                {
                    int count=port.Sent.Count;
                    select.Update(scan+=10);
                    return port.Sent.Count-count;
                },
                ()=>Click(true,38) && Click(false,44) && !(bool)Call(host,"CanStoreFishSource",actor,44));
        }

        private static void BeforeSave(CompanionProfile profile)
        {
            if (profile.Id != heldProfile) return;
            saveEntered.Set();
            if (!allowSave.Wait(5000)) throw new TimeoutException("Isolated roster save barrier was not released.");
        }
    }
}
