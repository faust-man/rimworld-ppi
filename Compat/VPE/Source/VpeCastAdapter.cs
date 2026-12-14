using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using VanillaPsycastsExpanded;
using UnityEngine;
using VEF.Abilities;
using Verse;
using Verse.AI;
using Verse.Sound;

using VefAbility = VEF.Abilities.Ability;
using VefAbilityDef = VEF.Abilities.AbilityDef;

namespace PersonaPsycastInfusion
{
    [StaticConstructorOnStartup]
    internal sealed class VpeCastAdapter : IVpeCastAdapter
    {
        private const string Guardian = "VPE_GuardianSkipbarrier";
        private readonly ConditionalWeakTable<InfusionComp, VpeItemAbility> instances =
            new ConditionalWeakTable<InfusionComp, VpeItemAbility>();

        static VpeCastAdapter()
        {
            var harmony = new Harmony("faustman.personapsycastinfusion.vpe");
            GuardianRemovalPatch.InstallReverse(harmony);
            harmony.PatchAll(typeof(VpeCastAdapter).Assembly);
            VpeCatalog.Adapter = new VpeCastAdapter();
        }

        public bool Supports(Def def)
        {
            if (!(def is VefAbilityDef ability)
                || ability.worldTargeting || ability.requiredHediff != null
                || ability.targetCount < 1 || ability.targetCount > 2 || ability.targetModes.Count != ability.targetCount
                || ability.Psycast()?.GetType() != typeof(AbilityExtension_Psycast))
                return false;
            if (VpeNativeEffects.IsReviewed(ability)) return true;
            if (ability.targetCount != 1 || ability.jobDef != null || ability.needsTicking || ability.needsTickingInterval)
                return false;
            if (IsGuardian(ability))
                return ability.abilityClass == typeof(Ability_GuardianSkipBarrier)
                    && ability.targetModes[0] == AbilityTargetingMode.Self && GuardianEffect != null;
            return ability.abilityClass == typeof(Ability_Blank)
                || ability.abilityClass == typeof(Ability_Explode)
                    && ability.GetModExtension<AbilityExtension_Explosion>()?.explosionDamageDef != null;
        }

        internal static bool IsGuardian(VefAbilityDef def) => def.defName == Guardian;
        public bool HasOriginalComa(Def def) => OriginalComaFor(def as VefAbilityDef) != null;

        internal static AbilityExtension_PsychicComa OriginalComaFor(VefAbilityDef def)
        {
            var coma = def?.GetModExtension<AbilityExtension_PsychicComa>();
            return coma?.GetType() == typeof(AbilityExtension_PsychicComa) && coma.autoApply ? coma : null;
        }
        internal static HediffDef GuardianEffect => DefDatabase<HediffDef>.GetNamedSilentFail("VPE_GuardianSkipBarrier");

        public int MasterLevel(Pawn master) => master.Psycasts()?.level ?? 0;

        public bool Knows(Pawn master, Def def) =>
            master.GetComp<CompAbilities>()?.LearnedAbilities.Any(ability => ability.def == def) == true;

        public float FocusCost(Pawn pawn, Def def)
        {
            var extension = (def as VefAbilityDef)?.Psycast();
            if (extension == null) return float.PositiveInfinity;
            return pawn == null ? extension.psyfocusCost : extension.GetPsyfocusUsedByPawn(pawn);
        }

        public float BaseEntropyGain(Def def) => (def as VefAbilityDef)?.Psycast()?.entropyGain ?? 0;

        public Gizmo GetGizmo(InfusionComp source, Pawn pawn, Def definition)
        {
            if (!Supports(definition)) return null;
            var ability = GetAbility(source, pawn);
            if (ability == null) return null;
            if (source.HasSustainedEffect)
                return new Command_Action
                {
                    defaultLabel = "PPI_EndChannel".Translate(),
                    defaultDesc = definition.description,
                    icon = ability.def.icon,
                    action = source.StopSustained
                };
            var command = new WeaponCastCommand(ability)
            {
                defaultLabel = definition.LabelCap,
                defaultDesc = definition.description + "\n\n" + source.DescribeWeaponCast(pawn)
                    + (HasOriginalComa(definition) ? "\n" + "PPI_OriginalComaDelay".Translate() : ""),
                icon = ability.def.icon,
                action = ability.BeginTargeting
            };
            if (!ability.IsEnabledForPawn(out var reason))
                command.Disable(reason);
            return command;
        }

        private sealed class WeaponCastCommand : Command_Action
        {
            private readonly VpeItemAbility cast;

            public WeaponCastCommand(VpeItemAbility cast)
            {
                this.cast = cast;
                shrinkable = true;
                Order = 10f;
            }

            public override Texture2D BGTexture => RimWorld.Command_Ability.BGTex;
            public override Texture2D BGTextureShrunk => RimWorld.Command_Ability.BGTexShrunk;
            public override void GizmoUpdateOnMouseover() => cast.GizmoUpdateOnMouseover();
            public override bool GroupsWith(Gizmo other) => false;
        }

        private VpeItemAbility GetAbility(InfusionComp source, Pawn pawn)
        {
            if (source == null || pawn == null || source.Wearer != pawn
                || !(source.PsycastDefinition is VefAbilityDef definition) || !Supports(definition))
                return null;

            if (instances.TryGetValue(source, out var current) && current.pawn == pawn && current.def == definition)
                return current;
            instances.Remove(source);
            var ability = new VpeItemAbility(source, pawn, definition);
            instances.Add(source, ability);
            return ability;
        }

        public bool Validate(InfusionComp source, Pawn pawn, LocalTargetInfo target, LocalTargetInfo secondary = default) =>
            GetAbility(source, pawn)?.ValidForItem(target, secondary) == true;

        public int WarmupTicks(InfusionComp source, Pawn pawn) =>
            GetAbility(source, pawn)?.GetCastTimeForPawn() ?? 0;

        public bool ReserveTarget(Def def) => (def as VefAbilityDef)?.reserveTargets == true;

        public bool ApproachesTarget(Def def) => def is VefAbilityDef ability && VpeNativeEffects.ApproachesTarget(ability);

        public void BeginWarmup(InfusionComp source, Pawn pawn)
        {
            GetAbility(source, pawn)?.def.warmupStartSound?.PlayOneShot(new TargetInfo(pawn.Position, pawn.Map));
        }

        public bool Activate(InfusionComp source, Pawn pawn, LocalTargetInfo target, bool confirmed, LocalTargetInfo secondary = default) =>
            GetAbility(source, pawn)?.Apply(target, confirmed, secondary) == true;

        public Job TryNpcCast(InfusionComp source, Pawn pawn, Pawn target)
        {
            var cast = GetAbility(source, pawn);
            if (cast == null || (cast.def.defName != "VPE_Stun" && cast.def.defName != "VPE_Burden")
                || !cast.ValidForItem(target))
                return null;
            return JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("PPI_VpeItemCast"), target, source.parent);
        }
    }

    internal sealed class VpeItemAbility : Ability_Blank
    {
        internal InfusionComp Source { get; }
        [ThreadStatic] private static VpeItemAbility effectOwner;
        private readonly VefAbility nativeEffect;
        private bool committing;
        internal float Sensitivity => InfusionRules.CasterSensitivity(Source.Quality);

        internal VpeItemAbility(InfusionComp source, Pawn pawn, VefAbilityDef definition)
        {
            Source = source;
            this.pawn = pawn;
            holder = source.parent;
            def = definition;
            Init();
            autoCast = false;
            if (definition.abilityClass != typeof(Ability_Blank) && !VpeCastAdapter.IsGuardian(definition))
            {
                nativeEffect = (VefAbility)Activator.CreateInstance(definition.abilityClass);
                nativeEffect.pawn = pawn;
                nativeEffect.holder = source.parent;
                nativeEffect.def = definition;
                nativeEffect.Init();
            }
        }

        internal static VpeItemAbility ResolveEffectOwner(VefAbility ability) =>
            ability as VpeItemAbility ?? (effectOwner != null && effectOwner.nativeEffect == ability ? effectOwner : null);

        private T WithNativeEffect<T>(Func<VefAbility, T> action)
        {
            var previous = effectOwner;
            effectOwner = this;
            try
            {
                if (nativeEffect != null)
                {
                    nativeEffect.currentTargetingIndex = currentTargetingIndex;
                    nativeEffect.currentTargets = currentTargets;
                }
                return action(nativeEffect ?? this);
            }
            finally { effectOwner = previous; }
        }

        public override bool ValidateTarget(LocalTargetInfo target, bool showMessages = true) => nativeEffect == null
            ? base.ValidateTarget(target, showMessages)
            : VpeNativeEffects.PlacementInBounds(def, target.Cell, pawn.Map)
                && WithNativeEffect(effect => effect.ValidateTarget(target, showMessages));

        public override void DrawHighlight(LocalTargetInfo target)
        {
            if (nativeEffect == null) base.DrawHighlight(target);
            else WithNativeEffect(effect => { effect.DrawHighlight(target); return true; });
        }

        internal void BeginTargeting()
        {
            currentTargetingIndex = -1;
            currentTargets = new GlobalTargetInfo[def.targetCount];
            DoTargeting();
        }

        internal bool CanUse(out string reason)
        {
            var report = Source.CanCastVpe(pawn, LocalTargetInfo.Invalid);
            reason = report.Reason;
            if (!report)
            {
                if (string.IsNullOrEmpty(reason)) reason = "PPI_CastUnavailable".Translate();
                return false;
            }
            var path = def.Psycast()?.path;
            if (VpeCastAdapter.IsGuardian(def)
                && (pawn.health.hediffSet.HasHediff(VpeCastAdapter.GuardianEffect) || GuardianDuration() <= 0))
            {
                reason = "PPI_CastUnavailable".Translate();
                return false;
            }
            if (path == null || path.CanPawnUnlock(pawn) || path.ignoreLockRestrictionsForNeurotrainers)
                return true;
            reason = path.lockedReason;
            return false;
        }

        private bool OnCurrentMap(LocalTargetInfo target) =>
            target.IsValid && target.Cell.InBounds(pawn.Map)
            && (!target.HasThing || !target.Thing.Destroyed && target.Thing.MapHeld == pawn.Map);

        private GlobalTargetInfo[] GlobalTargets(LocalTargetInfo target, LocalTargetInfo secondary) =>
            def.targetCount == 1 ? new[] { target.ToGlobalTargetInfo(pawn.Map) }
                : new[] { target.ToGlobalTargetInfo(pawn.Map), secondary.ToGlobalTargetInfo(pawn.Map) };

        internal bool ValidForItem(LocalTargetInfo target, LocalTargetInfo secondary = default)
        {
            if (committing || !CanUse(out _) || !Source.CanCastVpe(pawn, target)
                || !OnCurrentMap(target) || def.targetCount == 2 && (!OnCurrentMap(secondary) || secondary == target))
                return false;
            int previousIndex = currentTargetingIndex;
            var previousTargets = currentTargets;
            currentTargets = GlobalTargets(target, secondary);
            try
            {
                for (int i = 0; i < currentTargets.Length; i++)
                {
                    currentTargetingIndex = i;
                    var local = i == 0 ? target : secondary;
                    if (def.targetModes[i] == AbilityTargetingMode.Self)
                    {
                        if (local.Pawn != pawn || !AbilityModExtensions.All(extension => extension.ValidateTarget(local, this, false)))
                            return false;
                    }
                    else if (!ValidateTarget(local, false)) return false;
                }
                return true;
            }
            finally
            {
                currentTargetingIndex = previousIndex;
                currentTargets = previousTargets;
            }
        }

        public override void CreateCastJob(params GlobalTargetInfo[] targets)
        {
            if (targets.Length != def.targetCount || targets.Any(target => target.Map != pawn.Map)) return;
            LocalTargetInfo Local(GlobalTargetInfo target) => target.HasThing
                ? new LocalTargetInfo(target.Thing) : new LocalTargetInfo(target.Cell);
            var target = Local(targets[0]);
            var secondary = targets.Length == 2 ? Local(targets[1]) : LocalTargetInfo.Invalid;
            if (!ValidForItem(target, secondary)) return;
            var warning = Source.VpeWarning(pawn, target);
            if (string.IsNullOrEmpty(warning))
                Queue(target, secondary, false);
            else
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(warning,
                    () => Queue(target, secondary, true), destructive: true));
        }

        private void Queue(LocalTargetInfo target, LocalTargetInfo secondary, bool confirmed)
        {
            if (!ValidForItem(target, secondary)) return;
            var job = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("PPI_VpeItemCast"), target, Source.parent, secondary);
            job.count = confirmed ? 1 : 0;
            pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc);
        }

        internal bool Apply(LocalTargetInfo target, bool confirmed, LocalTargetInfo secondary)
        {
            if (!ValidForItem(target, secondary) || !confirmed && !string.IsNullOrEmpty(Source.VpeWarning(pawn, target)))
                return false;
            var targets = GlobalTargets(target, secondary);
            currentTargetingIndex = 0;
            try
            {
                if (!WithNativeEffect(effect =>
                {
                    if (!AbilityModExtensions.All(extension => extension.Valid(targets, effect, false))) return false;
                    effect.ModifyTargets(ref targets);
                    return targets.Length > 0;
                })) return false;
            }
            finally { currentTargetingIndex = -1; }
            int duration = VpeCastAdapter.IsGuardian(def) ? GuardianDuration() : 0;
            if (VpeCastAdapter.IsGuardian(def) && duration <= 0) return false;
            int comaDelay = 0;
            var coma = VpeCastAdapter.OriginalComaFor(def);
            if (coma != null && !OriginalComa.TryScale(
                WithNativeEffect(effect => coma.GetComaDuration(effect)), out comaDelay)) return false;
            if (!Source.CommitVpe(pawn, target, comaDelay, out var afterEffect)) return false;
            committing = true;
            try
            {
                WithNativeEffect(effect =>
                {
                    effect.Cast(targets);
                    effect.cooldown = 0;
                    return true;
                });
                if (duration > 0)
                    Source.StartSustained(pawn.health.hediffSet.GetFirstHediffOfDef(VpeCastAdapter.GuardianEffect), duration);
                afterEffect?.Invoke();
                return true;
            }
            finally
            {
                cooldown = 0;
                committing = false;
            }
        }

        private int GuardianDuration()
        {
            double heat = def.Psycast().GetEntropyUsedByPawn(pawn);
            if (double.IsNaN(heat) || double.IsInfinity(heat)) return 0;
            double capacity = InfusionRules.VirtualHeatCapacity(Source.Quality);
            return (int)Math.Min(int.MaxValue, Math.Max(0, (capacity - Math.Max(0, heat)) * 10));
        }
    }

    [HarmonyPatch(typeof(AbilityExtension_Psycast), nameof(AbilityExtension_Psycast.IsEnabledForPawn))]
    internal static class VpeItemEligibilityPatch
    {
        private static bool Prefix(VefAbility ability, ref string reason, ref bool __result)
        {
            var item = VpeItemAbility.ResolveEffectOwner(ability);
            if (item == null) return true;
            __result = item.CanUse(out reason);
            return false;
        }
    }

    [HarmonyPatch(typeof(AbilityExtension_Psycast), nameof(AbilityExtension_Psycast.Cast), typeof(GlobalTargetInfo[]), typeof(VefAbility))]
    internal static class VpeItemPaymentPatch
    {
        private static bool Prefix(VefAbility ability) => VpeItemAbility.ResolveEffectOwner(ability) == null;
    }

    [HarmonyPatch(typeof(AbilityExtension_PsychicComa), nameof(AbilityExtension_PsychicComa.ApplyComa))]
    internal static class VpeOriginalComaPatch
    {
        private static bool Prefix(AbilityExtension_PsychicComa __instance, VefAbility ability) =>
            VpeItemAbility.ResolveEffectOwner(ability) == null
            || __instance != VpeCastAdapter.OriginalComaFor(ability.def);
    }

    [HarmonyPatch(typeof(VefAbility), nameof(VefAbility.CalculateStatFactorForPawn))]
    internal static class VpeItemSensitivityFactorPatch
    {
        private static bool Prefix(VefAbility __instance, float current, StatModifier statFactor, ref float __result)
        {
            var item = VpeItemAbility.ResolveEffectOwner(__instance);
            if (item == null || statFactor.stat != StatDefOf.PsychicSensitivity) return true;
            __result = statFactor.value >= 0
                ? current * item.Sensitivity * statFactor.value
                : current / (item.Sensitivity * Math.Abs(statFactor.value));
            return false;
        }
    }

    [HarmonyPatch(typeof(VefAbility), nameof(VefAbility.AddEffecterToMaintain), typeof(Effecter), typeof(TargetInfo), typeof(int))]
    internal static class VpeItemEffecterPatch
    {
        private static bool Prefix(VefAbility __instance, Effecter eff, TargetInfo target, int ticks)
        {
            if (VpeItemAbility.ResolveEffectOwner(__instance) == null || target.Map == null) return true;
            target.Map.effecterMaintainer.AddEffecterToMaintain(eff, target.Cell, ticks);
            return false;
        }
    }

    [HarmonyPatch(typeof(VefAbility), nameof(VefAbility.AddEffecterToMaintain), typeof(Effecter), typeof(IntVec3), typeof(int), typeof(Map))]
    internal static class VpeItemCellEffecterPatch
    {
        private static bool Prefix(VefAbility __instance, Effecter eff, IntVec3 pos, int ticks, Map map)
        {
            map = map ?? __instance.pawn.Map;
            if (VpeItemAbility.ResolveEffectOwner(__instance) == null || map == null) return true;
            map.effecterMaintainer.AddEffecterToMaintain(eff, pos, ticks);
            return false;
        }
    }

    [HarmonyPatch(typeof(VefAbility), nameof(VefAbility.CalculateStatOffsetForPawn))]
    internal static class VpeItemSensitivityOffsetPatch
    {
        private static bool Prefix(VefAbility __instance, float current, StatModifier statOffset, ref float __result)
        {
            var item = VpeItemAbility.ResolveEffectOwner(__instance);
            if (item == null || statOffset.stat != StatDefOf.PsychicSensitivity) return true;
            __result = current + item.Sensitivity * statOffset.value;
            return false;
        }
    }

    [HarmonyPatch(typeof(Hediff_GuardianSkipBarrier), "AddEntropy")]
    internal static class GuardianEntropyPatch
    {
        private static bool Prefix(Hediff_GuardianSkipBarrier __instance) =>
            Current.Game?.GetComponent<InfusionTicker>().OwnsSustained(__instance) != true;
    }

    [HarmonyPatch(typeof(Hediff_GuardianSkipBarrier), nameof(Hediff_GuardianSkipBarrier.PostRemoved))]
    internal static class GuardianRemovalPatch
    {
        internal static void InstallReverse(Harmony harmony)
        {
            harmony.CreateReversePatcher(AccessTools.Method(typeof(Hediff_Overshield), nameof(Hediff.PostRemoved)),
                new HarmonyMethod(typeof(GuardianRemovalPatch), nameof(RemoveBase))).Patch();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RemoveBase(Hediff_Overshield hediff) => throw new NotSupportedException();

        private static bool Prefix(Hediff_GuardianSkipBarrier __instance, Sustainer ___sustainer)
        {
            if (___sustainer != null || Current.Game?.GetComponent<InfusionTicker>().OwnsSustained(__instance) != true)
                return true;
            RemoveBase(__instance);
            return false;
        }
    }
}
