using System;
using System.Collections.Generic;
using JueMingR.Features.Landmarks;
using JueMingR.Features.MapMarkers;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.F5
{
    // The map host alone owns the selections and publishes immutable batches.
    // Reading blocks edits, but the accepted master preference is already on.
    internal interface ILandmarkControls
    {
        long Session { get; }
        bool Enabled { get; }
        bool Reading { get; }
        bool Available { get; }
        bool Visible { get; }
        bool SetEnabled(bool value);
        bool IsShown(LandmarkKind kind);
        bool Toggle(LandmarkKind kind);
        LandmarkBox[] Terrain { get; }
        LandmarkBox[] Pillars { get; }
    }

    internal interface IMapControls
    {
        ILandmarkControls Landmarks { get; }
        long Session { get; }
        bool ControlsEnabled { get; }
        bool SearchAvailable { get; }
        bool SearchEnabled { get; }
        void SetSearch(bool value);
        bool SpelunkerAvailable { get; }
        bool SpelunkerEnabled { get; }
        void SetSpelunker(bool value);
        bool MarkersEnabled { get; }
        bool DynamicEnabled { get; }
        bool FastScan { get; set; }
        bool ScanPaused { get; }
        bool ScanActive { get; }
        string ExplorationText { get; }
        string ScanText { get; }
        string StatusMessage { get; }
        MarkerLibrary Markers { get; }
        MarkerWorkspace Workspace { get; }
        bool SetMarkers(bool value);
        bool SetDynamic(bool value);
        void PauseScan(bool pause);
        void Recount();
        bool Locate(string id);
        void TakeFeedback(Action<string> display);
    }
    internal sealed class MapControls
    {
        internal const string SpelunkerId = "spelunker.toggle";
        internal const string SpelunkerName = "洞穴探险原色高亮";
        private static readonly F5RowDescription spelunker = new F5RowDescription(SpelunkerId, "使洞穴探险效果不辣眼睛");
        internal const string ActionId = "map-markers.toggle";
        internal const string SearchId = "map-search.toggle";
        internal const string SearchName = "地图物块搜索";
        private static readonly F5RowDescription search = new F5RowDescription(SearchId, "在大地图左上角点击使用。");
        internal const string LandmarkId = "map-landmarks.toggle";
        internal const string LandmarkName = "地标定位";
        private static readonly F5RowDescription landmarks = new F5RowDescription(LandmarkId,
            "读取完成后，在大地图底部选择要显示的地标。四柱生成前显示预估范围，联机时位置可能不完整。");
        private static readonly F5RowDescription markers = new F5RowDescription(ActionId, "大地图新按右键选点，选择图标创建标记；管理中可改名、定位或删除。");
        private static readonly F5RowDescription exploration = new F5RowDescription("exploration", "当前本地角色揭示的地图比例。详情中可暂停、重新统计或开启动态更新。");
        private readonly IMapControls host;
        internal MapControls(IMapControls host) { this.host = host; }
        internal bool Reading => host.Landmarks?.Reading == true;
        internal static void AddRows(List<F5Element> elements, Func<string, float, F5Size> measure, ref float y, bool reading = false)
        {
            var rows = new F5RowLayout(elements, measure);
            rows.Row(ref y, 0, 522, SpelunkerName, new[] { "开启", "关闭", "键" }, text => text == "开启" ? F5Command.SpelunkerEnable : text == "关闭" ? F5Command.SpelunkerDisable : F5Command.None, spelunker);
            var toggleKey = elements[elements.Count - 1];
            elements[elements.Count - 1] = new F5Element(toggleKey.Kind, toggleKey.Rect, toggleKey.Text, toggleKey.TextSize, toggleKey.TextScale, F5Command.None, SpelunkerId);
            rows.Row(ref y, 0, 522, "地图标记", new[] { "管理", "开启", "关闭", "键" }, text => text == "管理" ? F5Command.MarkerManage : text == "开启" ? F5Command.MarkerEnable : text == "关闭" ? F5Command.MarkerDisable : F5Command.None, markers);
            var key = elements[elements.Count - 1]; elements[elements.Count - 1] = new F5Element(key.Kind, key.Rect, key.Text, key.TextSize, key.TextScale, F5Command.None, ActionId);
            rows.Row(ref y, 0, 522, LandmarkName, reading ? new[] { "读取中", "键" } : new[] { "开启", "关闭", "键" },
                text => text == "开启" ? F5Command.LandmarkEnable : text == "关闭" ? F5Command.LandmarkDisable :
                    text == "读取中" ? F5Command.LandmarkReading : F5Command.None, landmarks);
            key = elements[elements.Count - 1];
            elements[elements.Count - 1] = new F5Element(key.Kind, key.Rect, key.Text, key.TextSize, key.TextScale, F5Command.None, LandmarkId);
            rows.Row(ref y, 0, 522, SearchName, new[] { "开启", "关闭", "键" },
                text => text == "开启" ? F5Command.SearchEnable : text == "关闭" ? F5Command.SearchDisable : F5Command.None, search);
            key = elements[elements.Count - 1];
            elements[elements.Count - 1] = new F5Element(key.Kind, key.Rect, key.Text, key.TextSize, key.TextScale, F5Command.None, SearchId);
            int start = elements.Count;
            rows.Row(ref y, 0, 522, "揭示区域统计", new[] { "详情" }, _ => F5Command.ExplorationDetails, exploration);
            // The changing summary shares the feature row but never enters the
            // permanent text cache or invalidates a held details action.
            var label = elements[start + 1]; var action = elements[elements.Count - 1]; var panel = elements[start];
            float left = label.Rect.Right + 16;
            elements.Add(new F5Element(F5ElementKind.Text, new F5Rect(left, panel.Rect.Y, action.Rect.X - left - 12, panel.Rect.Height), "", default(F5Size), .70f, F5Command.ExplorationValue));
        }
        internal static bool Owns(F5Command command) { return command >= F5Command.SpelunkerEnable && command <= F5Command.ExplorationValue; }
        private static bool IsSearch(F5Command command) => command == F5Command.SearchEnable || command == F5Command.SearchDisable;
        private static bool IsLandmark(F5Command command) => command == F5Command.LandmarkEnable || command == F5Command.LandmarkDisable;
        internal bool Available(F5Command command)
        {
            if (IsSearch(command)) return host.SearchAvailable;
            if (command == F5Command.LandmarkReading) return false;
            if (IsLandmark(command)) return host.Landmarks?.Available == true && !Reading;
            return IsSpelunker(command) ? host.SpelunkerAvailable : host.ControlsEnabled && command != F5Command.ExplorationValue;
        }
        private static bool IsSpelunker(F5Command command) => command == F5Command.SpelunkerEnable || command == F5Command.SpelunkerDisable;
        internal Color? Selected(F5Command command)
        {
            if (IsSearch(command))
                return !Available(command) || host.SearchEnabled != (command == F5Command.SearchEnable)
                    ? null : (Color?)(host.SearchEnabled ? Color.LightGreen : Color.IndianRed);
            if (IsLandmark(command))
                return !Available(command) || host.Landmarks.Enabled != (command == F5Command.LandmarkEnable)
                    ? null : (Color?)(host.Landmarks.Enabled ? Color.LightGreen : Color.IndianRed);
            if (IsSpelunker(command)) return host.SpelunkerEnabled != (command == F5Command.SpelunkerEnable) ? null : (Color?)(host.SpelunkerEnabled ? Color.LightGreen : Color.IndianRed);
            return command == F5Command.MarkerEnable && host.MarkersEnabled ? (Color?)Color.LightGreen : command == F5Command.MarkerDisable && !host.MarkersEnabled ? (Color?)Color.IndianRed : null;
        }
        internal void Execute(F5Command command)
        {
            if (IsSearch(command)) host.SetSearch(command == F5Command.SearchEnable);
            else if (IsLandmark(command)) { if (Available(command)) host.Landmarks.SetEnabled(command == F5Command.LandmarkEnable); }
            else if (IsSpelunker(command)) host.SetSpelunker(command == F5Command.SpelunkerEnable);
            else if ((command == F5Command.MarkerEnable || command == F5Command.MarkerDisable) && Available(command)) host.SetMarkers(command == F5Command.MarkerEnable);
        }
        internal string Value { get { return host.ExplorationText; } }
        internal string Hint(F5Command command) { return Owns(command) && command != F5Command.LandmarkReading && !Available(command) ? "当前暂不可用。" : null; }
    }
}
