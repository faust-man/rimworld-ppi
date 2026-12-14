using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace PersonaPsycastInfusion
{
    public sealed class InfusionBench : Building, IThingHolder
    {
        private ThingWithComps weapon;
        private Pawn master;
        private string abilityId;
        private PowerMode mode;
        private string powerProviderId;
        private InfusionSource source;
        private int workLeft;
        private int materialPrice;
        private string materialId;
        private string benchModeId;
        private int benchRecipeVersion;
        private ThingOwner<Thing> ingredients;

        public InfusionBench()
        {
            ingredients = new ThingOwner<Thing>(this, false, LookMode.Deep);
        }

        public ThingOwner GetDirectlyHeldThings() => ingredients;
        public void GetChildHolders(List<IThingHolder> children) =>
            ThingOwnerUtility.AppendThingHoldersFromThings(children, ingredients);

        internal bool HasOrder => abilityId != null;
        internal ThingWithComps Weapon => weapon;
        internal PowerMode Mode => mode;
        internal Def Ability => VpeCatalog.Resolve(abilityId);
        internal bool Powered => GetComp<CompPowerTrader>()?.PowerOn == true && !this.IsBrokenDown();
        internal int WorkLeft => workLeft;
        internal int Price => materialPrice > 0 ? materialPrice
            : Ability == null ? 0 : InfusionRules.Price(source, Ability);
        internal ThingDef Material => materialId == null ? InfusionRules.Resource(source)
            : DefDatabase<ThingDef>.GetNamedSilentFail(materialId);
        internal int IngredientsNeeded => Math.Max(0, Price - ingredients.Where(item => item.def == Material).Sum(item => item.stackCount));

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref weapon, "ppiWeapon");
            Scribe_References.Look(ref master, "ppiMaster");
            Scribe_Values.Look(ref abilityId, "ppiAbility");
            Scribe_Values.Look(ref mode, "ppiMode");
            Scribe_Values.Look(ref powerProviderId, "ppiPowerProvider");
            Scribe_Values.Look(ref source, "ppiSource");
            Scribe_Values.Look(ref workLeft, "ppiWorkLeft");
            Scribe_Values.Look(ref materialPrice, "ppiMaterialPrice");
            Scribe_Values.Look(ref materialId, "ppiMaterialId");
            Scribe_Values.Look(ref benchModeId, "ppiBenchModeId");
            Scribe_Values.Look(ref benchRecipeVersion, "ppiBenchRecipeVersion");
            Scribe_Deep.Look(ref ingredients, "ppiIngredients", this);
            if (ingredients == null) ingredients = new ThingOwner<Thing>(this, false, LookMode.Deep);
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (var gizmo in base.GetGizmos()) yield return gizmo;
            if (Faction != Faction.OfPlayer) yield break;
            yield return new Command_Action
            {
                defaultLabel = (HasOrder ? "PPI_CancelOrder" : "PPI_CreateOrder").Translate(),
                icon = def.uiIcon,
                action = () =>
                {
                    if (HasOrder) ClearOrder();
                    else Find.WindowStack.Add(new InfusionWindow(this));
                }
            };
        }

        public override string GetInspectString()
        {
            var original = base.GetInspectString();
            if (!HasOrder) return original;
            return original + "\n" + "PPI_OrderStatus".Translate(Ability?.LabelCap.ToString() ?? abilityId,
                master?.LabelShort ?? "—", FormatWork(workLeft))
                + (CanWork(master) ? "" : "\n" + "PPI_OrderPaused".Translate().ToString());
        }

        internal static string FormatWork(int ticks) => StatDefOf.WorkToMake.Worker.ValueToString(ticks, finalized: true);

        internal bool Queue(ThingWithComps item, Pawn worker, Def ability, PowerMode power,
            InfusionSource funding, string providerId = null, string operationId = null)
        {
            if (HasOrder || item?.Map != Map || worker?.Map != Map
                || ability is AbilityDef royalty && VpeCatalog.ReplacesRoyalty(royalty)
                || Check(item, worker, ability, funding) != null
                || ModeFailure(item, worker, ability, power, providerId) != null)
                return false;
            var recipe = Plan(item, worker, ability, power, funding, operationId, out var failure);
            if (failure != null) return false;
            weapon = item;
            master = worker;
            abilityId = VpeCatalog.SaveId(ability);
            mode = power;
            powerProviderId = providerId;
            source = funding;
            materialPrice = recipe.Count;
            materialId = recipe.Material.defName;
            benchModeId = operationId;
            benchRecipeVersion = PpiApi.BenchMode(operationId)?.RecipeVersion ?? 0;
            workLeft = recipe.WorkTicks;
            return true;
        }

        internal BenchModeRecipe Plan(ThingWithComps item, Pawn worker, Def ability, PowerMode power,
            InfusionSource funding, string operationId, out string failure)
        {
            failure = null;
            if (operationId == null)
                return new BenchModeRecipe(InfusionRules.Resource(funding), InfusionRules.Price(funding, ability),
                    Math.Max(1, InfusionRules.Settings.workTicks));
            var provider = PpiApi.BenchMode(operationId);
            if (provider == null)
            {
                failure = "PPI_MissingMode".Translate(operationId);
                return default;
            }
            try
            {
                var context = new BenchModeContext(this, item, worker, ability, funding, power);
                var report = provider.Validate(context);
                if (!report)
                {
                    failure = string.IsNullOrEmpty(report.Reason) ? "PPI_OrderPaused".Translate().ToString() : report.Reason;
                    return default;
                }
                var recipe = provider.Plan(context);
                if (recipe.Valid) return recipe;
                failure = "PPI_NoResource".Translate();
                return default;
            }
            catch (Exception error)
            {
                Log.ErrorOnce("[PPI] Bench mode " + operationId + " failed: " + error, GenText.StableStringHash(operationId));
                failure = "PPI_OrderPaused".Translate();
                return default;
            }
        }

        internal static string Check(ThingWithComps item, Pawn worker, Def ability, InfusionSource funding)
        {
            if (!InfusionRules.Eligible(item) || item.GetComp<InfusionComp>()?.Infused != false)
                return "PPI_InvalidWeapon".Translate();
            if (ability != null && PpiMod.IsBlocked(ability)) return "PPI_BlockedPsycast".Translate();
            if (!InfusionRules.HasCastAdapter(ability)) return "PPI_UnsupportedAbility".Translate();
            if (!InfusionRules.AllowedQuality(item, ability))
                return "PPI_WeaponLevelLimit".Translate(InfusionRules.EffectiveLevel(ability), InfusionRules.MaximumWeaponLevel(item));
            if (InfusionRules.Resource(funding) == null) return "PPI_NoResource".Translate();
            return InfusionRules.MasterIssue(worker, ability, funding);
        }

        internal bool CanWork(Pawn worker) => HasOrder && Powered && worker != null && master == worker
            && worker.Map == Map && weapon?.MapHeld == Map
            && (weapon.Spawned || worker.carryTracker.CarriedThing == weapon) && !weapon.IsForbidden(worker)
            && Check(weapon, worker, Ability, source) == null
            && ModeFailure(weapon, worker, Ability, mode, powerProviderId) == null
            && Material != null && BenchModeStillValid(worker);

        private bool BenchModeStillValid(Pawn worker)
        {
            if (benchModeId == null) return true;
            var provider = PpiApi.BenchMode(benchModeId);
            if (provider?.RecipeVersion != benchRecipeVersion) return false;
            try { return provider.Validate(new BenchModeContext(this, weapon, worker, Ability, source, mode)); }
            catch (Exception error)
            {
                Log.ErrorOnce("[PPI] Bench mode " + benchModeId + " failed: " + error, GenText.StableStringHash(benchModeId));
                return false;
            }
        }

        internal static string ModeFailure(ThingWithComps item, Pawn worker, Def ability, PowerMode mode, string id)
        {
            if (mode != PowerMode.Extension) return null;
            if (OriginalComa.RequiresDelay(ability)) return "PPI_UnsupportedAbility".Translate().ToString();
            var provider = PpiApi.PowerMode(id);
            if (provider == null) return "PPI_MissingMode".Translate(id).ToString();
            try
            {
                var report = provider.Validate(new PowerModeContext(item, ability, worker));
                if (report) return null;
                return string.IsNullOrEmpty(report.Reason) ? "PPI_CastUnavailable".Translate().ToString() : report.Reason;
            }
            catch (Exception error)
            {
                PpiApi.LogFailure(provider, error);
                return "PPI_CastUnavailable".Translate().ToString();
            }
        }

        internal void Work(int amount) => workLeft = Math.Max(0, workLeft - amount);

        internal bool Deposit(Pawn worker)
        {
            var carried = worker.carryTracker.CarriedThing;
            if (!CanWork(worker) || carried == null || carried.def != Material
                || carried.stackCount > IngredientsNeeded)
                return false;
            int count = carried.stackCount;
            return worker.carryTracker.innerContainer.TryTransferToContainer(carried, ingredients, count) == count;
        }

        internal bool Complete(Pawn worker)
        {
            if (workLeft != 0 || !CanWork(worker) || IngredientsNeeded != 0
                || ingredients.Any(item => item.def != Material)
                || ingredients.Sum(item => item.stackCount) != Price)
                return false;
            float paidValue = Material.BaseMarketValue * Price;
            if (!weapon.GetComp<InfusionComp>().Install(Ability, mode, source, paidValue, worker, powerProviderId)) return false;
            ingredients.ClearAndDestroyContents();
            Messages.Message("PPI_OrderDone".Translate(weapon.LabelCap), weapon, MessageTypeDefOf.PositiveEvent);
            ClearOrder();
            return true;
        }

        private void ClearOrder()
        {
            ReturnIngredients();
            abilityId = null;
            weapon = null;
            master = null;
            workLeft = 0;
            materialPrice = 0;
            materialId = null;
            benchModeId = null;
            benchRecipeVersion = 0;
        }

        private void ReturnIngredients()
        {
            if (Map != null && ingredients.Count > 0)
                ingredients.TryDropAll(Position, Map, ThingPlaceMode.Near);
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            ReturnIngredients();
            base.Destroy(mode);
        }
    }

    public sealed class WorkGiver_PsycastInfusion : WorkGiver_Scanner
    {
        public override ThingRequest PotentialWorkThingRequest => ThingRequest.ForDef(DefDatabase<ThingDef>.GetNamed("PPI_InfusionBench"));
        public override PathEndMode PathEndMode => PathEndMode.InteractionCell;

        public override Job JobOnThing(Pawn pawn, Thing thing, bool forced = false)
        {
            var bench = (InfusionBench)thing;
            if (!bench.CanWork(pawn) || !pawn.CanReserve(bench, ignoreOtherReservations: forced)
                || !pawn.CanReserveAndReach(bench.Weapon, PathEndMode.Touch, Danger.Some))
                return null;
            int left = bench.IngredientsNeeded;
            var materials = new List<LocalTargetInfo>();
            var counts = new List<int>();
            foreach (var stack in pawn.Map.listerThings.ThingsOfDef(bench.Material))
            {
                if (left == 0) break;
                int count = Math.Min(left, stack.stackCount);
                if (stack.IsForbidden(pawn) || !pawn.CanReserveAndReach(stack, PathEndMode.Touch, Danger.Some, 1, count))
                    continue;
                materials.Add(stack);
                counts.Add(count);
                left -= count;
                if (left == 0) break;
            }
            if (left != 0) return null;
            var job = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("PPI_PerformInfusion"), bench, bench.Weapon);
            job.targetQueueB = materials;
            job.countQueue = counts;
            return job;
        }
    }

    public sealed class JobDriver_PsycastInfusion : JobDriver
    {
        private InfusionBench Bench => (InfusionBench)job.targetA.Thing;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            if (!pawn.Reserve(job.targetA, job, errorOnFailed: errorOnFailed)
                || !pawn.Reserve(job.targetB, job, errorOnFailed: errorOnFailed))
                return false;
            for (int i = 0; i < (job.targetQueueB?.Count ?? 0); i++)
                if (!pawn.Reserve(job.targetQueueB[i], job, 1, job.countQueue[i], errorOnFailed: errorOnFailed)) return false;
            return true;
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOn(() => Bench?.CanWork(pawn) != true || Bench.Weapon != job.targetB.Thing);
            this.FailOnDespawnedOrNull(TargetIndex.A);
            var gotoWeapon = Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.Touch);
            var nextMaterial = Toils_General.Do(() =>
            {
                if (job.targetQueueB.NullOrEmpty())
                {
                    job.count = 1;
                    JumpToToil(gotoWeapon);
                    return;
                }
                job.targetC = job.targetQueueB[0];
                job.count = job.countQueue[0];
                job.targetQueueB.RemoveAt(0);
                job.countQueue.RemoveAt(0);
            });
            yield return nextMaterial;
            yield return Toils_Goto.GotoThing(TargetIndex.C, PathEndMode.Touch);
            yield return Toils_Haul.StartCarryThing(TargetIndex.C, failIfStackCountLessThanJobCount: true);
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.InteractionCell);
            yield return Toils_General.Do(() =>
            {
                if (!Bench.Deposit(pawn))
                    EndJobWith(JobCondition.Incompletable);
            });
            yield return Toils_Jump.Jump(nextMaterial);
            yield return gotoWeapon;
            yield return Toils_Haul.StartCarryThing(TargetIndex.B, failIfStackCountLessThanJobCount: true);
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.InteractionCell);
            yield return Toils_General.Do(() =>
            {
                if (!pawn.carryTracker.TryDropCarriedThing(Bench.OccupiedRect().CenterCell, ThingPlaceMode.Direct, out var item)
                    || item != Bench.Weapon || !pawn.Reserve(item, job))
                    EndJobWith(JobCondition.Incompletable);
            });
            var work = ToilMaker.MakeToil("PPIWork");
            work.defaultCompleteMode = ToilCompleteMode.Never;
            work.tickAction = () =>
            {
                Bench.Work(1);
                if (Bench.WorkLeft <= 0) ReadyForNextToil();
            };
            yield return work;
            yield return Toils_General.Do(() =>
            {
                if (!Bench.Complete(pawn))
                    EndJobWith(JobCondition.Incompletable);
            });
        }
    }

    internal sealed class InfusionWindow : Window
    {
        private readonly InfusionBench bench;
        private ThingWithComps item;
        private Pawn master;
        private Def selected;
        private Def pathFilter;
        private InfusionSource source;
        private PowerMode mode;
        private string powerProviderId;
        private string benchModeId;
        private string search = "";
        private bool showUnavailable;
        private Vector2 scroll;
        private int levelFilter;

        public InfusionWindow(InfusionBench bench)
        {
            this.bench = bench;
            forcePause = true;
            doCloseX = true;
        }

        public override Vector2 InitialSize => new Vector2(790, 580);

        private Pawn Worker => source == InfusionSource.Eltex ? master : bench.Map.mapPawns.FreeColonistsSpawned
            .Where(pawn => pawn.skills != null && !pawn.Dead && !pawn.Downed
                && !pawn.WorkTagIsDisabled(WorkTags.Crafting)
                && pawn.CanReach(bench, PathEndMode.InteractionCell, Danger.Some)
                && (item == null || pawn.CanReach(item, PathEndMode.Touch, Danger.Some)))
            .OrderByDescending(pawn => pawn.skills.GetSkill(SkillDefOf.Intellectual).Level).FirstOrDefault();

        public override void DoWindowContents(Rect rect)
        {
            Widgets.Label(new Rect(0, 0, rect.width - 35, 28), "PPI_BenchTitle".Translate());
            float half = (rect.width - 12) / 2;
            Choose(new Rect(0, 34, half, 30), item?.LabelCap.ToString() ?? "PPI_SelectWeapon".Translate().ToString(),
                bench.Map.listerThings.AllThings.OfType<ThingWithComps>().Where(thing =>
                    InfusionRules.Eligible(thing) && thing.GetComp<InfusionComp>()?.Infused == false),
                thing => thing.LabelCap, thing => item = thing);
            if (source == InfusionSource.Eltex)
                Choose(new Rect(half + 12, 34, half, 30), master?.LabelShortCap.ToString() ?? "PPI_SelectMaster".Translate().ToString(),
                bench.Map.mapPawns.FreeColonistsSpawned.Where(InfusionRules.CanSelectMaster),
                pawn => pawn.LabelShortCap, pawn => master = pawn, "PPI_NoPsycasters");
            Choose(new Rect(0, 70, half, 30), ("PPI_" + source).Translate(),
                Enum.GetValues(typeof(InfusionSource)).Cast<InfusionSource>().Where(value => InfusionRules.Resource(value) != null),
                value => ("PPI_" + value).Translate(), value => source = value);
            string modeLabel = mode == PowerMode.Extension ? PpiApi.PowerMode(powerProviderId)?.Label ?? powerProviderId
                : ("PPI_" + mode).Translate().ToString();
            var options = new[] { PowerMode.Time, PowerMode.Focus, PowerMode.Memory }
                .Select(value => (Mode: value, Label: ("PPI_" + value).Translate().ToString(), Provider: (string)null))
                .Concat(PpiApi.RegisteredPowerModes.Select(provider => (Mode: PowerMode.Extension, Label: provider.Label, Provider: provider.Id)));
            Choose(new Rect(half + 12, 70, half, 30), modeLabel, options, option => option.Label,
                option => { mode = option.Mode; powerProviderId = option.Provider; });

            search = Widgets.TextField(new Rect(0, 108, half, 29), search);
            var royaltyEntries = DefDatabase<AbilityDef>.AllDefsListForReading.Where(InfusionRules.HasCastAdapter)
                .Where(def => !VpeCatalog.ReplacesRoyalty(def)).ToList();
            var vpeEntries = VpeCatalog.Entries.Where(entry => InfusionRules.HasCastAdapter(entry.Definition)).ToList();
            Choose(new Rect(half + 12, 108, half, 29), levelFilter == 0 ? "PPI_AllLevels".Translate().ToString() : levelFilter.ToString(),
                new[] { 0 }.Concat(royaltyEntries
                    .Select(InfusionRules.EffectiveLevel).Concat(vpeEntries.Select(entry => InfusionRules.EffectiveLevel(entry.Definition)))
                    .Distinct().OrderBy(level => level)), value => value == 0 ? "PPI_AllLevels".Translate().ToString() : value.ToString(),
                value => levelFilter = value);
            bool fullCatalog = source == InfusionSource.Neuroformer;
            if (!fullCatalog)
                Widgets.CheckboxLabeled(new Rect(0, 143, half, 28), "PPI_ShowUnavailable".Translate(), ref showUnavailable);
            TooltipHandler.TipRegion(new Rect(0, 108, half, 29), "PPI_Search".Translate());
            if (vpeEntries.Count > 0)
                Choose(new Rect(half + 12, 143, half, 28), pathFilter?.LabelCap.ToString() ?? "PPI_AllPaths".Translate().ToString(),
                    new Def[] { null }.Concat(vpeEntries.Select(entry => entry.Path).Distinct().OrderBy(path => path.label)),
                    path => path?.LabelCap.ToString() ?? "PPI_AllPaths".Translate().ToString(), path =>
                    {
                        pathFilter = path;
                        if (pathFilter != null) showUnavailable = true;
                    });

            var catalog = royaltyEntries.Where(def => (levelFilter == 0 || InfusionRules.EffectiveLevel(def) == levelFilter)
                && def.LabelCap.RawText.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                && (fullCatalog || showUnavailable || (item == null || master == null ? InfusionRules.Supports(def) :
                    InfusionBench.Check(item, master, def, source) == null)))
                .OrderBy(InfusionRules.EffectiveLevel).ThenBy(def => def.label).ToList();
            var vpeCatalog = vpeEntries.Where(entry => (fullCatalog || showUnavailable
                    || (item == null || master == null ? InfusionRules.Supports(entry.Definition) :
                        InfusionBench.Check(item, master, entry.Definition, source) == null))
                && (levelFilter == 0 || InfusionRules.EffectiveLevel(entry.Definition) == levelFilter)
                && (pathFilter == null || entry.Path == pathFilter)
                && entry.Definition.LabelCap.RawText.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(entry => entry.Path.label).ThenBy(entry => entry.Level).ThenBy(entry => entry.Definition.label).ToList();
            if (pathFilter != null) catalog.Clear();
            var benchModes = PpiApi.RegisteredBenchModes.ToList();
            float listTop = 176;
            if (benchModes.Count > 0)
            {
                string standard = "PPI_StandardInfusion".Translate();
                Choose(new Rect(0, 176, half, 28), PpiApi.BenchMode(benchModeId)?.Label ?? standard,
                    new IBenchModeProvider[] { null }.Concat(benchModes), option => option?.Label ?? standard,
                    option => benchModeId = option?.Id);
                listTop += 34;
            }
            float listHeight = rect.height - listTop - 54;
            Widgets.BeginScrollView(new Rect(0, listTop, half, listHeight), ref scroll,
                new Rect(0, 0, half - 18, Math.Max(listHeight - 1, (catalog.Count + vpeCatalog.Count) * 32)));
            for (int i = 0; i < catalog.Count; i++)
            {
                var def = catalog[i];
                if (Widgets.ButtonText(new Rect(0, i * 32, half - 20, 30),
                    InfusionRules.EffectiveLevel(def) + " · " + def.LabelCap))
                {
                    selected = def;
                }
            }
            for (int i = 0; i < vpeCatalog.Count; i++)
            {
                var entry = vpeCatalog[i];
                if (Widgets.ButtonText(new Rect(0, (catalog.Count + i) * 32, half - 20, 30),
                    "VPE · " + InfusionRules.EffectiveLevel(entry.Definition) + " · " + entry.Definition.LabelCap))
                    selected = entry.Definition;
            }
            Widgets.EndScrollView();
            if (selected == null)
            {
                DrawOrderFooter(rect, half, "PPI_SelectPsycastToQueue".Translate());
                return;
            }

            var worker = Worker;
            string cause = item == null ? "PPI_SelectWeaponToQueue".Translate().ToString()
                : worker == null && source == InfusionSource.Eltex ? "PPI_SelectMasterToQueue".Translate().ToString()
                : InfusionBench.Check(item, worker, selected, source);
            cause ??= InfusionBench.ModeFailure(item, worker, selected, mode, powerProviderId);
            var recipe = cause == null
                ? bench.Plan(item, worker, selected, mode, source, benchModeId, out cause)
                : default;
            var price = recipe.Material == null ? "—" : recipe.Count + " × " + recipe.Material.LabelCap.ToString();
            int level = InfusionRules.CalculationLevel(selected);
            string payment;
            switch (mode)
            {
                case PowerMode.Time:
                    payment = "PPI_TimePreview".Translate(InfusionRules.Charges(level, item == null ? 2 : InfusionRules.Quality(item)),
                        (InfusionRules.RechargeTicks(selected, item == null ? 2 : InfusionRules.Quality(item)) / InfusionRules.Hour).ToString("0.#"));
                    break;
                case PowerMode.Focus:
                    float overridePrice = selected.GetModExtension<PsycastInfusionExtension>()?.focusPrice ?? -1f;
                    float focusPrice = selected is AbilityDef royalty ? royalty.PsyfocusCost
                        : VpeCatalog.Adapter?.FocusCost(worker, selected) ?? float.NaN;
                    float previewPrice = Math.Max(InfusionRules.MinimumFocusPrice, overridePrice >= 0 ? overridePrice : focusPrice * 100);
                    payment = "PPI_FocusPreview".Translate(float.IsNaN(previewPrice) || float.IsInfinity(previewPrice)
                        ? "—" : previewPrice.ToString("0.#"),
                        InfusionRules.Cooldown(level) / 60);
                    break;
                case PowerMode.Memory:
                    payment = "PPI_MemoryPreview".Translate(InfusionRules.Erosion(level), InfusionRules.Cooldown(level) / 60);
                    break;
                default:
                    payment = "";
                    if (cause == null)
                    {
                        var provider = PpiApi.PowerMode(powerProviderId);
                        try { payment = provider.Preview(new PowerModeContext(item, selected, worker), null); }
                        catch (Exception error) { PpiApi.LogFailure(provider, error); }
                    }
                    break;
            }
            string qualityNote = item != null && !InfusionRules.HasCastAdapter(selected)
                && !InfusionRules.AllowedQuality(item, selected)
                ? "\n" + "PPI_WeaponLevelLimit".Translate(InfusionRules.EffectiveLevel(selected), InfusionRules.MaximumWeaponLevel(item))
                : "";
            string work = recipe.WorkTicks > 0 ? "\n" + "PPI_WorkRequired".Translate(InfusionBench.FormatWork(recipe.WorkTicks)) : "";
            string description = selected.LabelCap + qualityNote + "\n\n" + selected.description + "\n\n" + price + work + "\n" + payment;
            Widgets.Label(new Rect(half + 12, listTop, half, Mathf.Max(0, listHeight - 52)), description);
            DrawOrderFooter(rect, half, cause);
        }

        private void DrawOrderFooter(Rect rect, float half, string cause)
        {
            float left = half + 12;
            Widgets.Label(new Rect(left, rect.height - 91, half, 47), cause ?? "PPI_QueueOrderHelp".Translate().ToString());
            bool clicked;
            bool guiWasEnabled = GUI.enabled;
            GUI.enabled = guiWasEnabled && cause == null;
            try
            {
                clicked = Widgets.ButtonText(new Rect(left, rect.height - 42, half, 35), "PPI_QueueOrder".Translate());
            }
            finally { GUI.enabled = guiWasEnabled; }
            if (!guiWasEnabled || !clicked || cause != null) return;
            if (bench.Queue(item, Worker, selected, mode, source, powerProviderId, benchModeId))
                Close();
            else
                Messages.Message("PPI_OrderQueueFailed".Translate(), MessageTypeDefOf.RejectInput, historical: false);
        }

        private static void Choose<T>(Rect rect, string label, IEnumerable<T> items, Func<T, string> option, Action<T> select,
            string emptyKey = "PPI_NoOptions")
        {
            if (!Widgets.ButtonText(rect, label)) return;
            var choices = items.Select(value => new FloatMenuOption(option(value), () => select(value))).ToList();
            if (choices.Count == 0) choices.Add(new FloatMenuOption(emptyKey.Translate(), null));
            Find.WindowStack.Add(new FloatMenu(choices));
        }
    }
}




