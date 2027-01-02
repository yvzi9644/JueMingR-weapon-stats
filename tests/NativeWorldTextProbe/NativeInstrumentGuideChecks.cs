using System;
using System.Collections;
using System.Linq;
using System.Text;
using JueMingR.Features.Instruments;
using JueMingR.Platform.Hotkeys;
using JueMingR.Platform.Settings;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeInstrumentGuideChecks
    {
        internal static void Run(object context)
        {
            const string id = "instruments.guide";
            var guide = Get(context, "Guide");
            var shell = Get(context, "Shell");
            var misc = Get(shell, "MiscUi");
            var state = Get(shell, "State");
            var keys = Get(shell, "hotkeys");
            var action = ((HotkeyRegistry)Get(keys, "Registry")).Find(id);
            NativeQuickItemChecks.Until(() => { Call(guide, "Poll"); return (bool)Get(guide, "ControlsEnabled"); });
            Require(ReferenceEquals(guide, Get(misc, "Guide")) && !(bool)Get(guide, "DisplayEnabled") &&
                action?.Name == "乐器音区" && ((HotkeyBindings)Get(keys, "Bindings")).Get(id) == null,
                "one guide owner, initially off and unbound");
            var codec = new InstrumentGuidePreference();
            foreach (bool enabled in new[] { true, false })
                Require(codec.Decode(codec.Encode(enabled)) == enabled, "guide preference round trip");
            bool protectedVersion = false;
            try { codec.Decode(Encoding.UTF8.GetBytes("{\"format\":\"JueMingR.InstrumentGuide\",\"version\":2,\"enabled\":true}")); }
            catch (PreferenceFormatException e) { protectedVersion = e.Status == PreferenceStatus.UnsupportedVersion; }
            Require(protectedVersion, "unknown guide schema cannot silently downgrade");

            Call(state, "Navigate", 1); Call(state, "RestoreVisible"); Call(Get(shell, "renderer"), "RefreshResources");
            var sample = Activator.CreateInstance(state.GetType().Assembly.GetType("JueMingR.TerrariaHost.F5.F5Input"));
            Set(sample, "Width", 960f); Set(sample, "Height", 760f); Set(sample, "Scale", 1f);
            Set(sample, "X", -10f); Set(sample, "Y", -10f); Set(sample, "Active", true); Set(sample, "Focused", true);
            Call(state, "Update", sample);
            Action prepare = () => NativeProcessingUiChecks.Prepare(context, 960, 760, 1);
            prepare();
            var row = ((IEnumerable)Get(misc, "guideRows")).Cast<object>().First();
            Call(state, "ScrollTo", Get(Get(row, "Rect"), "Y")); prepare();
            var binding = NativeToolsUiChecks.Controls(misc).Single(c => Get(c, "Command").ToString() == "Hotkey" &&
                (string)Get(Get(c, "Element"), "HotkeyTarget") == id);
            NativeQuickUiChecks.FinalHint(shell, Get(binding, "Element"), "双击设置功能开关快捷键");
            var on = Get(misc, "guideOn"); var off = Get(misc, "guideOff");
            Require((bool)Get(off, "Selected") && !(bool)Get(on, "Selected"), "only the closed state starts underlined");
            Action<object> click = control =>
            {
                Vector2 point = NativeToolsUiChecks.Point(Get(control, "Rect"));
                foreach (bool down in new[] { false, true, false })
                {
                    NativeToolsUiChecks.Mouse(point, down);
                    Call(misc, "ProcessInput", true, new KeyboardState(), point, true, true, false);
                }
                Require((bool)Get(misc, "ConsumeLeft"), "the guide consumes its button release");
            };
            int builds = (int)Get(misc, "LayoutBuildCount");
            click(on); prepare();
            Require((bool)Get(guide, "GuideEnabled") && (bool)Get(on, "Selected") && !(bool)Get(off, "Selected"),
                "the real Misc button changes the guide permission without requiring a held instrument");
            Require(action.Invoke(HotkeyContext.Multiplayer) && !(bool)Get(guide, "GuideEnabled"), "client hotkey disables the same owner");
            for (int i = 0; i < 120; i++) prepare();
            Require((int)Get(misc, "LayoutBuildCount") == builds && (bool)Get(off, "Selected") && !(bool)Get(on, "Selected"),
                "guide toggle and steady frames reuse complete Misc layout");
            Require(action.Invoke(HotkeyContext.SinglePlayer) && (bool)Get(guide, "GuideEnabled"), "single-player hotkey enables display");
            prepare(); click(off); prepare();
            Require(!(bool)Get(guide, "GuideEnabled"), "the close switch retires the overlay without touching the actual item");
            click(binding); click(binding);
            var popup = Get(shell, "HotkeyPopup");
            Require((bool)Get(popup, "Visible") && (string)Get(popup, "Target") == id, "double click opens the dedicated guide binding");
            Call(popup, "Close"); Call(shell, "CloseAndSubmitPosition");
            Console.WriteLine("PASS instrument guide preferences, real Misc controls, hotkey registration and stable layout.");
        }
    }
}
