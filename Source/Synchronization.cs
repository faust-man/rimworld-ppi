using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;

namespace PersonaPsycastInfusion
{
    public sealed class Synchronization : HediffWithComps
    {
        private const string Name = "PPI_PsySynchronization";
        internal static bool CombatExtendedActive => ModsConfig.IsActive("ceteam.combatextended");
        private ThingWithComps weapon;
        private int lastMaintained;
        private int lastBirthdayTick = -1;
        private bool evaluatingProfile;
        private InfusionComp Infusion => weapon?.GetComp<InfusionComp>();
        public override string SeverityLabel => Severity.ToString("0") + "%";

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref weapon, "weapon");
            Scribe_Values.Look(ref lastMaintained, "lastMaintained");
            Scribe_Values.Look(ref lastBirthdayTick, "lastBirthdayTick", -1);
        }

        public override string LabelInBrackets
        {
            get
            {
                if (Infusion == null) return base.LabelInBrackets;
                string degree = Severity > 100 && Perfect ? "PPI_PerfectBond".Translate().ToString()
                    : "PPI_BondDegree".Translate(Math.Min(5, 1 + (int)(Severity / 20))).ToString();
                return Infusion.ModeLabel + " · " + degree;
            }
        }

        public override string TipStringExtra
        {
            get
            {
                var lines = new List<string>();
                void Add(string key, float delta)
                {
                    if (Math.Abs(delta) < 0.005f) return;
                    string value = (delta * 100).ToString("+0;-0;0") + "%";
                    lines.Add(key.Translate(value));
                }

                Add("PPI_BonusSensitivity", Sensitivity);
                switch (Infusion?.Mode)
                {
                    case PowerMode.Time:
                        Add("PPI_BonusManipulation", Bonus(20, 0.10f));
                        Add("PPI_BonusWork", Bonus(40, 0.15f));
                        Add("PPI_BonusHealing", Bonus(60, 0.25f));
                        if (pawn.DevelopmentalStage.Adult())
                        {
                            Add("PPI_BonusBirthday", Bonus(80, 1));
                            Add("PPI_BonusAgeIllness", -Bonus(80, 0.5f));
                        }
                        if (Perfect) Add("PPI_BonusMovement", 0.2f);
                        break;
                    case PowerMode.Focus:
                        if (Infusion.Wearer == pawn) Add("PPI_BonusFocusChargeCost", FocusChargeCost(Infusion, pawn) - 1);
                        Add("PPI_BonusMovement", Bonus(20, 0.25f));
                        Add("PPI_BonusDodge", Bonus(40, 0.15f));
                        Add("PPI_BonusMeleeCooldown", Math.Max(0.05f, 1 - Bonus(60, 0.15f)) - 1);
                        if (CombatExtendedActive) Add("PPI_BonusParry", Bonus(80, 0.1f));
                        else Add("PPI_BonusHit", Bonus(80, 0.15f));
                        if (Perfect) Add("PPI_BonusIncomingDamage", -0.2f);
                        break;
                    case PowerMode.Memory:
                        Add("PPI_BonusPainShockThreshold", Bonus(20, 0.10f));
                        Add("PPI_BonusMeleeDamage", Bonus(40, 0.12f));
                        if (CombatExtendedActive) Add("PPI_BonusParry", Bonus(40, 0.05f));
                        Add("PPI_BonusIncomingDamage", -Bonus(60, 0.05f));
                        Add("PPI_BonusPenetration", Bonus(80, 0.08f));
                        if (Perfect) lines.Add("PPI_BonusPerfectMemory".Translate());
                        break;
                }
                string inherited = base.TipStringExtra;
                if (lines.Count == 0) return inherited;
                string effects = "PPI_ActiveEffects".Translate() + "\n" + string.Join("\n", lines);
                return inherited.NullOrEmpty() ? effects : inherited.TrimEndNewlines() + "\n\n" + effects;
            }
        }

        public override bool Visible => Severity > 0 && For(pawn) == this && base.Visible;

        public override bool TryMergeWith(Hediff other) =>
            other is Synchronization link && link.weapon == weapon && base.TryMergeWith(other);

        private static Synchronization For(Pawn pawn)
        {
            if (pawn?.health == null) return null;
            var primary = pawn.equipment?.Primary;
            Synchronization residual = null;
            foreach (var hediff in pawn.health.hediffSet.hediffs)
            {
                if (!(hediff is Synchronization link) || link.Severity <= 0) continue;
                var item = link.Infusion;
                if (primary != null && primary == link.weapon && item != null && Owner(item) == pawn)
                    return link;
                if (residual == null || residual.lastMaintained < link.lastMaintained)
                    residual = link;
            }
            return residual;
        }
        private static Pawn Owner(InfusionComp item) => item.parent.GetComp<CompBladelinkWeapon>()?.CodedPawn;

        internal static float FocusChargeCost(InfusionComp item, Pawn pawn)
        {
            var link = For(pawn);
            return link?.weapon == item.parent && Owner(item) == pawn
                ? Math.Max(0.01f, 1 - link.Severity * 0.005f) : 1;
        }

        internal static float OwnSensitivity(Pawn pawn) =>
            pawn.GetStatValue(StatDefOf.PsychicSensitivity) - (For(pawn)?.Sensitivity ?? 0);

        private static bool Valid(InfusionComp item, Pawn pawn) =>
            (item.Mode != PowerMode.Extension || item.Profile != null) && item.Active
            && item.Wearer == pawn && Owner(item) == pawn && OwnSensitivity(pawn) > 0;

        private static Synchronization Bind(InfusionComp item, Pawn pawn)
        {
            var link = pawn.health.hediffSet.hediffs.OfType<Synchronization>()
                .FirstOrDefault(existing => existing.weapon == item.parent);
            if (link != null) return link;
            link = (Synchronization)HediffMaker.MakeHediff(DefDatabase<HediffDef>.GetNamed(Name), pawn);
            link.weapon = item.parent;
            link.Severity = 0;
            pawn.health.AddHediff(link);
            return link;
        }

        internal static void Update(InfusionComp item, int delta)
        {
            Pawn owner = Owner(item);
            if (owner == null || owner.Dead || !Valid(item, owner)) return;
            var bond = Bind(item, owner);
            bond.lastMaintained = item.Now;
            float cap = InfusionRules.BondLimit(item.Quality);
            bond.Severity = Math.Min(cap + 10, bond.Severity);
            if (bond.Severity <= cap)
                bond.Severity = Math.Min(cap, bond.Severity + cap * delta / (15 * InfusionRules.Day));
            else
                bond.Severity = Math.Max(cap, bond.Severity - cap * delta / (3 * InfusionRules.Day));
            if (bond.Severity > 100 && item.Mode == PowerMode.Memory)
            {
                var wound = owner.health.hediffSet.hediffs.OfType<Hediff_Injury>()
                    .FirstOrDefault(injury => injury.Part != null && injury.Severity > 0
                        && !owner.health.hediffSet.PartIsMissing(injury.Part));
                wound?.Heal(delta / (float)InfusionRules.Day);
            }
        }

        internal static void Award(InfusionComp item, Pawn pawn)
        {
            if (!Valid(item, pawn)) return;
            var link = Bind(item, pawn);
            link.lastMaintained = item.Now;
            float cap = InfusionRules.BondLimit(item.Quality);
            int level = Math.Min(Math.Max(1, InfusionRules.Settings.levelCap), InfusionRules.OriginalLevel(item.PsycastDefinition));
            float award = cap / 360 * 2 * (float)Math.Pow(level, 1.5) * (item.Mode == PowerMode.Memory ? 2 : 1);
            link.Severity = Math.Min(cap + 10, link.Severity + award);
        }

        internal static void ClampQuality(InfusionComp item)
        {
            var owner = Owner(item);
            if (owner?.health == null) return;
            var bond = owner.health.hediffSet.hediffs.OfType<Synchronization>()
                .FirstOrDefault(existing => existing.weapon == item.parent);
            if (bond != null)
                bond.Severity = Math.Min(bond.Severity, InfusionRules.BondLimit(item.Quality) + 10);
        }

        internal static void TransferBond(InfusionComp source, InfusionComp destination)
        {
            var owner = Owner(source);
            if (owner?.health == null || owner != Owner(destination)) return;
            var bond = owner.health.hediffSet.hediffs.OfType<Synchronization>()
                .FirstOrDefault(existing => existing.weapon == source.parent);
            if (bond == null) return;
            bond.weapon = destination.parent;
            ClampQuality(destination);
        }

        public override void PostTickInterval(int delta)
        {
            base.PostTickInterval(delta);
            var item = Infusion;
            if (item != null && Valid(item, pawn)) return;
            float cap = item == null ? 100 : InfusionRules.BondLimit(item.Quality);
            Severity = Math.Max(0, Math.Min(cap + 10, Severity) - cap * delta / (3 * InfusionRules.Day));
        }

        private float Bonus(int threshold, float max)
        {
            if (Infusion?.PsycastDefinition == null) return 0;
            return max * Math.Max(0, (Math.Min(100, Severity) - threshold) / (100 - threshold)) * Infusion.ModeFactor(pawn);
        }

        private bool Perfect => Severity > 100 && Infusion?.Wearer == pawn && Infusion.Active
            && Owner(Infusion) == pawn && OwnSensitivity(pawn) > 0;

        private float Sensitivity
        {
            get
            {
                if (Infusion == null) return 0;
                switch (Infusion.Mode)
                {
                    case PowerMode.Time: return Bonus(0, 1);
                    case PowerMode.Focus: return Bonus(0, 0.5f);
                    case PowerMode.Memory: return Bonus(0, 0.25f);
                    default:
                        return CustomModifier(StatDefOf.PsychicSensitivity, out var offset, out _) ? offset : 0;
                }
            }
        }

        private bool CustomModifier(StatDef stat, out float offset, out float factor)
        {
            offset = 0;
            factor = 1;
            var item = Infusion;
            var provider = item?.Profile;
            if (provider == null || evaluatingProfile) return false;
            evaluatingProfile = true;
            try
            {
                return provider.TryGetModifier(new PowerModeContext(item.parent, item.PsycastDefinition, pawn),
                    Math.Min(100, Severity), stat, out offset, out factor)
                    && !float.IsNaN(offset) && !float.IsInfinity(offset)
                    && factor >= 0 && !float.IsInfinity(factor);
            }
            catch (Exception error)
            {
                Log.ErrorOnce("[PPI] Synchronization profile " + provider.PowerModeId + " failed: " + error,
                    GenText.StableStringHash(provider.PowerModeId));
                return false;
            }
            finally
            {
                evaluatingProfile = false;
            }
        }

        internal static void ModifyStat(Pawn pawn, StatDef stat, ref float value)
        {
            var link = For(pawn);
            var mode = link?.Infusion?.Mode;
            if (stat == StatDefOf.PsychicSensitivity)
            {
                value += (link?.Sensitivity ?? 0) - FocusSickness.Get(pawn) / 100;
                return;
            }
            if (stat == StatDefOf.PsychicEntropyRecoveryRate)
                value *= Math.Max(0, 1 - FocusSickness.Get(pawn) * 0.005f);
            if (mode == PowerMode.Extension && link.CustomModifier(stat, out var offset, out var factor))
            {
                value = value * factor + offset;
                return;
            }
            if (mode == PowerMode.Time)
            {
                if (stat.defName == "WorkSpeedGlobal") value *= 1 + link.Bonus(40, 0.15f);
                if (stat.defName == "InjuryHealingFactor") value *= 1 + link.Bonus(60, 0.25f);
                if (stat == StatDefOf.MoveSpeed && link.Perfect) value *= 1.2f;
            }
            else if (mode == PowerMode.Focus)
            {
                if (stat == StatDefOf.MoveSpeed) value *= 1 + link.Bonus(20, 0.25f);
                if (stat == StatDefOf.MeleeCooldownFactor)
                    value *= Math.Max(0.05f, 1 - link.Bonus(60, 0.15f));
                if (stat.defName == "MeleeDodgeChance") value += link.Bonus(40, 0.15f);
                if (stat.defName == "MeleeHitChance" && !CombatExtendedActive)
                    value += link.Bonus(80, 0.15f);
                if (stat.defName == "MeleeParryChance" && CombatExtendedActive)
                    value = Math.Min(stat.maxValue, value + link.Bonus(80, 0.1f));
            }
            else if (mode == PowerMode.Memory)
            {
                if (stat.defName == "PainShockThreshold") value *= 1 + link.Bonus(20, 0.10f);
                if (stat == StatDefOf.MeleeDamageFactor && PenetrationScope.Caster != pawn)
                    value *= 1 + link.Bonus(40, 0.12f);
                if (stat.defName == "MeleeParryChance" && CombatExtendedActive)
                    value = Math.Min(stat.maxValue, value + link.Bonus(40, 0.05f));
            }
        }

        internal static float Manipulation(Pawn pawn)
        {
            var link = For(pawn);
            return link?.Infusion?.Mode == PowerMode.Time ? link.Bonus(20, 0.10f) : 0;
        }

        internal static float ArmorPenetration(Pawn pawn)
        {
            var link = For(pawn);
            return link?.Infusion?.Mode == PowerMode.Memory ? link.Bonus(80, 0.08f) : 0;
        }

        internal static bool SkipBirthday(Pawn pawn, Pawn_AgeTracker tracker, int age)
        {
            if (!tracker.Adult || !pawn.DevelopmentalStage.Adult() || tracker.AgeBiologicalYears != age)
                return false;
            var link = For(pawn);
            if (link?.Infusion?.Mode != PowerMode.Time || tracker.AgeBiologicalTicks - 3600000 < tracker.AdultMinAgeTicks)
                return false;
            int now = Find.TickManager.TicksGame;
            if (link.lastBirthdayTick == now) return false;
            link.lastBirthdayTick = now;
            if (!Rand.Chance(link.Bonus(80, 1))) return false;
            tracker.AgeBiologicalTicks -= 3600000;
            return true;
        }

        internal static float AgeDiseaseProtection(Pawn pawn)
        {
            var link = For(pawn);
            return link?.Infusion?.Mode == PowerMode.Time && pawn.DevelopmentalStage.Adult()
                ? link.Bonus(80, 0.5f) : 0;
        }

        internal static float Incoming(Pawn pawn, DamageInfo info)
        {
            if (!(info.Instigator is Pawn) || info.Weapon?.IsWeapon != true) return 1f;
            var link = For(pawn);
            switch (link?.Infusion?.Mode)
            {
                case PowerMode.Focus: return link.Perfect ? 0.8f : 1;
                case PowerMode.Memory: return 1 - link.Bonus(60, 0.05f);
                default: return 1;
            }
        }
    }

    [StaticConstructorOnStartup]
    internal static class InfusionBootstrap
    {
        static InfusionBootstrap()
        {
            foreach (var def in DefDatabase<ThingDef>.AllDefsListForReading)
            {
                if (!def.IsWeapon || !typeof(ThingWithComps).IsAssignableFrom(def.thingClass)) continue;
                if (def.comps == null) def.comps = new List<CompProperties>();
                if (!def.comps.Any(comp => comp.compClass == typeof(InfusionComp)))
                    def.comps.Add(new CompProperties(typeof(InfusionComp)));
            }
            var bench = DefDatabase<ThingDef>.GetNamed("PPI_InfusionBench");
            var eltex = InfusionRules.Resource(InfusionSource.Eltex);
            if (eltex != null) bench.costList.Add(new ThingDefCountClass(eltex, 2));
            else bench.costList.First(cost => cost.thingDef == ThingDefOf.Plasteel).count += 20;
            var harmony = new Harmony("faustman.personapsycastinfusion");
            harmony.PatchAll(typeof(InfusionBootstrap).Assembly);
            PersonaWeaponsUnboundCompatibility.Install(harmony);
        }
    }

    [HarmonyPatch(typeof(StatWorker), nameof(StatWorker.FinalizeValue))]
    internal static class InfusionStatPatch
    {
        private static void Postfix(StatDef ___stat, StatRequest req, ref float val)
        {
            if (!req.HasThing) return;
            if (req.Thing is Pawn pawn)
                Synchronization.ModifyStat(pawn, ___stat, ref val);
            else if (req.Thing is ThingWithComps item)
            {
                if (___stat == StatDefOf.MarketValue)
                    val += item.GetComp<InfusionComp>()?.MarketPremium ?? 0;
                if (___stat.defName == "MeleePenetrationFactor" && Synchronization.CombatExtendedActive
                    && item.ParentHolder is Pawn_EquipmentTracker equipment && equipment.Primary == item)
                    val *= 1 + Synchronization.ArmorPenetration(equipment.pawn);
            }
        }
    }

    [HarmonyPatch(typeof(Pawn), nameof(Pawn.PreApplyDamage))]
    internal static class DamagePatch
    {
        private static void Prefix(Pawn __instance, ref DamageInfo dinfo)
        {
            float factor = Synchronization.Incoming(__instance, dinfo);
            if (factor < 1) dinfo.SetAmount(dinfo.Amount * factor);
        }
    }

    [HarmonyPatch(typeof(CompQuality), nameof(CompQuality.SetQuality), typeof(QualityCategory), typeof(ArtGenerationContext))]
    internal static class InfusionQualityPatch
    {
        private static void Prefix(CompQuality __instance, out InfusionComp __state)
        {
            var item = __instance.parent.GetComp<InfusionComp>();
            __state = item?.Infused == true ? item : null;
            if (__state != null) __state.Advance(__state.Wearer);
        }

        private static void Postfix(InfusionComp __state)
        {
            if (__state == null) return;
            __state.ReconcileQuality();
            __state.TickSustained();
            Synchronization.ClampQuality(__state);
        }
    }

    [HarmonyPatch(typeof(Pawn_EquipmentTracker), nameof(Pawn_EquipmentTracker.GetGizmos))]
    internal static class EquipmentGizmos
    {
        private static IEnumerable<Gizmo> Postfix(IEnumerable<Gizmo> __result, Pawn_EquipmentTracker __instance)
        {
            var item = __instance.Primary?.GetComp<InfusionComp>();
            bool inserted = false;
            foreach (var gizmo in __result)
            {
                yield return gizmo;
                if (!inserted && item?.Infused == true)
                {
                    inserted = true;
                    foreach (var cast in item.CastGizmos(__instance.pawn)) yield return cast;
                }
            }
            if (!inserted && item?.Infused == true)
                foreach (var cast in item.CastGizmos(__instance.pawn)) yield return cast;
        }
    }

    [HarmonyPatch(typeof(PawnCapacityUtility), nameof(PawnCapacityUtility.CalculateCapacityLevel))]
    internal static class ManipulationPatch
    {
        private static void Postfix(HediffSet diffSet, PawnCapacityDef capacity, bool forTradePrice, ref float __result)
        {
            if (capacity == PawnCapacityDefOf.Manipulation && !forTradePrice)
                __result *= 1 + Synchronization.Manipulation(diffSet.pawn);
        }
    }

    [HarmonyPatch(typeof(VerbProperties), nameof(VerbProperties.AdjustedArmorPenetration), typeof(Verb), typeof(Pawn))]
    internal static class MeleePenetrationPatch
    {
        private static void Prefix(VerbProperties __instance, Pawn attacker, out Pawn __state)
        {
            __state = PenetrationScope.Caster;
            if (__instance.IsMeleeAttack) PenetrationScope.Caster = attacker;
        }

        private static void Postfix(VerbProperties __instance, Pawn attacker, ref float __result)
        {
            if (attacker != null && __instance.IsMeleeAttack && !Synchronization.CombatExtendedActive)
                __result *= 1 + Synchronization.ArmorPenetration(attacker);
        }

        private static void Finalizer(Pawn __state) => PenetrationScope.Caster = __state;
    }

    internal static class PenetrationScope
    {
        [ThreadStatic] internal static Pawn Caster;
    }

    [HarmonyPatch]
    internal static class CombatExtendedPenetrationPatch
    {
        private static bool Prepare() => Synchronization.CombatExtendedActive && TargetMethod() != null;

        private static System.Reflection.MethodBase TargetMethod()
        {
            var type = AccessTools.TypeByName("CombatExtended.Verb_MeleeAttackCE");
            return type == null ? null : AccessTools.PropertyGetter(type, "PenetrationOtherMultipliers");
        }

        private static void Prefix(Verb __instance, out Pawn __state)
        {
            __state = PenetrationScope.Caster;
            PenetrationScope.Caster = __instance.CasterPawn;
        }

        private static void Finalizer(Pawn __state) => PenetrationScope.Caster = __state;
    }

    [HarmonyPatch(typeof(Pawn_AgeTracker), "BirthdayBiological")]
    internal static class BirthdayPatch
    {
        [ThreadStatic] internal static Pawn ActivePawn;
        private static bool Prefix(Pawn_AgeTracker __instance, Pawn ___pawn, int birthdayAge, out Pawn __state)
        {
            __state = ActivePawn;
            if (Synchronization.SkipBirthday(___pawn, __instance, birthdayAge)) return false;
            ActivePawn = ___pawn;
            return true;
        }
        private static void Finalizer(Pawn __state) => ActivePawn = __state;
    }

    [HarmonyPatch(typeof(AgeInjuryUtility), nameof(AgeInjuryUtility.RandomHediffsToGainOnBirthday), typeof(Pawn), typeof(float))]
    internal static class BirthdayIllnessPatch
    {
        private static IEnumerable<HediffGiver_Birthday> Postfix(IEnumerable<HediffGiver_Birthday> __result, Pawn pawn)
        {
            float protection = BirthdayPatch.ActivePawn == pawn ? Synchronization.AgeDiseaseProtection(pawn) : 0;
            foreach (var hediff in __result)
                if (protection <= 0 || !Rand.Chance(protection)) yield return hediff;
        }
    }
}


