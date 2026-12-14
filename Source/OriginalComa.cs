using System;
using System.Linq;
using PsycastFramework;
using RimWorld;
using Verse;

namespace PersonaPsycastInfusion
{
    internal static class OriginalComa
    {
        internal static bool IsReviewed(AbilityDef def)
        {
            if (def?.defName != "Neuroquake") return false;
            return def.comps.OfType<CompProperties_AbilityGiveHediff>().Count(IsCasterOnly) == 1;
        }

        private static bool IsCasterOnly(CompProperties_AbilityGiveHediff effect) =>
            effect.compClass == typeof(CompAbilityEffect_GiveHediff)
            && effect.hediffDef == FocusSickness.ComaDef && effect.onlyApplyToSelf && !effect.ignoreSelf;

        internal static bool SkipEffect(ItemPsycast cast, CompAbilityEffect effect) =>
            IsReviewed(cast.def) && effect is CompAbilityEffect_GiveHediff hediff && IsCasterOnly(hediff.Props);

        internal static bool TryGetDelay(ItemPsycast cast, out int ticks)
        {
            ticks = 0;
            if (cast?.def.defName != "Neuroquake") return true;
            var coma = cast.EffectComps.OfType<CompAbilityEffect_GiveHediff>()
                .FirstOrDefault(effect => IsCasterOnly(effect.Props));
            if (coma == null) return false;
            return TryScale(coma.GetDurationSeconds(cast.pawn) * 60d, out ticks);
        }

        internal static bool RequiresDelay(Def def) => IsReviewed(def as AbilityDef)
            || VpeCatalog.Adapter?.HasOriginalComa(def) == true;

        internal static bool TryScale(double duration, out int ticks)
        {
            ticks = 0;
            if (!(duration > 0) || double.IsInfinity(duration)) return false;
            var multiplier = InfusionRules.Settings.originalComaMultiplier;
            if (!(multiplier >= 0) || float.IsInfinity(multiplier)) multiplier = 2;
            ticks = (int)Math.Min(int.MaxValue, Math.Ceiling(duration * multiplier));
            return true;
        }
    }
}
