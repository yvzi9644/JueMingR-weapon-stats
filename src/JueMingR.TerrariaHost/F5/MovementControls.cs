using System;
using System.Collections.Generic;
using JueMingR.Features.Movement;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.F5
{
    internal interface IMovementControls
    {
        event Action DashModeChanged;
        bool ControlsEnabled { get; }
        bool Available(int feature);
        bool IsEnabled(int feature);
        ContinuousDashMode DashMode { get; }
        SmartFallProtectionOptions SmartFallProtection { get; }
        GrappleRangeOptions GrappleRange { get; }
        bool SetGrappleRange(GrappleRangeOptions options);
        void PreviewGrappleRange(GrappleRangeOptions options);
        bool SetEnabled(int feature, bool enabled);
        bool SetDashMode(ContinuousDashMode mode);
        bool SetSmartFallPermission(int capability, bool allowed);
        void TakeFeedback(Action<string> display);
    }
    internal sealed class MovementControls
    {
        internal static readonly string[] ActionIds = { "movement.simulated-jump", "movement.continuous-dash", "movement.teleport-correction", "movement.smart-fall-protection", "movement.grapple-range" };
        internal static readonly string[] Names = { "模拟连跳", "连续冲刺", "传送修正", "智能防摔", "抓钩射程预览" };
        private static readonly F5Command[] on = { F5Command.MovementJumpOn, F5Command.MovementDashOn, F5Command.MovementTeleportOn, F5Command.MovementFallOn, F5Command.MovementGrappleOn };
        private static readonly F5Command[] off = { F5Command.MovementJumpOff, F5Command.MovementDashOff, F5Command.MovementTeleportOff, F5Command.MovementFallOff, F5Command.MovementGrappleOff };
        internal static readonly string[] CapabilityNames = { "二段跳", "火箭靴", "飞毯", "翅膀", "马掌", "雨伞", "抓钩", "飞行坐骑", "精灵腿", "免摔坐骑", "传送杖", "重力球", "蜘蛛网" };
        private static readonly F5RowDescription jump = new F5RowDescription(ActionIds[0], "按住跳跃键连跳，类似蛙腿效果");
        private static readonly F5RowDescription hold = new F5RowDescription(ActionIds[1], "按住方向键冲刺");
        private static readonly F5RowDescription doubleTap = new F5RowDescription(ActionIds[1], "双击按住方向键冲刺");
        private static readonly F5RowDescription teleport = new F5RowDescription(ActionIds[2], "传送杖点击到物块内时，传送到附近空地");
        private static readonly F5RowDescription fall = new F5RowDescription(ActionIds[3], "使用身上的装备或物品自动防摔");
        private static readonly F5RowDescription range = new F5RowDescription(ActionIds[4], "虚线表示理论射程，可加粗鼠标指向的圆弧");
        internal GrappleRangeOptions GrappleRange => owner.GrappleRange;
        internal bool CanEditGrappleRange => owner.ControlsEnabled;
        internal bool SetGrappleRange(GrappleRangeOptions options) => owner.SetGrappleRange(options);
        internal void PreviewGrappleRange(GrappleRangeOptions options) => owner.PreviewGrappleRange(options);
        internal const string CobwebHint = "允许消耗背包中的蜘蛛网进行防摔";
        internal bool ConfigurationExpanded { get; private set; }
        internal SmartFallProtectionOptions Protection => owner.SmartFallProtection;
        internal bool CanEditProtection => owner.ControlsEnabled;
        internal bool ToggleProtection(int capability) => CanEditProtection && owner.SetSmartFallPermission(capability, !Protection.Allows(capability));
        internal void CloseConfiguration() => ConfigurationExpanded = false;
        private readonly IMovementControls owner;
        internal MovementControls(IMovementControls owner) { this.owner = owner; }
        internal static void AddRows(List<F5Element> elements, Func<string, float, F5Size> measure, ref float y, ContinuousDashMode mode)
        {
            var rows = new F5RowLayout(elements, measure);
            for (int i = 0; i < ActionIds.Length; i++)
            {
                int feature = i;
                var labels = i == 1 ? new[] { mode == ContinuousDashMode.Hold ? "按住" : "双击", "开启", "关闭", "键" } : i == 3 || i == 4 ? new[]
                {
                    "配置",
                    "开启", "关闭", "键"
                } : new[] { "开启", "关闭", "键" };
                rows.Row(ref y, 0, 522, Names[i], labels,
                    text => text == "开启" ? on[feature] : text == "关闭" ? off[feature] : text == "键" ? F5Command.None :
                        feature == 4 ? F5Command.MovementGrappleConfigure : feature == 3 ? F5Command.MovementFallConfigure : F5Command.MovementDashMode,
                    i == 0 ? jump : i == 2 ? teleport : i == 3 ? fall : i == 4 ? range : mode == ContinuousDashMode.Hold ? hold : doubleTap);
                var key = elements[elements.Count - 1];
                elements[elements.Count - 1] = new F5Element(key.Kind, key.Rect, key.Text, key.TextSize, key.TextScale, key.Command, ActionIds[i], key.Description, key.HintRect);
            }
        }
        internal static bool Owns(F5Command command) => command >= F5Command.MovementJumpOn && command <= F5Command.MovementGrappleConfigure;
        private static int Feature(F5Command command)
        {
            if (command == F5Command.MovementDashMode) return 1;
            if (command == F5Command.MovementFallConfigure) return 3;
            if (command == F5Command.MovementGrappleConfigure) return 4;
            for (int i = 0; i < on.Length; i++) if (command == on[i] || command == off[i]) return i;
            throw new ArgumentOutOfRangeException(nameof(command));
        }
        private static bool IsConfiguration(F5Command command) => command == F5Command.MovementDashMode ||
            command == F5Command.MovementFallConfigure || command == F5Command.MovementGrappleConfigure;
        internal bool Available(F5Command command) => Owns(command) && (IsConfiguration(command) ? owner.ControlsEnabled : owner.Available(Feature(command)));
        internal Color? Selected(F5Command command)
        {
            if (!Owns(command) || IsConfiguration(command)) return null;
            int feature = Feature(command); return command == on[feature] && owner.IsEnabled(feature) ? Color.LightGreen : command == off[feature] && !owner.IsEnabled(feature) ? (Color?)Color.IndianRed : null;
        }
        internal void Execute(F5Command command)
        {
            if (!Available(command)) return;
            if (command == F5Command.MovementDashMode) owner.SetDashMode(owner.DashMode == ContinuousDashMode.Hold ? ContinuousDashMode.DoubleTap : ContinuousDashMode.Hold);
            else if (command == F5Command.MovementFallConfigure) ConfigurationExpanded = !ConfigurationExpanded;
            else if (command == F5Command.MovementGrappleConfigure) CloseConfiguration(); // The shell owns the grapple popup.
            else { int feature = Feature(command); owner.SetEnabled(feature, command == on[feature]); }
        }
        internal string Hint(F5Command command)
        { return !Owns(command) ? null : !Available(command) ? Names[Feature(command)] + "暂不可用。" : command == F5Command.MovementDashMode ? (owner.DashMode == ContinuousDashMode.Hold ? hold.Text : doubleTap.Text) : null; }
    }
}
