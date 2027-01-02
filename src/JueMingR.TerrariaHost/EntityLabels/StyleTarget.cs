using System;
using JueMingR.Features.EntityLabels;
using JueMingR.Platform.WorldTargets;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.WorldTargets;

namespace JueMingR.TerrariaHost.EntityLabels
{
    // Labels can expose size, while a world tint adds opacity. Only the
    // owning window knows the world and which tint is currently bound.
    internal sealed class StyleTarget
    {
        internal EntityLabelKind? Entity;
        internal WorldTargetKind? World;
        internal Platform.WorldObjectText.WorldObjectKind? WorldObject;
        internal Platform.Information.InformationKind? Information;
        internal Features.Guidance.GuidanceKind? Guidance;
        internal string Title;
        internal Func<bool> CanConfigure;
        internal Func<int> Color;
        internal Func<string> Message;
        internal Func<int, bool> SetColor;
        internal Func<int> Size;
        internal Func<int, bool> StepSize;
        internal Microsoft.Xna.Framework.Color? DefaultTint;
        internal Action Back;
        internal int DefaultRgb;
        internal Action Reset;
        internal bool Same(StyleTarget other) { return other != null && Entity == other.Entity && World == other.World && WorldObject == other.WorldObject && Information == other.Information && Guidance == other.Guidance; }
        internal static StyleTarget For(IGuidanceControls host, Features.Guidance.GuidanceKind kind)
        { var target = new StyleTarget { Guidance = kind, Title = GuidanceControls.Name(kind), CanConfigure = () => host.ControlsEnabled,
            Color = () => host.Settings.Style(kind).Rgb, Message = () => host.PreferenceMessage, SetColor = rgb => host.SetColor(kind, rgb),
            Reset = () => host.ResetStyle(kind) };
            if (kind != Features.Guidance.GuidanceKind.Treasure)
            {
                target.Size = () => host.Settings.Style(kind).Size;
                target.StepSize = direction => host.StepSize(kind, direction);
            }
            return target;
        }
        internal static StyleTarget For(Information.IInformationControls host, Platform.Information.InformationKind kind)
        { return new StyleTarget { Information = kind, Title = TerrariaHost.Information.InformationControls.Name(kind), CanConfigure = () => host.CanConfigure,
            Color = () => host.Settings.Style(kind).Rgb, Message = () => host.PreferenceMessage, SetColor = rgb => host.SetColor(kind, rgb),
            Size = () => host.Settings.Style(kind).Size, StepSize = direction => host.StepSize(kind, direction), Reset = () => host.ResetStyle(kind) }; }
        internal static StyleTarget For(HostEntityLabels host, EntityLabelKind kind)
        { return new StyleTarget { Entity = kind, Title = StylePopupLayout.Name(kind), CanConfigure = () => host.CanConfigure,
            Color = () => host.Preferences.Value.Style(kind).Rgb, Message = () => host.PreferenceMessage, SetColor = rgb => host.SetColor(kind, rgb),
            Size = () => host.Preferences.Value.Style(kind).NameSize, StepSize = direction => host.StepSize(kind, direction), Reset = () => host.ResetStyle(kind) }; }
        internal static StyleTarget For(HostWorldTargets host, WorldTargetKind kind)
        { return new StyleTarget { World = kind, Title = WorldTargetControls.Name(kind), CanConfigure = () => host.CanConfigure,
            Color = () => host.Preferences.Value.Color(kind), Message = () => host.PreferenceMessage, SetColor = rgb => host.SetColor(kind, rgb), Reset = () => host.ResetColor(kind) }; }
        internal static StyleTarget For(IWorldObjectControls host, Platform.WorldObjectText.WorldObjectKind kind)
        { return new StyleTarget { WorldObject = kind, Title = WorldObjectControls.Name(kind), CanConfigure = () => host.CanConfigure,
            Color = () => host.Settings.Style(kind).Rgb, Message = () => host.PreferenceMessage, SetColor = rgb => host.SetColor(kind, rgb),
            Size = () => host.Settings.Style(kind).Size,
            StepSize = direction => host.SetSize(kind, Math.Max(50, Math.Min(180, host.Settings.Style(kind).Size + direction * 10))),
            Reset = () => { host.ResetColor(kind); host.SetSize(kind, Features.WorldObjectText.WorldObjectSettings.Default.Style(kind).Size); } }; }
    }
}
