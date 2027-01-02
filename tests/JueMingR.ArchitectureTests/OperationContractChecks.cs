using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using JueMingR.Platform.Operations;

namespace JueMingR.ArchitectureTests
{
    internal static class OperationContractChecks
    {
        private static readonly KeyValuePair<string, int>[] ExpectedOutcomes =
        {
            new KeyValuePair<string, int>("Rejected", 0),
            new KeyValuePair<string, int>("Succeeded", 1),
            new KeyValuePair<string, int>("PartiallySucceeded", 2),
            new KeyValuePair<string, int>("Failed", 3),
            new KeyValuePair<string, int>("Cancelled", 4),
            new KeyValuePair<string, int>("TimedOut", 5),
            new KeyValuePair<string, int>("Unconfirmed", 6)
        };

        internal static void Check(IList<string> failures)
        {
            Type requestType = typeof(IGameOperationRequest);
            Type outcomeType = typeof(GameOperationOutcome);
            Type resultType = typeof(GameOperationResult);

            CheckExportedTypes(resultType.Assembly, failures);
            CheckRequestType(requestType, failures);
            CheckOutcomeType(outcomeType, failures);
            CheckResultType(resultType, outcomeType, failures);
        }

        private static void CheckExportedTypes(Assembly assembly, IList<string> failures)
        {
            var expected = new HashSet<string>(StringComparer.Ordinal)
            {
                "JueMingR.Platform.Llm.ILlmConnectionValidator", "JueMingR.Platform.Llm.ILlmStore", "JueMingR.Platform.Llm.ILlmTransport",
                "JueMingR.Platform.Llm.LlmCompletion", "JueMingR.Platform.Llm.LlmCompletionState", "JueMingR.Platform.Llm.LlmExchangeDiagnostic",
                "JueMingR.Platform.Llm.LlmConnectionDraft", "JueMingR.Platform.Llm.LlmConnectionInfo", "JueMingR.Platform.Llm.LlmConnectionSecrets",
                "JueMingR.Platform.Llm.LlmConnectionSettings", "JueMingR.Platform.Llm.LlmConnectionSnapshot", "JueMingR.Platform.Llm.LlmConnectionTest",
                "JueMingR.Platform.Llm.LlmException", "JueMingR.Platform.Llm.LlmFailure", "JueMingR.Platform.Llm.LlmHistoryEntry",
                "JueMingR.Platform.Llm.LlmHistoryPresentation",
                "JueMingR.Platform.Llm.LlmUsageSample", "JueMingR.Platform.Llm.LlmUsageTotals", "JueMingR.Platform.Llm.LlmConnectionUsage",
                "JueMingR.Platform.Llm.LlmChatUsage", "JueMingR.Platform.Llm.LlmChatProgress", "JueMingR.Platform.Llm.LlmChatArchive",
                "JueMingR.Platform.Llm.ILlmChatArchiveStore", "JueMingR.Platform.Llm.ILlmRequestMeter",
                "JueMingR.Platform.Llm.LlmMessage", "JueMingR.Platform.Llm.LlmMessageKind", "JueMingR.Platform.Llm.LlmModelInfo",
                "JueMingR.Platform.Llm.LlmPreset", "JueMingR.Platform.Llm.LlmProbeRecord", "JueMingR.Platform.Llm.LlmRequest",
                "JueMingR.Platform.Llm.LlmStoredConfiguration", "JueMingR.Platform.Llm.LlmStoredConnection", "JueMingR.Platform.Llm.LlmToolCall",
                "JueMingR.Platform.Llm.LlmToolDefinition", "JueMingR.Platform.Llm.LlmToolResult", "JueMingR.Platform.Llm.LlmTurn",
                "JueMingR.Platform.Instruments.IInstrumentLibraryStorage", "JueMingR.Platform.Instruments.IInstrumentFile", "JueMingR.Platform.Instruments.IInstrumentFileDialog",
                "JueMingR.Platform.Instruments.InstrumentStoredFile",
                "JueMingR.Platform.Blueprint.IBlueprintImportSelection", "JueMingR.Platform.Blueprint.IBlueprintLibraryCatalog",
                "JueMingR.Platform.Blueprint.IBlueprintLibraryFiles",
                "JueMingR.Platform.Blueprint.IBlueprintLibraryLayoutSteps",
                "JueMingR.Platform.Blueprint.IBlueprintLibraryExchangeSteps",
                "JueMingR.Platform.Blueprint.BlueprintExchangeIoCommand", "JueMingR.Platform.Blueprint.BlueprintExchangeIoKind", "JueMingR.Platform.Blueprint.BlueprintExchangeIoReceipt", "JueMingR.Platform.Blueprint.IBlueprintExchangeIo",
                "JueMingR.Platform.Blueprint.BlueprintFileDialogKind", "JueMingR.Platform.Blueprint.BlueprintFileDialogOutcome", "JueMingR.Platform.Blueprint.BlueprintFileDialogRequest", "JueMingR.Platform.Blueprint.BlueprintFileDialogResult", "JueMingR.Platform.Blueprint.BlueprintTargetDisposition", "JueMingR.Platform.Blueprint.IBlueprintExchangeTicket", "JueMingR.Platform.Blueprint.IBlueprintFileDialog",
                "JueMingR.Platform.Blueprint.BlueprintCleanupProof",
                "JueMingR.Platform.Combat.NpcIdentity", "JueMingR.Platform.Combat.PredictionAssumption", "JueMingR.Platform.Combat.PredictionStop",
                "JueMingR.Platform.Combat.PredictionStrategy", "JueMingR.Platform.Combat.PredictionQuality", "JueMingR.Platform.Combat.PredictionFailureLayer",
                "JueMingR.Platform.Combat.PredictionPlayerMotion",
                "JueMingR.Platform.Combat.PredictionPlayerCondition", "JueMingR.Platform.Combat.PredictionPlayerConditionKind",
                "JueMingR.Platform.Combat.MovementJumpPhase",
                // DD2's actual target search needs immutable player/pet and
                // aggro facts shared by Host capture and the pure feature model.
                "JueMingR.Platform.Combat.PredictionInvasionPlayer", "JueMingR.Platform.Combat.PredictionInvasionPlayers",
                "JueMingR.Platform.Combat.PredictionMageCorpses",
                "JueMingR.Platform.Combat.PredictionGravitySource", "JueMingR.Platform.Combat.PredictionGravitySources",
                "JueMingR.Platform.Combat.PredictionWallPlayer", "JueMingR.Platform.Combat.PredictionWallPlayers", "JueMingR.Platform.Combat.PredictionWallSource", "JueMingR.Platform.Combat.PredictionWallSources",
                "JueMingR.Platform.Combat.PredictionTowerShieldConsumer", "JueMingR.Platform.Combat.PredictionTowerShieldConsumers",
                "JueMingR.Platform.Combat.PredictionMoonLeech", "JueMingR.Platform.Combat.PredictionMoonLeeches",
                "JueMingR.Platform.Combat.PredictionDeerclopsPlayer", "JueMingR.Platform.Combat.PredictionDeerclopsPlayers",
                "JueMingR.Platform.Combat.MotionRect", "JueMingR.Platform.Combat.NpcMotionState", "JueMingR.Platform.Combat.NpcHealthState", "JueMingR.Platform.Combat.NpcBuffLayout", "JueMingR.Platform.Combat.PredictionEnvironment", "JueMingR.Platform.Combat.PredictionTile", "JueMingR.Platform.Combat.PredictionPlayers",
                "JueMingR.Platform.Combat.IPredictionTerrain", "JueMingR.Platform.Combat.IPredictionResizeTerrain", "JueMingR.Platform.Combat.IPredictionWaterSurfaceTerrain", "JueMingR.Platform.Combat.IPredictionPlayerTerrain", "JueMingR.Platform.Combat.NpcTrajectoryPoint", "JueMingR.Platform.Combat.NpcTrajectory",
                "JueMingR.Platform.ItemCatalog.ItemCategory", "JueMingR.Platform.ItemCatalog.CatalogItem",
                "JueMingR.Platform.ItemCatalog.RelationKind", "JueMingR.Platform.ItemCatalog.RelationIngredient", "JueMingR.Platform.ItemCatalog.ItemRelation",
                "JueMingR.Platform.Footprints.FootprintPosition", "JueMingR.Platform.Footprints.FootprintSample",
                "JueMingR.Platform.Footprints.IFootprintArchiveFiles", "JueMingR.Platform.Footprints.FootprintQuery",
                "JueMingR.Platform.Footprints.FootprintOverviewRequest", "JueMingR.Platform.Footprints.FootprintOverviewEdge", "JueMingR.Platform.Footprints.FootprintOverviewSnapshot", "JueMingR.Platform.Footprints.IFootprintOverviewFiles",
                "JueMingR.Platform.DeathHistory.DeathEventId", "JueMingR.Platform.DeathHistory.DeathFact", "JueMingR.Platform.DeathHistory.DeathMarker",
                "JueMingR.Platform.DeathHistory.IDeathArchiveFiles", "JueMingR.Platform.DeathHistory.DeathHistorySnapshot", "JueMingR.Platform.DeathHistory.DeathReadText",
                "JueMingR.Platform.Guidance.NpcDemand", "JueMingR.Platform.Guidance.GuidanceNpc", "JueMingR.Platform.Guidance.IGuidanceNpcSource",
                "JueMingR.Platform.Guidance.GuidancePylon", "JueMingR.Platform.Guidance.IGuidanceLocationSource",
                "JueMingR.Platform.Guidance.MerchantTestRequest", "JueMingR.Platform.Guidance.MerchantTestReceipt", "JueMingR.Platform.Guidance.IMerchantTestPort",
                "JueMingR.Platform.Information.InformationKind", "JueMingR.Platform.Information.InformationAvailability",
                "JueMingR.Platform.Information.InfectionObservation", "JueMingR.Platform.Information.LuckObservation", "JueMingR.Platform.Information.AnglerObservation",
                "JueMingR.Platform.WorldObjectText.WorldObjectKind", "JueMingR.Platform.WorldObjectText.WorldObjectMode",
                "JueMingR.Platform.WorldObjectText.WorldObject", "JueMingR.Platform.WorldObjectText.ContainerNameFamily",
                "JueMingR.Platform.WorldObjectText.WorldObjectView", "JueMingR.Platform.WorldObjectText.IWorldObjectSource",
                "JueMingR.Platform.WorldTargets.WorldTargetKind", "JueMingR.Platform.WorldTargets.WorldTargetTile",
                "JueMingR.Platform.WorldTargets.WorldTargetView", "JueMingR.Platform.WorldTargets.IWorldTargetSource",
                "JueMingR.Platform.Entities.EntityObservationDemand", "JueMingR.Platform.Entities.EntitySegmentRole",
                "JueMingR.Platform.Entities.EntityFact", "JueMingR.Platform.Entities.EntityObservation",
                "JueMingR.Platform.Entities.IEntityObservationSource",
                "JueMingR.Platform.Biomes.BiomeFlags",
                "JueMingR.Platform.Biomes.BiomeObservation",
                "JueMingR.Platform.Biomes.IBiomeObservationSource",
                "JueMingR.Platform.Operations.GameOperationOutcome",
                "JueMingR.Platform.Operations.GameOperationResult",
                "JueMingR.Platform.Operations.IGameOperationRequest",
                "JueMingR.Platform.Items.ItemIdentity", "JueMingR.Platform.Items.ItemSlotObservation",
                "JueMingR.Platform.Items.ItemInventoryObservation", "JueMingR.Platform.Items.IItemObservationSource",
                "JueMingR.Platform.Items.ItemOperationState", "JueMingR.Platform.Items.ItemOperationResult",
                "JueMingR.Platform.Items.SellItemRequest", "JueMingR.Platform.Items.DiscardItemRequest",
                "JueMingR.Platform.Items.StoreItemsRequest", "JueMingR.Platform.Items.IItemOperationPort",
                "JueMingR.Platform.Items.ItemOperationOwnership",
                "JueMingR.Platform.Runtime.IGameSessionProbe",
                "JueMingR.Platform.Runtime.IGameSessionIdentityProbe",
                "JueMingR.Platform.Runtime.IRuntimeFeature",
                "JueMingR.Platform.Runtime.IRuntimeFailureCleanup",
                "JueMingR.Platform.Runtime.SingleFeatureRuntime",
                "JueMingR.Platform.Settings.IPreferenceCodec`1",
                "JueMingR.Platform.Settings.IPreferenceStorage",
                "JueMingR.Platform.Settings.PreferenceReadStatus",
                "JueMingR.Platform.Settings.PreferenceWriteStatus",
                "JueMingR.Platform.Settings.PreferenceReadResult",
                "JueMingR.Platform.Settings.PreferenceWriteResult",
                "JueMingR.Platform.Settings.PreferenceStatus",
                "JueMingR.Platform.Settings.PreferenceFormatException",
                "JueMingR.Platform.Settings.PreferenceSnapshot`1",
                "JueMingR.Platform.Settings.PreferenceDocument`1",
                "JueMingR.Platform.Settings.PreferenceJson",
                "JueMingR.Platform.Hotkeys.HotkeyModifiers",
                "JueMingR.Platform.Hotkeys.HotkeyChord",
                "JueMingR.Platform.Hotkeys.HotkeyInput",
                "JueMingR.Platform.Hotkeys.HotkeyContext",
                "JueMingR.Platform.Hotkeys.HotkeyAction",
                "JueMingR.Platform.Hotkeys.HotkeyRegistry",
                "JueMingR.Platform.Hotkeys.DynamicHotkeyOwner",
                "JueMingR.Platform.Hotkeys.HotkeyDocument",
                "JueMingR.Platform.Hotkeys.HotkeyBindings",
                "JueMingR.Platform.Hotkeys.HotkeyFeedback",
                "JueMingR.Platform.Hotkeys.HotkeyAdvisory",
                "JueMingR.Platform.Hotkeys.HotkeyOverlap",
                "JueMingR.Platform.Hotkeys.HotkeyFeedbackKind",
                "JueMingR.Platform.Settings.UiPreferenceCodec",
                "JueMingR.Platform.Settings.WindowPosition",
                "JueMingR.Platform.Persistence.DocumentWorker`1",
                "JueMingR.Platform.Persistence.DocumentResult`1",
                "JueMingR.Features.Fishing.FishKind",
                "JueMingR.Features.Fishing.FishKey",
                "JueMingR.Features.Fishing.FishList",
                "JueMingR.Features.Fishing.FishPreset",
                "JueMingR.Features.Fishing.FishingOptions",
                "JueMingR.Features.Fishing.FishingCodec",
                "JueMingR.Platform.Companions.CompanionInventoryArea",
                "JueMingR.Platform.Companions.CompanionBehavior",
                "JueMingR.Platform.Companions.CompanionProfile",
                "JueMingR.Platform.Companions.CompanionWeaponPreference",
                "JueMingR.Platform.Companions.CompanionHealthRecoveryMode",
                "JueMingR.Platform.Companions.CompanionSetting",
                "JueMingR.Platform.Companions.CompanionOwnerArchive",
                "JueMingR.Platform.Companions.CompanionRenameResult",
                "JueMingR.Platform.Companions.CompanionDeletion",
                "JueMingR.Platform.Companions.CompanionTaskIdentity",
                "JueMingR.Platform.Companions.CompanionTaskCondition",
                "JueMingR.Platform.Companions.CompanionTaskStep",
                "JueMingR.Platform.Companions.CompanionTaskOutcome",
                "JueMingR.Platform.Companions.CompanionTaskAttempt",
                "JueMingR.Platform.Companions.CompanionTaskSnapshot",
                "JueMingR.Platform.Companions.ICompanionArchive"
            };
            var actual = new HashSet<string>(assembly.GetExportedTypes().Select(type => type.FullName), StringComparer.Ordinal);
            if (!expected.SetEquals(actual))
            {
                failures.Add("Platform must export exactly the approved contracts. Unexpected: " + string.Join(", ", actual.Except(expected).OrderBy(name => name)) + "; missing: " + string.Join(", ", expected.Except(actual).OrderBy(name => name)));
            }
        }

        private static void CheckRequestType(Type requestType, IList<string> failures)
        {
            MemberInfo[] members = requestType.GetMembers(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            if (!requestType.IsPublic ||
                !requestType.IsInterface ||
                requestType.IsGenericType ||
                requestType.GetInterfaces().Length != 0 ||
                members.Length != 0)
            {
                failures.Add("IGameOperationRequest must be a public empty marker interface.");
            }
        }

        private static void CheckOutcomeType(Type outcomeType, IList<string> failures)
        {
            bool matches = outcomeType.IsPublic &&
                outcomeType.IsEnum &&
                Enum.GetUnderlyingType(outcomeType) == typeof(int) &&
                Enum.GetNames(outcomeType).SequenceEqual(ExpectedOutcomes.Select(item => item.Key)) &&
                ExpectedOutcomes.All(item =>
                    Enum.IsDefined(outcomeType, item.Key) &&
                    Convert.ToInt32(Enum.Parse(outcomeType, item.Key, false)) == item.Value);
            if (!matches)
            {
                failures.Add("GameOperationOutcome must expose exactly the seven approved terminal outcomes.");
            }
        }

        private static void CheckResultType(Type resultType, Type outcomeType, IList<string> failures)
        {
            ConstructorInfo[] constructors = resultType.GetConstructors(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            ParameterInfo[] parameters = constructors.Length == 1
                ? constructors[0].GetParameters()
                : new ParameterInfo[0];
            PropertyInfo[] properties = resultType.GetProperties(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            MethodInfo[] methods = resultType.GetMethods(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            FieldInfo[] fields = resultType.GetFields(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            EventInfo[] events = resultType.GetEvents(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);

            bool matches = resultType.IsPublic &&
                resultType.IsSealed &&
                !resultType.IsGenericType &&
                resultType.BaseType == typeof(object) &&
                resultType.GetInterfaces().Length == 0 &&
                constructors.Length == 1 &&
                parameters.Length == 1 &&
                parameters[0].ParameterType == outcomeType &&
                !parameters[0].IsOptional &&
                !parameters[0].HasDefaultValue &&
                properties.Length == 1 &&
                properties[0].Name == "Outcome" &&
                properties[0].PropertyType == outcomeType &&
                properties[0].GetGetMethod() != null &&
                properties[0].GetSetMethod(true) == null &&
                methods.Length == 1 &&
                methods[0] == properties[0].GetGetMethod() &&
                fields.Length == 0 &&
                events.Length == 0 &&
                resultType.GetNestedTypes(BindingFlags.Public).Length == 0;
            if (!matches)
            {
                failures.Add("GameOperationResult must expose only an immutable Outcome set by its constructor.");
            }
        }
    }
}
