using System;
using System.Collections.Generic;
using JueMingR.Platform.Hotkeys;
using JueMingR.TerrariaHost.Companions;

namespace JueMingR.TerrariaHost.Hotkeys
{
    // Bind once per installation. Neither selecting nor deleting a profile
    // changes these actions. Resolve the current world only at invocation.
    internal sealed class CompanionZoneAction
    {
        internal static readonly CompanionZoneAction Forbid = new CompanionZoneAction("forbid-build", "禁止AI拆建");
        internal static readonly CompanionZoneAction Build = new CompanionZoneAction("show-build", "显示拆建禁区", ZoneKind.Build);
        internal static readonly CompanionZoneAction Interact = new CompanionZoneAction("show-interact", "显示交互禁区", ZoneKind.Interact);
        internal static readonly CompanionZoneAction Move = new CompanionZoneAction("show-move", "显示通行禁区", ZoneKind.Move);
        internal static readonly CompanionZoneAction Edit = new CompanionZoneAction("edit", "编辑禁区");
        internal readonly string Id, Name;
        internal readonly ZoneKind Kind;

        private CompanionZoneAction(string key, string name, ZoneKind kind = ZoneKind.None)
        {
            Id = "companions.zones." + key;
            Name = name;
            Kind = kind;
        }

        internal bool Active(CompanionZoneMap map) => this == Forbid ? map.ForbidBuild : (map.Visible & Kind) != 0;

        internal void Set(bool enabled)
        {
            if (this == Forbid) CompanionZones.SetForbidBuild(enabled);
            else if (Kind != ZoneKind.None)
            {
                var visible = CompanionZones.Current.Visible;
                CompanionZones.SetVisible(enabled ? visible | Kind : visible & ~Kind);
            }
        }

        internal static void Register(HotkeyRegistry registry, HotkeyStateFeedback feedback, Func<bool> available, Action edit)
        {
            // Core slots share a limit with quick-item actions. Publish this
            // fixed group once in its own reservation so a previously full
            // quick-item list remains registrable. The file limit is unchanged.
            var actions = new List<HotkeyAction>(5);
            foreach (var action in new[] { Forbid, Build, Interact, Move })
            {
                Action toggle = () => action.Set(!action.Active(CompanionZones.Current));
                // A visibility save may leave the navigation revision unchanged.
                // Acknowledge only the matching command, including session-only
                // multiplayer permission changes which settle synchronously.
                if (feedback != null)
                    toggle = feedback.Committed(action.Id, action.Name, toggle,
                        () => action.Active(CompanionZones.Current) ? 1 : 0, () => CompanionZones.CanEdit,
                        () => CompanionZones.AcceptedCommand, () => CompanionZones.CompletedCommand,
                        () => string.IsNullOrEmpty(CompanionZones.Error));
                actions.Add(new HotkeyAction(action.Id, action.Name, HotkeyContext.Gameplay, available, toggle));
            }
            actions.Add(new HotkeyAction(Edit.Id, Edit.Name, HotkeyContext.Gameplay, available, edit));
            var owner = registry.CreateDynamicOwner("companions.zones.", actions.Count);
            if (!owner.TryReplace(actions, out string error)) throw new InvalidOperationException(error);
        }
    }
}
