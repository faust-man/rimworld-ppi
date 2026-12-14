using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;

namespace PersonaPsycastInfusion
{
    public sealed class MemorySocial : GameComponent
    {
        private List<SocialRecord> records = new List<SocialRecord>();
        private List<SocialRecord> progress = new List<SocialRecord>();
        public MemorySocial(Game game) {}

        public override void ExposeData()
        {
            Scribe_Collections.Look(ref records, "ppiSocialRecords", LookMode.Deep);
            Scribe_Collections.Look(ref progress, "ppiSocialProgress", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (records == null) records = new List<SocialRecord>();
                if (progress == null) progress = new List<SocialRecord>();
                records.RemoveAll(record => record.observer == null || record.other == null);
                progress.RemoveAll(record => record.observer == null);
            }
        }

        internal static void Apply(Pawn pawn, float weight) =>
            Current.Game.GetComponent<MemorySocial>().ApplyLoss(pawn, weight);

        private SocialRecord Record(Pawn pawn, Pawn other)
        {
            var record = records.Find(entry => entry.observer == pawn && entry.other == other);
            if (record != null) return record;
            record = new SocialRecord { observer = pawn, other = other };
            records.Add(record);
            return record;
        }

        private SocialRecord Meter(Pawn pawn)
        {
            var meter = progress.Find(entry => entry.observer == pawn);
            if (meter != null) return meter;
            meter = new SocialRecord { observer = pawn };
            progress.Add(meter);
            return meter;
        }

        internal int TakeMemoryEvents(Pawn pawn, float cost)
        {
            var meter = Meter(pawn);
            float step = InfusionRules.Positive(InfusionRules.Settings.memoryForgetStep, 5);
            double total = meter.memories + (double)cost;
            meter.memories = (float)(total % step);
            return (int)Math.Min(int.MaxValue, Math.Floor(total / step));
        }

        private void ApplyLoss(Pawn pawn, float weight)
        {
            if (ModsConfig.IdeologyActive && pawn.ideo?.Ideo != null && !Find.IdeoManager.classicMode)
            {
                float loss = 0.005f * weight;
                var alternatives = Find.IdeoManager.IdeosListForReading.Where(ideo => ideo != pawn.Ideo).ToList();
                if (loss >= pawn.ideo.Certainty && alternatives.Count != 0)
                    pawn.ideo.IdeoConversionAttempt(loss, alternatives.RandomElement(), applyCertaintyFactor: false);
                else if (loss < pawn.ideo.Certainty)
                    pawn.ideo.IdeoConversionAttempt(loss, pawn.Ideo, applyCertaintyFactor: false);
            }
            if (pawn.relations == null) return;
            var meter = Meter(pawn);
            meter.adjustment += weight;
            var known = pawn.relations.PotentiallyRelatedPawns.Where(other => !other.Dead
                && other.RaceProps.Humanlike && pawn.relations.OpinionOf(other) != 0).Distinct().ToList();
            while (meter.adjustment >= 10)
            {
                meter.adjustment -= 10;
                if (known.Count == 0) continue;
                var other = known.RandomElement();
                Record(pawn, other).adjustment -= pawn.relations.OpinionOf(other) * Rand.Range(0.10f, 0.30f);
            }
            if (!Rand.Chance(1 - (float)Math.Exp(-0.005 * weight))) return;
            var close = pawn.relations.PotentiallyRelatedPawns.Where(other => !other.Dead
                && !records.Any(entry => entry.observer == pawn && entry.other == other && entry.forgotten)
                && pawn.GetRelations(other).Any(IsClose)).ToList();
            if (close.Count == 0) return;
            Record(pawn, close.RandomElement()).forgotten = true;
        }

        private static bool IsClose(PawnRelationDef def) => def.familyByBloodRelation
            || def == PawnRelationDefOf.Lover || def == PawnRelationDefOf.Fiance || def == PawnRelationDefOf.Spouse;

        internal int Opinion(Pawn pawn, Pawn other, int opinion)
        {
            var record = records.Find(entry => entry.observer == pawn && entry.other == other);
            if (record == null) return opinion;
            float forgotten = record.forgotten
                ? pawn.GetRelations(other).Where(IsClose).Sum(def => def.opinionOffset) : 0;
            return Math.Max(-100, Math.Min(100, (int)Math.Round(opinion + record.adjustment - forgotten)));
        }

        public sealed class SocialRecord : IExposable
        {
            public Pawn observer;
            public Pawn other;
            public float adjustment;
            public bool forgotten;
            public float memories;

            public void ExposeData()
            {
                Scribe_References.Look(ref observer, "observer");
                Scribe_References.Look(ref other, "other");
                Scribe_Values.Look(ref adjustment, "adjustment");
                Scribe_Values.Look(ref forgotten, "forgotten");
                Scribe_Values.Look(ref memories, "memories");
            }
        }
    }

    [HarmonyPatch(typeof(Pawn_RelationsTracker), nameof(Pawn_RelationsTracker.OpinionOf))]
    internal static class OpinionPatch
    {
        private static void Postfix(Pawn ___pawn, Pawn other, ref int __result)
        {
            if (other != null && ___pawn != other && Current.Game?.GetComponent<MemorySocial>() is MemorySocial history)
                __result = history.Opinion(___pawn, other, __result);
        }
    }
}


