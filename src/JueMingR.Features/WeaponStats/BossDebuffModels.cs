using System.Collections.Generic;

namespace JueMingR.Features.WeaponStats
{
    public enum BossDebuffMultiPartMode
    {
        FocusedPart = 0,
        AllParts = 1
    }

    public enum BossDebuffCategory
    {
        DefenseShred = 0,
        DamageOverTime = 1,
        WhipTag = 2
    }

    public sealed class BossDebuffDefinition
    {
        public readonly int BuffId;
        public readonly string ShortName;
        public readonly string EffectTag;
        public readonly BossDebuffCategory Category;
        public readonly float DefaultDurationSeconds;
        public readonly int Priority;
        public readonly bool IsPrimaryOffhandTarget;

        public BossDebuffDefinition(
            int buffId,
            string shortName,
            string effectTag,
            BossDebuffCategory category,
            float defaultDurationSeconds,
            int priority,
            bool isPrimaryOffhandTarget)
        {
            BuffId = buffId;
            ShortName = shortName ?? string.Empty;
            EffectTag = effectTag ?? string.Empty;
            Category = category;
            DefaultDurationSeconds = defaultDurationSeconds > 0.1f ? defaultDurationSeconds : 4f;
            Priority = priority;
            IsPrimaryOffhandTarget = isPrimaryOffhandTarget;
        }
    }

    public sealed class OffhandWeaponRule
    {
        public readonly int ItemId;
        public readonly string DisplayName;
        public readonly int PrimaryBuffId;
        public readonly int Priority;

        public OffhandWeaponRule(int itemId, string displayName, int primaryBuffId, int priority)
        {
            ItemId = itemId;
            DisplayName = displayName ?? string.Empty;
            PrimaryBuffId = primaryBuffId;
            Priority = priority;
        }
    }

    public sealed class OffhandRefreshCandidate
    {
        public int BuffId;
        public string BuffName = string.Empty;
        public int HotbarSlot = -1;
        public int WeaponItemId;
        public string WeaponName = string.Empty;
        public string SourceKind = string.Empty;
        public int RemainingTicks;
        public int Priority;
        public bool NeedsRefresh;
        public bool IsImmune;
    }

    public sealed class BossDebuffEntry
    {
        public int BuffId;
        public string ShortName;
        public string EffectTag;
        public BossDebuffCategory Category;
        public int RemainingTicks;
        public int MaxObservedTicks;
        public bool IsMissingWarning;
        public bool IsLowWarning;
        public bool IsPrimaryTarget;
        public bool IsImmune;
        public bool IsEstimated;
        public int Priority;

        public float RemainingSeconds
        {
            get { return RemainingTicks <= 0 ? 0f : RemainingTicks / 60f; }
        }

        public float FillRatio
        {
            get
            {
                if (IsMissingWarning || IsImmune || RemainingTicks <= 0) return 0f;
                int denom = MaxObservedTicks > RemainingTicks ? MaxObservedTicks : RemainingTicks;
                if (denom <= 0) return 0f;
                float ratio = (float)RemainingTicks / denom;
                return ratio < 0f ? 0f : (ratio > 1f ? 1f : ratio);
            }
        }
    }

    public sealed class BossDebuffViewModel
    {
        public bool HasTarget;
        public int TargetNpcIndex = -1;
        public string TargetName = string.Empty;
        public bool IsBoss;
        public int TargetLife;
        public int TargetLifeMax;
        public int OffhandSlot = -1;
        public string OffhandWeaponName = string.Empty;
        public int PrimaryTargetBuffId;
        public string PrimaryTargetName = string.Empty;
        public bool PrimaryTargetImmune;
        public bool NeedsRefresh;
        public bool AutoRefreshEnabled;
        public int ThresholdSeconds = 2;
        public bool IsMultiplayerEstimated;
        public string TriggerStatusText = string.Empty;
        public readonly List<BossDebuffEntry> Entries = new List<BossDebuffEntry>(16);
        public readonly List<OffhandRefreshCandidate> Candidates = new List<OffhandRefreshCandidate>(4);
    }
}
