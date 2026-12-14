using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;

namespace PersonaPsycastInfusion
{
    internal static class InfusionHealth
    {
        internal static T Find<T>(Pawn pawn, string name) where T : Hediff =>
            pawn?.health?.hediffSet.GetFirstHediffOfDef(DefDatabase<HediffDef>.GetNamed(name)) as T;

        internal static T Add<T>(Pawn pawn, string name, BodyPartRecord part = null) where T : Hediff
        {
            var hediff = (T)HediffMaker.MakeHediff(DefDatabase<HediffDef>.GetNamed(name), pawn, part);
            pawn.health.AddHediff(hediff);
            return hediff;
        }
    }

    public sealed class FocusSickness : HediffWithComps
    {
        private const string Name = "PPI_FocusSickness";
        private readonly HediffStage effects = new HediffStage
        {
            capMods = new List<PawnCapacityModifier> { new PawnCapacityModifier() }
        };

        internal static HediffDef ComaDef => DefDatabase<HediffDef>.GetNamed("PsychicComa");
        internal static float Get(Pawn pawn) => InfusionHealth.Find<FocusSickness>(pawn, Name)?.Severity ?? 0;
        public override string SeverityLabel => Severity.ToString("0.#") + " / 100";

        public override HediffStage CurStage
        {
            get
            {
                effects.capMods[0].capacity = PawnCapacityDefOf.Consciousness;
                effects.capMods[0].offset = -0.005f * Severity;
                return effects;
            }
        }

        public override void PostTickInterval(int delta)
        {
            base.PostTickInterval(delta);
            float hours = InfusionRules.Positive(InfusionRules.Settings.focusSicknessRecoveryHours, 72);
            Severity = Math.Max(0, Severity - 100f * delta / (hours * InfusionRules.Hour));
        }

        internal static void RestoreFromPsyfocus(Pawn pawn, float gain)
        {
            if (gain <= 0) return;
            var sickness = InfusionHealth.Find<FocusSickness>(pawn, Name);
            if (sickness != null) sickness.Severity = Math.Max(0, sickness.Severity - gain * 100);
        }

        internal static float Donate(Pawn pawn, float offered, InfusionComp weapon)
        {
            if (offered <= 0 || pawn.health.hediffSet.HasHediff(ComaDef)) return 0;
            if (pawn.GetPsylinkLevel() > 0 && pawn.psychicEntropy != null)
            {
                var entropy = pawn.psychicEntropy;
                var before = entropy.CurrentPsyfocus;
                if (before <= 0) return 0;
                entropy.OffsetPsyfocusDirectly(-Math.Min(before, offered / 100));
                if (entropy.CurrentPsyfocus <= 0) EnterComa(pawn, weapon);
                return (before - entropy.CurrentPsyfocus) * 100;
            }

            var sickness = InfusionHealth.Find<FocusSickness>(pawn, Name);
            float old = sickness?.Severity ?? 0;
            if (old >= 100) return 0;
            float paid = Math.Min(100 - old, offered);
            float next = old + paid;
            bool coma = false;
            int riskStart = Math.Max(0, Math.Min(99, InfusionRules.Settings.focusRiskStart));
            float riskPerPoint = InfusionRules.NonNegative(InfusionRules.Settings.focusRiskPerPoint, 0.1f);
            for (int threshold = Math.Max(riskStart + 1, (int)old + 1); threshold <= next; threshold++)
            {
                if (threshold < 100 && !Rand.Chance(Math.Min(1, (threshold - riskStart) * riskPerPoint))) continue;
                paid = threshold - old;
                next = 100;
                coma = true;
                break;
            }
            if (!coma && Synchronization.OwnSensitivity(pawn) - paid / 100f < 0)
                coma = true;
            if (sickness == null) sickness = InfusionHealth.Add<FocusSickness>(pawn, Name);
            sickness.Severity = next;
            if (coma) EnterComa(pawn, weapon);
            return paid;
        }

        private static void EnterComa(Pawn pawn, InfusionComp weapon)
        {
            int minimum = Math.Max(1, InfusionRules.Settings.focusComaMinimumHours);
            int spread = Math.Max(0, InfusionRules.Settings.focusComaHoursPerQuality);
            int low = InfusionRules.UntilHours(0, minimum);
            long high = (long)low + (long)InfusionRules.Hour * spread * weapon.Quality;
            int length = low == int.MaxValue ? low : Rand.RangeInclusive(low, (int)Math.Min(int.MaxValue - 1, high));
            var hediff = HediffMaker.MakeHediff(ComaDef, pawn, pawn.health.hediffSet.GetBrain());
            pawn.health.AddHediff(hediff);
            var timer = hediff.TryGetComp<HediffComp_Disappears>();
            if (timer != null) timer.ticksToDisappear = length;
            weapon.BlockForComa(pawn, length);
        }
    }

    public sealed class MemoryErosion : HediffWithComps
    {
        private const string Name = "PPI_MemoryErosion";
        private int lastCast;
        private float memoryRemainder;

        internal static float Get(Pawn pawn) => InfusionHealth.Find<MemoryErosion>(pawn, Name)?.Severity ?? 0;
        internal static float Critical(float erosion) => Math.Max(0, Math.Min(1, (400f - erosion) / 100));
        public override string SeverityLabel => Severity.ToString("0.#") + " / 400";
        public override string TipStringExtra
        {
            get
            {
                var lines = new List<string>
                {
                    "PPI_ErosionMood".Translate(MoodPenalty(Severity).ToString("0.#")),
                    "PPI_ErosionMemories".Translate()
                };
                if (Severity > 80) lines.Add("PPI_ErosionSocial".Translate());
                if (Severity > 200) lines.Add("PPI_ErosionExperience".Translate());
                if (Severity > 300)
                    lines.Add("PPI_ErosionCritical".Translate(Critical(Severity).ToStringPercent()));
                string effects = "PPI_ActiveEffects".Translate() + "\n" + string.Join("\n", lines);
                string inherited = base.TipStringExtra;
                return inherited.NullOrEmpty() ? effects : inherited.TrimEndNewlines() + "\n\n" + effects;
            }
        }

        internal static float MoodPenalty(float erosion) => erosion <= 80
            ? -10 * UnitCurve(erosion / 80) : -Math.Min(30, 10 + 0.25f * (erosion - 80));

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref lastCast, "lastCast");
            Scribe_Values.Look(ref memoryRemainder, "memoryRemainder");
        }

        public override void PostTickInterval(int delta)
        {
            base.PostTickInterval(delta);
            int afterDelay = Find.TickManager.TicksGame - InfusionRules.UntilHours(lastCast, InfusionRules.Settings.memoryRecoveryDelayHours);
            if (afterDelay <= 0) return;
            float multiplier = 1;
            if (pawn.CurJobDef == JobDefOf.Meditate)
                multiplier = InfusionRules.NonNegative(InfusionRules.Settings.memoryMeditationRecoveryFactor, 2);
            else if (!pawn.Awake())
                multiplier = InfusionRules.NonNegative(InfusionRules.Settings.memorySleepRecoveryFactor, 1.5f);
            float daily = InfusionRules.NonNegative(InfusionRules.Settings.memoryRecoveryDaily, 5);
            float doubling = InfusionRules.Positive(InfusionRules.Settings.memoryRecoveryDoublingInterval, 80);
            if (daily == 0 || multiplier == 0) return;
            double Rate(float e) => daily * Math.Pow(2, Math.Min(30, e / doubling)) * Critical(e) * multiplier;
            int remaining = Math.Min(delta, afterDelay);
            float severity = Severity;
            while (remaining > 0 && severity > 0)
            {
                int step = Math.Min(remaining, InfusionRules.Hour);
                float dt = step / (float)InfusionRules.Day;
                double initial = Rate(severity);
                float midpoint = (float)Math.Max(0, severity - initial * dt / 2);
                severity = (float)Math.Max(0, severity - Rate(midpoint) * dt);
                remaining -= step;
            }
            Severity = severity;
        }

        internal static void Pay(Pawn pawn, float cost)
        {
            if (pawn.Destroyed) return;
            float previous = Get(pawn);
            float next = previous + cost;
            if (next >= 400)
            {
                Annihilate(pawn);
                return;
            }
            if (pawn.Dead) return;
            var erosion = InfusionHealth.Find<MemoryErosion>(pawn, Name)
                ?? InfusionHealth.Add<MemoryErosion>(pawn, Name, pawn.health.hediffSet.GetBrain());
            erosion.Severity = next;
            erosion.lastCast = Find.TickManager.TicksGame;
            erosion.Forget(cost);
            if (pawn.needs?.joy != null)
            {
                float joy = InfusionRules.NonNegative(InfusionRules.Settings.memoryJoyLossPerWeight, 0.25f);
                pawn.needs.joy.CurLevel = Math.Max(0, pawn.needs.joy.CurLevel
                    - joy / 100 * Weight(previous, next, 0, 80));
            }
            float social = Weight(previous, next, 80, 200);
            if (social > 0) MemorySocial.Apply(pawn, social);
            float knowledge = Weight(previous, next, 200, 300);
            if (knowledge > 0) LoseExperience(pawn, knowledge * Rand.Range(100f, 300f));
        }

        internal static float Weight(float from, float to, float start, float end)
        {
            double curve = Curve;
            double Integral(double erosion)
            {
                double width = end - start;
                double x = Math.Max(0, Math.Min(1, (erosion - start) / width));
                double inside = curve < 0.0001 ? width * x * x / 2
                    : width * ((Math.Exp(curve * x) - 1) / curve - x) / (Math.Exp(curve) - 1);
                double excess = Math.Max(0, erosion - end);
                return inside + excess + excess * excess / (2 * width);
            }
            return (float)(Integral(to) - Integral(from));
        }

        private static double Curve => Math.Min(30, InfusionRules.NonNegative(InfusionRules.Settings.memoryCurve, 2));
        internal static float UnitCurve(float x)
        {
            double curve = Curve;
            return curve < 0.0001 ? x : (float)((Math.Exp(curve * x) - 1) / (Math.Exp(curve) - 1));
        }

        private void Forget(float cost)
        {
            int count = Current.Game.GetComponent<MemorySocial>().TakeMemoryEvents(pawn, cost + memoryRemainder);
            memoryRemainder = 0;
            var handler = pawn.needs?.mood?.thoughts.memories;
            if (handler == null) return;
            for (int i = 0; i < count; i++)
            {
                var candidates = handler.Memories.Where(memory => memory.def.durationDays > 0
                    && memory.def.IsMemory && !memory.def.IsSocial && memory.GetType() == typeof(Thought_Memory)).ToList();
                if (candidates.Count == 0) return;
                handler.RemoveMemory(candidates.RandomElement());
            }
        }

        private static void LoseExperience(Pawn pawn, float budget)
        {
            if (pawn.skills == null) return;
            var candidates = pawn.skills.skills.Where(skill => !skill.TotallyDisabled
                && (skill.levelInt > 0 || skill.xpSinceLastLevel > 0)).ToList();
            while (budget > 0 && candidates.Count > 0)
            {
                var skill = candidates.RandomElement();
                float total = Math.Max(0, skill.XpTotalEarned + skill.xpSinceLastLevel);
                float loss = Math.Min(total, budget);
                float remaining = total - loss;
                int level = 0;
                for (; level < 20; level++)
                {
                    float needed = SkillRecord.XpRequiredToLevelUpFrom(level);
                    if (remaining < needed) break;
                    remaining -= needed;
                }
                skill.levelInt = level;
                skill.xpSinceLastLevel = remaining;
                budget -= loss;
                if (total <= loss) candidates.Remove(skill);
            }
        }

        private static void Annihilate(Pawn pawn)
        {
            var map = pawn.MapHeld;
            var cell = pawn.PositionHeld;
            pawn.equipment?.DestroyAllEquipment();
            pawn.apparel?.DestroyAll();
            pawn.inventory?.innerContainer.ClearAndDestroyContents();
            if (!pawn.Dead) pawn.Kill(null);
            if (pawn.Corpse is Corpse corpse && !corpse.Destroyed) corpse.Destroy();
            if (!pawn.Destroyed) pawn.Destroy();
            if (map != null && cell.InBounds(map))
            {
                FilthMaker.TryMakeFilth(cell, map, ThingDefOf.Filth_Ash);
                FleckMaker.ThrowDustPuff(cell.ToVector3Shifted(), map, 1.5f);
            }
        }
    }

    public sealed class Thought_MemoryErosion : Thought_Situational
    {
        public override float MoodOffset()
        {
            float erosion = MemoryErosion.Get(pawn);
            return MemoryErosion.MoodPenalty(erosion);
        }
    }

    public sealed class ThoughtWorker_MemoryErosion : ThoughtWorker
    {
        protected override ThoughtState CurrentStateInternal(Pawn pawn) => MemoryErosion.Get(pawn) > 0;
    }

    [HarmonyPatch(typeof(SkillRecord), nameof(SkillRecord.Learn))]
    internal static class LearningPatch
    {
        private static void Prefix(SkillRecord __instance, ref float xp)
        {
            if (xp > 0) xp *= MemoryErosion.Critical(MemoryErosion.Get(__instance.Pawn));
        }
    }

    [HarmonyPatch(typeof(Need_Joy), nameof(Need_Joy.GainJoy))]
    internal static class JoyPatch
    {
        private static void Prefix(Pawn ___pawn, ref float amount)
        {
            if (amount > 0) amount *= MemoryErosion.Critical(MemoryErosion.Get(___pawn));
        }
    }

    [HarmonyPatch]
    internal static class FocusRecoveryPatch
    {
        private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(Pawn_PsychicEntropyTracker), nameof(Pawn_PsychicEntropyTracker.OffsetPsyfocusDirectly));
            yield return AccessTools.Method(typeof(Pawn_PsychicEntropyTracker), nameof(Pawn_PsychicEntropyTracker.GainPsyfocus_NewTemp));
        }

        private static void Prefix(Pawn_PsychicEntropyTracker __instance, out float __state) =>
            __state = Math.Max(0, __instance.CurrentPsyfocus);

        private static void Postfix(Pawn_PsychicEntropyTracker __instance, float __state) =>
            FocusSickness.RestoreFromPsyfocus(__instance.Pawn, __instance.CurrentPsyfocus - __state);
    }
}
