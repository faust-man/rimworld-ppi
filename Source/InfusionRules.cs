using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace PersonaPsycastInfusion
{
    public enum PowerMode { Time, Focus, Memory, Extension }
    public enum InfusionSource { Neuroformer, Eltex }

    public sealed class InfusionSettings : Def
    {
        public int levelCap = 7;
        public bool allowRanged;
        public bool allowNpcCasting = true;
        public int noQualityFallback = 2;
        public int[] qualityLevelCaps = { 1, 2, 3, 4, 5, int.MaxValue, int.MaxValue };
        public float[] focusCapacity = { 40, 60, 80, 100, 125, 200, 200 };
        public float[] casterSensitivity = { 0.4f, 0.6f, 0.8f, 1, 1.25f, 2, 2 };
        public float[] virtualHeatCapacity = { 40, 60, 80, 100, 125, 200, 200 };
        public float[] synchronizationLimit = { 20, 30, 45, 60, 75, 100, 100 };
        public string eltexDef = "Eltex";
        public float minimumFocusPrice = 5;
        public float storageTimeRate = 0.25f;
        public int cooldownBaseSeconds = 5;
        public int cooldownPerLevelSeconds = 5;
        public int cooldownMaxSeconds = 300;
        public float memoryBasePrice = 5;
        public float memoryPerLevelPrice = 2.5f;
        public float memoryPriceMax = 395;
        public float memoryCurve = 2;
        public float memoryForgetStep = 5;
        public float memoryJoyLossPerWeight = 0.25f;
        public int memoryRecoveryDelayHours = 24;
        public float memoryRecoveryDaily = 5;
        public float memoryRecoveryDoublingInterval = 80;
        public float memorySleepRecoveryFactor = 1.5f;
        public float memoryMeditationRecoveryFactor = 2;
        public int workTicks = 6000;
        public int minimumCrafting = 8;
        public int minimumPsylink = 1;
        public float qualificationMultiplier = 1;
        public float marketFactor = 100;
        public float marketExponent = 1.5f;
        public int focusRechargeHours = 24;
        public int focusLockHours = 3;
        public int focusTransferHours = 1;
        public float focusSicknessRecoveryHours = 72;
        public int focusRiskStart = 90;
        public float focusRiskPerPoint = 0.1f;
        public int focusComaMinimumHours = 8;
        public int focusComaHoursPerQuality = 4;
        public float originalComaMultiplier = 2;
    }

    public sealed class PsycastInfusionExtension : DefModExtension
    {
        public bool disabled;
        public bool reviewed;
        public bool allowNpcUse;
        public int effectiveLevel;
        public bool ignoreLevelCap;
        public int eltexPrice;
        public float focusPrice = -1;
        public int masterLevel;
    }

    public sealed class WeaponInfusionExtension : DefModExtension
    {
        public bool convertible;
        public bool disabled;
        public bool compatibleExternalCast;
    }

    internal static class InfusionRules
    {
        internal const int Hour = 2500;
        internal const int Day = 60000;

        private static readonly HashSet<string> ReviewedRoyaltyNpc = new HashSet<string>
        {
            "Stun", "Burden", "Berserk"
        };

        internal static bool AllowsNpc(AbilityDef def) => def.aiCanUse
            || def.GetModExtension<PsycastInfusionExtension>()?.allowNpcUse == true
            || (def.modContentPack?.PackageId == "ludeon.rimworld.royalty" && ReviewedRoyaltyNpc.Contains(def.defName));

        private static readonly InfusionSettings Defaults = new InfusionSettings();
        internal static InfusionSettings Settings =>
            DefDatabase<InfusionSettings>.GetNamedSilentFail("PPI_Defaults") ?? Defaults;

        internal static int Quality(Thing weapon) => Math.Max(0, Math.Min((int)QualityCategory.Masterwork,
            weapon.TryGetQuality(out var quality) ? (int)quality : Settings.noQualityFallback));

        internal static int OriginalLevel(Def def) => def is AbilityDef royalty
            ? Math.Max(1, royalty.level) : Math.Max(1, VpeCatalog.Level(def));

        internal static int EffectiveLevel(Def def)
        {
            var extension = def.GetModExtension<PsycastInfusionExtension>();
            return extension?.effectiveLevel > 0 ? extension.effectiveLevel : OriginalLevel(def);
        }

        internal static int CalculationLevel(Def def) =>
            def.GetModExtension<PsycastInfusionExtension>()?.ignoreLevelCap == true
                ? EffectiveLevel(def) : Math.Min(EffectiveLevel(def), Math.Max(1, Settings.levelCap));

        internal static bool Supports(Def def)
        {
            if (def == null) return false;
            return !PpiMod.IsBlocked(def) && HasCastAdapter(def);
        }

        internal static bool HasCastAdapter(Def def)
        {
            if (!(def is AbilityDef royalty))
                return def != null && VpeCatalog.Adapter?.Supports(def) == true;
            if (!royalty.IsPsycast || royalty.abilityClass != typeof(Psycast) || royalty.targetWorldCell
                || royalty.verbProperties?.verbClass != typeof(Verb_CastPsycast))
                return false;
            if (royalty.defName == "Neuroquake")
                return OriginalComa.IsReviewed(royalty);
            return true;
        }

        internal static bool Eligible(Thing weapon)
        {
            var comps = weapon as ThingWithComps;
            if (comps == null || weapon.Destroyed || !weapon.def.IsWeapon)
                return false;
            if (!weapon.def.IsMeleeWeapon && !Settings.allowRanged && !IsReviewedRangedWeapon(weapon.def.defName))
                return false;

            var policy = weapon.def.GetModExtension<WeaponInfusionExtension>();
            if (policy?.disabled == true) return false;
            bool convertible = PpiMod.AllowsOrdinaryWeapon(weapon.def.defName)
                || comps.GetComp<CompBladelinkWeapon>() != null || policy?.convertible == true;
            bool approved = policy?.compatibleExternalCast == true;
            if (!PpiApi.ResolveWeaponCompatibility(comps, ref convertible, approved) || !convertible)
                return false;
            return approved || !comps.AllComps.Any(c =>
                c.GetType().Namespace == "GiveThingsPsycasts"
                || c is PsycastFramework.IItemPsycastHost && !(c is InfusionComp));
        }

        private static bool IsReviewedRangedWeapon(string defName) =>
            defName == "CAT_MonoWhipClaw" || defName == "CAT_MonoWhipClawBladelink"
            || defName == "CAT_MonoChargeLance" || defName == "CAT_MonoChargeLanceBladelink"
            || defName == "CAT_Fletcher_Crossbow" || defName == "CAT_PlasmaSaw" || defName == "CAT_PlasmaSawBladelink"
            || defName == "CAT_ZeusTome" || defName == "CAT_ZeusTomeBladelink"
            || defName == "CAT_ToxGauntlet" || defName == "CAT_ToxGauntletBladelink";

        internal static bool AllowedQuality(Thing weapon, Def ability) =>
            EffectiveLevel(ability) <= MaximumWeaponLevel(weapon);

        internal static int MaximumWeaponLevel(Thing weapon) =>
            IntAt(Settings.qualityLevelCaps, Defaults.qualityLevelCaps, Quality(weapon));

        internal static bool CanSelectMaster(Pawn pawn) =>
            pawn?.skills != null && !pawn.Dead && !pawn.Downed
            && (pawn.GetPsylinkLevel() > 0 || VpeCatalog.Adapter?.MasterLevel(pawn) > 0);

        internal static string MasterIssue(Pawn master, Def ability, InfusionSource source)
        {
            if (master?.skills == null || master.Dead || master.Downed
                || source == InfusionSource.Eltex && !CanSelectMaster(master))
                return "PPI_MasterUnavailable".Translate();
            var crafting = master.skills.GetSkill(SkillDefOf.Crafting);
            if (crafting.TotallyDisabled) return "PPI_MasterCraftingDisabled".Translate();
            int minimumCrafting = Math.Max(0, Settings.minimumCrafting);
            if (crafting.Level < minimumCrafting)
                return "PPI_MasterCrafting".Translate(minimumCrafting, crafting.Level);
            if (source == InfusionSource.Neuroformer) return null;
            int required = ability.GetModExtension<PsycastInfusionExtension>()?.masterLevel ?? 0;
            int minimum = Math.Max(1, Settings.minimumPsylink);
            if (required <= 0)
                required = (int)Math.Min(int.MaxValue,
                    Math.Ceiling(EffectiveLevel(ability) * (double)Positive(Settings.qualificationMultiplier, 1)));
            required = Math.Max(minimum, required);
            var royalty = ability as AbilityDef;
            int level = royalty != null ? master.GetPsylinkLevel() : VpeCatalog.Adapter?.MasterLevel(master) ?? 0;
            if (level < required) return "PPI_MasterLevel".Translate(required, level);
            if (source == InfusionSource.Eltex && (royalty != null
                ? master.abilities?.GetAbility(royalty) == null
                : VpeCatalog.Adapter?.Knows(master, ability) != true))
                return "PPI_MasterDoesNotKnow".Translate();
            return null;
        }

        internal static ThingDef Resource(InfusionSource source)
        {
            if (source == InfusionSource.Neuroformer)
                return DefDatabase<ThingDef>.GetNamedSilentFail("PsychicAmplifier");

            var requested = Settings.eltexDef ?? "Eltex";
            var resource = DefDatabase<ThingDef>.GetNamedSilentFail(requested);
            if (resource == null && requested == "Eltex")
                resource = DefDatabase<ThingDef>.GetNamedSilentFail("VPE_Eltex");
            return resource?.category == ThingCategory.Item && !resource.IsWeapon && !resource.IsApparel
                ? resource : null;
        }

        internal static int Price(InfusionSource source, Def ability)
        {
            if (source == InfusionSource.Neuroformer) return 1;
            return EffectiveLevel(ability);
        }

        internal static float FocusLimit(int quality) => FloatAt(Settings.focusCapacity, Defaults.focusCapacity, quality);
        internal static float CasterSensitivity(int quality) => FloatAt(Settings.casterSensitivity, Defaults.casterSensitivity, quality);
        internal static float VirtualHeatCapacity(int quality) => FloatAt(Settings.virtualHeatCapacity, Defaults.virtualHeatCapacity, quality);
        internal static float MinimumFocusPrice
        {
            get
            {
                var price = Settings.minimumFocusPrice;
                return price > 0 && !float.IsInfinity(price) ? price : Defaults.minimumFocusPrice;
            }
        }
        internal static float BondLimit(int quality) => Math.Min(100, FloatAt(Settings.synchronizationLimit, Defaults.synchronizationLimit, quality));
        internal static int Charges(int level) => Math.Max(1, 4 - level);

        internal static float BaseFocusPrice(Def ability)
        {
            float price = ability.GetModExtension<PsycastInfusionExtension>()?.focusPrice ?? -1f;
            if (price < 0)
                price = (ability is AbilityDef royalty ? royalty.PsyfocusCost
                    : VpeCatalog.Adapter?.FocusCost(null, ability) ?? float.NaN) * 100;
            return float.IsNaN(price) || float.IsInfinity(price) ? MinimumFocusPrice : Math.Max(MinimumFocusPrice, price);
        }

        internal static double RechargeTicks(Def ability, int quality)
        {
            double price = BaseFocusPrice(ability);
            float heat = ability is AbilityDef royalty ? royalty.EntropyGain
                : VpeCatalog.Adapter?.BaseEntropyGain(ability) ?? 0;
            double qualityFactor = 1 + 0.2 * Math.Max(0, quality - (int)QualityCategory.Normal);
            double timeHours = price / (1.5 * qualityFactor) + NonNegative(heat, 0) / 5d;
            double focusLock = Math.Max(Math.Max(0, Settings.focusLockHours),
                Cooldown(CalculationLevel(ability)) / (double)Hour);
            double focusHours = focusLock + price * Math.Max(1, Settings.focusRechargeHours) / FocusLimit(quality);
            return Math.Max(timeHours, 1.2 * focusHours) * Hour;
        }

        internal static int Cooldown(int level)
        {
            long seconds = Math.Max(0, Settings.cooldownBaseSeconds)
                + (long)Math.Max(0, Settings.cooldownPerLevelSeconds) * level;
            seconds = Math.Min(Math.Max(0, Settings.cooldownMaxSeconds), seconds);
            return (int)Math.Min(int.MaxValue, seconds * 60);
        }

        internal static float Erosion(int level) =>
            (float)Math.Min(Positive(Settings.memoryPriceMax, 395),
                Positive(Settings.memoryBasePrice, 5) + NonNegative(Settings.memoryPerLevelPrice, 2.5f) * level * (level - 1d));

        internal static float NonNegative(float value, float fallback) =>
            value >= 0 && !float.IsInfinity(value) ? value : fallback;

        internal static float Positive(float value, float fallback) =>
            value > 0 && !float.IsInfinity(value) ? value : fallback;
        internal static int UntilHours(int now, int hours) =>
            (int)Math.Min(int.MaxValue, (long)now + (long)Math.Max(0, hours) * Hour);
        internal static int AddTicks(int now, int ticks) => (int)Math.Min(int.MaxValue, (long)now + ticks);

        private static int IntAt(int[] values, int[] fallback, int index) =>
            values?.Length > index && values[index] > 0 ? values[index] : fallback[index];
        private static float FloatAt(float[] values, float[] fallback, int index) =>
            values?.Length > index && values[index] > 0 && !float.IsInfinity(values[index]) ? values[index] : fallback[index];
    }
}



