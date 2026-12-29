using System;
using System.Collections.Generic;
using JueMingR.Platform.Hotkeys;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.Input
{
    // Shares the Host's frozen sample. Ownership is of physical press tails,
    // not of an item operation: completion/cancellation must not replay a hold.
    internal sealed class HotkeyUseGesture
    {
        private static readonly string[] actions = { "MouseLeft", "MouseRight", "SmartSelect" };
        private static readonly Dictionary<string, int> codes = BuildCodes();
        private readonly bool[] owned = new bool[HotkeyChord.KeyCount];
        private bool active, previousUse, shopKeyboard;
        private readonly bool[] gamepad = new bool[3];
        private KeyboardState mappedKeyboard;
        internal bool HasTail { get { return active; } }
        internal bool Owns(int key) => active && owned[key];
        internal bool Enabled { get; set; }
        internal bool ToolsEnabled {get;set;}
#if DEBUG
        internal long SourceChecks { get; private set; }
#endif
        internal void BeginUpdate()
        {
            previousUse = PlayerInput.Triggers.Current.MouseLeft;
            gamepad[0] = gamepad[1] = gamepad[2] = false;
        }
        internal void ObserveMapping(KeyConfiguration configuration, TriggersSet set, string token, InputMode mode)
        {
            if ((!Enabled && !ToolsEnabled && !active) || (mode != InputMode.XBoxGamepad && mode != InputMode.XBoxGamepadUI) || !ReferenceEquals(set, PlayerInput.Triggers.Current)) return;
            // Observe native mapping, including BEFORE the first dispatch. Its
            // LatestInputMode dictionary survives Reset and cannot prove source.
            for (int i = 0; i < actions.Length; i++)
            {
#if DEBUG
                SourceChecks++;
#endif
                // UI and gameplay profiles need not publish the same actions.
                // A missing binding contributes no physical ownership.
                if (configuration.KeyStatus.TryGetValue(actions[i], out var bindings) && bindings != null)
                    gamepad[i] |= bindings.Contains(token);
            }
        }
        internal void AfterMapping() { mappedKeyboard = Main.keyState; }
        internal void Claim(HotkeyChord chord, HotkeyInput input, bool[] physical)
        {
            if (chord == null || !input.IsNew(chord.MainKey)) return;
            var current = PlayerInput.CurrentProfile;
            if (current == null || !current.InputModes.TryGetValue(InputMode.Keyboard, out var profile) || profile == null) return;
            owned[chord.MainKey] = active = true;
            if (chord.MainKey < 256 && Main.playerInventory && Main.npcShop > 0 && Main.LocalPlayer?.talkNPC >= 0)
                shopKeyboard = true;
            for (int i = 0; i < 6; i++)
            {
                int key = HotkeyChord.ModifierCode(i);
                if (((int)chord.Modifiers & 1 << i) == 0) continue;
                // A modifier that was already driving an attack remains foreign.
                // Default Shift's SmartSelect may be borrowed by this new chord.
                if (previousUse && !input.IsNew(key) && profile.KeyStatus.TryGetValue("MouseLeft", out var use)
                    && use != null && use.Contains(HotkeyChord.KeyName(key))) continue;
                owned[key] = true;
            }
            Consume(physical);
        }
        internal void AfterSample(bool[] physical, bool reliable, bool permitted)
        {
            if (!active) return;
            if (permitted) Consume(physical);
            if (!reliable) return; // Focus-generated releases are not proof.
            active = false;
            for (int key = 0; key < owned.Length; key++)
            { owned[key] &= physical[key]; active |= owned[key]; }
            if (!active) shopKeyboard = false;
        }
        private void Consume(bool[] physical)
        {
            if (Main.gameMenu || Main.player == null || Main.myPlayer < 0 || Main.myPlayer >= Main.player.Length ||
                Main.LocalPlayer == null || Main.LocalPlayer.sign != -1 || Terraria.UI.IngameFancyUI.CanCover()) return;
            // KeyboardInput still maps gameplay aliases in shops. Keep the
            // claimed chord through release even if walking away leaves the
            // inventory open. Steam Deck can inject a UI click without mapping
            // provenance, so never subtract from that ambiguous sample.
            bool ui = Main.LocalPlayer.talkNPC != -1 ||
                Terraria.UI.Gamepad.UILinkPointNavigator.Available && !PlayerInput.InBuildingMode;
            if (ui && (!shopKeyboard || !Main.playerInventory || Main.LocalPlayer.talkNPC >= 0 && Main.npcShop == 0 ||
                PlayerInput.SteamDeckIsUsed && PlayerInput.SettingsForUI.CurrentCursorMode == CursorMode.Mouse)) return;
            var pack = PlayerInput.Triggers;
            var current = PlayerInput.CurrentProfile;
            if (current == null || !current.InputModes.TryGetValue(InputMode.Keyboard, out var profile) || profile == null) return;
            for (int i = 0; i < actions.Length; i++)
            {
                string action = actions[i];
                bool ours = false, foreign = false;
                if (!profile.KeyStatus.TryGetValue(action, out var bindings) || bindings == null ||
                    !pack.Current.KeyStatus.TryGetValue(action, out bool before) ||
                    !pack.Old.KeyStatus.TryGetValue(action, out bool wasHeld)) continue;
                foreach (string token in bindings)
                {
                    if (string.IsNullOrEmpty(token)) continue;
#if DEBUG
                    SourceChecks++;
#endif
                    int key;
                    if (!codes.TryGetValue(token, out key)) { foreign |= before; continue; }
                    bool claimed = owned[key] && (!ui || key < 256);
                    ours |= claimed;
                    foreign |= (key < 256 ? !PlayerInput.WritingText && token != Main.blockKey && mappedKeyboard.IsKeyDown((Keys)key) : physical[key]) && !claimed;
                }
                if (!ours) continue;
                // Only subtract from the actual mapped action. In particular,
                // never revive an action cleared by focus or modal ownership.
                foreign = before && (foreign || gamepad[i]);
                pack.Current.KeyStatus[action] = foreign;
                pack.JustPressed.KeyStatus[action] = foreign && !wasHeld;
                pack.JustReleased.KeyStatus[action] = !foreign && wasHeld;
                // Main's mouse flags are mapped actions, not raw MouseInfo.
                // Preserve an independently injected flag with no mapped source.
                if (action == "MouseLeft" && (before || foreign)) Main.mouseLeft = foreign;
                if (action == "MouseRight" && (before || foreign)) Main.mouseRight = foreign;
            }
        }
        private static Dictionary<string, int> BuildCodes()
        {
            var result = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int key = 0; key < HotkeyChord.KeyCount; key++)
                if (HotkeyChord.KeyName(key) != null) result.Add(HotkeyChord.KeyName(key), key);
            return result;
        }
    }
}
