using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using JueMingR.Features.Companions;
using Terraria;
using Microsoft.Xna.Framework;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        internal static object MotionProbe(object navigator) => GetOptional(navigator, "probe") ?? navigator;

        // Inspect the actual candidates, including indirect host helpers. Never
        // execute a counterexample, and never modify the inspected instructions.
        private static void MotionOwnership(object host, object profiles, Player human)
        {
            Assembly assembly = host.GetType().Assembly;
            Type navigator = NavigationType(assembly, "CompanionNavigator");
            Type path = NavigationType(assembly, "CompanionRoutePath");
            Type frame = NavigationType(assembly, "CompanionMobilityFrame");
            Type probe = NavigationType(assembly, "CompanionMotionProbe");
            Type survey = NavigationType(assembly, "CompanionAscentSurvey");
            Type request = NavigationType(assembly, "MotionLeg");
            Type proposal = NavigationType(assembly, "MotionSuggestion");
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            var ownerOnly = new HashSet<Type> { navigator, path, frame, host.GetType() };
            var walker = new HashSet<(MethodBase, FieldInfo)>();
            FieldInfo playback = probe.GetField("releasePath", flags);
            FieldInfo scratch = probe.GetField("releasePreview", flags);
            Require(playback.IsPrivate && scratch.IsPrivate, "motion paths cannot be shared out to a selector");
            var visited = new HashSet<Type>();
            bool Value(Type t)
            {
                if (t == typeof(void) || t.IsPrimitive || t.IsEnum) return true;
                return t.IsValueType && !t.IsPointer &&
                    (!visited.Add(t) || t.GetFields(flags).All(f => f.IsStatic || Value(f.FieldType)));
            }
            bool Private(Type t)
            {
                if (t == null) return false;
                if (t.HasElementType) return Private(t.GetElementType());
                return ownerOnly.Contains(t) || (t.IsGenericType && t.GetGenericArguments().Any(Private));
            }
            string Inspect(MethodBase method, Assembly scope, FieldInfo playbackField)
            {
                if (!walker.Add((method,playbackField)) || method.GetMethodBody() == null) return null;
                if (method.GetParameters().Any(p => Private(p.ParameterType)) ||
                    method is MethodInfo info && Private(info.ReturnType)) return "signature " + method;
                foreach (var op in PatchProcessor.GetOriginalInstructions(method))
                {
                    if (!(op.operand is MemberInfo member)) continue;
                    Type owner = member.DeclaringType;
                    if (Private(owner) || member is Type type && Private(type) ||
                        member is FieldInfo field && Private(field.FieldType))
                        return method.Name + " accesses " + member;
                    if (member.Equals(playbackField) && method.Name != "Trial" &&
                        method.Name != "RestoreBuffers" && method.Name != "AcceptRelease" &&
                        method.Name != "ReleasePoint" && method.Name != "get_HasRelease")
                        return method.Name + " accesses playback through " + member;
                    if (op.opcode == OpCodes.Stfld || op.opcode == OpCodes.Stsfld)
                    {
                        if (owner == typeof(Player) || owner == typeof(Entity) || owner == typeof(Main))
                            return method.Name + " writes " + member;
                    }
                    if (member is MethodBase call && owner != null)
                    {
                        if (owner.Assembly == typeof(Player).Assembly &&
                            (call.Name.StartsWith("set_", StringComparison.Ordinal) ||
                            call.Name == nameof(Player.Teleport) || call.Name == nameof(Mount.SetMount) ||
                            call.Name == nameof(Mount.Dismount))) return method.Name + " invokes " + call;
                        if (owner.Assembly != scope) continue;
                        string issue = Inspect(call, scope, playbackField);
                        if (issue != null) return method.Name + " -> " + issue;
                    }
                }
                return null;
            }
            Require(Value(request) && Value(proposal) && Value(typeof(AscentBody)) && Value(typeof(AscentStep)) &&
                !Value(typeof(Action)) && !Value(typeof(int[])), "a movement observation or suggestion cannot carry writable references");
            foreach (var t in new[] { typeof(CompanionAscent), typeof(CompanionMovementPrediction), typeof(CompanionMovementChoice) })
                foreach (MethodInfo method in t.GetMethods(flags).Where(m => m.IsPublic))
                    Require(Value(method.ReturnType) && method.GetParameters().All(p => Value(p.ParameterType)),
                        "movement calculation accepts and returns values only: " + method);
            var issues = new List<string>();
            foreach (Type t in new[] { probe, survey, NavigationType(assembly, "CompanionTravelGeometry") })
            {
                Require(!t.GetFields(flags).Any(f => Private(f.FieldType)), "probe has privileged state: " + t);
                foreach (MethodInfo method in t.GetMethods(flags))
                {
                    string issue = Inspect(method, assembly, playback);
                    if (issue != null) issues.Add(issue);
                }
            }
            // The same traversal must catch a relay, even when no privileged
            // parameter appears in the entry method. It never calls this code.
            var negative = typeof(NativeCompanionVerticalFollowChecks).GetMethod(nameof(InvalidRelay), flags);
            Require(Inspect(negative, negative.DeclaringType.Assembly, playback) != null, "reject a native write through an indirect helper");
            var alias = typeof(NativeCompanionVerticalFollowChecks).GetMethod(nameof(InvalidBufferRelay), flags);
            var buffer = typeof(NativeCompanionVerticalFollowChecks).GetField(nameof(aliasCounterexample), flags);
            Require(Inspect(alias, alias.DeclaringType.Assembly, buffer)?.Contains("accesses playback through") == true,
                "reject shared trajectory mutation through a helper");
            // A detached trial may change its own preview. It cannot advance
            // the owner's cursor, mutate an accepted pose or swap buffers.
            var motion = Activator.CreateInstance(probe);
            var accepted = new[] { Vector2.UnitX };
            var preview = new[] { Vector2.UnitY };
            playback.SetValue(motion, accepted);
            scratch.SetValue(motion, preview);
            Set(motion, "releaseLength", 1);
            var trial = Call(motion, "Trial");
            Require(playback.GetValue(trial) == null && scratch.GetValue(trial) == null,
                "the actual trial copy detaches both buffers");
            scratch.SetValue(trial, new[] { Vector2.Zero });
            Set(trial, "previewLength", 1);
            Call(trial, "AcceptRelease");
            Require(ReferenceEquals(playback.GetValue(motion), accepted) && ReferenceEquals(scratch.GetValue(motion), preview) &&
                (Vector2)Call(motion, "ReleasePoint", 0) == Vector2.UnitX && (int)Get(motion, "releaseFrame") == 0 &&
                (Vector2)Call(trial, "ReleasePoint", 0) == Vector2.Zero, "a losing preview cannot mutate playback");
            Require(issues.Count == 0, "movement probe escaped its authority: " + string.Join(" | ", issues));
            Console.WriteLine($"PASS motion ownership. Inspected {walker.Count} methods and rejected indirect native input.");
        }

        private static readonly Vector2[] aliasCounterexample = Array.Empty<Vector2>();
        private static void InvalidBufferRelay() => InvalidBufferWrite();
        private static void InvalidBufferWrite() => aliasCounterexample[0] = Vector2.Zero;
        private static void InvalidRelay(Player player) => InvalidInput(player);
        private static void InvalidInput(Player player) => player.controlJump = true;
    }
}
