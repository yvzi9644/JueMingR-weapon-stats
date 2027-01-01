using System;
using System.Text;
using JueMingR.Features.Exploration;
using JueMingR.Platform.Settings;
using JueMingR.TerrariaHost.Input;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameInput;
using Terraria.Graphics.Capture;

namespace JueMingR.TerrariaHost.Map
{
    internal sealed class MapSearchCodec : IPreferenceCodec<bool>
    {
        public bool Decode(byte[] bytes)
        {
            var value = PreferenceJson.Required(PreferenceJson.Read(bytes, "JueMingR.MapSearch", "format", "version", "enabled"), "enabled", "boolean");
            if (value.HasElements || value.Value != "true" && value.Value != "false") throw PreferenceJson.Invalid();
            return value.Value == "true";
        }

        public byte[] Encode(bool value) => Encoding.UTF8.GetBytes(
            "{\"format\":\"JueMingR.MapSearch\",\"version\":1,\"enabled\":" + (value ? "true" : "false") + "}");
    }

    // Owned by the active player/world session, independent of marker files,
    // landmark reads and exploration history. All native reads stay on Update.
    internal sealed class MapSearchSession
    {
        private const string CapacityMessage = "最多同时追踪3个目标，请先停止一项追踪。";
        private readonly HostMapFeatures host;
        private readonly HostInputState input;
        internal readonly MapSearchSelection Selection = new MapSearchSelection();
        internal readonly MapSearchLayer Layer;
        internal readonly MapSearchWorld World = new MapSearchWorld();
        private static readonly Func<MapSearchTarget, bool> Refresh = NativeMapSearch.Refresh;
        private NativeMapSearch job;
        private object map;
        private int width, height, epoch;
        private bool temporary;
        internal Action CloseBrowser;
        internal string Message { get; private set; }
        internal bool Bar => temporary || host.SearchEnabled;
        internal bool Showing => Bar || Selection.Tracking.Count > 0;
        internal bool Searching => job != null;
        internal bool Current => host.OwnershipCurrent && !Main.gameMenu && !Main.dedServ;
        internal bool Ready => Current && Main.mapEnabled && !Main.hideUI && !Main.inFancyUI && !Main.onlyDrawFancyUI &&
            !Main.ingameOptionsWindow && !CaptureManager.Instance.Active && !CaptureManager.Instance.UsingMap;
        private bool SameMap => ReferenceEquals(map, Main.Map) && width == Main.maxTilesX && height == Main.maxTilesY &&
            epoch == ExplorationMapHooks.Epoch && !ExplorationMapHooks.Loading;

        internal MapSearchSession(HostMapFeatures host, HostInputState input)
        {
            this.host = host;
            this.input = input;
            Layer = new MapSearchLayer(this, input);
        }

        internal void Reset()
        {
            Selection.Reset();
            World.Clear();
            Layer.Panel.Invalidate();
            ClearSearch();
            Layer.Suspend();
        }

        internal void ClearSearch()
        {
            temporary = false;
            CancelResults();
            Layer.SetDraft("");
        }

        internal void CancelResults()
        {
            job = null;
            map = null;
            Message = null;
            Selection.ClearResults();
        }

        internal bool CanFind(int id)
        {
            try { return Current && id > 0 && NativeMapSearch.CanFind(id); }
            catch (Exception error) when (Recoverable(error)) { Layer.ReportFailure("catalog", error); return false; }
        }

        // Construct the new job before relinquishing the browser. A refused
        // handoff must not change the page, the preference, or an earlier search.
        internal bool FromItem(int id)
        {
            if (!CanFind(id) || !Ready || !input.CanUseInput || input.NativeUiTransitionRequest ||
                input.HotkeyCapture || PlayerInput.UsingGamepad || Main.blockInput || PlayerInput.WritingText ||
                Main.CurrentInputTextTakerOverride != null || Main.drawingPlayerChat || Main.editChest || Main.editSign ||
                Layer.Paused || CloseBrowser == null) return false;
            var player = Main.LocalPlayer.Center / 16f;
            string name = Lang.GetItemNameValue(id);
            NativeMapSearch next;
            try { next = NativeMapSearch.Start(name, id, player.X, player.Y); }
            catch (Exception error) when (Recoverable(error)) { Layer.ReportFailure("item", error); return false; }
            if (next == null) return false;
            CloseBrowser();
            temporary = !host.SearchEnabled;
            Layer.SetDraft(name);
            Begin(next);
            Main.mapFullscreen = true;
            Center(player.X, player.Y);
            return true;
        }

        internal void Submit(string text)
        {
            CancelResults();
            if (string.IsNullOrWhiteSpace(text)) { Message = "请输入要查找的名称"; return; }
            var player = Main.LocalPlayer.Center / 16f;
            Begin(NativeMapSearch.Start(text.Trim(), 0, player.X, player.Y));
        }

        internal void SearchFromPin(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || !Ready) return;
            temporary = !host.SearchEnabled;
            Layer.SetDraft(text.Trim());
            Submit(text);
        }

        private void Begin(NativeMapSearch next)
        {
            CancelResults();
            if (next == null) { Message = "地图尚未就绪，请稍后再搜"; return; }
            map = Main.Map;
            width = Main.maxTilesX;
            height = Main.maxTilesY;
            epoch = ExplorationMapHooks.Epoch;
            job = next;
            Message = "正在搜索…";
        }

        internal static bool Recoverable(Exception e) => !(e is OutOfMemoryException || e is AccessViolationException);

        internal void Update()
        {
            if (!Main.mapFullscreen)
            {
                if (temporary) ClearSearch();
                else if (job != null) CancelResults();
                Layer.Suspend();
            }
            if (map == null && Selection.Tracking.Count == 0) return;
            try
            {
                if (map != null && !SameMap) CancelResults();
                var player = Main.LocalPlayer;
                var pos = player.Center / 16f;
                Selection.Refresh(pos.X, pos.Y, player.active && !player.dead, Main.mapFullscreen, Refresh);
                RetireCapacityMessage();
                if (job == null) return;
                var active = job;
                if (!active.Current) { CancelResults(); return; }
                if (!active.Advance()) return;
                if (!active.Current || active != job) { CancelResults(); return; }
                job = null; // Keep the compact result only, never the scan buffers.
                Selection.Publish(active.Results);
                Message = Selection.Selected == null ? "已探索区域中未找到该目标" : null;
                if (Selection.Selected != null) Center(Selection.Selected.X, Selection.Selected.Y);
            }
            catch (Exception error) when (Recoverable(error))
            {
                CancelResults();
                Message = "搜索暂不可用，请重试";
                Layer.ReportFailure("update", error);
            }
        }

        internal void Focus(MapSearchTarget target, bool candidate)
        {
            if (target == null || !Refresh(target) || !target.Visible || candidate && !Selection.Select(target)) return;
            Center(target.X, target.Y);
        }

        private void Center(float x, float y)
        {
            if (!(Main.mapFullscreenScale > 0) || float.IsInfinity(Main.mapFullscreenScale)) Main.mapFullscreenScale = 2.5f;
            Main.resetMapFull = Main.PanTargetMapFullscreen = false;
            Main.mapFullscreenPos = new Vector2(MathHelper.Clamp(x, 10, Main.maxTilesX - 10), MathHelper.Clamp(y, 10, Main.maxTilesY - 19));
            Main.grabMapX = input.MapMouseX;
            Main.grabMapY = input.MapMouseY;
        }

        internal void Track()
        {
            var target = Selection.Selected;
            if (target == null || !SameMap || !Refresh(target) || !target.Visible) return;
            if (!Selection.Track()) { Message = CapacityMessage; return; }
            ClearSearch();
            Main.mapFullscreen = false;
            Layer.Suspend();
        }

        internal void Stop(TrackedLocation track)
        {
            Selection.Stop(track);
            RetireCapacityMessage();
        }

        // Stopping, arriving or centering a tracked target is independent
        // of the current query. Only a newly free slot resolves this warning.
        private void RetireCapacityMessage()
        {
            if (Message == CapacityMessage && Selection.Tracking.Count < 3) Message = null;
        }
    }
}
