using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using JueMingR.Features.MapMarkers;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.World;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        internal Func<IReadOnlyList<MarkerRecord>> TaskMarkers = () => Array.Empty<MarkerRecord>();
        internal Func<string> TaskSelectedMarker = () => null;
        private FishingAnchor CaptureTaskSendAnchor(Player player)
        {
            var anchor = new FishingAnchor(CaptureFishingAnchor(player), TaskSelectedMarker(), session);
            bool known = CompanionNativeContact.TryOwnerSupport(player, out bool supported, out _);
            return new FishingAnchor(anchor, known ? (bool?)supported : null);
        }
        // The immutable request contains only an opaque key. Live inventory
        // objects remain in this bounded game-thread table.
        private readonly Dictionary<Guid,(Actor Actor,int Slot,Item Item,int Type,int Stack,bool OwnerMatched)> taskTalkItems =
            new Dictionary<Guid,(Actor,int,Item,int,int,bool)>();
        private readonly Queue<Guid> taskTalkItemOrder = new Queue<Guid>();

        private FishingAnchor CaptureChatTaskAnchor(Player player,Guid profileId)
        {
            var anchor=CaptureTaskSendAnchor(player);
            if (!actors.TryGetValue(profileId,out var actor) || !SupplyActorReady(actor)) return anchor;
            int slot=actor.Body.selectedItem;
            if (slot<0 || slot>=CompanionBehavior.MainInventorySlots) return anchor;
            var held=actor.Body.inventory[slot];
            if (held==null || held.IsAir || held.favorited || TaskResourceSlotBlocked(actor,false,CompanionInventoryArea.Inventory,slot)) return anchor;
            var key=Guid.NewGuid();
            taskTalkItems.Add(key,(actor,slot,held,held.type,held.stack,player.HeldItem?.type==held.type || Main.mouseItem?.type==held.type));
            taskTalkItemOrder.Enqueue(key);
            if (taskTalkItemOrder.Count>128) taskTalkItems.Remove(taskTalkItemOrder.Dequeue());
            return new FishingAnchor(anchor,anchor.SelectedMarkerId,anchor.MarkerSession,key);
        }

        private bool TryTaskTalkItem(Actor actor,FishingAnchor anchor,out int slot,out Item item)
        {
            slot=-1; item=null;
            if (anchor.MarkerSession!=session || !taskTalkItems.TryGetValue(anchor.TalkItemWitness,out var witness) ||
                !ReferenceEquals(witness.Actor,actor) || !ReferenceEquals(actor.Body.inventory[witness.Slot],witness.Item) ||
                witness.Item.type!=witness.Type || witness.Item.stack!=witness.Stack || witness.Item.favorited ||
                TaskResourceSlotBlocked(actor,false,CompanionInventoryArea.Inventory,witness.Slot)) return false;
            slot=witness.Slot; item=witness.Item; return true;
        }
        private readonly Dictionary<int,TaskNpcWitness> taskNpcWitnesses = new Dictionary<int,TaskNpcWitness>();

        private sealed class TaskNpcWitness
        {
            internal NPC Body;
            internal int Generation;
            internal long World;
            internal Guid Key;
        }

        internal sealed class TaskTravel
        {
            internal Vector2 Feet;
            internal bool FollowOwner, Temporary, Arrived, LocalHold;
            internal bool AirWork, BoardForWork;
            // A short vertical hand window has no support at the goal yet.
            // Only an actual jump is requested. Placement owns its own proof.
            internal bool LiftWindow { get; set; }
            internal Vector2? Departure;
            internal bool BatchStand;
            // The face is a requested first hook contact. Feet remains the
            // geometric approach goal, never proof of support at that tile.
            internal Point? HookFace;
            // A surveyed bank calls for a landing, never a hanging hand.
            internal Point? BankAnchor;
            internal TaskWorldHand WalkingHand;
            internal int FootingShift;
            internal string Name;
            internal ArrivalSearch Destination;
            internal Guid Control;
            internal TaskExecution Attempt;
            internal int StableArrivalFrames;
            internal uint StableArrivalAt;
            internal CompanionTravelMethod Method;
            internal Point? SourcePylon, DestinationPylon;
            internal int? LimitedRevision;
            internal long LimitedProgress;
        }

        internal sealed class TaskCombat
        {
            internal NPC Target;
            internal int Generation;
            internal float Radius;
            internal bool HoldFire, GuardOwner, LacewingEvent, AreaFriendly;
            internal Vector2 Center;
        }

        internal sealed class ArrivalSearch
        {
            internal int X, Y, Next;
            internal long OwnerWarpRevision;
            internal uint? OwnerProjectionAt;
            internal NavigationStandAnchor? StandAnchor;
            internal Queue<(int Sample, Point Missing)> DeferredStands;
            internal int HorizontalRadius, VerticalRadius, Side;
            internal Point? Awaiting, PreferredFooting, OnlyFooting;
            internal Rectangle? ResourceBounds;
            internal bool PreferredChecked;
            internal bool AirChecked;
            internal Vector2? Launch;
            internal bool Rotated;
            internal Vector2? Takeoff;
            internal Vector2? Descent;
            internal readonly Dictionary<Point, Queue<Point>> Deferred = new Dictionary<Point, Queue<Point>>();
            internal readonly HashSet<Vector2> Offered = new HashSet<Vector2>();
            internal Queue<Point> Reopened;
            internal HashSet<Point> RejectedBiomeOrigins;
            internal HashSet<Point> RejectedBiomeStands;
            internal int BiomeRevision;
            // Offered also contains rejected geometry samples. Only
            // the travel owner can count a failed trip to a chosen stand.
            internal int ReturnedStands;
            internal bool RejectedRoute, UnprovenRoute, TerrainStalled;
            internal Vector2? LimitedStand;
            internal string Name, Reference;
            internal NPC Npc;
            internal int NpcGeneration;
            internal TeleportPylonInfo? Pylon;
            internal bool NearWater, OwnerTarget;
            internal Point? SiteWater;
        }

        private static class TravelLocationContract
        {
            internal static readonly string[] Destinations =
            {
                "here", "owner", "bed", "world_spawn", "left_ocean", "right_ocean", "marker", "selected",
                "task_target", "departure", "reference", "memory", "site"
            };
        }

        private void RegisterMovementTaskOperations()
        {
            TaskField destination = new TaskField("destination", "string", true, 1, 24, TravelLocationContract.Destinations);
            TaskField reference = new TaskField("reference", "string", false, 1, 120);
            RegisterTravelTaskOperation("move_to", "Reach an observed destination on the real body. Here means the send-time location. Use a returned reference for NPCs or a saved map marker.",
                TravelTask, CancelTravelTask, destination, reference);
            RegisterTaskOperation("stand_by", "Hold the companion's current location using normal movement and local safety.",
                StandByTask);
            RegisterTaskOperation("follow_owner", "Start following the real owner until the player changes the activity.", FollowTask);
            RegisterTaskOperation("recall_to_owner", "Use the native wormhole recall at the admitted payer slot and wait for its result.", RecallTask);
            RegisterTravelTaskOperation("fish_at", "Fish at the resolved destination. Quantity zero waits for a real wet cast then keeps fishing. Positive quantities count actual catches. " +
                "Only on explicit request, finish_if_blocked ends this step with the observed catch count when out of bait or after actual inventory overflow.",
                FishTask, CancelFishingTask, destination, reference, new TaskField("item_type","integer", false, 1, ItemID.Count - 1),
                new TaskField("quantity","integer", false, 0, 100), new TaskField("quest_fish","boolean"),
                new TaskField("notify_no_bait","boolean"),new TaskField("finish_if_blocked","boolean"), new TaskField("finish_when", "string", false, 1, 9, "bait", "inventory", "either"));
            RegisterTaskOperation("summon_duke", "Only on explicit request: fish with one eligible Truffle Worm and confirm Duke Fishron using the native coastal pond and pull rules.",
                FishTask,CancelFishingTask,destination,reference);
            RegisterTaskOperation("attack_npc", "Engage the observed enemy within a fixed pursuit radius. The NPC reference includes instance generation.",
                AttackTask, CancelCombatTask, new TaskField("target","string",true, 1), new TaskField("leash_tiles","integer",false,4,100));
            RegisterTravelTaskOperation("guard", "Guard the owner or a fixed location with the existing combat system and a bounded pursuit radius.",
                GuardTask, null, new TaskField("destination","string",true,1,16,"owner","here","task_target"),
                new TaskField("leash_tiles","integer",false,4,100));
            RegisterTaskOperation("cease_fire", "Release combat input and temporarily hold fire without changing saved preferences.",
                HoldFireTask);
            RegisterAreaCombat();
            RegisterSiteTaskOperations();
            RegisterTaskObservation("observe_destinations", "Find valid landmark references and saved map names for this world.", DestinationObservation,
                new TaskField("filter"));
            RegisterTaskObservation("observe_npcs", "Read nearby observed target names and NPC instance references.", NpcTaskObservation,
                new TaskField("filter"),new TaskField("around","string",false,1,12,"here","companion"),
                new TaskField("radius","integer",false,1,100),new TaskField("offset","integer",false,0,200));
            RegisterTaskObservation("has_item", "Count the exact item type in the actual inventory, including the native coin and ammo slots.", HasTaskItem,
                new TaskField("item_type","integer",true,1,ItemID.Count - 1), new TaskField("quantity","integer",false,1,9999));
            RegisterTaskObservation("observe_settings","查询当前队友的常规与钓鱼设置、可用名称和合法值。", ReadChatSettings);
        }

        private CompanionTaskOutcome DestinationObservation(TaskExecution execution)
        {
            string filter = execution.Text("filter", "");
            var places = TaskMarkers() ?? Array.Empty<MarkerRecord>();
            var matching = places.Where(marker => marker.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0).Take(12).ToArray();
            var references = matching.Select(marker => (Name: marker.Name, Ref: "marker:" + marker.Id)).ToList();
            if (Main.PylonSystem?.Pylons != null)
                foreach (var pylon in Main.PylonSystem.Pylons)
                {
                    string name = PylonTaskName(pylon);
                    if (references.Count < 12 && (name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        PylonChineseName(pylon.TypeOfPylon).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0))
                        references.Add((name, PylonTaskReference(pylon)));
                }
            if (references.Count < 12)
                references.AddRange(FindTaskMemoryDestinations(filter, CompanionNativeContact.Feet(execution.Actor.Body).ToTileCoordinates())
                    .Take(12-references.Count));
            string details = String.Join("；", references.Select(place => place.Name + " → " + place.Ref));
            string defaults = filter.Length == 0 ?
                "可用地点引用：发送点 here、主人 owner、队友出发点 departure、床 bed、世界出生 world_spawn、左海岸 left_ocean、右海岸 right_ocean。" : "";
            return TaskOutcome("succeeded", defaults + (references.Count == 0 ? "没有匹配的已存地点或设施。" : details),
                references.Count, references.Count == 1 ? references[0].Ref : null);
        }

        private static string PylonTaskReference(TeleportPylonInfo pylon) => "pylon:" +
            pylon.PositionInTiles.X + ":" + pylon.PositionInTiles.Y + ":" + (int)pylon.TypeOfPylon;
        private static string PylonTaskName(TeleportPylonInfo pylon)
        {
            int item;
            switch (pylon.TypeOfPylon)
            {
                case TeleportPylonType.SurfacePurity: item = ItemID.TeleportationPylonPurity; break;
                case TeleportPylonType.Jungle: item = ItemID.TeleportationPylonJungle; break;
                case TeleportPylonType.Hallow: item = ItemID.TeleportationPylonHallow; break;
                case TeleportPylonType.Underground: item = ItemID.TeleportationPylonUnderground; break;
                case TeleportPylonType.Beach: item = ItemID.TeleportationPylonOcean; break;
                case TeleportPylonType.Desert: item = ItemID.TeleportationPylonDesert; break;
                case TeleportPylonType.Snow: item = ItemID.TeleportationPylonSnow; break;
                case TeleportPylonType.GlowingMushroom: item = ItemID.TeleportationPylonMushroom; break;
                case TeleportPylonType.Victory: item = ItemID.TeleportationPylonVictory; break;
                case TeleportPylonType.Underworld: item = ItemID.TeleportationPylonUnderworld; break;
                case TeleportPylonType.Shimmer: item = ItemID.TeleportationPylonShimmer; break;
                default: return pylon.TypeOfPylon + " 晶塔";
            }
            return Lang.GetItemNameValue(item);
        }

        private static string PylonChineseName(TeleportPylonType type)
        {
            switch (type)
            {
                case TeleportPylonType.SurfacePurity: return "森林晶塔";
                case TeleportPylonType.Beach: return "海洋晶塔 海岸晶塔";
                case TeleportPylonType.Snow: return "雪原晶塔 雪地晶塔";
                case TeleportPylonType.GlowingMushroom: return "蘑菇晶塔";
                case TeleportPylonType.Victory: return "万能晶塔";
                case TeleportPylonType.Underworld: return "地狱晶塔";
                default: return SiteBiomeName(type.ToString().ToLowerInvariant()) + "晶塔";
            }
        }

        private CompanionTaskOutcome NpcTaskObservation(TaskExecution execution)
        {
            string filter = execution.Text("filter", "");
            var actor = execution.Actor;
            bool here=execution.Text("around")=="here";
            if (here && !execution.Anchor.Valid) return TaskOutcome("rejected","发送时没有有效的位置。");
            Vector2 center=here?execution.Anchor.BodyCenter:actor.Body.Center;
            int radius=execution.Number("radius",100),offset=execution.Number("offset");
            float range=radius*16f;
            var nearby = new List<NPC>();
            var table = TaskNpcTable;
            if (table == null) return TaskOutcome("waiting", "正在等待当前世界的 NPC 观察。");
            for (int i = 0; i < table.Length; i++)
            {
                var npc = table[i];
                if (!TaskNpcObserved(npc) ||
                    Vector2.DistanceSquared(center,npc.Center+npc.netOffset)>range*range ||
                    npc.FullName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                nearby.Add(npc);
            }
            var rows=nearby.OrderBy(npc=>Vector2.DistanceSquared(center,npc.Center+npc.netOffset)).Skip(offset).Take(12).ToArray();
            var cell=center.ToTileCoordinates();
            var evidence = rows.Select(npc => (Name: npc.FullName, Friendly: npc.friendly, Reference: NpcTaskReference(npc))).ToArray();
            return TaskOutcome("succeeded", (rows.Length==0 ? "本页没有匹配生物。" : "已观察到 " + nearby.Count+" 个，显示：" +
                String.Join("；",evidence.Select(npc=>npc.Name+(npc.Friendly?"（友好）":"（敌对）")+" → "+npc.Reference)))+
                "；"+(here?"发送时主人":"当前队友")+"中心 ("+cell.X+","+cell.Y+")，半径 "+radius+" 格，当前世界刻 "+Main.GameUpdateCount+
                "；"+(Main.netMode==1?"仅当前联机观测。":"当前本地世界生物。")+(offset+12<nearby.Count?"下一页 offset="+(offset+12):""),
                nearby.Count, nearby.Count == 1 && rows.Length == 1 ? evidence[0].Reference : null,
                observationEvidence: execution.CaptureObservationEvidence ? ObservationEvidence(offset + 12 < nearby.Count,
                    evidence.OrderBy(npc => npc.Reference, StringComparer.Ordinal)
                        .Select(npc => (object)ObservationEvidence(npc.Reference, npc.Name, npc.Friendly)).ToArray()) : null);
        }

        private string NpcTaskReference(NPC npc)
        {
            int slot = npc.whoAmI;
            if (!taskNpcWitnesses.TryGetValue(slot,out var witness) || !ReferenceEquals(witness.Body,npc) ||
                witness.Generation != npc.generation || witness.World != session)
            {
                // Vanilla's per-slot byte can wrap. A chat reference witnesses
                // the actual NPC instance and world at the time of observation.
                witness = new TaskNpcWitness { Body=npc,Generation=npc.generation,World=session,Key=Guid.NewGuid() };
                taskNpcWitnesses[slot] = witness;
            }
            return "npc:" + slot + ":" + witness.Key.ToString("N");
        }

        private NPC[] TaskNpcTable => Main.netMode == 1 ? observedNpcs : Main.npc;

        private bool TaskNpcObserved(NPC npc) => npc?.active == true && (Main.netMode != 1 ||
            // Vanilla omits idle townsfolk from its proximity refresh. The
            // current baseline and original instance still gate every service.
            NpcBaselineCurrent(npc.whoAmI) && (npc.townNPC || Main.GameUpdateCount - observedTicks[npc.whoAmI] <= 600));

        private NPC ReadTaskNpc(string reference)
        {
            if (reference == null) return null;
            var parts = reference.Split(':');
            if (parts.Length != 3 || parts[0] != "npc" ||
                !Int32.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int slot) ||
                !Guid.TryParseExact(parts[2],"N",out Guid key) || slot < 0 || slot >= Main.maxNPCs ||
                !taskNpcWitnesses.TryGetValue(slot,out var witness) || witness.World != session || witness.Key != key) return null;
            var npc = TaskNpcTable?[slot];
            return npc?.active == true && ReferenceEquals(witness.Body,npc) && npc.generation == witness.Generation ? npc : null;
        }

        private CompanionTaskOutcome HasTaskItem(TaskExecution execution)
        {
            int type = execution.Number("item_type");
            // Use the original backpack scope, including dedicated coin
            // and ammo slots. Denominations remain distinct item types, and
            // task material and product receipts keep their own scope.
            int count = execution.Actor.Body.CountItem(type, int.MaxValue);
            bool enough = count >= execution.Number("quantity", 1);
            return TaskOutcome("succeeded", "当前背包中该物品数量 " + count + "。", count, enough ? "true" : "false",
                observationEvidence: execution.CaptureObservationEvidence ? ObservationEvidence(type, enough) : null);
        }

        private static int CountTaskInventory(Actor actor, int type)
        {
            int count = 0;
            for (int slot = 0; slot < CompanionBehavior.MainInventorySlots; slot++)
                if (actor.Body.inventory[slot]?.type == type) count += actor.Body.inventory[slot].stack;
            return count;
        }

        private static bool AwaitingFixedDestination(Actor actor) => actor.TaskTravel == null &&
            actor.TaskWork is TaskJob job && !job.Paused && actor.TaskControlId == job.Id &&
            job.Current is TaskExecution attempt && attempt.Operation == "move_to" &&
            attempt.State is ArrivalSearch destination && !destination.OwnerTarget;

        private CompanionTaskOutcome TravelTask(TaskExecution execution) => TravelTask(execution, execution);

        private CompanionTaskOutcome TravelTask(TaskExecution execution, TaskExecution ownerAttempt)
        {
            if (IsSiteDestination(execution)) return TaskInvestigateSite(execution);
            var actor = execution.Actor;
            bool explicitDestination = ReferenceEquals(ownerAttempt, execution);
            if (execution.State == null)
            {
                if (!TryTaskArrival(execution, out var search, out var error)) return TaskOutcome("failed", error);
                // Work owns its real approach and target checks. Only a move
                // order requires standing at the player's explicit destination.
                if (!explicitDestination) search.StandAnchor = null;
                else if (search.OwnerTarget && search.StandAnchor?.Grounded == false)
                    search.OwnerProjectionAt = Main.GameUpdateCount;
                if (actor.Fishing != null) EndFishingActivity(actor);
                SetTaskTravel(actor,null);
                actor.TaskControlId = execution.Job.Id;
                execution.State = search;
            }
            var site = (ArrivalSearch)execution.State;
            if (site.Pylon.HasValue && Main.PylonSystem?.Pylons?.Contains(site.Pylon.Value) != true)
                return TaskOutcome("failed", "目标晶塔已消失。");
            if (site.OwnerTarget)
            {
                if (owner?.active != true || owner.dead) return TaskOutcome("waiting","正在等主人重新出现。");
                var ownerFeet = CompanionNativeContact.Feet(owner);
                var latest = ownerFeet.ToTileCoordinates();
                if (site.OwnerProjectionAt.HasValue && (ownerWarpRevision != site.OwnerWarpRevision ||
                    Math.Abs(owner.velocity.X) <= .5f && CompanionNativeContact.TryOwnerSupport(owner, out bool resting, out _) && resting))
                    site.OwnerProjectionAt = null;
                // A jump can land first on the top of a lip and then on
                // the opposite floor, all within the normal two-cell gate.
                if (ownerWarpRevision != site.OwnerWarpRevision ||
                    Math.Abs(latest.X - site.X) > 2 || Math.Abs(latest.Y - site.Y) > 2 ||
                    explicitDestination && site.StandAnchor is NavigationStandAnchor held &&
                    (held.Grounded != true || Math.Abs(held.Feet.Y - ownerFeet.Y) > 16f) &&
                    CompanionNativeContact.TryOwnerSupport(owner, out bool landed, out _) && landed)
                {
                    UpdateOwnerDestination(site, owner, ownerWarpRevision);
                    if (!explicitDestination) site.StandAnchor = null;
                    SetTaskTravel(actor,null);
                }
            }
            if (site.Npc != null && (site.Npc.active != true || site.Npc.generation != site.NpcGeneration ||
                !ReferenceEquals(TaskNpcTable?[site.Npc.whoAmI], site.Npc)))
                return TaskOutcome("failed", "目标 NPC 已离开。");
            if (site.Npc != null && !TaskNpcObserved(site.Npc))
                return TaskOutcome("waiting", "正在等待更新的目标 NPC 位置。");
            if (site.Npc != null && Vector2.DistanceSquared(site.Npc.Bottom, new Vector2(site.X * 16, site.Y * 16)) > 64 * 64)
            {
                var actual = site.Npc.Bottom;
                MoveArrivalCenter(site, actual.ToTileCoordinates());
                if (explicitDestination) site.StandAnchor = new NavigationStandAnchor(actual, actor.Body.gravDir, null);
                SetTaskTravel(actor, null);
            }
            RotateTaskFooting(actor, site);
            if (actor.TaskTravel == null)
            {
                bool found = site.StandAnchor.HasValue ? FindExactTaskFooting(actor, site, out var feet, out bool exhausted) :
                    FindTaskFooting(actor, site, out feet, out exhausted);
                if (!found)
                {
                    if (exhausted)
                    {
                        if (site.UnprovenRoute)
                            return TaskOutcome("failed", "已核对附近站位，仍未取得可通行的路线。", reason: "route_unconfirmed");
                        if (site.RejectedRoute)
                            return TaskOutcome("failed", "已知通路未能抵达此地点的可用落脚点。", reason: "route_unreachable");
                        return TaskOutcome("failed", site.StandAnchor.HasValue ? "原目标没有可确认的同侧落脚点。" : "已知目标附近未找到可站立的落脚点。");
                    }
                    return TaskFootingWait(site);
                }
                SetTaskTravel(actor, new TaskTravel { Feet = feet, Name = site.Name, Destination = site });
            }
            var travel = actor.TaskTravel;
            if (travel.Arrived && !travel.Temporary && travel.Control == execution.Job.Id &&
                ReferenceEquals(travel.Destination, site) && ReferenceEquals(travel.Attempt, ownerAttempt) &&
                TaskPylonRequirementMet(actor, execution.Job))
            {
                // Route arrival only proves the selected pose. Read the
                // original destination and current native body before the job
                // reports success or yields control to its next effect.
                if (Math.Abs(actor.Body.velocity.X) > .5f || Math.Abs(actor.Body.velocity.Y) > .5f)
                {
                    travel.StableArrivalFrames = 0;
                    return TaskTravelProgress(actor, "正在站稳。");
                }
                var original = site.StandAnchor;
                if (explicitDestination && site.OwnerTarget) original = OwnerStandAnchor(owner);
                else if (explicitDestination && site.Npc != null)
                    original = new NavigationStandAnchor(site.Npc.Bottom, actor.Body.gravDir, null);
                if (original is NavigationStandAnchor anchor && !anchor.Receives(actor.Body, travel.Feet, out var missing))
                {
                    MoveArrivalCenter(site, anchor.Feet.ToTileCoordinates());
                    site.StandAnchor = anchor;
                    SetTaskTravel(actor, null);
                    if (missing is Point point)
                    {
                        site.Awaiting = point;
                        RegisterSharedTerrainDependency(actor, point);
                    }
                    return TaskFootingWait(site);
                }
                if (explicitDestination && !site.OwnerTarget && site.Npc == null && !StableTaskArrival(travel))
                    return TaskTravelProgress(actor, "正在站稳。");
                // Reuse the verified contact plane, including a marker whose input is inside its floor.
                actor.TaskLastFeet = travel.Feet;
                return TaskOutcome("succeeded", "已抵达" + site.Name + "。", 1, site.Reference);
            }
            return TaskTravelProgress(actor, "正在前往" + site.Name + "。");
        }

        private static bool StableTaskArrival(TaskTravel travel)
        {
            // Verify consecutive native steps before yielding the fixed
            // position. The next step owns any requested standby; a bare move
            // releases its lease so the saved Follow can resume immediately.
            const int requiredFrames = 12;
            uint now = Main.GameUpdateCount;
            if (travel.StableArrivalFrames == 0 || travel.StableArrivalAt != now)
            {
                travel.StableArrivalFrames = unchecked(now - travel.StableArrivalAt) == 1 ?
                    travel.StableArrivalFrames + 1 : 1;
                travel.StableArrivalAt = now;
            }
            return travel.StableArrivalFrames >= requiredFrames;
        }

        private bool TryTaskArrival(TaskExecution execution, out ArrivalSearch site, out string error)
        {
            var actor = execution.Actor;
            var body = actor.Body;
            string destination = execution.Text("destination", "here");
            string reference = execution.Text("reference");
            error = "未取得当前世界的有效地点。";
            Vector2 feet = Vector2.Zero;
            site = new ArrivalSearch { Name = "目标地点", HorizontalRadius = 6, VerticalRadius = 10, Reference = destination };
            switch (destination)
            {
                case "here":
                    if (!execution.Anchor.Valid) return false;
                    feet = execution.Anchor.Feet;
                    site.Name = "消息发送点";
                    break;
                case "owner":
                    if (owner?.active != true || owner.dead) { error = "当前玩家无法作为返回目标。"; return false; }
                    feet = CompanionNativeContact.Feet(owner);
                    site.Name = "玩家所在位置";
                    site.OwnerTarget = true;
                    site.OwnerWarpRevision = ownerWarpRevision;
                    break;
                case "departure":
                    if (execution.Job == null) return false;
                    feet = execution.Job.Departure;
                    site.Name = "队友本次出发点";
                    break;
                case "task_target":
                    if (!actor.TaskLastFeet.HasValue) return false;
                    feet = actor.TaskLastFeet.Value;
                    site.Name = "先前的任务地点";
                    break;
                case "bed":
                    if (!Player.CheckSpawn(body.SpawnX, body.SpawnY))
                    { error = "队友在当前世界没有可用床位。"; return false; }
                    feet = new Vector2(body.SpawnX * 16 + 8, body.SpawnY * 16);
                    site.Name = "队友床位";
                    break;
                case "world_spawn":
                    feet = new Vector2(Main.spawnTileX * 16 + 8, Main.spawnTileY * 16);
                    site.Name = "世界出生点";
                    break;
                case "left_ocean":
                case "right_ocean":
                    site.Side = destination == "left_ocean" ? -1 : 1;
                    site.HorizontalRadius = 48;
                    site.VerticalRadius = 90;
                    site.Name = destination == "left_ocean" ? "左海岸" : "右海岸";
                    int inner = Math.Min(WorldGen.beachDistance - 12, Main.maxTilesX / 3);
                    int x = site.Side < 0 ? inner : Main.maxTilesX - inner;
                    feet = new Vector2(x * 16 + 8, (float)Main.worldSurface * 16);
                    break;
                case "selected":
                    // Freeze selection at the player input edge. Current map
                    // records can invalidate that ID but cannot substitute it.
                    if (execution.Anchor.MarkerSession != session || execution.Anchor.SelectedMarkerId == null)
                    { error = "发送消息时没有在当前世界定位已保存的标记。"; return false; }
                    var selected = (TaskMarkers() ?? Array.Empty<MarkerRecord>()).FirstOrDefault(marker =>
                        marker.Id == execution.Anchor.SelectedMarkerId);
                    if (selected == null) { error = "发送时定位的地图标记已不可用。"; return false; }
                    feet = new Vector2((float)selected.X * 16, (float)selected.Y * 16);
                    site.Name = selected.Name; site.Reference = "marker:" + selected.Id;
                    break;
                case "marker":
                case "memory":
                case "reference":
                    if (destination == "memory" || destination == "reference" && reference?.StartsWith("memory:",StringComparison.Ordinal) == true)
                    {
                        if (!TryTaskMemoryDestination(reference,out var remembered,out string name,out error)) return false;
                        feet = remembered.ToWorldCoordinates(8,0); site.Name = name; site.Reference = reference;
                        if (SharedWorldMemory.TryGetPlace(reference, out var place)) site.PreferredFooting = place.Footing;
                        break;
                    }
                    if (reference?.StartsWith("pylon:", StringComparison.Ordinal) == true && Main.PylonSystem?.Pylons != null)
                    {
                        foreach (var pylon in Main.PylonSystem.Pylons)
                        {
                            if (PylonTaskReference(pylon) != reference) continue;
                            site.Pylon = pylon;
                            site.Name = PylonTaskName(pylon);
                            site.Reference = reference;
                            feet = pylon.PositionInTiles.ToWorldCoordinates();
                            break;
                        }
                        if (!site.Pylon.HasValue) { error = "当前世界没有该已登记晶塔。"; return false; }
                        break;
                    }
                    var npc = ReadTaskNpc(reference);
                    if (TaskNpcObserved(npc))
                    {
                        site.Npc = npc; site.NpcGeneration = npc.generation; site.Name = npc.FullName;
                        feet = npc.Bottom; site.Reference = NpcTaskReference(npc);
                        break;
                    }
                    if (reference?.StartsWith("marker:", StringComparison.Ordinal) == true) reference = reference.Substring(7);
                    var matches = (TaskMarkers() ?? Array.Empty<MarkerRecord>()).Where(marker => marker.Id == reference ||
                        String.Equals(marker.Name, reference, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                    if (matches.Length != 1)
                    { error = matches.Length == 0 ? "未找到当前世界中对应的标记或仍有效的 NPC。" : "同名标记不止一个，请使用查询返回的引用。"; return false; }
                    feet = new Vector2((float)matches[0].X * 16, (float)matches[0].Y * 16);
                    site.Name = matches[0].Name; site.Reference = "marker:" + matches[0].Id;
                    break;
                default: return false;
            }
            var point = feet.ToTileCoordinates();
            if (execution.Anchor.WorkPoint is Point authorized && execution.Anchor.WorkReference==site.Reference && authorized!=point)
            { error="发话时指定的地点已变化，请重新确认。"; return false; }
            site.X = point.X; site.Y = point.Y;
            if (!site.Pylon.HasValue && site.Side == 0)
            {
                if (site.PreferredFooting is Point witnessed) feet = witnessed.ToWorldCoordinates(8, 0);
                site.StandAnchor = site.OwnerTarget ? OwnerStandAnchor(owner) :
                    new NavigationStandAnchor(feet, destination == "here" ? execution.Anchor.Gravity : body.gravDir,
                        destination == "here" ? execution.Anchor.GroundedAtSend : destination == "task_target" ? (bool?)true : null,
                        observedPose: destination == "here" || destination == "task_target",
                        mapMarker: site.Reference?.StartsWith("marker:", StringComparison.Ordinal) == true,
                        sameColumn: destination == "task_target");
            }
            return WorldGen.InWorld(site.X, site.Y, 4);
        }

        private static NavigationStandAnchor OwnerStandAnchor(Player player)
        {
            bool known = CompanionNativeContact.TryOwnerSupport(player, out bool supported, out _);
            return new NavigationStandAnchor(CompanionNativeContact.Feet(player), player.gravDir, known ? (bool?)supported : null,
                observedPose: true);
        }

        private static void UpdateOwnerDestination(ArrivalSearch area, Player owner, long warpRevision)
        {
            var anchor = OwnerStandAnchor(owner);
            MoveArrivalCenter(area, anchor.Feet.ToTileCoordinates());
            area.StandAnchor = anchor;
            area.OwnerWarpRevision = warpRevision;
        }

        private static int AlternatingOffset(int index) => index == 0 ? 0 : ((index + 1) / 2) * (index % 2 == 0 ? -1 : 1);

        private static void MoveArrivalCenter(ArrivalSearch area, Point point)
        {
            area.X = point.X;
            area.Y = point.Y;
            area.Next = 0;
            area.Awaiting = null;
            area.Deferred.Clear();
            area.DeferredStands?.Clear();
            area.Offered.Clear();
            area.ReturnedStands=0;
            area.Reopened?.Clear();
            area.RejectedBiomeOrigins?.Clear();
            area.RejectedBiomeStands?.Clear();
            area.RejectedRoute = false;
            area.UnprovenRoute = false;
            area.LimitedStand = null;
        }

        private void RotateTaskFooting(Actor actor, ArrivalSearch area, bool arrivedOutsideReach = false)
        {
            var travel = actor.TaskTravel;
            if (travel == null || travel.Temporary) return;
            var route = actor.Behavior.Navigator.ReadTaskProgress(travel.Feet);
            if (!arrivedOutsideReach && route.Scope != CompanionNavigationFailureScope.Standpoint)
            {
                if (!area.StandAnchor.HasValue || travel.Arrived || route.Waiting != CompanionNavigationWait.None ||
                    !actor.Behavior.Navigator.FixedStandSearchLimited(travel.Feet)) return;
                // A result belongs only to the request that produced it.
                // NoGoal, cancelled and superseded requests all break a pair,
                // even if the task never polled during that intervening job.
                if (travel.LimitedRevision == route.Revision) return;
                if (!travel.LimitedRevision.HasValue || unchecked(travel.LimitedRevision.Value + 1) != route.Revision ||
                    travel.LimitedProgress != route.ProgressSequence)
                {
                    travel.LimitedRevision = route.Revision;
                    travel.LimitedProgress = route.ProgressSequence;
                    return;
                }
                area.LimitedStand = travel.Feet;
            }
            // Capacity without a connecting prefix may justify testing a
            // different surveyed stand. It cannot rule out this route.
            if (route.QueryStatus == NavigationQueryStatus.NeedsMoreRegion) area.UnprovenRoute = true;
            else area.RejectedRoute = true;
            SetTaskTravel(actor, null);
        }

        private static CompanionTaskOutcome TaskFootingWait(ArrivalSearch area, int completed = 0) => area.TerrainStalled ?
            TaskOutcome("blocked", "目标附近有原版地形经重试仍未收到，落脚点尚无法确认。", completed, reason: "site_coverage_incomplete") :
            area.Awaiting.HasValue ?
            TaskOutcome("waiting", "正在等待目标附近的原版地形。", completed, reason: "waiting_for_world") :
            TaskOutcome("running", "正在核对目标附近可用的站位。", completed, reason: "search_budget");

        private CompanionTaskOutcome TaskTravelProgress(Actor actor, string travelling, int completed = 0)
        {
            var travel = actor.TaskTravel;
            if (travel.Temporary) return TaskOutcome("waiting", "正在避险或处理近处威胁，原目标保留。", completed, reason: "temporary_control");
            if (travel.Method == CompanionTravelMethod.RequirePylon)
            {
                var navigator = actor.Behavior.Navigator;
                if (navigator.HasTaskPylonPending(travel.Control, actor.Mobility))
                    return TaskOutcome("waiting", "正在等待晶塔传送结果。", completed, reason: "native_action");
                switch (navigator.RequiredTripFailure(travel.Control))
                {
                    case CompanionNavigator.PylonFailure.Unconfirmed:
                        return TaskOutcome("failed", "未能确认晶塔传送结果，已停止重试。", completed, reason: "pylon_unconfirmed");
                    case CompanionNavigator.PylonFailure.Rejected:
                        return TaskOutcome("failed", "晶塔多次未能传送，请检查两端的使用条件。", completed, reason: "pylon_rejected");
                    case CompanionNavigator.PylonFailure.Unavailable:
                        return TaskOutcome("failed", "没有符合要求且可安全使用的晶塔。", completed, reason: "pylon_unavailable");
                    case CompanionNavigator.PylonFailure.Approach:
                        return TaskOutcome("failed", "未能接近指定的出发晶塔。", completed, reason: "pylon_approach");
                }
            }
            var navigatorForTrip = actor.Behavior.Navigator;
            CompanionNavigationProgress progress;
            if (travel.Attempt?.State is BlueprintWork construction && construction.Order!=null)
            {
                if (!navigatorForTrip.ReadWorkTravel(travel,out progress))
                    return TaskOutcome("running",travelling,completed);
            }
            else progress=navigatorForTrip.ReadTaskProgress(travel.Feet);
            if (progress.Scope == CompanionNavigationFailureScope.Action || progress.Scope == CompanionNavigationFailureScope.Route)
                return TaskOutcome("blocked", "当前路段受阻，正在核对其它通路。", completed, reason: "route_recovery");
            switch (progress.Waiting)
            {
                case CompanionNavigationWait.WorldData:
                    if (actor.Behavior.Navigator.AwaitingRouteCell is Point missing)
                    {
                        RegisterNavigationTerrain(actor, missing, travel);
                        if (TerrainClaimExhausted(actor, missing, travel))
                            return TaskOutcome("blocked", "沿途所需的原版地形经重试仍未收到。", completed, reason: "site_coverage_incomplete");
                    }
                    return TaskOutcome("waiting", "正在等待沿途原版地形。", completed, reason: "waiting_for_world");
                case CompanionNavigationWait.NativeAction: return TaskOutcome("waiting", "正在核对已发起的原版移动。", completed, reason: "native_action");
                case CompanionNavigationWait.Planning: return TaskOutcome("running", "正在核算通往目标的下一段路线。", completed, reason: "search_budget");
                case CompanionNavigationWait.TemporaryControl: return TaskOutcome("waiting", "临时走位后继续原目标。", completed, reason: "temporary_control");
                default: return TaskOutcome("running", travelling, completed);
            }
        }

        private bool TaskSearchTurn(Actor actor) => HasTaskSearchGrant(actor);

        // A small sliding mask for overlapping searches by the same
        // unmounted body. Losing a bit only costs another native probe.
        // Unknown cells, reachable supports, changing terrain and other
        // workers' searches must always go through ordinary admission.
        private sealed class FootingSurvey
        {
            private readonly ulong[] rows=new ulong[64];
            private Point origin;
            private Vector2 size;
            private int revision;
            // A completed search can hand the rest of this same tick to
            // another cell. Sliding the mask never buys a second grant.
            private uint? frame;
            internal int RemainingProbes, RemainingReuse;
#if DEBUG
            internal long Probes, Reused;
#endif

            internal void Begin(Player body,ArrivalSearch area,int stamp)
            {
                if (frame!=Main.GameUpdateCount)
                {
                    frame=Main.GameUpdateCount;
                    RemainingProbes=72;
                    RemainingReuse=512;
                }
                if (size==body.Size && revision==stamp && Math.Abs(area.X-origin.X-32)<16 &&
                    Math.Abs(area.Y-origin.Y-32)<16) return;
                Array.Clear(rows,0,rows.Length);
                size=body.Size;
                revision=stamp;
                origin=new Point(area.X-32,area.Y-32);
            }

            internal bool Empty(Point p) => (uint)(p.X-origin.X)<64 && (uint)(p.Y-origin.Y)<64 &&
                (rows[p.Y-origin.Y]&(1UL<<(p.X-origin.X)))!=0;

            internal void Miss(Point p)
            {
                if ((uint)(p.X-origin.X)<64 && (uint)(p.Y-origin.Y)<64)
                    rows[p.Y-origin.Y]|=1UL<<(p.X-origin.X);
            }
        }

        private bool FindTaskFooting(Actor actor, ArrivalSearch area, out Vector2 feet, out bool exhausted,
            Func<Vector2, bool> accept = null, bool edgeFootings = false,FootingSurvey survey=null,bool halfSteps=false)
        {
            feet = Vector2.Zero;
            if (!TaskSearchTurn(actor))
            {
                exhausted = false;
                return false;
            }
            // An exact delayed fishing retry has its own cursor. The pool's
            // wet row still constrains native footing, but does not set the scan bounds.
            Rectangle bounds;
            if (area.OnlyFooting is Point only) bounds = new Rectangle(only.X, only.Y, 1, 1);
            else
            {
                bounds = area.ResourceBounds ?? new Rectangle(area.X, area.Y, 1, 1);
                bounds.Inflate(area.HorizontalRadius, area.VerticalRadius);
            }
            int total = bounds.Width * bounds.Height;
            int budget = survey?.RemainingProbes ?? (area.NearWater ? 16 : 72);
            area.TerrainStalled = false;
            while (area.Reopened?.Count > 0 && budget-- > 0)
            {
                var reopened = area.Reopened.Dequeue();
                var support = new Point(reopened.X, reopened.Y - (actor.Body.gravDir < 0 ? 1 : 0));
                if (Test(support, out feet)) { exhausted = false; return true; }
            }
            if (!area.PreferredChecked && area.PreferredFooting is Point preferred)
            {
                if (survey!=null && budget--<=0) { exhausted=false; return false; }
                area.PreferredChecked = true;
                var support = new Point(preferred.X, preferred.Y - (actor.Body.gravDir < 0 ? 1 : 0));
                if (Test(support, out feet)) { exhausted = false; return true; }
            }
            // Any received section may become actionable first. A stalled
            // request for a different section cannot hold this cursor.
            Point? ready = null;
            area.Awaiting = null;
            foreach (var entry in area.Deferred)
            {
                var missing = new Point(entry.Key.X * Main.sectionWidth, entry.Key.Y * Main.sectionHeight);
                if (WorldTileKnowledge.CellKnown(missing.X, missing.Y)) ready = ready ?? entry.Key;
                else
                {
                    area.Awaiting = area.Awaiting ?? missing;
                    RegisterSharedTerrainDependency(actor, missing);
                }
            }
            if (ready is Point section)
            {
                var deferred = area.Deferred[section];
                while (budget > 0 && deferred.Count != 0)
                {
                    budget--;
                    var point = deferred.Dequeue();
                    if (Test(point, out feet))
                    {
                        if (deferred.Count == 0) area.Deferred.Remove(section);
                        exhausted = false;
                        return true;
                    }
                }
                if (deferred.Count == 0) area.Deferred.Remove(section);
            }
            int xCenter = Math.Max(bounds.Left, Math.Min(bounds.Right - 1, area.X));
            int yCenter = Math.Max(bounds.Top, Math.Min(bounds.Bottom - 1, area.Y));
            // Keep the same 72 real probes and the same grant. Limit
            // cheap bit reads as well, even with exceptional tool reach.
            while (area.Next < total && budget>0)
            {
                int index = area.Next++;
                int x = OrderedCoordinate(index % bounds.Width, xCenter, bounds.Left, bounds.Right);
                int y = OrderedCoordinate(index / bounds.Width, yCenter, bounds.Top, bounds.Bottom);
                var point = new Point(x, y);
                if (survey!=null && survey.RemainingReuse>0 && survey.Empty(point))
                {
                    survey.RemainingReuse--;
#if DEBUG
                    survey.Reused++;
#endif
                    continue;
                }
                budget--;
                if (Test(point, out feet)) { exhausted = false; return true; }
            }
            exhausted = area.Next >= total && area.Deferred.Count == 0 && (area.Reopened == null || area.Reopened.Count == 0);
            area.TerrainStalled = area.Next >= total && area.Deferred.Count != 0 && area.Deferred.Keys.All(key =>
                TerrainDependencyExhausted(actor, new Point(key.X * Main.sectionWidth, key.Y * Main.sectionHeight)));
            return false;

            bool Test(Point point, out Vector2 candidate)
            {
                if (survey!=null)
                {
                    survey.RemainingProbes--;
#if DEBUG
                    survey.Probes++;
#endif
                }
                candidate = Vector2.Zero;
                if (!WorldGen.InWorld(point.X, point.Y, 5)) return false;
                if (ProbeFooting(actor.Body, actor.Mobility.Observed, area, point,0,out candidate,out var unknown,survey,edgeFootings))
                {
                    // The preferred blueprint bank can be outside standing
                    // reach yet be the only takeoff. Reserve its centre like
                    // its edges, only when selected. Other surveys still
                    // consume rejected samples as they advance their cursor.
                    if (edgeFootings)
                    {
                        if (accept(candidate) && area.Offered.Add(candidate)) return true;
                    }
                    else if (area.Offered.Add(candidate) && (accept?.Invoke(candidate) ?? true)) return true;
                }
                // A one-tile support may have a blocked centre but enough
                // free width on either side. Probe the real body sweep at
                // each edge, not a horizontal translation of a valid centre.
                // At a half-step the centre can leave the hand just
                // short, even on a bank the worker just crossed.
                if ((edgeFootings || halfSteps) && !unknown.HasValue &&
                    CompanionNativeContact.Loaded(point.X,point.Y) &&
                    Main.tile[point.X,point.Y].nactive() && (edgeFootings || Main.tile[point.X,point.Y].halfBrick()))
                    for (int offset=8;offset>=-8;offset-=16)
                    {
                        if (ProbeFooting(actor.Body,actor.Mobility.Observed,area,point,offset,out candidate,out var missingEdge) &&
                            accept(candidate) && area.Offered.Add(candidate)) return true;
                        unknown=unknown ?? missingEdge;
                    }
                if (unknown is Point missing)
                {
                    var key = TaskFootingSection(missing);
                    if (!area.Deferred.TryGetValue(key, out var deferred))
                        area.Deferred.Add(key, deferred = new Queue<Point>());
                    deferred.Enqueue(point);
                    area.Awaiting = area.Awaiting ?? missing;
                    RegisterSharedTerrainDependency(actor, missing);
                }
                return false;
            }
        }

        private bool FindExactTaskFooting(Actor actor, ArrivalSearch area, out Vector2 feet, out bool exhausted)
        {
            feet = default;
            exhausted = false;
            if (!TaskSearchTurn(actor)) return false;
            var anchor = area.StandAnchor.Value;
            int samples = anchor.WidthSamples(actor.Body);
            area.Awaiting = null;
            area.TerrainStalled = false;
            int attempts = 4;
            int pending = area.DeferredStands?.Count ?? 0;
            for (int i = 0; i < pending; i++)
            {
                var deferred = area.DeferredStands.Dequeue();
                if (!WorldTileKnowledge.CellKnown(deferred.Missing.X, deferred.Missing.Y))
                    WaitFor(deferred.Sample, deferred.Missing);
                else if (attempts == 0) area.DeferredStands.Enqueue(deferred);
                else
                {
                    attempts--;
                    if (Read(deferred.Sample, out feet)) return true;
                }
            }
            while (area.Next < samples && attempts-- > 0)
                if (Read(area.Next++, out feet)) return true;
            bool pendingTerrain = area.DeferredStands?.Count > 0;
            exhausted = area.Next >= samples && !pendingTerrain;
            area.TerrainStalled = area.Next >= samples && pendingTerrain &&
                area.DeferredStands.All(entry => TerrainDependencyExhausted(actor, entry.Missing));
            return false;

            bool Read(int sample, out Vector2 point)
            {
                var body = actor.Body;
                float x = anchor.Feet.X + AlternatingOffset(sample);
                Point? unknown = null;
                var shapes = new NavigationFootingShapes(body, actor.Mobility.Observed);
                while (shapes.TryNext(out var shape))
                {
                    if (anchor.TryFooting(body, x, out point, out var missingCell, shape))
                    {
                        if (shape == body.Size && area.LimitedStand is Vector2 prior &&
                            SameLimitedStand(body, anchor, prior, point)) return false;
                        return area.Offered.Add(point);
                    }
                    unknown = unknown ?? missingCell;
                }
                point = default;
                if (unknown is Point missing) WaitFor(sample, missing);
                return false;
            }

            void WaitFor(int sample, Point missing)
            {
                if (area.DeferredStands == null) area.DeferredStands = new Queue<(int, Point)>();
                area.DeferredStands.Enqueue((sample, missing));
                area.Awaiting = area.Awaiting ?? missing;
                RegisterSharedTerrainDependency(actor, missing);
            }
        }

        // Width sampling can produce many pixels on the very same stand.
        // Skip only a pose inside the last acceptance band that the current
        // body can still reach from there in one level native sweep.
        private static bool SameLimitedStand(Player body, NavigationStandAnchor anchor, Vector2 prior, Vector2 point)
        {
            if (body.gravDir != 1f || prior.Y != point.Y ||
                Math.Abs(prior.X - point.X) > Math.Min(CompanionNavigator.TaskArrivedHorizontal, anchor.TravelSpacing(body, prior)) ||
                !anchor.TryFooting(body, prior.X, out var original, out _) || original != prior) return false;
            Vector2 at = prior - new Vector2(body.width * .5f, body.height);
            return CompanionNativeContact.TryMove(body, at, point - prior,
                CompanionNativeContact.PlatformContact.Geometry(true), false, out var step) &&
                step.Position == at + (point - prior) && !CompanionZoneMotion.Enters(body, at, step.Position);
        }

        private static Point TaskFootingSection(Point point) => new Point(Netplay.GetSectionX(point.X), Netplay.GetSectionY(point.Y));

        private static int OrderedCoordinate(int index, int center, int start, int end)
        {
            int paired = Math.Min(center - start, end - center - 1);
            if (index <= paired * 2) return center + AlternatingOffset(index);
            return center - start > paired ? center - (index - paired) : center + (index - paired);
        }

        private static bool TryFooting(Player body, CompanionMobilitySnapshot mobility, ArrivalSearch area, Point point, out Vector2 feet, out Point? unknown)
            => ProbeFooting(body,mobility,area,point,0,out feet,out unknown) && area.Offered.Add(feet);

        // Comparing stations must not consume a candidate that was never
        // sent to navigation. Only the selected pose enters Offered.
        private static bool ProbeFooting(Player body, CompanionMobilitySnapshot mobility, ArrivalSearch area, Point point,
            int offset,out Vector2 feet, out Point? unknown,FootingSurvey survey=null,bool edgeFootings=false)
        {
            feet = Vector2.Zero;
            unknown = null;
            if (!WorldTileKnowledge.CellKnown(point.X, point.Y))
            {
                unknown = point;
                return false;
            }
            if (!CompanionNativeContact.Loaded(point.X, point.Y) || area.Side != 0 &&
                (!WorldGen.oceanDepths(point.X, point.Y) || (point.X < Main.maxTilesX / 2 ? -1 : 1) != area.Side)) return false;
            var tile = Main.tile[point.X, point.Y];
            bool reversed = body.gravDir < 0;
            if (tile?.active() != true || tile.inActive() || !Main.tileSolid[tile.type] ||
                reversed && Main.tileSolidTop[tile.type])
            {
                survey?.Miss(point);
                return false;
            }
            var baseFeet = new Vector2(point.X * 16 + 8 + offset, (point.Y + (reversed ? 1 : 0)) * 16);
            var shapes = new NavigationFootingShapes(body, mobility);
            while (shapes.TryNext(out var size))
            {
                var half = new Vector2(size.X * .5f, reversed ? 0 : size.Y);
                var start = baseFeet - half;
                const float border = 640f; // Player.BordersMovement
                if (start.X < Main.leftWorld + border || start.X + size.X > Main.rightWorld - border ||
                    start.Y < Main.topWorld + border || start.Y + size.Y > Main.bottomWorld - border) continue;
                var sweep = new Vector2(0, reversed ? -18 : 18);
                if (!CompanionNativeContact.TryMoveShape(body, (int)size.X, (int)size.Y, start, sweep,
                    CompanionNativeContact.PlatformContact.Geometry(!reversed), false, out var contact) || !contact.Ground)
                {
                    unknown = unknown ?? contact.MissingCell;
                    continue;
                }
                var candidate = contact.Position + half;
                // A real contact can fit another hand even if this one
                // has already tried it. Never cache that refusal.
                survey=null;
                if (area.RejectedBiomeOrigins?.Contains((contact.Position + size * .5f).ToTileCoordinates()) == true) continue;
                if (area.NearWater && !CoastalWaterNear(point.X, point.Y, area.Side, out var waterUnknown))
                {
                    unknown = unknown ?? waterUnknown;
                    continue;
                }
                if (area.SiteWater.HasValue && !SiteFootingNearWater(body, candidate, area.SiteWater.Value, area.ResourceBounds,
                    out var siteUnknown, size))
                {
                    unknown = unknown ?? siteUnknown;
                    continue;
                }
                if (area.Offered.Contains(candidate)) continue;
                feet = candidate;
                return true;
            }
            // A blocked centre cannot retire both edge sweeps. Another
            // blueprint hand may be able to use a side contact here.
            if (!edgeFootings && !unknown.HasValue && tile.liquid==0 && !tile.halfBrick()) survey?.Miss(point);
            return false;
        }

        private static Point SiteBiomeScanOrigin(Player body, Vector2 feet) =>
            (CompanionNativeContact.TopLeft(body, feet) + new Vector2(body.width / 2f, body.height / 2f)).ToTileCoordinates();

        private static bool CoastalWaterNear(int x, int y, int side, out Point? unknown)
        {
            unknown = null;
            for (int distance = 1; distance <= 20; distance++)
            {
                int column = x + side * distance;
                for (int depth = -3; depth <= 8; depth++)
                {
                    int row = y + depth;
                    if (!CompanionNativeContact.Loaded(column,row))
                    {
                        if (WorldGen.InWorld(column, row, 1) && !WorldTileKnowledge.CellKnown(column, row))
                            unknown = unknown ?? new Point(column, row);
                        continue;
                    }
                    var tile = Main.tile[column,row];
                    if (tile.liquid > 0 && !tile.lava() && !tile.honey() && !tile.shimmer() &&
                        WorldGen.oceanDepths(column,row))
                    {
                        unknown = null;
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool IsSiteDestination(TaskExecution execution) => IsSiteDestination(execution.Text("destination"), execution.Text("reference"));

        private static bool IsSiteDestination(string destination, string reference) => destination == "site" ||
            destination == "reference" && reference?.StartsWith("site:", StringComparison.Ordinal) == true;

        private static bool SiteFootingNearWater(Player body, Vector2 feet, Point water, Rectangle? resource, out Point? unknown, Vector2? shape = null)
        {
            unknown = null;
            if (resource is Rectangle span) water.X = Math.Max(span.Left, Math.Min(span.Right - 1, (int)(feet.X / 16)));
            var surface = water.ToWorldCoordinates();
            if (!CompanionFishingWater.WithinCircle(feet, surface)) return false;
            var size = shape ?? body.Size;
            var topLeft = feet - new Vector2(size.X * .5f, body.gravDir < 0 ? 0 : size.Y);
            // The navigation sweep checks the body's whole width. A dry
            // center tile can still place its shoulder in the pool and
            // leave the navigator stopped just short of the chosen footing.
            var first = topLeft.ToTileCoordinates();
            var last = (topLeft + size - new Vector2(.01f)).ToTileCoordinates();
            for (int x = first.X; x <= last.X; x++)
                for (int y = first.Y; y <= last.Y; y++)
                {
                    if (!WorldTileKnowledge.CellKnown(x, y))
                    {
                        unknown = new Point(x, y);
                        return false;
                    }
                    if (Main.tile[x, y].liquid != 0) return false;
                }
            // A dry stand is an opportunity. The actual bobber sweep from
            // this body is the authority for reaching a patch of water.
            return true;
        }

        private void CancelTravelTask(TaskExecution execution)
        {
            if (execution.State is SiteWork) CancelSiteTask(execution);
            else SetTaskTravel(execution.Actor, null);
        }

        private void SetTaskTravel(Actor actor, TaskTravel target)
        {
            if (ReferenceEquals(actor.TaskTravel,target)) return;
            var owner = actor.TaskWork ?? actor.ContinuousSiteFishing?.Job;
            if (target != null && owner?.Current != null && owner.Active && !owner.Paused)
                actor.TaskControlId = owner.Id;
            if (target != null)
            {
                target.Control = actor.TaskControlId;
                target.Attempt = owner?.Current;
                if (!target.Departure.HasValue && !target.LocalHold && target.Attempt?.State is BlueprintWork order &&
                    order.Order!=null && CompanionNativeContact.ObservedSupport(actor.Body))
                    target.Departure=actor.Body.Bottom;
            }
            if (owner?.Current is TaskExecution current && actor.TaskControlId == current.Job.Id)
            {
                // Receiving the native route or reaching the worksite are body
                // facts. A temporary safety controller has no authority over them.
                if (target != null) current.WorksiteReached = target.Arrived;
                else if (actor.TaskTravel?.Arrived == true) current.WorksiteReached = true;
            }
            bool followChanged = (actor.TaskTravel?.FollowOwner == true) != (target?.FollowOwner == true);
            if (owner?.Paused != true && target != null && actor.TaskTravel is TaskTravel previous && previous.Feet == target.Feet &&
                previous.FollowOwner == target.FollowOwner && previous.Control == target.Control &&
                // One construction execution can offer the same feet for
                // several independent hands. Keep each journey's identity,
                // including when switching between a hold and a new trip.
                !(target.Attempt?.State is BlueprintWork construction && construction.Order!=null &&
                    (!previous.LocalHold || !target.LocalHold)) &&
                previous.HookFace == target.HookFace && previous.BankAnchor == target.BankAnchor &&
                ReferenceEquals(previous.Attempt, target.Attempt) && ReferenceEquals(previous.Destination, target.Destination))
            {
                if (target.Arrived) previous.Arrived = true;
                previous.LocalHold = target.LocalHold;
                previous.AirWork = target.AirWork;
                previous.BoardForWork = target.BoardForWork;
                previous.BatchStand = target.BatchStand;
                previous.WalkingHand = target.WalkingHand;
                previous.FootingShift = target.FootingShift;
                previous.Name = target.Name;
                ApplyTaskTravelMethod(actor, owner);
                return;
            }
            actor.TaskTravel = target;
            ApplyTaskTravelMethod(actor, owner);
            // Navigator owns coordinate and method changes. Clearing a
            // rejected stand while looking for another is not a new intent.
            if (followChanged) actor.AutoTeleport?.ResetObservation();
        }

        private static bool TaskPylonRequirementMet(Actor actor, TaskJob job) =>
            job.TravelMethod != CompanionTravelMethod.RequirePylon ||
                actor.Behavior.Navigator.HasTaskPylonReceipt(job.Id, job.SourcePylon, job.DestinationPylon);

        private void ApplyTaskTravelMethod(Actor actor, TaskJob job)
        {
            if (actor.TaskTravel is TaskTravel travel && job != null && !job.Paused && actor.TaskControlId == job.Id)
            {
                var method = travel.LocalHold ? CompanionTravelMethod.Walk : job.TravelMethod;
                var from = travel.LocalHold ? null : job.SourcePylon;
                var to = travel.LocalHold ? null : job.DestinationPylon;
                if (!travel.LocalHold && method == CompanionTravelMethod.RequirePylon &&
                    (travel.Method != method || travel.SourcePylon != from || travel.DestinationPylon != to))
                    travel.Arrived = false;
                travel.Method = method;
                travel.SourcePylon = from;
                travel.DestinationPylon = to;
            }
        }

        private CompanionTaskOutcome StandByTask(TaskExecution execution)
        {
            var actor = execution.Actor;
            if (actor.Fishing != null) EndFishingActivity(actor);
            actor.TaskControlId = execution.Job.Id;
            execution.Job.KeepControl = true;
            SetTaskTravel(actor, new TaskTravel
            { Feet = CompanionNativeContact.Feet(actor.Body), Arrived = true, LocalHold = true, Name = "当前位置" });
            return TaskOutcome("succeeded", "已切换为原地待命。");
        }

        private CompanionTaskOutcome FollowTask(TaskExecution execution)
        {
            var actor = execution.Actor;
            if (actor.Fishing != null) EndFishingActivity(actor);
            actor.TaskControlId = execution.Job.Id;
            execution.Job.KeepControl = true;
            SetTaskTravel(actor, new TaskTravel { FollowOwner = true, Name = "主人" });
            return TaskOutcome("succeeded", "已开始跟随主人。");
        }

        private void ClearTaskControl(Actor actor)
        {
            // Restoring a persisted off preference must hold here, without
            // sending the body back to where it was before the independent job.
            if (actor.TaskControlId!=Guid.Empty && !actor.Profile.Behavior.Follow) actor.Behavior.ResumeStandbyAt(actor.Body);
            actor.ContinuousSiteFishing = null;
            actor.TaskControlId = Guid.Empty;
            SetTaskTravel(actor,null);
            if (actor.TaskCombat != null)
            {
                actor.TaskCombat = null;
                actor.Combat.Reset();
            }
            if (actor.Fishing?.OwnerTaskId != null) EndFishingActivity(actor);
        }

    }
}
