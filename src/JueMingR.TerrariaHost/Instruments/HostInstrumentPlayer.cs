using System;
using JueMingR.Features.Instruments;
using JueMingR.TerrariaHost.Combat;
using JueMingR.TerrariaHost.Tools;
using Terraria;
using Terraria.GameInput;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Instruments
{
    // Library owns this local session. Only a real local ItemCheck advances
    // time. UI drawing, file work and delayed updates cannot add owed attacks.
    internal sealed class HostInstrumentPlayer
    {
        internal readonly HostTools Tools;
        private InstrumentTimeline timeline;
        private InstrumentSong song;
        private InstrumentVersion version;
        private Player owner;
        private long session;
        private uint lastStep;
        private bool sampled, waitRelease, resumeAfterSeek, barHeld, waitingForInstrument;
        private double preview;
        private InstrumentUse active, pendingNote, axeTail;
        internal bool Visible => song != null;
        internal bool Playing { get; private set; }
        internal bool Looping { get; private set; }
        internal int InstrumentType => version?.Playable == true ? version.ItemType : 0;
        internal bool CanPlay => Visible && !Dragging && version != null && version.Playable && ReadyReason(owner) == null;
        internal bool Dragging { get; private set; }
        internal double Progress => Dragging ? preview : timeline?.Progress ?? 0;
        internal long DurationUs => timeline?.DurationUs ?? 0;
        internal long ElapsedUs => Dragging ? (long)(preview * DurationUs) : timeline?.ElapsedUs ?? 0;
        internal string SongId { get; private set; }
        internal string Name { get; private set; }
        internal string Reason { get; private set; }
        internal InstrumentUse Active => active;
        internal InstrumentUse PendingNote => pendingNote;

        internal HostInstrumentPlayer(HostTools tools) { Tools = tools; }

        internal bool Start(string id, string name, InstrumentSong source)
        {
            var player = Tools.Player;
            if (source == null || player == null || !Tools.Available || !InstrumentHooks.Available) return false;
            Stop();
            owner = player;
            session = Tools.Runtime.Generation;
            song = source;
            SongId = id;
            Name = name;
            timeline = new InstrumentTimeline(source);
            InstrumentHooks.Playback = this;
            ChangeInstrument();
            Resume();
            return true;
        }

        internal void Rename(string name) { if (Visible) Name = name; }

        internal void Stop()
        {
            CancelPending();
            owner = null;
            song = null;
            version = null;
            timeline = null;
            Name = SongId = Reason = null;
            Playing = Dragging = resumeAfterSeek = sampled = barHeld = waitingForInstrument = Looping = false;
            // An already-started axe is still capable of cutting during its
            // animation. Its safety guard retires with the native hand.
            if (axeTail != null && !axeTail.Swinging(axeTail.Frame.Owner)) axeTail = null;
            if (axeTail == null && ReferenceEquals(InstrumentHooks.Playback, this)) InstrumentHooks.Playback = null;
        }

        private void CancelPending()
        {
            pendingNote = null;
            active?.Cancel();
        }

        internal void HoldBar(bool pressed)
        {
            barHeld = pressed;
            if (!pressed) waitRelease = true;
        }

        // Manual pause also follows the current hand's eligibility. Poll
        // may change the reason, but only an explicit resume starts play.
        internal void Pause() { WaitForInstrument(ReadyReason(owner) ?? "已暂停"); }

        internal void ToggleLoop()
        {
            if (Visible && !Dragging) Looping = !Looping;
        }

        internal void Suspend(string reason)
        {
            Playing = resumeAfterSeek = waitingForInstrument = false;
            Reason = reason;
        }

        private void WaitForInstrument(string reason)
        {
            Suspend(reason);
            waitingForInstrument = true;
        }

        internal void Resume()
        {
            if (!Visible || Dragging) return;
            ChangeInstrument();
            string blocked = ReadyReason(owner);
            if (blocked != null) { WaitForInstrument(blocked); return; }
            Playing = waitRelease = true;
            waitingForInstrument = false;
            Reason = null;
        }

        internal void BeginSeek()
        {
            if (!Visible || Dragging) return;
            resumeAfterSeek = Playing;
            Playing = false;
            preview = Progress;
            Dragging = true;
        }

        internal void Seek(double ratio)
        {
            if (Dragging && !double.IsNaN(ratio)) preview = Math.Max(0, Math.Min(1, ratio));
        }

        internal void EndSeek(bool commit)
        {
            if (!Dragging) return;
            Dragging = false;
            if (commit)
            {
                CancelPending();
                timeline.Seek(preview);
                HandleEnd();
                if (!Visible) return;
            }
            if (resumeAfterSeek) Resume();
        }

        private bool Borrowed(Player p)
        {
            return p.selectedItemState.HasBufferedChange || p.selectedItemState.HasActiveOverride ||
                Tools.Use.Active || Tools.Items.Ownership.HasUse || Tools.Items.World.HasManualOperation ||
                Tools.Combat?.Use.Active == true || Tools.Afk?.Running == true;
        }

        private void ChangeInstrument()
        {
            if (owner == null || Borrowed(owner)) return;
            if (version != null && version.ItemType == owner.HeldItem.type) return;
            var next = song.Find(owner.HeldItem.type);
            if (!ReferenceEquals(version, next))
            {
                version = next;
                if (next?.Playable == true) timeline.Switch(next);
                // A failed or unconfirmed use keeps its original warning
                // across hand changes until the player elects to resume.
                else if (Playing || resumeAfterSeek || waitingForInstrument) WaitForInstrument(InstrumentReason);
            }
        }

        private string InstrumentReason => version == null ? "请手持乐器" :
            !version.HasScore ? "本曲未提供这件乐器的乐谱" : "这件乐器无法演奏本曲";

        private string ReadyReason(Player p, bool checkMana = true)
        {
            if (p == null) return "请手持乐器";
            if (!InstrumentHooks.Available) return "暂时无法确认乐器发声";
            if (Tools.Afk?.Running == true) return "请先停止挂机";
            if (Drilling(p)) return "请先离开挖掘机坐骑";
            if (p.selectedItem >= 50) return "请从快捷栏手持乐器";
            if (Borrowed(p)) return "等待手持物可用";
            if (version?.Playable != true) return InstrumentReason;
            if (p.HeldItem.type != version.ItemType) return "等待手持物可用";
            if (version.ItemType == 4673 && !InstrumentFrame.OnDrumSet(p)) return "请站在鼓组上";
            if (checkMana && (version.ItemType == 494 || version.ItemType == 4715) &&
                p.statMana < (int)(p.HeldItem.mana * p.manaCost)) return "魔力不足";
            return null;
        }

        internal void Poll()
        {
            if (!Visible) return;
            if (!Current) { Stop(); return; }
            if (!Tools.Input.IsFocused && Dragging) EndSeek(false);
            if (active == null && pendingNote == null) ChangeInstrument();
            if (!Playing && !Dragging && waitingForInstrument)
                Reason = ReadyReason(owner) ?? "已暂停";
        }

        private bool Current => session == Tools.Runtime.Generation && ReferenceEquals(Tools.Player, owner) && owner != null && !owner.ghost;

        // ItemCheck_HandleMount consumes an injected press before TryStartUse
        // and can start the drill even when ResetEffects has cleared noItems.
        private static bool Drilling(Player player) => player.mount.Active && player.mount.Type == MountID.Drill;

        // Focus runs before HandleInput and the world step. A previous pause
        // cannot veto an existing performance, nor can focus loss release a
        // pending start, resume or bar gesture. Neither background gate
        // charges the next note against a rest or tail: Begin checks mana
        // when a strike is due and pauses there if it cannot be paid.
        internal bool WantsBackground => Playing && !barHeld && !waitRelease && Current &&
            !Tools.Input.ExternalModalBusy && !owner.isControlledByFilm &&
            Tools.CanRetainBackgroundUse(owner, false) && ReadyReason(owner, checkMana: false) == null;

        // A stale Draw hover may otherwise set delayUseItem again after
        // vanilla mapped neutral controls. Never clear an existing delay.
        internal bool IgnoreBackgroundDrawMouse(Player p) =>
            !Tools.Input.IsFocused && ReferenceEquals(owner, p) && Playing && !barHeld && !waitRelease &&
            Current && !Main.blockMouse && !p.controlUseItem && !p.controlUseTile && !p.isControlledByFilm &&
            Tools.Admit(p, false) && ReadyReason(p, checkMana: false) == null;

        // Background steps need no physical gesture. Foreground steps still
        // require the shared input gate's trusted sample after reactivation.
        private bool CanStep(Player p) => Tools.Input.CanRunAutomaticActions && !Main.blockMouse &&
            !Main.playerInventory && (Tools.Input.IsFocused ? !p.mouseInterface : !waitRelease);

        // Defer the one existing multiplayer control diff only when a note
        // could start now. ItemCheck will dispatch it with the admitted pulse
        // (or with unmodified input if a later owner vetoes the operation).
        internal bool WantsSync(Player p)
        {
            return Playing && !barHeld && ReferenceEquals(owner, p) && Current && !Drilling(p) && !Borrowed(p) &&
                CanStep(p) && !p.controlUseItem && !p.controlUseTile &&
                WeaponCatalog.Ready(p) && timeline.TryPeek(out _);
        }

        internal InstrumentUse Begin(Player p, bool syncReady)
        {
            if (axeTail != null && !axeTail.Swinging(p))
            {
                axeTail = null;
                if (!Visible) InstrumentHooks.Playback = null;
            }
            if (!Visible || !ReferenceEquals(owner, p) || active != null) return null;
            if (!Current) { Stop(); return null; }
            if (sampled && lastStep == Main.GameUpdateCount) return null;
            sampled = true;
            lastStep = Main.GameUpdateCount;
            if (pendingNote != null)
            {
                pendingNote = null;
                Suspend("未能确认发声，演奏已暂停");
                return null;
            }
            if (!Playing || Dragging || barHeld) return null;
            if (Drilling(p)) { WaitForInstrument("请先离开挖掘机坐骑"); return null; }
            if (!CanStep(p)) return null;
            if (waitRelease)
            {
                if (Tools.Input.RawMouseLeft || Tools.Input.RawMouseRight || !Main.mouseLeftRelease) return null;
                waitRelease = false;
            }
            if (p.controlUseItem || p.controlUseTile || Main.mouseLeft || Main.mouseRight || Tools.ManualLeft || Tools.ManualRight ||
                PlayerInput.ShouldFastUseItem || Tools.Afk?.Running == true || Tools.Combat?.Use.Active == true)
            { Suspend("手动使用或其他操作，演奏已暂停"); return null; }
            if (Borrowed(p) || !Tools.Admit(p, false) || Tools.Input.ManualItemInput(false, false) ||
                p.isControlledByFilm || p.altFunctionUse != 0 || p.channel) return null;
            ChangeInstrument();
            if (!Playing) return null;
            if (!timeline.TryPeek(out var action)) { Advance(); return null; }
            if (Main.netMode == 1 && !syncReady || !WeaponCatalog.Ready(p) || !p.releaseUseItem || !Main.mouseLeftRelease) return null;
            string reason = ReadyReason(p);
            if (reason != null) { WaitForInstrument(reason); return null; }
            if (!InstrumentFrame.TryRead(p, out var frame)) { Suspend("无法确定乐器位置"); return null; }
            if (frame.ItemType == 1305 && !InstrumentAxeSafety.CanSwing(p, frame.Item))
            { Suspend("吉他斧可能破坏周围物块"); return null; }
            if (!InstrumentTarget.TryFind(frame, action, out var point, out var pitch))
            { Suspend(frame.ItemType == 1305 ? "吉他斧没有安全落点" : "当前画面无法演奏这个音"); return null; }
            var ownership = Tools.Items.Ownership;
            long token = ownership.NewUseToken();
            if (!ownership.TryBeginUse(session, frame.Slot, token)) return null;
            var use = new InstrumentUse(this, frame, pitch, session, token);
            active = use;
            try { use.Apply(point); return use; }
            catch { use.End(false); throw; }
        }

        private void Advance()
        {
            timeline.Step();
            HandleEnd();
        }

        private void HandleEnd()
        {
            if (!timeline.Finished) return;
            // Rewind only the musical position. The next ItemCheck must
            // still see a real release, a ready hand and sufficient mana,
            // even if the last note and the first are only one grid apart.
            if (Looping) timeline.Seek(0);
            else Stop();
        }

        internal void Started(InstrumentUse use)
        {
            if (use.Frame.ItemType == 1305) axeTail = use;
        }

        internal InstrumentUse Axe(Player p, Item item)
        {
            return axeTail != null && axeTail.Owns(p, item) && p.itemAnimation > 0 ? axeTail : null;
        }

        internal void End(InstrumentUse use, bool success)
        {
            if (!ReferenceEquals(active, use)) return;
            active = null;
            if (!Visible || use.Cancelled) return;
            if (!success || !use.Started) { Suspend("乐器未能使用，演奏已暂停"); return; }
            if (use.Frame.ItemType == 494 && use.Note != null) { pendingNote = use; return; }
            Confirm(use);
        }

        internal void Confirm(InstrumentUse use)
        {
            if (ReferenceEquals(use, pendingNote)) pendingNote = null;
            if (!Visible || use.Cancelled) return;
            // Unknown or off-target results must never trigger a blind retry.
            if (!use.Confirmed) { Suspend("未能确认发声，演奏已暂停"); return; }
            timeline.Confirm();
            Advance();
        }
    }
}
