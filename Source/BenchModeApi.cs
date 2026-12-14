using System;
using System.Collections.Generic;
using Verse;

namespace PersonaPsycastInfusion
{
    public readonly struct BenchModeContext
    {
        public InfusionBench Bench { get; }
        public ThingWithComps Weapon { get; }
        public Pawn Master { get; }
        public Def Psycast { get; }
        public InfusionSource Source { get; }
        public PowerMode Power { get; }

        internal BenchModeContext(InfusionBench bench, ThingWithComps weapon, Pawn master, Def psycast,
            InfusionSource source, PowerMode power)
        {
            Bench = bench;
            Weapon = weapon;
            Master = master;
            Psycast = psycast;
            Source = source;
            Power = power;
        }
    }

    public readonly struct BenchModeRecipe
    {
        public ThingDef Material { get; }
        public int Count { get; }
        public int WorkTicks { get; }

        public BenchModeRecipe(ThingDef material, int count, int workTicks)
        {
            Material = material;
            Count = count;
            WorkTicks = workTicks;
        }

        internal bool Valid => Material != null && Material.category == ThingCategory.Item && Count > 0 && WorkTicks > 0;
    }

    public interface IBenchModeProvider
    {
        string Id { get; }
        string Label { get; }
        int RecipeVersion { get; }
        AcceptanceReport Validate(BenchModeContext context);
        BenchModeRecipe Plan(BenchModeContext context);
    }

    public static partial class PpiApi
    {
        private static readonly Dictionary<string, IBenchModeProvider> BenchModes =
            new Dictionary<string, IBenchModeProvider>(StringComparer.Ordinal);

        public static bool RegisterBenchMode(IBenchModeProvider provider)
        {
            if (provider?.RecipeVersion > 0 && ValidId(provider.Id) && BenchModes.TryAdd(provider.Id, provider)) return true;
            Log.Error("[PPI] Invalid or duplicate bench mode: " + provider?.Id);
            return false;
        }

        internal static IEnumerable<IBenchModeProvider> RegisteredBenchModes => BenchModes.Values;
        internal static IBenchModeProvider BenchMode(string id) =>
            id != null && BenchModes.TryGetValue(id, out var provider) ? provider : null;
    }
}
