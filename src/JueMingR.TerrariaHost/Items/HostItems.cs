using System;
using System.Diagnostics;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using HarmonyLib;
using JueMingR.Features.Items;
using JueMingR.Infrastructure.Storage;
using JueMingR.Platform.Items;
using JueMingR.Platform.Runtime;
using JueMingR.Platform.Settings;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Items
{
    // Composition and lifetime only. The Feature owns lists/priority; concrete
    // adapters own native calls and causal scopes. One real config document.
    internal sealed class HostItems : IRuntimeFeature, IRuntimeFailureCleanup
    {
        private readonly PreferenceDocument<ItemAutomationSettings> preferences;
        private readonly Stopwatch startup = Stopwatch.StartNew();
        private long appliedRevision = -1;
        private bool stopping;
        private bool actionPlayerAvailable;
        private PreferenceStatus? reported;
        private string reportedCapability, reportedSource;
        internal readonly SingleFeatureRuntime Runtime;
        internal Action<string, Exception, Exception> FaultReport { get; set; }
        internal F5.F5FailureReport BusinessReport { get { return World.BusinessReport; } set { World.BusinessReport=value; if(Operations.DiscardFeedback!=null)Operations.DiscardFeedback.BusinessReport=value; } }
        private sealed class SourceFailure
        {
            internal string Phase;
            internal Exception Error;
        }
        private SourceFailure pendingSourceFailure;
        private bool sourceStopped;

        // MessageBuffer can run outside the game thread. Publish only the first
        // fault there; all ownership changes and reporting remain on this host.
        internal void SourceFailed(string phase, Exception error)
        {
            if (Thread.CurrentThread.ManagedThreadId != ThreadId)
            {
                Interlocked.CompareExchange(ref pendingSourceFailure,
                    new SourceFailure { Phase = phase, Error = error }, null);
                return;
            }
            Exception cleanup = null;
            if (!sourceStopped)
            {
                sourceStopped = true;
                try { FailClosed(); } catch (Exception failure) { cleanup = failure; }
            }
            FaultReport?.Invoke(phase, error, cleanup);
        }
        internal void DrainSourceFailure()
        {
            if (Volatile.Read(ref pendingSourceFailure) == null) return;
            var fault = Interlocked.Exchange(ref pendingSourceFailure, null);
            if (fault != null) SourceFailed(fault.Phase, fault.Error);
        }
        internal readonly ItemOperationOwnership Ownership = new ItemOperationOwnership();
        internal readonly ItemHostObservation World;
        internal readonly ItemAutomationFeature Feature;
        internal readonly ItemVanillaOperations Operations;
        internal readonly ItemNearbyStorage Storage;
        internal readonly int ThreadId = Thread.CurrentThread.ManagedThreadId;
        internal Func<int, bool> AllowsOwnedUse;
        internal Func<Item[],int,bool> AllowsOwnedTools {get;set;}
        internal Func<Item,bool> OwnsBuildHeldMaterial;
        internal Func<bool> HasConstructionPending;
        internal Func<Item,bool> ConstructionPendingProtected;
        internal Func<Item[],int,bool> AllowsOwnedConstructionMaterial;
        internal Func<Item[],int,bool> AllowsOwnedCombat {get;set;}
        internal bool ReturningSelection {get;private set;}
        // Synchronous owner scope only: explicit user Select still advances
        // intent, while a completed native lease returns without impersonating it.
        internal void ReturnSelection(Action select)
        {ReturningSelection=true;try{select();}finally{ReturningSelection=false;}}
        internal Func<Item[],int,bool> AllowsOwnedRecovery {get;set;}
        internal Func<bool> AllowsOwnedPayment {get;set;}
        internal Func<Item[],int,bool> AllowsOwnedProcessing {get;set;}
        internal Func<Item[],int,bool> ControlledBag {get;set;}
        internal Func<bool> ObservesProcessing {get;set;}
        internal Func<bool> AllowsProcessingPayment {get;set;}
        internal Action UpdateFishingStorage {get;set;}
        internal Func<ulong> FishingClock {get;set;}
        internal string CapabilityError { get; private set; }
        internal string SourceMessage { get; set; }
        internal Exception SetupError { get; private set; }
        internal bool Available { get; private set; }
        internal ulong Tick { get; private set; }
        internal PreferenceSnapshot<ItemAutomationSettings> Preferences { get { return preferences.Snapshot; } }
        public bool Enabled { get { return Feature.Enabled; } }
        internal HostItems(string verifiedGameDirectory, SingleFeatureRuntime runtime, Func<bool> canStartActions)
            :this(verifiedGameDirectory,runtime,canStartActions,canStartActions) { }
        internal HostItems(string verifiedGameDirectory, SingleFeatureRuntime runtime, Func<bool> canStartActions,Func<bool> canReleaseManualInput)
        {
            Runtime = runtime;
            World = new ItemHostObservation(() => Runtime.Generation, Ownership, canStartActions,canReleaseManualInput);
            Operations = new ItemVanillaOperations(World, Ownership);
            Storage = new ItemNearbyStorage(World, Ownership);
            Operations.Store = Storage.Execute;
            Feature = new ItemAutomationFeature(World, Operations, canStartActions,()=>FishingClock?.Invoke()??Tick);
            Storage.Consolidated = Feature.MapConsolidatedAcquisition;
            Storage.CanConsolidate = () => !Feature.HasFailed;
            var file = new AtomicFileDocument(Path.Combine(verifiedGameDirectory,
                "JueMingRData", "config", "features", "item-automation.json"), 65536, true, ".schema1-original");
            preferences = new PreferenceDocument<ItemAutomationSettings>(file, new RetiringItemCodec(file), ItemAutomationSettings.Default);
            Operations.DiscardFeedback = new ItemDiscardFeedback(() => Preferences.Value.DiscardFeedbackEnabled);
            var harmony = new Harmony("JueMingR.Items");
            try
            {
                // Resolve version-specific entry points inside this capability
                // boundary, so failure cannot take away Notes or the F5 shell.
                Operations.BindNativeOperation(); Storage.BindNativeOperation();
                ItemSourceHooks.Install(this, harmony);
                ItemPendingGuards.Install(this, harmony);
                World.AdditionalProtection = ItemPendingGuards.ProtectActiveMaterial;
                Storage.GuardsReady = true; Available = true;
            }
            catch (Exception e)
            {
                SetupError = e;
                try { foreach (var method in harmony.GetPatchedMethods().ToArray()) harmony.Unpatch(method, HarmonyPatchType.All, harmony.Id); } catch { }
                CapabilityError = "物品处理暂不可用，本次未启用自动操作。";
                Feature.FailClosed();
            }
            AppDomain.CurrentDomain.ProcessExit += OnExit;
        }
        internal void PollPreferences()
        {
            if (!Preferences.IsLoaded && startup.ElapsedMilliseconds >= 2000) preferences.AbandonSlowLoad();
            PreferenceSnapshot<ItemAutomationSettings> snapshot = Preferences;
            if (snapshot.IsLoaded && snapshot.Revision != appliedRevision) ApplyPreferences(snapshot);
        }
        internal bool Change(ItemAutomationSettings value)
        {
            if (stopping || !preferences.Set(value)) return false;
            ApplyPreferences(Preferences);
            return true;
        }
        private void ApplyPreferences(PreferenceSnapshot<ItemAutomationSettings> snapshot)
        {
            if (!snapshot.IsLoaded) return;
            Feature.Configure(snapshot.Value);
            Storage.ConfigureConsolidation(snapshot.Value);
            appliedRevision = snapshot.Revision;
        }
        internal bool ControlsEnabled { get { return !stopping && Available && !Feature.HasFailed && Preferences.IsLoaded && Runtime.IsSessionActive && World.Player != null; } }
        internal bool CompanionSlotProtected(Player player, Item[] array, int slot)
        {
            if (!ReferenceEquals(player, World.SessionPlayer) || slot < 0 || slot >= array.Length) return false;
            if (!ReferenceEquals(array, player.inventory)) return false;
            return CompanionMainSlotProtected(player, array, slot);
        }

        internal bool CompanionPaymentSlotProtected(Player player, Item[] array, int slot)
        {
            return !World.OwnsSessionPlayer(player) || ReferenceEquals(array, player.inventory) &&
                (slot == World.ManualSlot || CompanionMainSlotProtected(player, array, slot));
        }

        private bool CompanionMainSlotProtected(Player player, Item[] array, int slot)
        {
            var item = array[slot];
            // Manual organization does not inherit automation's favorite or
            // idle-selected-slot exclusions. Real pending/material owners do.
            return player.inventoryChestStack[slot] || (ConstructionPendingProtected?.Invoke(item) ?? false) ||
                (World.ProcessingProtection?.Invoke(item) ?? false) || (World.AdditionalProtection?.Invoke(item) ?? false);
        }

        internal void NotifyManualItemReplacement(Player player, Item[] array, int slot, Item before, Item after)
        {
            if (Thread.CurrentThread.ManagedThreadId != ThreadId || !ReferenceEquals(player, World.SessionPlayer) ||
                slot < 0 || slot >= array.Length || !ReferenceEquals(array[slot], after)) return;
            // This is the real post-commit event from the independent panel,
            // never a pickup receipt. Retire only that slot's reception history
            // and material return duty; no Store/Use/Recovery lease is cleared.
            Storage.RetireReception(array, slot);
            World.BeforeManualFallSlot?.Invoke(array, slot);
            ItemMaterialPreparation.Current?.AfterManualReplacement(before, after, ReferenceEquals(array, player.inventory) && slot < 50);
            World.InvalidateObservation();
        }
        internal int[] PickerTypes(ItemListKind list, out bool hasInventoryTypes)
        {
            // Membership and presentation order are separate. One opening reads
            // legal slots once; no live Item or slot identity escapes to the UI.
            var result = new List<int>(); var seen = new HashSet<int>(); Player player = World.Player;
            hasInventoryTypes = false;
            if (player == null) return result.ToArray();
            var existing = new HashSet<int>(list == ItemListKind.Sell ? Preferences.Value.SellTypes : Preferences.Value.DiscardTypes);
            for (int i = 0; i < 58; i++)
            {
                if (i >= 50 && i < 54) continue;
                Item item = player.inventory[i];
                if (item == null || item.stack <= 0 || item.type <= 0 || item.type >= ItemID.Count || ItemAutomationSettings.IsCoin(item.type)) continue;
                hasInventoryTypes = true;
                if (seen.Add(item.type) && !existing.Contains(item.type)) result.Add(item.type);
            }
            return result.ToArray();
        }
        internal bool CanCapture
        { get { return Feature.OrdinaryEnabled && CanObserve; } }
        private bool SourceAvailable
        {get{return !stopping && !sourceStopped && Volatile.Read(ref pendingSourceFailure) == null && Available && Preferences.IsLoaded && Runtime.IsSessionActive && Thread.CurrentThread.ManagedThreadId==ThreadId && World.Player!=null && !World.AutomaticOperation;}}
        internal bool CanCaptureFishing {get{return SourceAvailable && Feature.FishingStorageEnabled;}}
        internal bool CanObserve
        { get { return SourceAvailable && (Feature.OrdinaryEnabled || Storage.HasPendingReception || (ObservesProcessing?.Invoke()??false)); } }
        public void OnSessionStarted()
        { SourceMessage = null; Ownership.SetSession(Runtime.Generation); World.BeginSession(); Storage.RecheckManualSources(); actionPlayerAvailable = World.Player != null; Feature.OnSessionStarted(); }
        public void OnSessionEnded()
        { Feature.OnSessionEnded(); Ownership.SetSession(0); Storage.EndSession(); World.EndSession(); ItemSourceHooks.EndSession(); }
        public void Update(ulong tick)
        {
            // Session/World also serve other native consumers. Retain their
            // identity edges and only the original source's pending receipts.
            DrainSourceFailure();
            if (sourceStopped) { UpdateFailureCleanup(tick); return; }
            Tick = tick;
            bool available = World.Player != null;
            if (actionPlayerAvailable && !available) DiscardUnsubmittedAcquisitions();
            actionPlayerAvailable = available;
            Storage.Tick = tick; Storage.Update();UpdateFishingStorage?.Invoke(); Feature.Update(tick);
            if (Feature.HasFailed && CapabilityError == null) CapabilityError = "物品信息读取出错，自动处理已停止；结果未确认的操作不会自动重试。"; }
        internal void DiscardUnsubmittedAcquisitions()
        { Feature.DiscardPendingAcquisitions(); Storage.DiscardReceptions(); World.DiscardUnsubmittedObservation(); ItemSourceHooks.CancelPendingAcquisition(); }
        public void FailClosed()
        {
            Feature.FailClosed();
            var unknown = new ItemOperationResult(ItemOperationState.Unconfirmed, reason: "item-host-failed");
            Ownership.FinishSale(Runtime.Generation, unknown); Ownership.FinishDiscard(Runtime.Generation, unknown); Ownership.FinishStore(Runtime.Generation, unknown, Storage.AwaitingReplies);
            CapabilityError = "物品自动处理出错，已停止；结果未确认的操作不会自动重试。";
        }
        public void UpdateFailureCleanup(ulong tick)
        {
            // Accept only the pending source group's actual authority replies
            // (and its finite timeout). No acquisition drain, candidate scan,
            // source submission, resend or feature Update runs after failure.
            DrainSourceFailure();
            Tick = tick; Storage.Tick = tick; Storage.Update();
        }
        internal string PreferenceMessage
        {
            get
            {
                if (Preferences.CommitUnconfirmed) return "无法确认物品设置是否保存成功；本次仍可使用，文件已保护。";
                switch (Preferences.Status)
                {
                    case PreferenceStatus.Loading: return "正在加载物品设置";
                    case PreferenceStatus.Missing:
                    case PreferenceStatus.Pending:
                    case PreferenceStatus.Saved: return null;
                    default: return "物品设置加载或保存失败；当前修改仅本次有效，原文件已保留。";
                }
            }
        }
        internal void TakeFeedback(Action<string> display)
        {
            string message = PreferenceMessage;
            if (Preferences.IsLoaded && message != null && reported != Preferences.Status) { display(message); reported = Preferences.Status; }
            if (CapabilityError != null && CapabilityError != reportedCapability) { display(CapabilityError); reportedCapability = CapabilityError; }
            if (SourceMessage != null && SourceMessage != reportedSource) { display(SourceMessage); reportedSource = SourceMessage; }
        }
        private void OnExit(object sender, EventArgs args)
        { AppDomain.CurrentDomain.ProcessExit -= OnExit; stopping = true; preferences.Stop(750); }

        private sealed class RetiringItemCodec : IPreferenceCodec<ItemAutomationSettings>
        {
            private readonly AtomicFileDocument file;
            private readonly ItemAutomationCodec codec = new ItemAutomationCodec(ItemID.Count);
            internal RetiringItemCodec(AtomicFileDocument file) { this.file = file; }
            public ItemAutomationSettings Decode(byte[] contents)
            {
                int version;
                ItemAutomationSettings value = codec.Decode(contents, out version);
                // Validation precedes retention; loading only marks the source.
                // First real save archives exact v1 bytes before atomic replacement.
                if (version == 1) file.RetainLoadedSource();
                return value;
            }
            public byte[] Encode(ItemAutomationSettings value) { return codec.Encode(value); }
        }
    }
}
