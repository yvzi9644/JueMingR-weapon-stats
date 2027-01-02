using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using JueMingR.Features.Movement;
using JueMingR.Infrastructure.Storage;
using JueMingR.Platform.Settings;

namespace JueMingR.ArchitectureTests
{
    internal static class MovementPreferenceChecks
    {
        internal static void Check(List<string> failures)
        { try { Format(); Storage(); } catch (Exception error) { failures.Add("Movement preference: " + error); } }
        private static void Format()
        {
            var codec = new MovementPreferenceCodec(); var initial = new MovementOptions();
            Require(!initial.SimulatedJumpEnabled && !initial.ContinuousDashEnabled && !initial.TeleportCorrectionEnabled && initial.DashMode == ContinuousDashMode.DoubleTap, "first defaults all off/double tap");
            Require(!initial.SmartFallProtection.Enabled, "first rescue main OFF");
            for (int i = 0; i < SmartFallProtectionOptions.CapabilityCount; i++) Require(initial.SmartFallProtection.Allows(i), "all first permissions true, main stays off");
            for (int bits = 0; bits < 8; bits++) foreach (ContinuousDashMode mode in new[] { ContinuousDashMode.Hold, ContinuousDashMode.DoubleTap })
            { var value = new MovementOptions((bits & 1) != 0, (bits & 2) != 0, (bits & 4) != 0, mode); Require(codec.Decode(codec.Encode(value)).Equals(value), "independent settings round trip"); }
            string valid = Encoding.UTF8.GetString(codec.Encode(initial));
            var oldChoices=initial.WithSmartFallProtection(new SmartFallProtectionOptions(true,0x5A5));
            string oldTwelve=Encoding.UTF8.GetString(codec.Encode(oldChoices)).Replace(",\"cobweb\":false", "");
            var oldRestored=codec.Decode(Encoding.UTF8.GetBytes(oldTwelve));
            Require(oldRestored.SmartFallProtection.Enabled && oldRestored.SmartFallProtection.Cobweb,"old twelve-field document adds only the new default permission");
            for(int i=0;i<12;i++)Require(oldRestored.SmartFallProtection.Allows(i)==oldChoices.SmartFallProtection.Allows(i),"old per-family permission survives migration");
            Require(new SmartFallProtectionOptions(false,4096).GetHashCode()!=new SmartFallProtectionOptions(true,0).GetHashCode(),"new thirteenth permission cannot overlap enabled in hash");
            const string legacy = "{\"format\":\"JueMingR.Movement\",\"version\":1,\"simulatedJump\":true,\"continuousDash\":false,\"teleportCorrection\":true,\"dashMode\":\"hold\"}";
            var migrated = codec.Decode(Encoding.UTF8.GetBytes(legacy));
            GrapplePreferences(codec, migrated, valid, legacy);
            Require(migrated.SimulatedJumpEnabled && migrated.TeleportCorrectionEnabled && migrated.DashMode == ContinuousDashMode.Hold && !migrated.SmartFallProtection.Enabled, "old v1 preserves original settings and leaves rescue OFF");
            for (int i = 0; i < SmartFallProtectionOptions.CapabilityCount; i++)
            {
                var selected = initial.WithSmartFallProtection(initial.SmartFallProtection.WithPermission(i, false)).WithEnabled(3, true).WithEnabled(3, false);
                var restored = codec.Decode(codec.Encode(selected));
                Require(!restored.SmartFallProtection.Enabled && !restored.SmartFallProtection.Allows(i), "disabled main preserves this independently saved permission");
                for (int j = 0; j < SmartFallProtectionOptions.CapabilityCount; j++) Require(restored.SmartFallProtection.Allows(j) == (j != i), "no neighbouring permission changed");
            }
            Reject(codec, valid.Replace("\"grapple\":true", "\"grapple\":true,\"grapple\":false"), PreferenceStatus.Invalid);
            Reject(codec, valid.Replace("\"grapple\":true", "\"grapple\":true,\"future\":true"), PreferenceStatus.UnknownFields);
            Reject(codec, valid.Replace("\"horseshoe\":true", "\"horseshoe\":1"), PreferenceStatus.Invalid);
            Reject(codec, valid.Replace("\"cobweb\":true", "\"cobweb\":1"), PreferenceStatus.Invalid);
            Reject(codec, valid.Replace(",\"gravityGlobe\":true", ""), PreferenceStatus.Invalid);
            Reject(codec, valid.Replace("\"doubleTap\"", "\"off\""), PreferenceStatus.Invalid);
            Reject(codec, valid.Replace("\"version\":1", "\"version\":2"), PreferenceStatus.UnsupportedVersion);
            Reject(codec, valid.Replace("\"simulatedJump\":false,", ""), PreferenceStatus.Invalid);
            Reject(codec, valid.Replace("\"dashMode\":", "\"unknown\":true,\"dashMode\":"), PreferenceStatus.UnknownFields);
            Reject(codec, valid.Replace("\"continuousDash\":false", "\"continuousDash\":false,\"continuousDash\":true"), PreferenceStatus.Invalid);
        }
        private static void GrapplePreferences(MovementPreferenceCodec codec, MovementOptions old, string valid, string legacy)
        {
            var defaults = old.GrappleRange;
            Require(!old.Enabled(4) && !defaults.ArcOnly && defaults.Emphasize && defaults.Opacity == 55 &&
                defaults.Angle == 25 && defaults.Rgb == 0xC5F4FC, "old movement v1 supplies all grapple defaults");
            string beforeRange = valid.Substring(0, valid.IndexOf(",\"grappleRange\":", StringComparison.Ordinal)) + "}";
            Require(codec.Decode(Encoding.UTF8.GetBytes(beforeRange)).GrappleRange.Equals(defaults), "smart fall without preview remains valid");
            string onlyRange = legacy.TrimEnd('}') + ",\"grappleRange\":{\"enabled\":true,\"arcOnly\":true,\"emphasize\":false,\"opacity\":10,\"angle\":20,\"rgb\":0}}";
            var arc = codec.Decode(Encoding.UTF8.GetBytes(onlyRange));
            Require(arc.Enabled(4) && !arc.Enabled(3) && arc.GrappleRange.EmphasisActive && !arc.GrappleRange.Emphasize, "arc uses forced emphasis independently of rescue");
            var ring = arc.GrappleRange.WithAngle(90).WithOpacity(100).WithRgb(0xffffff).WithArcOnly(false);
            Require(!ring.EmphasisActive && !ring.Emphasize && ring.Angle == 90, "return restores full-ring switch and shares angle");
            var edited = arc.WithGrappleRange(ring).WithMode(ContinuousDashMode.DoubleTap)
                .WithSmartFallProtection(arc.SmartFallProtection.WithPermission(6, false)).WithEnabled(3, true).WithEnabled(4, false);
            var copy = codec.Decode(codec.Encode(edited));
            Require(!copy.Enabled(4) && copy.Enabled(3) && !copy.SmartFallProtection.Allows(6) && copy.GrappleRange.Equals(ring.WithEnabled(false)),
                "mode, rescue and preview retain one another's choices");
            Require(!copy.Equals(copy.WithGrappleRange(copy.GrappleRange.WithEmphasize(true))), "editing only the line style is a real revision");
            Reject(codec, onlyRange.Replace("\"opacity\":10", "\"opacity\":9"), PreferenceStatus.Invalid);
            Reject(codec, onlyRange.Replace("\"angle\":20", "\"angle\":91"), PreferenceStatus.Invalid);
            Reject(codec, onlyRange.Replace("\"rgb\":0", "\"rgb\":16777216"), PreferenceStatus.Invalid);
            Reject(codec, onlyRange.Replace("\"rgb\":0", "\"rgb\":0,\"rgb\":1"), PreferenceStatus.Invalid);
            Reject(codec, onlyRange.Replace("\"arcOnly\":true,", ""), PreferenceStatus.Invalid);
            Reject(codec, onlyRange.Replace("\"arcOnly\":true", "\"arcOnly\":1"), PreferenceStatus.Invalid);
            Reject(codec, onlyRange.Replace("\"rgb\":0", "\"rgb\":0,\"future\":1"), PreferenceStatus.UnknownFields);
        }
        private static void Storage()
        {
            string root = Path.Combine(Path.GetTempPath(), "JueMingR-movement-preferences-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
            string path = Path.Combine(root, "movement.json"); bool stopped = true;
            try
            {
                With(path, document =>
                {
                    Require(!File.Exists(path), "missing defaults do not write a document");
                    Require(document.Set(document.Snapshot.Value.WithMode(ContinuousDashMode.Hold)), "mode changes while dash disabled");
                    Require(!document.Snapshot.Value.ContinuousDashEnabled, "mode change does not enable dash");
                    var current = document.Snapshot.Value;
                    Require(document.Set(current.WithGrappleRange(current.GrappleRange.WithArcOnly(true).WithRgb(0x112233))), "preview style saves while off");
                }, ref stopped);
                With(path, document =>
                {
                    Require(document.Snapshot.Value.DashMode == ContinuousDashMode.Hold && !document.Snapshot.Value.ContinuousDashEnabled, "disabled mode persists across owner restart");
                    var range = document.Snapshot.Value.GrappleRange;
                    Require(!range.Enabled && range.ArcOnly && range.Rgb == 0x112233, "preview preference survives owner restart");
                    document.Set(document.Snapshot.Value.WithEnabled(1, true));
                    Require(document.Snapshot.Value.DashMode == ContinuousDashMode.Hold, "reenable keeps current mode");
                }, ref stopped);
                string bad = "{\"format\":\"JueMingR.Movement\",\"version\":99}"; File.WriteAllText(path, bad, new UTF8Encoding(false));
                With(path, document => { Require(document.Snapshot.IsProtected, "future version protected"); document.Set(new MovementOptions(true)); }, ref stopped);
                Require(File.ReadAllText(path) == bad, "protected source not overwritten by in-memory choice");
            }
            finally { if (stopped) Directory.Delete(root, true); }
        }
        private static void With(string path, Action<PreferenceDocument<MovementOptions>> test, ref bool stopped)
        {
            var document = new PreferenceDocument<MovementOptions>(new AtomicFileDocument(path, 65536, true), new MovementPreferenceCodec(), new MovementOptions()); stopped = false;
            try { var timer = System.Diagnostics.Stopwatch.StartNew(); while (!document.Snapshot.IsLoaded && timer.ElapsedMilliseconds < 3000) Thread.Sleep(5); Require(document.Snapshot.IsLoaded, "load bounded"); test(document); }
            finally { stopped = document.Stop(3000); }
            Require(stopped, "worker released isolated root");
        }
        private static void Reject(MovementPreferenceCodec codec, string text, PreferenceStatus expected)
        { try { codec.Decode(Encoding.UTF8.GetBytes(text)); } catch (PreferenceFormatException error) { Require(error.Status == expected, "specific protected cause"); return; } throw new InvalidOperationException("invalid accepted"); }
        private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    }
}
