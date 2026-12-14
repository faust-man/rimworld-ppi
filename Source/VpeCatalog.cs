using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace PersonaPsycastInfusion
{
    internal sealed class VpeCatalogEntry
    {
        internal Def Definition { get; }
        internal Def Path { get; }
        internal int Level { get; }

        internal VpeCatalogEntry(Def definition, Def path, int level)
        {
            Definition = definition;
            Path = path;
            Level = level;
        }
    }

    internal static class VpeCatalog
    {
        private const string PackageId = "vanillaexpanded.vpsycastse";
        private const string SavePrefix = "VPE:";
        private static IReadOnlyList<VpeCatalogEntry> entries;
        private static Dictionary<string, VpeCatalogEntry> byName;
        internal static IVpeCastAdapter Adapter { get; set; }

        internal static Def Resolve(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (!id.StartsWith(SavePrefix, StringComparison.Ordinal))
                return DefDatabase<AbilityDef>.GetNamedSilentFail(id);
            return Entry(id.Substring(SavePrefix.Length))?.Definition;
        }

        internal static string SaveId(Def def) => def is AbilityDef ? def.defName : SavePrefix + def.defName;

        internal static int Level(Def def) => Entry(def.defName)?.Level ?? 0;

        internal static bool ReplacesRoyalty(AbilityDef def)
        {
            if (def.modContentPack?.PackageId != "ludeon.rimworld.royalty") return false;
            string name = def.defName;
            if (name == "EntropyDump") name = "NeuralHeatDump";
            if (name == "BulletShield") name = "Skipshield";
            return Entries.Any(entry => string.Equals(entry.Definition.defName, "VPE_" + name,
                StringComparison.OrdinalIgnoreCase));
        }

        private static VpeCatalogEntry Entry(string defName)
        {
            if (byName == null) byName = Entries.ToDictionary(entry => entry.Definition.defName);
            return byName.TryGetValue(defName, out var value) ? value : null;
        }

        internal static IReadOnlyList<VpeCatalogEntry> Entries
        {
            get
            {
                if (entries != null) return entries;
                if (!ModsConfig.IsActive(PackageId)) return entries = Array.Empty<VpeCatalogEntry>();
                try
                {
                    return entries = Read().ToArray();
                }
                catch (Exception error)
                {
                    Log.Warning("[PPI] VPE catalog unavailable: " + error.Message);
                    return entries = Array.Empty<VpeCatalogEntry>();
                }
            }
        }

        private static IEnumerable<VpeCatalogEntry> Read()
        {
            Type defType = AccessTools.TypeByName("VEF.Abilities.AbilityDef");
            Type extensionType = AccessTools.TypeByName("VanillaPsycastsExpanded.AbilityExtension_Psycast");
            if (defType == null || extensionType == null) yield break;

            var database = typeof(DefDatabase<>).MakeGenericType(defType);
            var definitions = (IEnumerable)database.GetProperty("AllDefsListForReading", BindingFlags.Public | BindingFlags.Static)
                .GetValue(null);
            var path = AccessTools.Field(extensionType, "path");
            var level = AccessTools.Field(extensionType, "level");
            foreach (Def definition in definitions)
            {
                var extension = definition.modExtensions?.FirstOrDefault(extensionType.IsInstanceOfType);
                if (extension == null || !(path.GetValue(extension) is Def branch)) continue;
                yield return new VpeCatalogEntry(definition, branch, Math.Max(1, (int)level.GetValue(extension)));
            }
        }
    }

    internal interface IVpeCastAdapter
    {
        bool Supports(Def def);
        bool HasOriginalComa(Def def);
        int MasterLevel(Pawn master);
        bool Knows(Pawn master, Def def);
        float FocusCost(Pawn pawn, Def def);
        float BaseEntropyGain(Def def);
        Gizmo GetGizmo(InfusionComp source, Pawn pawn, Def def);
        bool Validate(InfusionComp source, Pawn pawn, LocalTargetInfo target, LocalTargetInfo secondary = default);
        int WarmupTicks(InfusionComp source, Pawn pawn);
        bool ReserveTarget(Def def);
        bool ApproachesTarget(Def def);
        void BeginWarmup(InfusionComp source, Pawn pawn);
        bool Activate(InfusionComp source, Pawn pawn, LocalTargetInfo target, bool confirmed, LocalTargetInfo secondary = default);
        Job TryNpcCast(InfusionComp source, Pawn pawn, Pawn target);
    }

    public sealed class JobDriver_ItemVpeCast : JobDriver
    {
        private InfusionComp Source => (job.targetB.Thing as ThingWithComps)?.GetComp<InfusionComp>();
        private IVpeCastAdapter Adapter => VpeCatalog.Adapter;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            var source = Source;
            if (source == null || Adapter == null || !Adapter.Validate(source, pawn, job.targetA, job.targetC)) return false;
            if (!Adapter.ReserveTarget(source.PsycastDefinition)) return true;
            return (job.targetA.Thing == pawn || pawn.Reserve(job.targetA, job, errorOnFailed: errorOnFailed))
                && (!job.targetC.IsValid || job.targetC.Thing == pawn || pawn.Reserve(job.targetC, job, errorOnFailed: errorOnFailed));
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOn(() => Source == null || Adapter == null || !Adapter.Validate(Source, pawn, job.targetA, job.targetC));
            if (Adapter?.ApproachesTarget(Source?.PsycastDefinition) == true && job.targetA.Thing != pawn)
                yield return Toils_Goto.Goto(TargetIndex.A, PathEndMode.Touch);
            int duration = Math.Max(0, Adapter?.WarmupTicks(Source, pawn) ?? 0);
            if (duration > 0)
            {
                var warmup = Toils_General.Wait(duration, TargetIndex.A).WithProgressBarToilDelay(TargetIndex.A);
                warmup.AddPreInitAction(() => Adapter?.BeginWarmup(Source, pawn));
                yield return warmup;
            }
            yield return Toils_General.Do(() =>
            {
                if (Adapter?.Activate(Source, pawn, job.targetA, job.count == 1, job.targetC) != true)
                    EndJobWith(JobCondition.Incompletable);
            });
        }
    }
}
