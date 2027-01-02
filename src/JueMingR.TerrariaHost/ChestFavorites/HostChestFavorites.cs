using System;
using System.IO;
using System.Threading;
using JueMingR.Features.ChestFavorites;
using JueMingR.Infrastructure.Storage;
using JueMingR.Platform.Persistence;
using JueMingR.Platform.Runtime;
using JueMingR.TerrariaHost.Companions;
using JueMingR.TerrariaHost.Input;
using JueMingR.TerrariaHost.Onboarding;
using Terraria;

namespace JueMingR.TerrariaHost.ChestFavorites
{
    // The local world and character are independent consistency units. The
    // client never stores items, account balances or network chest indices.
    internal sealed class HostChestFavorites : IRuntimeFeature
    {
        private readonly int thread = Thread.CurrentThread.ManagedThreadId;
        private readonly string directory;
        private readonly DocumentWorker<bool> preference;
        private FavoriteDocument world, bank, retiringWorld, retiringBank;
        private object file, socket, character;
        private Guid worldId;
        private string path;
        private bool cloud, loaded, active, failed, locked, session, multiplayer, warned;
        private long revision, worldRevision, bankRevision;
        private string notice, retiredWorldNotice, retiredBankNotice;
        internal Exception SetupError { get; private set; }
        internal long Accepted { get; private set; }
        internal long Completed { get; private set; }
        internal bool Succeeded { get; private set; }
        internal bool Active => active && !failed && !locked;
        internal bool ControlsEnabled => loaded && !failed && !locked && Accepted == Completed;
        internal int Selection => !loaded || failed || locked ? -1 : active ? 0 : 1;
        public bool Enabled => !failed; // Also drain preferences and retired leases while off.

        internal HostChestFavorites(string gameDirectory, HostInputState input)
        {
            directory = Path.Combine(gameDirectory, "JueMingRData");
            FavoriteSlots.Owner = this;
            try
            {
                FavoriteChestLifecycle.Install(input);
                string name = Path.Combine(directory, "config", "features", "chest-favorites.json");
                preference = new DocumentWorker<bool>(new AtomicFileDocument(name, 4096, true, true, true),
                    FavoriteLayoutCodec.ReadSwitch, FavoriteLayoutCodec.WriteSwitch, false);
                AppDomain.CurrentDomain.ProcessExit += Exit;
            }
            catch (Exception error)
            {
                SetupError = error;
                FailClosed();
                FavoriteChestLifecycle.Uninstall();
            }
        }

        internal void SetEnabled(bool value)
        {
            if (ControlsEnabled && value != active && preference.TrySubmit(Accepted + 1, value)) Accepted++;
        }

        private void PollPreference()
        {
            if (loaded && Accepted == Completed || !preference.TryTake(out var result)) return;
            loaded = true;
            Completed = result.CommandId;
            Succeeded = result.Success;
            if (result.Success) active = result.Value;
            else
            {
                locked = result.CommandId == 0 || result.IsProtected || result.CommitUnconfirmed;
                notice = result.CommitUnconfirmed ? "无法确认箱内收藏开关是否已保存，请重新进入游戏核对。" :
                    locked ? "箱内收藏开关文件不可用，已保留原文件。" : "箱内收藏开关保存失败，仍沿用原设置。";
            }
            worldRevision = bankRevision = ++revision;
        }

        public void OnSessionStarted() { session = true; }
        public void OnSessionEnded() { session = false; Retire(); }
        public void FailClosed()
        {
            failed = true;
            notice = "箱内收藏暂不可用，原版存取不受影响。";
            Retire();
        }

        private static bool Connected => Main.netMode == 0 || Main.netMode == 1 &&
            Netplay.Connection?.State == 10 && Netplay.Connection.Socket != null;
        private bool SameWorld => file != null && ReferenceEquals(file, Main.ActiveWorldFileData) &&
            worldId == Main.ActiveWorldFileData.UniqueId && multiplayer == (Main.netMode == 1) &&
            (!multiplayer || ReferenceEquals(socket, Netplay.Connection?.Socket));
        private bool SameCharacter => character != null && ReferenceEquals(character, Main.ActivePlayerFileData) &&
            CharacterIdentity.Path(out bool currentCloud) == path && cloud == currentCloud;

        private FavoriteDocument Open(string key, bool personal)
        {
            string name = Path.Combine(directory, "chest-favorites", personal ? "characters" : "worlds", key + ".bin");
            return new FavoriteDocument(new AtomicFileDocument(name, FavoriteLayoutCodec.MaximumBytes, true, true, true), key, personal);
        }

        public void Update(ulong updateTick)
        {
            if (failed) return;
            // Even a switch-off may have retired a write. Keep its failure
            // separate from notices about the newly opened world or character.
            DrainRetired(ref retiringWorld, ref retiredWorldNotice, "世界箱");
            DrainRetired(ref retiringBank, ref retiredBankNotice, "存钱罐");
            PollPreference();
            if (!session || !Active || Main.gameMenu)
            {
                if (file != null) Retire();
                return;
            }
            if (!Connected || Main.ActiveWorldFileData == null || Main.ActiveWorldFileData.UniqueId == Guid.Empty)
            {
                if (file != null) Retire();
                WarnIdentity();
                return;
            }
            if (!SameWorld)
            {
                Retire();
                file = Main.ActiveWorldFileData;
                worldId = Main.ActiveWorldFileData.UniqueId;
                multiplayer = Main.netMode == 1;
                socket = multiplayer ? Netplay.Connection.Socket : null;
            }
            if (world == null && retiringWorld == null)
                world = Open(worldId.ToString("N"), false);
            Poll(world, false);

            // Companion execution can temporarily replace Main.myPlayer. Never
            // retire or lend the real player's bank during that synchronous scope.
            if (CompanionHooks.CurrentActor != null) return;
            if (!SameCharacter)
            {
                if (character != null) RetireBank();
                path = CharacterIdentity.Path(out cloud);
                if (path == null) { WarnIdentity(); return; }
                character = Main.ActivePlayerFileData;
            }
            if (bank == null && retiringBank == null)
                bank = Open(CharacterIdentity.Key(path, cloud), true);
            Poll(bank, true);
        }

        private static void DrainRetired(ref FavoriteDocument document, ref string feedback, string container)
        {
            if (document == null || !document.Finished) return;
            if (document.TakeRetiredWriteFailure(out bool unconfirmed))
                feedback = unconfirmed ? "无法确认上次修改的" + container + "收藏是否已保存。请核对原布局。" :
                    "上次修改的" + container + "收藏保存失败。请核对原布局。";
            document = null;
        }

        private void WarnIdentity()
        {
            if (warned) return;
            warned = true;
            notice = "暂时无法确认箱内收藏的归属，相关容器暂停自动整理和取出。";
        }

        private void Poll(FavoriteDocument document, bool personal)
        {
            if (document == null || document.Failed) return;
            var before = document.Current;
            document.Poll();
            if (!ReferenceEquals(before, document.Current)) Changed(personal);
            if (document.Failed)
                notice = (personal ? "存钱罐" : "世界箱") + "收藏记录无法确认，已暂停相关自动存取。请检查文件后重新进入世界。";
        }

        private void Changed(bool personal)
        {
            if (personal) bankRevision = ++revision;
            else worldRevision = ++revision;
        }

        internal SlotLayout Lookup(Chest chest)
        {
            if (!Active || chest == null || Thread.CurrentThread.ManagedThreadId != thread || Main.netMode == 2 || Main.gameMenu)
                return new SlotLayout(null, 0, 0, revision);
            bool personal = ReferenceEquals(chest, Main.LocalPlayer?.bank);
            if (personal)
            {
                if (CompanionHooks.CurrentActor != null) return default;
            }
            else if (chest.bankChest || (uint)chest.index >= (uint)Main.chest.Length ||
                !ReferenceEquals(Main.chest[chest.index], chest)) return default;
            int capacity = personal ? FavoriteLayout.BankSlots : FavoriteLayout.WorldSlots;
            int count = chest.maxItems;
            bool valid = session && Connected && SameWorld && count > 0 && count <= capacity && chest.item?.Length >= count &&
                (personal ? SameCharacter : (uint)chest.x < 8400 && (uint)chest.y < 2400);
            var data = valid ? (personal ? bank : world)?.Current : null;
            return new SlotLayout(data, personal ? 0 : FavoriteLayout.Origin(chest.x, chest.y),
                valid ? count : capacity, personal ? bankRevision : worldRevision);
        }

        internal bool Change(Chest chest, int slot, bool toggle)
        {
            var view = Lookup(chest);
            if (!view.Ready || (uint)slot >= (uint)chest.maxItems || chest.item == null || slot >= chest.item.Length) return false;
            bool personal = ReferenceEquals(chest, Main.LocalPlayer?.bank);
            if (personal && CompanionHooks.CurrentActor != null || !personal && !ReferenceEquals(Main.chest[chest.index], chest)) return false;
            var document = personal ? bank : world;
            if (document?.Current == null) return false;
            var item = chest.item[slot];
            bool present = item != null && !item.IsAir;
            if (!toggle && (!personal || !present || !view.IsMarked(slot))) return false;
            var next = document.Current.With(personal ? 0 : FavoriteLayout.Origin(chest.x, chest.y), slot,
                !toggle || !view.IsMarked(slot), present ? item.type : 0);
            if (ReferenceEquals(next, document.Current)) return false;
            document.Publish(next);
            Changed(personal);
            return true;
        }

        internal void Destroyed(int x, int y)
        {
            if (!Active || !session || !Connected || !SameWorld || world?.Current == null) return;
            var next = world.Current.Remove(FavoriteLayout.Origin(x, y));
            if (ReferenceEquals(next, world.Current)) return;
            world.Publish(next);
            Changed(false);
        }

        private void RetireBank()
        {
            if (bank != null) { bank.Retire(); retiringBank = bank; bank = null; }
            path = null;
            character = null;
            Changed(true);
        }

        private void Retire()
        {
            if (world != null) { world.Retire(); retiringWorld = world; world = null; }
            RetireBank();
            file = socket = null;
            warned = false;
            Changed(false);
        }

        internal void TakeFeedback(Action<string> display)
        {
            if (retiredWorldNotice != null) { display(retiredWorldNotice); retiredWorldNotice = null; }
            if (retiredBankNotice != null) { display(retiredBankNotice); retiredBankNotice = null; }
            if (notice == null) return;
            display(notice);
            notice = null;
        }

        private void Exit(object sender, EventArgs args)
        {
            AppDomain.CurrentDomain.ProcessExit -= Exit;
            // No native reads or UI calls on the CLR shutdown thread.
            (world ?? retiringWorld)?.Stop(750);
            (bank ?? retiringBank)?.Stop(750);
            preference?.Stop(750);
        }
    }
}
