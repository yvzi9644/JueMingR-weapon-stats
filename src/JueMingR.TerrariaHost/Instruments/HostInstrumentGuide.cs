using System;
using System.Diagnostics;
using System.IO;
using JueMingR.Features.Instruments;
using JueMingR.Infrastructure.Storage;
using JueMingR.Platform.Hotkeys;
using JueMingR.Platform.Runtime;
using JueMingR.Platform.Settings;
using Terraria;

namespace JueMingR.TerrariaHost.Instruments
{
    internal sealed class HostInstrumentGuide : IRuntimeFeature
    {
        internal const string ActionId = "instruments.guide";
        internal const string Name = "乐器音区";
        internal readonly InstrumentStrikes Strikes = new InstrumentStrikes();
        internal readonly InstrumentWorldLayer World = new InstrumentWorldLayer();
        internal readonly Tools.HostTools Tools;
        private readonly PreferenceDocument<bool> preference;
        private readonly Stopwatch startup = Stopwatch.StartNew();
        private bool failed, stopping, suspended, reported;

        internal HostInstrumentGuide(string gameDirectory, Tools.HostTools tools)
        {
            Tools = tools;
            var path = Path.Combine(gameDirectory, "JueMingRData", "config", "features", "instrument-guide.json");
            preference = new PreferenceDocument<bool>(new AtomicFileDocument(path, 65536, true), new InstrumentGuidePreference(), false);
            AppDomain.CurrentDomain.ProcessExit += OnExit;
        }

        // The preference survives switching items and worlds. Neither held
        // item eligibility nor a failed strike observer may rewrite it.
        internal Player Player => Tools.Player;
        internal bool ControlsEnabled => !failed && !stopping && preference.Snapshot.IsLoaded && Player != null;
        internal bool DisplayEnabled => preference.Snapshot.Value;
        internal bool GuideEnabled => DisplayEnabled && !suspended && ControlsEnabled;
        public bool Enabled => GuideEnabled;

        internal bool SetEnabled(bool value)
        {
            if (!ControlsEnabled || !preference.Set(value)) return false;
            if (!value) Clear();
            return true;
        }

        internal void Register(HotkeyRegistry registry, Hotkeys.HotkeyStateFeedback feedback)
        {
            Action toggle = () => SetEnabled(!DisplayEnabled);
            if (feedback != null)
                toggle = feedback.Immediate(ActionId, Name, toggle, () => DisplayEnabled ? 1 : 0, () => ControlsEnabled);
            registry.RegisterReserved(new HotkeyAction(ActionId, Name, HotkeyContext.Gameplay, () => ControlsEnabled, toggle));
        }

        internal void Poll()
        {
            if (!preference.Snapshot.IsLoaded && startup.ElapsedMilliseconds >= 2000) preference.AbandonSlowLoad();
        }

        private string PreferenceWarning
        {
            get
            {
                var state = preference.Snapshot;
                if (state.CommitUnconfirmed) return "无法确认乐器音区设置是否保存成功，已停止写入。";
                if (state.Status == PreferenceStatus.Conflict) return "乐器音区设置文件已更改，本次调整仅在退出游戏前有效。";
                if (state.Status == PreferenceStatus.UnsupportedVersion || state.Status == PreferenceStatus.UnknownFields)
                    return "乐器音区设置包含当前版本不支持的内容，已保留原文件，本次调整不会保存。";
                if (state.IsProtected || state.Status == PreferenceStatus.IoFailure || state.Status == PreferenceStatus.Busy)
                    return "乐器音区设置无法读取或保存，本次调整仅在退出游戏前有效。";
                return null;
            }
        }

        internal string StatusMessage
        {
            get
            {
                if (failed || suspended) return "乐器音区暂时无法显示。";
                if (!preference.Snapshot.IsLoaded) return "正在读取乐器音区设置。";
                return PreferenceWarning ?? (Strikes.Failure == null ? null : "可以预览音区，暂时无法标记实际演奏位置。");
            }
        }

        internal void TakeFeedback(Action<string> display)
        {
            if (reported) return;
            var warning = PreferenceWarning;
            if (warning == null) return;
            reported = true;
            display(warning);
        }

        private void Clear()
        {
            Strikes.Clear();
            World.Clear();
        }

        // Match the host's session-scoped optional draw suspension. Keep
        // original input and attacks independent of both visual consumers.
        internal void SuspendDisplay() { suspended = true; Clear(); }
        public void OnSessionStarted() { suspended = false; Clear(); }
        public void OnSessionEnded() { Clear(); }
        public void Update(ulong updateTick) { } // Projection is sampled only at draw and actual instrument use.
        public void FailClosed() { failed = true; Clear(); }
        private void OnExit(object sender, EventArgs args)
        {
            stopping = true;
            AppDomain.CurrentDomain.ProcessExit -= OnExit;
            preference.Stop(750);
        }
    }
}
