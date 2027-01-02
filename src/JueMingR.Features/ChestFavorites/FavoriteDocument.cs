using System;
using JueMingR.Platform.Persistence;
using JueMingR.Platform.Settings;

namespace JueMingR.Features.ChestFavorites
{
    // On the game thread a new mark takes effect before the next inventory
    // operation. Only the immutable latest state, never a list of edits, waits
    // behind an active write. A failed receipt must not trigger a blind retry.
    public sealed class FavoriteDocument
    {
        private readonly DocumentWorker<FavoriteLayout> worker;
        private FavoriteLayout submitted;
        private bool waiting = true;
        public FavoriteLayout Current { get; private set; }
        public bool Failed { get; private set; }
        public bool Finished => worker.IsFinished;
        public long Writes { get; private set; }

        public FavoriteDocument(IPreferenceStorage storage, string identity, bool bank)
        {
            var codec = new FavoriteLayoutCodec(identity, bank);
            worker = new DocumentWorker<FavoriteLayout>(storage, codec.Decode, codec.Encode, new FavoriteLayout(bank));
        }
        public void Publish(FavoriteLayout value)
        {
            if (Current == null || value.Bank != Current.Bank) throw new InvalidOperationException();
            Current = value;
        }
        public void Poll()
        {
            if (Failed) return;
            if (waiting)
            {
                if (!worker.TryTake(out var receipt)) return;
                waiting = false;
                if (!receipt.Success) { Protect(); return; }
                if (receipt.CommandId == 0) Current = submitted = receipt.Value;
            }
            if (ReferenceEquals(Current, submitted)) return;
            if (!worker.TrySubmit(Writes + 1, Current)) { Protect(); return; }
            Writes++;
            submitted = Current;
            waiting = true;
        }
        private void Protect()
        {
            Failed = true;
            Current = null;
            worker.BeginStop();
        }
        public void Retire()
        {
            var latest = Current;
            if (latest != null && !ReferenceEquals(latest, submitted)) worker.BeginStop(_ => latest);
            else worker.BeginStop();
        }
        // Wait for disposal before consuming the last receipt. A pending
        // command may still be followed by the coalesced final write (-1).
        // Neither result may publish a snapshot into the replacement session.
        public bool TakeRetiredWriteFailure(out bool unconfirmed)
        {
            unconfirmed = false;
            if (!Finished || !worker.TryTake(out var receipt) || receipt.CommandId == 0 || receipt.Success) return false;
            unconfirmed = receipt.CommitUnconfirmed;
            return true;
        }
        public bool Stop(int milliseconds) { Retire(); return worker.Stop(milliseconds); }
    }
}
