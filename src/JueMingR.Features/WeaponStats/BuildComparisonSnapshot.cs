using System;

namespace JueMingR.Features.WeaponStats
{
    public sealed class BuildComparisonSnapshot
    {
        public string WeaponName { get; set; }
        public WeaponDamageClass DamageClass { get; set; }
        public float EffectiveUseTimeTicks { get; set; }
        public float AttacksPerSecond { get; set; }
        public float TotalDamageMultiplier { get; set; }
        public float AverageSingleHitDamage { get; set; }
        public int CritChancePercent { get; set; }
        public float TheoreticalDps { get; set; }
        public int Defense { get; set; }
        public float EndurancePercent { get; set; }
        public int MaxLife { get; set; }
        public int EffectiveHp { get; set; }
        public int MaxMinions { get; set; }
        public float LifeRegenPerSecond { get; set; }

        public static BuildComparisonSnapshot FromViewModel(WeaponStatsViewModel model)
        {
            if (model == null) return null;

            float useTicks = model.AttackSpeed != null ? model.AttackSpeed.RoundedUseTimeFrames : 0f;
            float aps = model.AttackSpeed != null ? model.AttackSpeed.AttacksPerSecond : 0f;
            float mult = model.Damage != null ? model.Damage.TotalDamageMultiplier : 1f;
            float avgHit = 0f;
            int crit = 0;
            int defense = 0;
            float endurance = 0f;
            int maxLife = 100;
            int ehp = 100;
            float regen = 0f;

            if (model.Damage != null)
            {
                avgHit = model.Damage.FinalDamage > 0
                    ? model.Damage.FinalDamage
                    : (model.Damage.MinDamage + model.Damage.MaxDamage) * 0.5f;
                crit = Math.Max(0, Math.Min(100, model.Damage.CritChancePercent));
                defense = model.Damage.PlayerDefense;
                endurance = model.Damage.PlayerEndurancePercent;
                maxLife = Math.Max(1, model.Damage.PlayerMaxLife);
                ehp = model.Damage.CurrentEhp > 0
                    ? model.Damage.CurrentEhp
                    : (int)Math.Round(maxLife / Math.Max(0.15f, 1f - endurance / 100f));
                regen = model.Damage.PlayerLifeRegenPerSecond;
            }

            float dps = (model.HasWeapon && aps > 0f)
                ? avgHit * aps * (1f + crit / 100f)
                : 0f;

            int minions = model.Summon != null ? model.Summon.MaxMinions : 0;

            return new BuildComparisonSnapshot
            {
                WeaponName = model.WeaponHeaderText ?? "空手",
                DamageClass = model.DamageClass,
                EffectiveUseTimeTicks = useTicks,
                AttacksPerSecond = aps,
                TotalDamageMultiplier = mult,
                AverageSingleHitDamage = avgHit,
                CritChancePercent = crit,
                TheoreticalDps = dps,
                Defense = defense,
                EndurancePercent = endurance,
                MaxLife = maxLife,
                EffectiveHp = ehp,
                MaxMinions = minions,
                LifeRegenPerSecond = regen
            };
        }
    }

    public sealed class BuildComparisonDelta
    {
        public float DpsDeltaPercent { get; set; }
        public int UseTimeTicksDelta { get; set; }
        public int CritDeltaPercent { get; set; }
        public int DefenseDelta { get; set; }
        public float EnduranceDeltaPercent { get; set; }
        public float EhpDeltaPercent { get; set; }
        public int MaxMinionsDelta { get; set; }
        public int BaselineUseTimeTicks { get; set; }
        public int CurrentUseTimeTicks { get; set; }

        public static BuildComparisonDelta Compare(BuildComparisonSnapshot baseline, BuildComparisonSnapshot current)
        {
            if (baseline == null || current == null) return null;

            float dpsPct = baseline.TheoreticalDps > 0.01f
                ? (current.TheoreticalDps - baseline.TheoreticalDps) / baseline.TheoreticalDps * 100f
                : 0f;

            int baseTicks = (int)Math.Round(baseline.EffectiveUseTimeTicks);
            int curTicks = (int)Math.Round(current.EffectiveUseTimeTicks);

            float ehpPct = baseline.EffectiveHp > 0
                ? (float)(current.EffectiveHp - baseline.EffectiveHp) / baseline.EffectiveHp * 100f
                : 0f;

            return new BuildComparisonDelta
            {
                DpsDeltaPercent = dpsPct,
                UseTimeTicksDelta = curTicks - baseTicks,
                CritDeltaPercent = current.CritChancePercent - baseline.CritChancePercent,
                DefenseDelta = current.Defense - baseline.Defense,
                EnduranceDeltaPercent = current.EndurancePercent - baseline.EndurancePercent,
                EhpDeltaPercent = ehpPct,
                MaxMinionsDelta = current.MaxMinions - baseline.MaxMinions,
                BaselineUseTimeTicks = baseTicks,
                CurrentUseTimeTicks = curTicks
            };
        }
    }
}
