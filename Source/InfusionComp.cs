using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using PsycastFramework;
using Verse;
using Verse.AI;

namespace PersonaPsycastInfusion
{
    public sealed class InfusionComp : ThingComp, IItemPsycastHost, IItemPsycastEffectAdapter, IItemPsycastPresentation
    {
        private string abilityId;
        private PowerMode mode;
        private string extensionId;
        private int extensionVersion;
        private PowerModeState extensionState;
        private bool extensionFaulted;
        private InfusionSource source;
        private ItemPsycast cast;
        private int lastTick = -1;
        private int cooldownEnd;
        private int rechargeUnlock;
        private int comaEnd;
        private int ready;
        private float timeProgress;
        private List<float> timeDelays;
        private float focus;
        private bool paused;
        private Pawn previousWearer;
        private Pawn comaPawn;
        private float marketPremium;
        private Hediff sustainedEffect;
        private int sustainedEnd;

        public Def PsycastDefinition => VpeCatalog.Resolve(abilityId);
        public AbilityDef Ability => PsycastDefinition as AbilityDef;
        public bool Infused => !string.IsNullOrEmpty(abilityId);
        public PowerMode Mode => mode;
        public string ModeLabel => mode == PowerMode.Extension
            ? Extension?.Label ?? extensionId ?? "—"
            : ("PPI_" + mode).Translate().ToString();
        private IPowerModeProvider Extension => PpiApi.PowerMode(extensionId);
        internal ISynchronizationProfileProvider Profile => mode == PowerMode.Extension && Active
            ? PpiApi.Profile(extensionId) : null;
        public float MarketPremium => marketPremium;
        internal int Quality => InfusionRules.Quality(parent);
        internal int Now => Find.TickManager.TicksGame;
        internal Pawn Wearer => parent.ParentHolder is Pawn_EquipmentTracker equipment && equipment.Primary == parent
            ? equipment.pawn : null;
        internal bool Active => InfusionRules.Eligible(parent) && InfusionRules.Supports(PsycastDefinition)
            && InfusionRules.AllowedQuality(parent, PsycastDefinition)
            && (mode != PowerMode.Extension || Extension != null
                && (!extensionFaulted || Extension.StateVersion != extensionVersion));
        internal int Level => InfusionRules.CalculationLevel(PsycastDefinition);
        internal float FocusStored => focus;
        internal bool FocusPaused => paused;
        internal int FocusLockRemaining => Math.Max(0, rechargeUnlock - Now);
        internal bool HasSustainedEffect => sustainedEffect != null;

        internal void ToggleFocus()
        {
            Advance(Wearer);
            paused = !paused;
        }

        internal float FocusCapacity => InfusionRules.FocusLimit(Quality);
        internal int TimeCapacity => InfusionRules.Charges(Level, Quality);
        internal float ModeFactor(Pawn pawn)
        {
            switch (mode)
            {
                case PowerMode.Time: return 0.25f + 0.75f * Math.Min(1, (ready + timeProgress) / TimeCapacity);
                case PowerMode.Focus: return Math.Max(0, 0.5f + 0.5f * focus / FocusCapacity - 0.005f * FocusSickness.Get(pawn));
                case PowerMode.Memory: return 1 + MemoryErosion.Get(pawn) / 100;
                default: return 1;
            }
        }

        internal bool Install(Def ability, PowerMode selectedMode, InfusionSource selectedSource, float materialValue, Pawn master = null, string powerProviderId = null)
        {
            if (Infused || !InfusionRules.Eligible(parent) || !InfusionRules.Supports(ability)
                || !InfusionRules.AllowedQuality(parent, ability))
                return false;
            if (selectedMode == PowerMode.Extension)
            {
                if (OriginalComa.RequiresDelay(ability)) return false;
                var provider = PpiApi.PowerMode(powerProviderId);
                if (provider == null) return false;
                try
                {
                    var context = new PowerModeContext(parent, ability, master);
                    if (!provider.Validate(context)) return false;
                    var state = provider.CreateState(context);
                    if (state == null) return false;
                    extensionId = provider.Id;
                    extensionVersion = provider.StateVersion;
                    extensionState = state;
                }
                catch (Exception error)
                {
                    PpiApi.LogFailure(provider, error);
                    return false;
                }
            }
            abilityId = VpeCatalog.SaveId(ability);
            mode = selectedMode;
            source = selectedSource;
            lastTick = Now;
            float factor = InfusionRules.NonNegative(InfusionRules.Settings.marketFactor, 100);
            float exponent = InfusionRules.Positive(InfusionRules.Settings.marketExponent, 1.5f);
            double premium = factor > 0 ? factor * Math.Pow(Level, exponent) : 0;
            marketPremium = (float)Math.Min(float.MaxValue / 2d, materialValue + premium);
            if (mode == PowerMode.Memory)
                cooldownEnd = InfusionRules.AddTicks(Now, InfusionRules.Cooldown(Level));
            StatDefOf.MarketValue.Worker.ClearCacheForThing(parent);
            Current.Game.GetComponent<InfusionTicker>().Track(this);
            return true;
        }

        internal bool TransferTo(InfusionComp destination)
        {
            if (!Infused || parent.Destroyed || destination.Infused || !InfusionRules.Eligible(destination.parent))
                return false;
            var wearer = Wearer;
            if (HasSustainedEffect || wearer?.jobs?.AllJobs().Any(job => cast != null && job.ability == cast
                || job.def.defName == "PPI_VpeItemCast" && job.targetB.Thing == parent) == true)
                return false;

            Advance(wearer);
            destination.abilityId = abilityId;
            destination.mode = mode;
            destination.source = source;
            destination.lastTick = lastTick;
            destination.cooldownEnd = cooldownEnd;
            destination.rechargeUnlock = rechargeUnlock;
            destination.comaEnd = comaEnd;
            destination.ready = ready;
            destination.timeProgress = timeProgress;
            destination.timeDelays = timeDelays;
            destination.focus = focus;
            destination.paused = paused;
            destination.previousWearer = previousWearer;
            destination.comaPawn = comaPawn;
            destination.marketPremium = marketPremium;
            destination.extensionId = extensionId;
            destination.extensionVersion = extensionVersion;
            destination.extensionState = extensionState;
            destination.extensionFaulted = extensionFaulted;
            if (destination.mode == PowerMode.Focus) destination.NoteFocusWearer(destination.Wearer);
            Synchronization.TransferBond(this, destination);
            FocusRechargeLock.Remove(wearer, this);
            ResetInfusion();

            destination.ReconcileQuality();
            Current.Game.GetComponent<InfusionTicker>().Track(destination);
            StatDefOf.MarketValue.Worker.ClearCacheForThing(destination.parent);
            StatDefOf.MarketValue.Worker.ClearCacheForThing(parent);
            return true;
        }

        private void ResetInfusion()
        {
            abilityId = null;
            cast = null;
            extensionId = null;
            extensionVersion = 0;
            extensionState = null;
            extensionFaulted = false;
            cooldownEnd = 0;
            rechargeUnlock = 0;
            comaEnd = 0;
            ready = 0;
            timeProgress = 0;
            timeDelays = null;
            focus = 0;
            paused = false;
            previousWearer = null;
            comaPawn = null;
            marketPremium = 0;
        }

        public override void PostExposeData()
        {
            Scribe_Values.Look(ref abilityId, "ppiAbility");
            Scribe_Values.Look(ref mode, "ppiMode");
            Scribe_Values.Look(ref extensionId, "ppiExtensionId");
            Scribe_Values.Look(ref extensionVersion, "ppiExtensionVersion");
            Scribe_Values.Look(ref extensionFaulted, "ppiExtensionFaulted");
            Scribe_Deep.Look(ref extensionState, "ppiExtensionState");
            Scribe_Values.Look(ref source, "ppiSource");
            Scribe_Values.Look(ref lastTick, "ppiLastTick", -1);
            Scribe_Values.Look(ref cooldownEnd, "ppiCooldownEnd");
            Scribe_Values.Look(ref rechargeUnlock, "ppiRechargeUnlock");
            Scribe_Values.Look(ref comaEnd, "ppiComaEnd");
            Scribe_Values.Look(ref ready, "ppiReady");
            Scribe_Values.Look(ref timeProgress, "ppiTimeProgress");
            Scribe_Collections.Look(ref timeDelays, "ppiTimeDelays", LookMode.Value);
            Scribe_Values.Look(ref focus, "ppiFocus");
            Scribe_Values.Look(ref paused, "ppiSuspended");
            Scribe_Values.Look(ref marketPremium, "ppiPremium");
            Scribe_References.Look(ref previousWearer, "ppiPreviousWearer");
            Scribe_References.Look(ref comaPawn, "ppiComaPawn");
            Scribe_References.Look(ref sustainedEffect, "ppiSustainedEffect");
            Scribe_Values.Look(ref sustainedEnd, "ppiSustainedEnd");
            Scribe_Deep.Look(ref cast, "ppiCast", new object[] { null });
            if (Scribe.mode == LoadSaveMode.PostLoadInit && Infused)
            {
                ReconcileQuality();
                var ticker = Current.Game.GetComponent<InfusionTicker>();
                ticker.Track(this);
                if (sustainedEffect != null) ticker.TrackSustained(sustainedEffect, this);
            }
        }

        public override void Notify_Equipped(Pawn pawn)
        {
            if (!Infused) return;
            Advance(null);
            if (mode == PowerMode.Focus) NoteFocusWearer(pawn);
        }

        private void NoteFocusWearer(Pawn pawn)
        {
            if (pawn == null) return;
            if (previousWearer != null && previousWearer != pawn)
                rechargeUnlock = Math.Max(rechargeUnlock, InfusionRules.UntilHours(Now, InfusionRules.Settings.focusTransferHours));
            previousWearer = pawn;
        }

        public override void Notify_Unequipped(Pawn pawn)
        {
            if (!Infused) return;
            Advance(pawn);
            StopSustained();
            if (mode == PowerMode.Focus) FocusRechargeLock.Remove(pawn, this);
        }

        internal void StartSustained(Hediff effect, int ticks)
        {
            if (effect == null || ticks <= 0 || sustainedEffect != null) return;
            sustainedEffect = effect;
            sustainedEnd = InfusionRules.AddTicks(Now, ticks);
            Current.Game.GetComponent<InfusionTicker>().TrackSustained(effect, this);
        }

        internal void StopSustained()
        {
            var effect = sustainedEffect;
            if (effect == null) return;
            sustainedEffect = null;
            sustainedEnd = 0;
            lastTick = Now;
            try
            {
                if (effect.pawn?.health?.hediffSet.hediffs.Contains(effect) == true)
                    effect.pawn.health.RemoveHediff(effect);
            }
            finally
            {
                Current.Game.GetComponent<InfusionTicker>().UntrackSustained(effect);
            }
        }

        internal void TickSustained()
        {
            var effect = sustainedEffect;
            if (effect == null) return;
            var pawn = Wearer;
            if (parent.Destroyed || Now >= sustainedEnd || !Active || pawn == null
                || pawn != effect.pawn || pawn.Dead || pawn.Downed || !pawn.Spawned || !pawn.Awake()
                || !pawn.health.hediffSet.hediffs.Contains(effect))
                StopSustained();
        }

        internal void ReconcileQuality()
        {
            if (mode == PowerMode.Focus)
                focus = Math.Min(focus, FocusCapacity);
            if (mode != PowerMode.Time || PsycastDefinition == null) return;
            int capacity = TimeCapacity;
            ready = Math.Min(ready, capacity);
            if (ready == capacity) timeProgress = 0;
            AlignTimeDelays(capacity - ready);
        }

        internal void Advance(Pawn wearer)
        {
            int now = Now;
            int from = lastTick;
            lastTick = now;
            if (from < 0 || from >= now || PsycastDefinition == null || HasSustainedEffect) return;

            if (mode == PowerMode.Extension)
            {
                if (!Active) return;
                var provider = Extension;
                try
                {
                    if (extensionVersion != provider.StateVersion)
                    {
                        extensionState = provider.Migrate(extensionState?.Copy() ?? new PowerModeState(), extensionVersion)
                            ?? throw new InvalidOperationException("Mode migration returned no state.");
                        extensionVersion = provider.StateVersion;
                        extensionFaulted = false;
                    }
                    var next = extensionState?.Copy() ?? new PowerModeState();
                    provider.Advance(new PowerModeContext(parent, PsycastDefinition, wearer), next, now - from);
                    extensionState = next;
                }
                catch (Exception error)
                {
                    extensionFaulted = true;
                    PpiApi.LogFailure(provider, error);
                }
                return;
            }

            if (mode == PowerMode.Time)
            {
                ReconcileQuality();
                int capacity = TimeCapacity;
                if (!Active || ready == capacity) return;
                float storageRate = InfusionRules.NonNegative(InfusionRules.Settings.storageTimeRate, 0.25f);
                AdvanceTime(now - from, wearer == null ? storageRate : 1, capacity);
            }
            else if (mode == PowerMode.Focus)
            {
                ReconcileQuality();
                NoteFocusWearer(wearer);
                if (comaPawn != null && !comaPawn.Dead && comaPawn.health.hediffSet.HasHediff(FocusSickness.ComaDef))
                    return;
                comaPawn = null;
                if (!Active || paused || wearer == null || wearer.Dead || wearer.Downed || !wearer.Awake())
                    return;
                int availableTicks = now - Math.Max(from, Math.Max(rechargeUnlock, comaEnd));
                if (availableTicks <= 0 || focus >= FocusCapacity) return;
                float possible = FocusCapacity * availableTicks / (Math.Max(1f, InfusionRules.Settings.focusRechargeHours) * InfusionRules.Hour);
                focus += FocusSickness.Donate(wearer, Math.Min(possible, FocusCapacity - focus), this);
            }
        }

        private void AlignTimeDelays(int missing)
        {
            if (timeDelays == null) return;
            if (timeDelays.Count > missing)
                timeDelays.RemoveRange(missing, timeDelays.Count - missing);
            while (timeDelays.Count < missing)
                timeDelays.Add(0);
        }

        private void AdvanceTime(double ticks, float rate, int capacity)
        {
            if (rate <= 0) return;
            double duration = InfusionRules.RechargeTicks(Level) / rate;
            while (ticks > 0 && ready < capacity)
            {
                if (timeDelays?.Count > 0 && timeDelays[0] > 0)
                {
                    double wait = Math.Min(ticks, timeDelays[0]);
                    timeDelays[0] = (float)(timeDelays[0] - wait);
                    ticks -= wait;
                }
                double needed = (1 - timeProgress) * duration;
                if (ticks < needed)
                {
                    timeProgress = (float)Math.Min(1, timeProgress + ticks / duration);
                    break;
                }
                ticks -= needed;
                ready++;
                timeProgress = 0;
                if (timeDelays?.Count > 0) timeDelays.RemoveAt(0);
            }
        }

        internal void BlockForComa(Pawn pawn, int duration)
        {
            comaPawn = pawn;
            comaEnd = Math.Max(comaEnd, InfusionRules.AddTicks(Now, duration));
        }

        private float FocusPrice(Pawn pawn, LocalTargetInfo target, ItemPsycast itemCast)
        {
            var definition = PsycastDefinition;
            float cost = definition.GetModExtension<PsycastInfusionExtension>()?.focusPrice ?? -1;
            if (cost < 0)
            {
                if (definition is AbilityDef royalty)
                    cost = (target.IsValid && itemCast != null ? itemCast.FinalPsyfocusCost(target) : royalty.PsyfocusCost) * 100;
                else
                    cost = (VpeCatalog.Adapter?.FocusCost(pawn, definition) ?? float.PositiveInfinity) * 100;
            }
            return float.IsNaN(cost) || float.IsInfinity(cost) ? float.PositiveInfinity : Math.Max(InfusionRules.MinimumFocusPrice, cost);
        }

        public string DescribeItemCast(ItemPsycast itemCast) => DescribeWeaponCast(itemCast.pawn);

        internal string DescribeWeaponCast(Pawn pawn)
        {
            string title = "PPI_WeaponCast".Translate(ModeLabel);
            switch (mode)
            {
                case PowerMode.Time: return title + "\n" + "PPI_WeaponCastTime".Translate() + "\n" + TimeStatus();
                case PowerMode.Focus: return title + "\n" + "PPI_WeaponCastFocus".Translate(
                    FocusPrice(pawn, LocalTargetInfo.Invalid, null).ToString("0.#"));
                case PowerMode.Memory: return title + "\n" + "PPI_WeaponCastMemory".Translate(
                    InfusionRules.Erosion(Level).ToString("0.#"));
                default: return title;
            }
        }

        private string TimeStatus()
        {
            var wearer = Wearer;
            Advance(wearer);
            ReconcileQuality();
            string charges = "PPI_TimeStatus".Translate(ready, TimeCapacity);
            if (ready >= TimeCapacity) return charges;
            float rate = wearer != null ? 1 : InfusionRules.NonNegative(InfusionRules.Settings.storageTimeRate, 0.25f);
            if (!Active || HasSustainedEffect || rate <= 0)
                return charges + "\n" + "PPI_TimeRechargePaused".Translate();
            double delay = timeDelays?.Count > 0 ? timeDelays[0] : 0;
            double remaining = delay + (1 - timeProgress) * InfusionRules.RechargeTicks(Level) / rate;
            int ticks = (int)Math.Min(int.MaxValue, Math.Max(1, Math.Ceiling(remaining)));
            return charges + "\n" + "PPI_TimeRechargeRemaining".Translate(ticks.ToStringTicksToPeriod());
        }

        internal AcceptanceReport CanCastVpe(Pawn pawn, LocalTargetInfo target) => CanCastFor(pawn, target, null);
        internal string VpeWarning(Pawn pawn, LocalTargetInfo target) => WarningFor(pawn, target);
        internal bool CommitVpe(Pawn pawn, LocalTargetInfo target, int comaDelay, out Action afterEffect) =>
            CommitFor(pawn, target, null, out afterEffect, comaDelay);

        public AcceptanceReport CanCast(ItemPsycast itemCast, LocalTargetInfo target) =>
            itemCast == cast ? CanCastFor(itemCast.pawn, target, itemCast) : AcceptanceReport.WasRejected;

        private AcceptanceReport CanCastFor(Pawn pawn, LocalTargetInfo target, ItemPsycast itemCast)
        {
            if (pawn == null || pawn.Dead || pawn.Downed || !pawn.Spawned || !pawn.Awake() || Wearer != pawn || !Active)
                return "PPI_CastUnavailable".Translate();
            if (HasSustainedEffect) return "PPI_ChannelActive".Translate();
            Advance(Wearer);
            int lockTicks = Math.Max(cooldownEnd, comaEnd) - Now;
            if (lockTicks > 0) return "PPI_CooldownRemaining".Translate(lockTicks.ToStringTicksToPeriod());
            if (comaPawn != null) return "PPI_Cooldown".Translate();
            if (mode == PowerMode.Extension)
            {
                if (!Active) return "PPI_CastUnavailable".Translate();
                try { return Extension.CanCast(new PowerModeContext(parent, PsycastDefinition, pawn, target), extensionState?.Copy()); }
                catch (Exception error)
                {
                    extensionFaulted = true;
                    PpiApi.LogFailure(Extension, error);
                    return "PPI_CastUnavailable".Translate();
                }
            }
            if (mode == PowerMode.Time && ready == 0)
                return "PPI_NoCharges".Translate() + "\n" + TimeStatus();
            if (mode == PowerMode.Focus && focus < FocusPrice(pawn, target, itemCast))
                return "PPI_NotEnoughFocus".Translate();
            return true;
        }

        public string Warning(ItemPsycast itemCast, LocalTargetInfo target) => WarningFor(itemCast.pawn, target);
        public bool ReplaceConfirmation(ItemPsycast itemCast) => OriginalComa.IsReviewed(itemCast.def);
        public bool SkipEffect(ItemPsycast itemCast, CompAbilityEffect effect) => OriginalComa.SkipEffect(itemCast, effect);

        private string WarningFor(Pawn pawn, LocalTargetInfo target)
        {
            if (mode == PowerMode.Extension && Active)
            {
                try { return Extension.Warning(new PowerModeContext(parent, PsycastDefinition, pawn, target), extensionState?.Copy()); }
                catch (Exception error)
                {
                    extensionFaulted = true;
                    PpiApi.LogFailure(Extension, error);
                }
            }
            string warning = mode == PowerMode.Memory && MemoryErosion.Get(pawn) + InfusionRules.Erosion(Level) >= 400
                ? "PPI_FatalMemory".Translate().ToString() : null;
            if (!OriginalComa.IsReviewed(Ability)) return warning;
            string special = "PPI_NeuroquakeWarning".Translate();
            return warning == null ? special : special + "\n\n" + warning;
        }

        public bool TryCommit(ItemPsycast itemCast, LocalTargetInfo target, out Action afterEffect)
        {
            afterEffect = null;
            return itemCast == cast && CommitFor(itemCast.pawn, target, itemCast, out afterEffect);
        }

        private bool CommitFor(Pawn pawn, LocalTargetInfo target, ItemPsycast itemCast, out Action afterEffect, int comaDelay = 0)
        {
            afterEffect = null;
            // Revalidate the actual price once at the commit point.
            if (Wearer != pawn || !Active || HasSustainedEffect || Now < cooldownEnd
                || Now < comaEnd || comaPawn != null || mode == PowerMode.Time && ready == 0)
                return false;
            if (mode == PowerMode.Extension)
            {
                try
                {
                    var context = new PowerModeContext(parent, PsycastDefinition, pawn, target);
                    if (!Extension.CanCast(context, extensionState?.Copy())) return false;
                    var next = extensionState?.Copy() ?? new PowerModeState();
                    if (!Extension.TryPay(context, next, out var paidEffect)) return false;
                    extensionState = next;
                    if (paidEffect != null)
                    {
                        var provider = Extension;
                        afterEffect = () =>
                        {
                            try { paidEffect(); }
                            catch (Exception error)
                            {
                                extensionFaulted = true;
                                PpiApi.LogFailure(provider, error);
                            }
                        };
                    }
                    return true;
                }
                catch (Exception error)
                {
                    afterEffect = null;
                    extensionFaulted = true;
                    PpiApi.LogFailure(Extension, error);
                    return false;
                }
            }
            float cost = mode == PowerMode.Focus ? FocusPrice(pawn, target, itemCast) : 0;
            if (mode == PowerMode.Focus && cost > focus) return false;
            if (itemCast != null && !OriginalComa.TryGetDelay(itemCast, out comaDelay)) return false;
            float erosion = mode == PowerMode.Memory ? InfusionRules.Erosion(Level) : 0;
            afterEffect = () => PayForCompletedCast(pawn, cost, comaDelay, erosion);
            return true;
        }

        private void PayForCompletedCast(Pawn pawn, float focusCost, int comaDelay, float erosion)
        {
            if (mode == PowerMode.Time)
            {
                if (comaDelay > 0 && timeDelays == null) timeDelays = new List<float>();
                AlignTimeDelays(TimeCapacity - ready);
                ready--;
                timeDelays?.Add(comaDelay);
            }
            if (mode == PowerMode.Focus)
            {
                focus -= focusCost;
                int normalUnlock = InfusionRules.UntilHours(Now, InfusionRules.Settings.focusLockHours);
                rechargeUnlock = Math.Max(rechargeUnlock, InfusionRules.AddTicks(normalUnlock, comaDelay));
            }
            if (mode != PowerMode.Time)
                cooldownEnd = InfusionRules.AddTicks(InfusionRules.AddTicks(Now, InfusionRules.Cooldown(Level)), comaDelay);
            Synchronization.Award(this, pawn);
            if (erosion > 0) MemoryErosion.Pay(pawn, erosion);
        }

        internal IEnumerable<Gizmo> CastGizmos(Pawn pawn)
        {
            var ability = PsycastDefinition;
            if (!Infused || ability == null || Wearer != pawn) yield break;
            if (ability is AbilityDef royalty)
            {
                foreach (var gizmo in RoyaltyCast(pawn, royalty).GetGizmos()) yield return gizmo;
            }
            else
            {
                var gizmo = VpeCatalog.Adapter?.GetGizmo(this, pawn, ability);
                if (gizmo == null) yield break;
                yield return gizmo;
            }
            if (mode == PowerMode.Focus) yield return new FocusDisplay(this);
        }

        private ItemPsycast RoyaltyCast(Pawn pawn, AbilityDef definition)
        {
            if (cast?.pawn != pawn || cast.def != definition) cast = new ItemPsycast(pawn, definition, parent, this);
            return cast;
        }

        internal Job TryNpcCast(Pawn pawn, Pawn target)
        {
            if (!Infused || !Active || Wearer != pawn || pawn.Faction?.IsPlayer != false
                || target == null || target.Dead || target.Downed || !target.HostileTo(pawn)
                || !string.IsNullOrEmpty(WarningFor(pawn, target)))
                return null;
            if (!(PsycastDefinition is AbilityDef royalty))
                return VpeCatalog.Adapter?.TryNpcCast(this, pawn, target);
            if (!royalty.hostile || !InfusionRules.AllowsNpc(royalty)
                || !royalty.targetRequired || royalty.targetWorldCell || royalty.HasAreaOfEffect
                || !string.IsNullOrEmpty(royalty.confirmationDialogText))
                return null;
            var itemCast = RoyaltyCast(pawn, royalty);
            var local = new LocalTargetInfo(target);
            return itemCast.CanQueueCast && itemCast.verb.ValidateTarget(local, false)
                && itemCast.CanApplyOn(local) && itemCast.EffectComps.All(effect => effect.AICanTargetNow(local))
                && CanCast(itemCast, target)
                ? itemCast.GetJob(target, LocalTargetInfo.Invalid) : null;
        }

        internal void TickCast() => cast?.AbilityTick();

        public override string CompInspectStringExtra()
        {
            if (!Infused) return null;
            if (PsycastDefinition == null) return "PPI_MissingAbility".Translate(abilityId);
            if (!Active) return "PPI_CastUnavailable".Translate();
            Advance(Wearer);
            string label = PsycastDefinition.LabelCap + " (" + ModeLabel + ")";
            switch (mode)
            {
                case PowerMode.Time: return label + "\n" + TimeStatus();
                case PowerMode.Focus: return label + "\n" + "PPI_FocusStatus".Translate(focus.ToString("0.#"), FocusCapacity);
                case PowerMode.Memory: return label + "\n" + "PPI_ErosionPrice".Translate(InfusionRules.Erosion(Level));
                default:
                    try { return label + "\n" + Extension.Preview(new PowerModeContext(parent, PsycastDefinition, Wearer), extensionState?.Copy()); }
                    catch (Exception error)
                    {
                        extensionFaulted = true;
                        PpiApi.LogFailure(Extension, error);
                        return "PPI_CastUnavailable".Translate();
                    }
            }
        }
    }

    public sealed class InfusionTicker : GameComponent
    {
        private readonly HashSet<InfusionComp> active = new HashSet<InfusionComp>();
        private readonly Dictionary<Hediff, InfusionComp> sustained = new Dictionary<Hediff, InfusionComp>();
        public InfusionTicker(Game game) {}
        internal void Track(InfusionComp weapon) => active.Add(weapon);
        internal void TrackSustained(Hediff effect, InfusionComp weapon) => sustained[effect] = weapon;
        internal void UntrackSustained(Hediff effect) => sustained.Remove(effect);
        internal bool OwnsSustained(Hediff effect) => sustained.ContainsKey(effect);

        public override void GameComponentTick()
        {
            int now = Find.TickManager.TicksGame;
            foreach (var weapon in active)
            {
                weapon.TickSustained();
                if (weapon.parent.Destroyed || !weapon.Infused) continue;
                if (now % 60 == 0)
                {
                    weapon.Advance(weapon.Wearer);
                    Synchronization.Update(weapon, 60);
                    if (weapon.Mode == PowerMode.Focus) FocusRechargeLock.Refresh(weapon.Wearer, weapon);
                }
                if (weapon.Wearer != null) weapon.TickCast();
            }
            if (now % 600 == 0) active.RemoveWhere(weapon => weapon.parent.Destroyed || !weapon.Infused);
        }
    }
}








