using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using HarmonyLib;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.ChestLocator;
using JueMingR.TerrariaHost.World;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.IO;
using Terraria.Net;
using Terraria.WorldBuilding;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private readonly Dictionary<Actor, NativeTaskCraft> taskCrafts = new Dictionary<Actor, NativeTaskCraft>();
        private static readonly Harmony TaskCraftHarmony = new Harmony("JueMingR.Companions.TaskCrafting");

        private static readonly AccessTools.FieldRef<Dictionary<int, int>> CraftOwned = AccessTools.StaticFieldRefAccess<Dictionary<int, int>>(
            AccessTools.Field(typeof(Recipe), "_ownedItems"));
        private static readonly AccessTools.FieldRef<List<Chest>> CraftChests = AccessTools.StaticFieldRefAccess<List<Chest>>(
            AccessTools.Field(typeof(Recipe), "_recipeChests"));
        private static readonly AccessTools.FieldRef<Queue<CraftingRequests.RemoteCraftRequest>> CraftPending =
            AccessTools.StaticFieldRefAccess<Queue<CraftingRequests.RemoteCraftRequest>>(AccessTools.Field(typeof(CraftingRequests), "_pendingCrafts"));
        private static readonly AccessTools.FieldRef<int> CraftFakeCursorType = AccessTools.StaticFieldRefAccess<int>(AccessTools.Field(typeof(FakeCursorItem), "_type"));
        private static readonly AccessTools.FieldRef<int> CraftFakeCursorStack = AccessTools.StaticFieldRefAccess<int>(AccessTools.Field(typeof(FakeCursorItem), "_stack"));
        private static readonly AccessTools.FieldRef<int> CraftFakeCursorPrefix = AccessTools.StaticFieldRefAccess<int>(AccessTools.Field(typeof(FakeCursorItem), "_prefix"));
        private static readonly AccessTools.FieldRef<int> CraftEffectType = AccessTools.StaticFieldRefAccess<int>(AccessTools.Field(typeof(CraftingEffects), "_justCraftedItemType"));
        private static readonly AccessTools.FieldRef<float> CraftEffectGlow = AccessTools.StaticFieldRefAccess<float>(AccessTools.Field(typeof(CraftingEffects), "_mouseItemGlow"));
        private static readonly Action<Player> CollectCraftMaterials = (Action<Player>)Delegate.CreateDelegate(typeof(Action<Player>),
            AccessTools.Method(typeof(Recipe), "CollectItemsToCraftWithFrom"));
        private static readonly Action<Item[], int> CountCraftMaterials = (Action<Item[], int>)Delegate.CreateDelegate(typeof(Action<Item[], int>),
            AccessTools.Method(typeof(Recipe), "CollectItems", new[] { typeof(Item[]), typeof(int) }));
        private static readonly Action CountCraftGroups = (Action)Delegate.CreateDelegate(typeof(Action), AccessTools.Method(typeof(Recipe), "AddFakeCountsForItemGroups"));
        private static readonly Action<bool> SettleCraftWithoutSend = (Action<bool>)Delegate.CreateDelegate(typeof(Action<bool>),
            AccessTools.Method(typeof(CraftingRequests), "HandleResponse"));
        private static readonly AccessTools.FieldRef<Recipe, Recipe.RequiredItemEntry[]> CraftRequirements =
            AccessTools.FieldRefAccess<Recipe, Recipe.RequiredItemEntry[]>("requiredItemQuickLookup");

        [ThreadStatic] private static NativeTaskCraft craftingTask;
        private static bool craftHooksInstalled;
        partial void RegisterTaskProcessing();

        private sealed class NativeTaskCraft
        {
            internal TaskExecution Execution;
            internal readonly Queue<CraftingRequests.RemoteCraftRequest> Pending = new Queue<CraftingRequests.RemoteCraftRequest>();
            internal CompanionConnection Connection;
            internal Player Body, Owner;
            internal WorldFileData World;
            internal CompanionProfile ProtectedRevision;
            internal Recipe Recipe;
            internal byte[] Frame;
            internal int BodySlot, Completed, Granted;
            internal int ReceiveRemaining = -1; // Unfrozen until the first deadline or the old body retires.
            internal uint Deadline;
            internal long ReceiptActivation;
            internal bool Cancelled, Sent, PreviousCraftUnconfirmed, SettlingOnExit;
        }

        private sealed class NativeTaskCraftScope : IDisposable
        {
            private readonly Dictionary<int, int> previousCounts;
            private readonly List<Chest> previousChests;
            private readonly Queue<CraftingRequests.RemoteCraftRequest> previousPending;
            private readonly Item previousCursor;
            private readonly int cursorType, cursorStack, cursorPrefix, effectType;
            private readonly float effectGlow;
            private readonly NativeTaskCraft previousCraft;
            private readonly CompanionHooks.Scope ownerScope;

            internal NativeTaskCraftScope(Actor actor, NativeTaskCraft work = null)
            {
                ownerScope = work == null ? null : CompanionHooks.Enter(actor, actor.Body.Center, inventory: true,
                    suppressSend: work.SettlingOnExit);
                previousCounts = CraftOwned();
                previousChests = CraftChests();
                previousPending = CraftPending();
                previousCursor = Main.mouseItem;
                cursorType = CraftFakeCursorType();
                cursorStack = CraftFakeCursorStack();
                cursorPrefix = CraftFakeCursorPrefix();
                effectType = CraftEffectType();
                effectGlow = CraftEffectGlow();
                previousCraft = craftingTask;
                CraftOwned() = new Dictionary<int, int>();
                CraftChests() = new List<Chest>();
                CraftPending() = work?.Pending ?? new Queue<CraftingRequests.RemoteCraftRequest>();
                if (work != null)
                {
                    craftingTask = work;
                    Main.mouseItem = new Item();
                    FakeCursorItem.Reset();
                }
            }

            public void Dispose()
            {
                CraftOwned() = previousCounts;
                CraftChests() = previousChests;
                CraftPending() = previousPending;
                Main.mouseItem = previousCursor;
                CraftFakeCursorType() = cursorType;
                CraftFakeCursorStack() = cursorStack;
                CraftFakeCursorPrefix() = cursorPrefix;
                CraftEffectType() = effectType;
                CraftEffectGlow() = effectGlow;
                craftingTask = previousCraft;
                ownerScope?.Dispose();
            }
        }

        partial void RegisterCraftTaskOperations()
        {
            var output = new TaskField("item_type", "integer", true, 1, ItemID.Count - 1);
            var recipe = new TaskField("recipe_id", "integer", min: 0, max: 65535);
            var nearby = new TaskField("allow_nearby", "boolean");
            RegisterTaskObservation("craft_availability", "查指定成品的当前原版配方条件、实际材料与可制作数量。附近储存须显式 allow_nearby。",
                ObserveTaskCraft, output, new TaskField("amount", "integer", min: 1, max: 99999), recipe, nearby);
            RegisterTaskOperation("craft_item", "使用原版配方和队友的实际材料制作至少指定成品数量。允许附近储存须显式 allow_nearby。",
                CraftTaskItem, CancelTaskCraft, output, new TaskField("amount", "integer", true, 1, 99999), recipe, nearby);
            RegisterTaskProcessing();
        }

        private CompanionTaskOutcome ObserveTaskCraft(TaskExecution execution)
        {
            using (new NativeTaskCraftScope(execution.Actor))
            {
                if (!PrepareCraftScene(execution, out var missing)) return TaskOutcome("waiting", missing);
                var pick = ChooseCraftRecipe(execution, execution.Number("amount", 1), out int count, out string reason);
                return TaskOutcome("succeeded", reason, count, pick >= 0 ? "recipe:" + pick : null,
                    observationEvidence: execution.CaptureObservationEvidence ? ObservationEvidence(execution.Number("item_type"), pick, reason) : null);
            }
        }

        private bool PrepareCraftScene(TaskExecution execution, out string reason)
        {
            var actor = execution.Actor;
            var body = actor.Body;
            reason = "等待队友周围制作站和环境地形加载。";
            if (!RefreshActorEnvironment(actor)) return false;
            var reach = WorldUtils.ClampToWorld(TileReachCheckSettings.Simple.GetTileRegion(body, body.ateArtisanBread ? 4 : 0));
            if (!WorldTileKnowledge.RegionKnown(reach.Left, reach.Top, reach.Right + 1, reach.Bottom + 1)) return false;
            body.AdjTiles();
            bool allowed = execution.Flag("allow_nearby") && Player.Settings.CraftFromNearbyChests;
            // The original nearby-bank scan indexes every tile in its range.
            // Let main inventory recipes progress while that region is unknown.
            var center = body.Center.ToTileCoordinates();
            var banks = WorldUtils.ClampToWorld(new Microsoft.Xna.Framework.Rectangle(center.X - 40, center.Y - 40, 81, 81));
            bool enableNear = allowed && WorldTileKnowledge.RegionKnown(banks.Left, banks.Top, banks.Right, banks.Bottom);
            bool original = Player.Settings.CraftFromNearbyChests;
            try
            {
                Player.Settings.CraftFromNearbyChests = enableNear;
                CollectCraftMaterials(body);
            }
            finally { Player.Settings.CraftFromNearbyChests = original; }

            var chests = CraftChests();
            if (chests.RemoveAll(chest => !CraftSourceCurrent(actor, chest, enableNear)) > 0)
            {
                // Original collection included the candidate list. Rebuild
                // the native counts and recipe groups from admitted sources.
                CraftOwned().Clear();
                CountCraftMaterials(body.inventory, 58);
                foreach (var chest in chests) CountCraftMaterials(chest.item, chest.maxItems);
                CountCraftGroups();
                CraftingRequests.SubtractPendingRequests();
            }
            reason = null;
            return true;
        }

        private bool CraftSourceCurrent(Actor actor, Chest chest, bool allowNearby)
        {
            if (chest == null) return false;
            if (chest.bankChest) return ReferenceEquals(chest, actor.Body.bank4) ? actor.Body.disableVoidBag < 0 : allowNearby;
            if (!allowNearby || !WorldTileKnowledge.CellKnown(chest.x, chest.y) || chest.index < 0 || chest.index >= Main.chest.Length ||
                !ReferenceEquals(Main.chest[chest.index], chest) || !CraftingRequests.CanCraftFromChest(chest, actor.Body.whoAmI)) return false;
            var origin = Main.tile[chest.x, chest.y];
            return origin.active() && TileID.Sets.BasicChest[origin.type] &&
                (Main.netMode != 1 || !ReferenceEquals(actor.Connection, actor.ExpiredCraftConnection) && ChestReceiveObserver.TaskContentsCurrent(chest));
        }

        private int ChooseCraftRecipe(TaskExecution execution, int amount, out int count, out string reason)
        {
            int recipe = execution.Number("recipe_id", -1), type = execution.Number("item_type"), best = -1;
            count = 0;
            reason = "当前版本未找到指定产物的配方。";
            var body = execution.Actor.Body;
            int end = recipe >= 0 ? Math.Min(Recipe.numRecipes, recipe + 1) : Recipe.numRecipes;
            for (int i = Math.Max(0, recipe); i < end; i++)
            {
                var candidate = Main.recipe[i];
                if (candidate?.createItem?.type != type || candidate.createItem.stack <= 0) continue;
                var missing = new List<string>();
                if (!candidate.PlayerMeetsEnvironmentConditions(body, missing))
                {
                    if (best == -1) reason = missing.Count > 0 ? "缺少当前制作条件：" + String.Join("、", missing) : "当前世界或人物条件不允许此配方。";
                    continue;
                }
                if (!Recipe.CollectedEnoughItemsToCraft(candidate))
                {
                    if (best == -1) reason = execution.Flag("allow_nearby") ? "当前已确认可用材料不足，附近箱子须已同步、解锁且空闲。" :
                        "队友背包和原版可用虚空袋的材料不足。";
                    continue;
                }
                int batches = CountTaskCraftBatches(execution.Actor, candidate, Math.Min(128, (amount + candidate.createItem.stack - 1) / candidate.createItem.stack));
                int available = batches * candidate.createItem.stack;
                if (available <= count)
                {
                    if (count == 0) reason = "原版扣料次序会触及收藏、占用槽或不够分配的配方组。";
                    continue;
                }
                count = available;
                best = i;
                reason = "可按原版配方制作 " + count + " 件。";
                if (count >= amount) break;
            }
            return best;
        }

        private int CountTaskCraftBatches(Actor actor, Recipe recipe, int limit)
        {
            var sources = new List<(Item Item, bool Protected, int Left)>();
            void Add(Item[] items, int count, CompanionInventoryArea? area)
            {
                for (int index = 0; index < count; index++)
                {
                    var item = items[index];
                    if (item == null || item.IsAir) continue;
                    sources.Add((item, item.favorited || area.HasValue && TaskResourceSlotBlocked(actor, false, area.Value, index), item.stack));
                }
            }
            Add(actor.Body.inventory, 58, CompanionInventoryArea.Inventory);
            foreach (var chest in CraftChests())
            {
                CompanionInventoryArea? area = null;
                foreach (var entry in BankTaskEndpoints)
                    if (ReferenceEquals(CompanionResources.Items(actor.Body, entry.Area), chest.item)) { area = entry.Area; break; }
                Add(chest.item, chest.maxItems, area);
            }
            // Forecast only. Vanilla still chooses and debits the materials,
            // including its alchemy discount RNG, during the real craft.
            var requirements = CraftRequirements(recipe);
            for (int batch = 0; batch < limit; batch++)
                foreach (var ingredient in requirements)
                {
                    if (ingredient.itemIdOrRecipeGroup == 0) break;
                    int left = ingredient.stack;
                    for (int s = 0; s < sources.Count && left > 0; s++)
                    {
                        var source = sources[s];
                        if (source.Left <= 0 || !ingredient.Matches(source.Item.type)) continue;
                        if (source.Protected) return batch;
                        int used = Math.Min(left, source.Left);
                        left -= used;
                        sources[s] = (source.Item, source.Protected, source.Left - used);
                    }
                    if (left != 0) return batch;
                }
            return limit;
        }

        private CompanionTaskOutcome CraftTaskItem(TaskExecution execution)
        {
            var actor = execution.Actor;
            int amount = execution.Number("amount");
            if (actor.RecallAfterItemReceipt) return TaskOutcome("waiting", RecallSettlementMessage);
            if (!(execution.State is NativeTaskCraft work))
            {
                if (taskCrafts.ContainsKey(actor)) return TaskOutcome("waiting", "正在等待上次制作结算。");
                execution.State = work = new NativeTaskCraft { Execution = execution, Connection = actor.Connection,
                    Body = actor.Body, BodySlot = actor.Body.whoAmI, Owner = owner, World = Main.ActiveWorldFileData };
            }
            if (work.Pending.Count != 0) return work.Sent ? WaitingForCraftReceipt(work) : SendPreparedTaskCraft(work);
            if (work.Completed >= amount) return CompletedTaskCraft(work);
            if (!FishingHandFree(actor.Body) || actor.Body.IsStackingItems() || actor.Body.chest != -1)
                return TaskOutcome("waiting", "等待队友结束手中动作和容器操作。", work.Completed);
            if (Main.netMode == 1 && (actor.Connection == null || actor.Connection.Finished))
                return TaskOutcome("failed", "队友的原版制作连接未就绪。", work.Completed);
            if (!EnsureCraftHooks()) return TaskOutcome("failed", "原版制作结果接口未就绪。", work.Completed);
            using (new NativeTaskCraftScope(actor, work))
            {
                if (!PrepareCraftScene(execution, out string failure)) return TaskOutcome("waiting", failure, work.Completed);
                int index = ChooseCraftRecipe(execution, 1, out _, out failure);
                if (index < 0)
                {
                    if (actor.Connection != null && ReferenceEquals(actor.Connection, actor.ExpiredCraftConnection))
                        failure = "上次联机制作未确认。当前连接只使用本地材料。";
                    return TaskOutcome(work.Completed > 0 ? "partial" : "failed", failure, work.Completed);
                }
                work.Recipe = Main.recipe[index];
                work.Frame = null;
                work.Granted = 0;
                work.PreviousCraftUnconfirmed = actor.CraftResultEvidenceUpdate ?? actor.Profile.CraftResultUnconfirmed;
                try
                {
                    CraftingRequests.CraftItem(work.Recipe, 1, quickCraft: true);
                    FinishNativeCraftCursor(actor);
                }
                catch (Exception) when (work.Pending.Count == 1)
                {
                    // The actor's original packet is intercepted, not sent
                    // here. There is a native refund only if it kept the debit.
                    SettleCraftWithoutSend(false);
                    InvalidateItemSources(actor);
                    return TaskOutcome(work.Completed > 0 ? "partial" : "failed", CraftNotSentMessage, work.Completed);
                }
                catch (Exception)
                {
                    execution.MarkSubmitted(); // A local native debit may already have happened.
                    throw;
                }
                finally { actor.Dirty = true; }
            }
            InvalidateItemSources(actor);
            if (work.Pending.Count != 0)
            {
                taskCrafts[actor] = work;
                if (work.Frame == null) return CancelPreparedTaskCraft(work);
                // Capture the real post-debit body and uncertainty together.
                // A process exit cannot reload it as a clean, pre-debit save.
                work.Deadline = Main.GameUpdateCount + CraftWaitTicks;
                actor.CraftResultEvidenceUpdate = true;
                try { CaptureActorState(actor); }
                catch (Exception) { return CancelPreparedTaskCraft(work); }
                work.ProtectedRevision = actor.Profile;
                return TaskOutcome("waiting", "正在保存本次联机制作的扣料记录。", work.Completed);
            }
            execution.MarkSubmitted();
            work.Completed += work.Granted;
            if (work.Granted == 0) return TaskOutcome(work.Completed > 0 ? "partial" : "failed", "原版未发放指定产物。", work.Completed);
            return work.Completed >= amount ? CompletedTaskCraft(work) :
                TaskOutcome("running", "已制作 " + work.Completed + " 件。", work.Completed);
        }

        private const string CraftNotSentMessage = "联机制作请求未发出，原版已退回本次扣料。";
        private const string CraftUnconfirmedMessage = "这名队友有尚未确认的联机制作。未补发材料或成品。";
        private const uint CraftWaitTicks = 600;

        private static CompanionTaskOutcome WaitingForCraftReceipt(NativeTaskCraft work) =>
            TaskOutcome("waiting", "制作已交给队友连接，等待服务器确认材料。", work.Completed);

        private bool CraftContextCurrent(NativeTaskCraft work)
        {
            var actor = work.Execution.Actor;
            var identity = work.Execution.Job.Identity;
            return Main.netMode == 1 && work.World != null && ReferenceEquals(work.World, world) &&
                ReferenceEquals(world, Main.ActiveWorldFileData) && ReferenceEquals(work.Owner, owner) && identity.WorldSession == session &&
                identity.OwnerId == actor.Profile.OwnerId && identity.ProfileId == actor.Profile.Id && identity.DataEpoch == actor.Profile.DataEpoch &&
                work.Connection != null && ReferenceEquals(actor.Connection, work.Connection) && ReferenceEquals(actor.Body, work.Body) &&
                actor.Ready && !actor.Faulted && !actor.PermanentDeathPending && work.Body.active && work.Body.whoAmI == work.BodySlot &&
                ReferenceEquals(OwnedSlot(work.BodySlot), actor) && ReferenceEquals(Main.player[work.BodySlot], work.Body);
        }

        private bool CraftPreparedCurrent(NativeTaskCraft work) => CraftContextCurrent(work) && !work.Body.dead &&
            work.Execution.Job.Identity.Activation == work.Execution.Actor.Generation &&
            profiles.OwnsActivation(work.Execution.Actor.Profile.Id, work.Execution.Actor.Generation);

        private bool CraftReceiptCurrent(NativeTaskCraft work) => work.Sent && work.Pending.Count == 1 &&
            !work.Execution.Actor.Closing && CraftContextCurrent(work) && (!work.Body.dead || work.Body.difficulty == 0) &&
            work.ReceiptActivation == work.Execution.Actor.Generation && profiles.OwnsActivation(work.Execution.Actor.Profile.Id, work.ReceiptActivation);

        private CompanionTaskOutcome SendPreparedTaskCraft(NativeTaskCraft work)
        {
            var actor = work.Execution.Actor;
            if (!CraftPreparedCurrent(work)) return ForgetUnconfirmedCraft(work);
            if (actor.Closing || actor.DrainingActions || work.Cancelled ||
                !ReferenceEquals(actor.Profile, work.ProtectedRevision) || profiles.SaveFailed(actor.Profile.Id) ||
                CraftWaitExpired(work)) return CancelPreparedTaskCraft(work);
            if (!profiles.IsRevisionSaved(work.ProtectedRevision))
                return TaskOutcome("waiting", "正在保存本次联机制作的扣料记录。", work.Completed);
            bool accepted;
            try { accepted = work.Connection.TrySend(work.Frame); }
            catch (CompanionConnection.SendQueueFullException) when (!work.Connection.IsRelay) { accepted = false; }
            // A relay can publish the frame before throwing. Only a proven
            // non-send can run the native refund without a server denial.
            catch (Exception) { accepted = true; }
            if (!accepted) return CancelPreparedTaskCraft(work);
            work.Sent = true;
            // The bool carries no recipe, slot or sequence. The one submitted
            // FIFO entry owns this receipt; the execution identity never moves.
            work.ReceiptActivation = actor.Generation;
            work.Frame = null;
            work.ReceiveRemaining = -1;
            work.Deadline = Main.GameUpdateCount + CraftWaitTicks;
            work.Execution.MarkSubmitted();
            return WaitingForCraftReceipt(work);
        }

        private CompanionTaskOutcome CancelPreparedTaskCraft(NativeTaskCraft work, bool capture = true)
        {
            if (work.Sent || work.Pending.Count != 1) return ForgetUnconfirmedCraft(work);
            taskCrafts.Remove(work.Execution.Actor);
            bool refunded = ApplyNativeCraftResult(work, null);
            RecordSettledCraft(work, capture, uncertain: !refunded);
            return refunded ? TaskOutcome(work.Completed > 0 ? "partial" : "failed", CraftNotSentMessage, work.Completed) :
                TaskOutcome("unconfirmed", "本次制作未发出，未能确认全部材料已退回。", work.Completed);
        }

        private void RecordSettledCraft(NativeTaskCraft work, bool capture = true, bool uncertain = false)
        {
            var actor = work.Execution.Actor;
            actor.CraftResultEvidenceUpdate = uncertain || work.PreviousCraftUnconfirmed;
            actor.Dirty = true;
            InvalidateItemSources(actor);
            // The exact grant/refund and removal of this attempt's marker
            // must share a save. A capture error retains the real live body.
            if (!capture) return;
            try { CaptureActorState(actor); }
            catch (Exception) { pendingItemCaptures.Add(actor.Profile.Id); }
        }

        private static CompanionTaskOutcome CompletedTaskCraft(NativeTaskCraft work) => TaskOutcome("succeeded",
            "实际制作 " + work.Completed + " 件。", work.Completed, work.Completed.ToString(CultureInfo.InvariantCulture));

        private static bool EnsureCraftHooks()
        {
            if (craftHooksInstalled) return true;
            try
            {
                TaskCraftHarmony.Patch(AccessTools.Method(typeof(NetManager), nameof(NetManager.SendToServer)),
                    prefix: new HarmonyMethod(typeof(HostCompanions), nameof(CaptureNativeCraftFrame)));
                TaskCraftHarmony.Patch(AccessTools.Method(typeof(Main), nameof(Main.CraftItem_GrantItem)),
                    postfix: new HarmonyMethod(typeof(HostCompanions), nameof(ObserveNativeCraftGrant)));
                return craftHooksInstalled = true;
            }
            catch (Exception) { TaskCraftHarmony.UnpatchAll(TaskCraftHarmony.Id); return false; }
        }

        private static bool CaptureNativeCraftFrame(NetPacket __0)
        {
            var work = craftingTask;
            if (work == null || __0.Id != NetManager.Instance.GetId<CraftingRequests.NetCraftingRequestsModule>()) return true;
            try
            {
                __0.ShrinkToFit();
                work.Frame = new byte[__0.Length];
                Buffer.BlockCopy(__0.Buffer.Data, 0, work.Frame, 0, __0.Length);
            }
            finally { __0.Recycle(); }
            return false;
        }

        private static void ObserveNativeCraftGrant(Recipe __0, bool __runOriginal)
        {
            if (__runOriginal && craftingTask != null && ReferenceEquals(craftingTask.Recipe, __0)) craftingTask.Granted += __0.createItem.stack;
        }

        private static void FinishNativeCraftCursor(Actor actor)
        {
            // The native grant may retain a remainder in the actor's borrowed
            // cursor. Keep its actual Item and let vanilla return or drop it.
            if (!Main.mouseItem.IsAir) actor.Body.GetOrDropItem(Main.mouseItem, GetItemSettings.ReturnItemShowAsNewNoCoinMerge);
            Main.mouseItem = new Item();
        }

        private static void SettleNativeCraftReceipt(bool accepted)
        {
            var module = (CraftingRequests.NetCraftingRequestsModule)NetManager.Instance.GetModule<CraftingRequests.NetCraftingRequestsModule>();
            using (var stream = new MemoryStream(new[] { accepted ? (byte)1 : (byte)0 }))
            using (var reader = new BinaryReader(stream)) module.DeserializeResponse(reader);
        }

        private static int CraftItemBalance(Actor actor, int type, bool includeVoid)
        {
            int count = 0;
            // Native GetItem can fill the dedicated ammo/coin slots too.
            for (int slot = 0; slot < 58; slot++)
                if (actor.Body.inventory[slot]?.type == type) count += actor.Body.inventory[slot].stack;
            if (includeVoid)
                foreach (var item in actor.Body.bank4.item)
                    if (item?.type == type) count += item.stack;
            return count;
        }

        // null is a proven non-send; false is the server's own denial. Both
        // use the native refund. An overflow request is not an inventory gain
        // (in particular an EOF socket cannot send a reserved world drop).
        private static bool ApplyNativeCraftResult(NativeTaskCraft work, bool? receipt)
        {
            var actor = work.Execution.Actor;
            var request = work.Pending.Peek();
            bool approved = receipt == true;
            int type = request.result.type, expected = request.result.stack;
            int before = approved ? CraftItemBalance(actor, type, includeVoid: false) : 0;
            var refunds = approved ? null : request.consumed.GroupBy(item => item.type)
                .Select(group => (Type: group.Key, Amount: group.Sum(item => item.stack),
                    Before: CraftItemBalance(actor, group.Key, includeVoid: true))).ToArray();
            bool consumed = false;
            try
            {
                using (new NativeTaskCraftScope(actor, work))
                {
                    if (receipt.HasValue) SettleNativeCraftReceipt(receipt.Value);
                    else SettleCraftWithoutSend(false);
                    FinishNativeCraftCursor(actor);
                }
                consumed = work.Pending.Count == 0;
            }
            catch (Exception)
            {
                // Native dequeues first. Preserve real changes and the save
                // marker; an interrupted consumer must never be replayed.
            }
            work.Granted = approved ? Math.Min(expected, Math.Max(0, CraftItemBalance(actor, type, includeVoid: false) - before)) : 0;
            return consumed && (approved ? work.Granted == expected : refunds.All(refund =>
                CraftItemBalance(actor, refund.Type, includeVoid: true) - refund.Before >= refund.Amount));
        }

        private bool ConsumeTaskCraftResponse(Actor actor, CompanionConnection source, byte[] packet, int indexInBatch)
        {
            if (packet.Length != 4 || packet[0] != MessageID.NetModules ||
                BitConverter.ToUInt16(packet, 1) != NetManager.Instance.GetId<CraftingRequests.NetCraftingRequestsModule>()) return false;
            if (!taskCrafts.TryGetValue(actor, out var work) || !ReferenceEquals(source, work.Connection) ||
                work.ReceiveRemaining >= 0 && indexInBatch >= work.ReceiveRemaining || packet[3] > 1 || !CraftReceiptCurrent(work)) return true;
            taskCrafts.Remove(actor);
            bool approved = packet[3] != 0;
            bool credited = ApplyNativeCraftResult(work, approved);
            work.Sent = false;
            work.ProtectedRevision = null;
            RecordSettledCraft(work, uncertain: !credited);
            work.Completed += work.Granted;
            if (!credited)
                work.Execution.Settle(TaskOutcome("unconfirmed", approved ? "服务器已批准制作，但未能确认成品全部入包。" :
                    "服务器未批准制作，未能确认全部材料已退回。", work.Completed));
            else if (work.Completed >= work.Execution.Number("amount")) work.Execution.Settle(CompletedTaskCraft(work));
            else if (work.Cancelled || actor.RecallAfterItemReceipt || !approved)
                work.Execution.Settle(TaskOutcome(work.Completed > 0 ? "partial" : "failed",
                    approved ? "服务器已确认，实际制作 " + work.Completed + " 件。" : "服务器未批准扣料，原版已退回本次本地材料。", work.Completed));
            return true;
        }

        private static void CancelTaskCraft(TaskExecution execution)
        {
            if (execution.State is NativeTaskCraft work) work.Cancelled = true;
        }

        private bool CraftAwaiting(Actor actor) => taskCrafts.TryGetValue(actor, out var work) && work.Sent;
        private bool CraftPreparingArchive(Actor actor) => taskCrafts.TryGetValue(actor, out var work) && !work.Sent;

        private CompanionTaskOutcome ForgetUnconfirmedCraft(NativeTaskCraft work)
        {
            var actor = work.Execution.Actor;
            taskCrafts.Remove(actor);
            // Do not reuse an unfenced bool on this socket after an expired
            // request. Neither a late frame nor a fresh login can replay it.
            if (work.Sent) actor.ExpiredCraftConnection = work.Connection;
            return TaskOutcome("unconfirmed", CraftUnconfirmedMessage, work.Completed);
        }

        private static bool CraftWaitExpired(NativeTaskCraft work) => unchecked((int)(Main.GameUpdateCount - work.Deadline)) >= 0;

        private static void FreezeCraftReceivePrefix(NativeTaskCraft work, bool retiring = false)
        {
            if (work.ReceiveRemaining < 0 && (retiring || CraftWaitExpired(work)))
                work.ReceiveRemaining = work.Connection.BufferedReceiveCount;
        }

        private NativeTaskCraft BeginTaskCraftReceiveBatch(Actor actor, CompanionConnection source)
        {
            if (!taskCrafts.TryGetValue(actor, out var work) || !work.Sent || !ReferenceEquals(work.Connection, source)) return null;
            // Sample before dequeuing the first frame at the deadline. A
            // full budget delays only this prefix, not later incoming bytes.
            FreezeCraftReceivePrefix(work);
            return work.ReceiveRemaining >= 0 ? work : null;
        }

        private void SealWorldExitCraftReceipts()
        {
            foreach (var work in taskCrafts.Values)
            {
                if (!CraftReceiptCurrent(work)) continue;
                // Seal the game thread's eligible FIFO prefix at entry. A
                // prior deadline may already have fixed a shorter prefix.
                FreezeCraftReceivePrefix(work, retiring: true);
                work.SettlingOnExit = true;
            }
        }

        private void DrainWorldExitCraftReceipt(Actor actor)
        {
            if (!taskCrafts.TryGetValue(actor, out var work) || !work.SettlingOnExit || !CraftReceiptCurrent(work)) return;
            // Input and task continuation are retired. Only this receipt can
            // change the bag. The transport's capped FIFO bounds the scan,
            // and the borrow suppresses even a native overflow drop request.
            // Keep the transport available for the independent death tail.
            for (int index = 0; index < work.ReceiveRemaining && work.Sent; index++)
            {
                var packet = work.Connection.Receive();
                if (packet == null || packet[0] == MessageID.Kick) break;
                ConsumeTaskCraftResponse(actor, work.Connection, packet, index);
            }
        }

        private void PumpTaskCraftReceipts(Actor actor, NativeTaskCraft frozen, int framesRead)
        {
            if (!taskCrafts.TryGetValue(actor, out var work)) return;
            if (work.Sent)
            {
                if (ReferenceEquals(work, frozen)) work.ReceiveRemaining = Math.Max(0, work.ReceiveRemaining - framesRead);
                if (!CraftReceiptCurrent(work) || work.ReceiveRemaining == 0 || work.Connection.Finished && work.Connection.FinishedAndDrained)
                    work.Execution.Settle(ForgetUnconfirmedCraft(work));
            }
            else if (!CraftPreparedCurrent(work)) work.Execution.Settle(ForgetUnconfirmedCraft(work));
            else if (actor.DrainingActions || CraftWaitExpired(work) || work.Cancelled ||
                !ReferenceEquals(actor.Profile, work.ProtectedRevision) || profiles.SaveFailed(actor.Profile.Id))
                work.Execution.Settle(CancelPreparedTaskCraft(work));
        }

        internal void BeforeCompanionCraftDeath(Actor actor)
        {
            if (!taskCrafts.TryGetValue(actor, out var work)) return;
            if (work.Sent)
            {
                if (CraftReceiptCurrent(work)) FreezeCraftReceivePrefix(work);
            }
            else if (CraftPreparedCurrent(work)) work.Execution.Settle(CancelPreparedTaskCraft(work, capture: false));
        }

        private void RenewTaskCraftReceiptAfterDeath(Actor actor, long previous)
        {
            if (!actor.Body.dead || actor.Body.difficulty != 0 || !taskCrafts.TryGetValue(actor, out var work) ||
                !work.Sent || work.Pending.Count != 1 || work.ReceiptActivation != previous || !CraftContextCurrent(work)) return;
            // The real death retired the plan. Move only this sent entry's
            // receipt onto the replacement activation of the same body. EOF
            // does not revoke bytes already accepted on the original FIFO.
            FreezeCraftReceivePrefix(work);
            // An already expired request can still consume its frozen prefix,
            // but a new activation cannot reopen it or admit future bytes.
            if (work.ReceiveRemaining < 0 && previous == work.Execution.Job.Identity.Activation)
                work.Deadline = Main.GameUpdateCount + (uint)Math.Max(0, work.Body.respawnTimer) + CraftWaitTicks;
            work.Cancelled = true;
            work.ReceiptActivation = actor.Generation;
        }

        private void RetireTaskCraftConnection(Actor actor)
        {
            if (!taskCrafts.TryGetValue(actor, out var work)) return;
            work.Execution.Settle(!work.Sent && CraftPreparedCurrent(work) ? CancelPreparedTaskCraft(work, capture: false) : ForgetUnconfirmedCraft(work));
        }
    }
}
