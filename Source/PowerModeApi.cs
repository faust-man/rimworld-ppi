using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace PersonaPsycastInfusion
{
    public readonly struct PowerModeContext
    {
        public ThingWithComps Weapon { get; }
        public Def Definition { get; }
        public AbilityDef Ability => Definition as AbilityDef;
        public Pawn Pawn { get; }
        public LocalTargetInfo Target { get; }
        public int Quality { get; }
        public int EffectiveLevel { get; }
        public int CalculationLevel { get; }

        internal PowerModeContext(ThingWithComps weapon, Def ability, Pawn pawn, LocalTargetInfo target = default)
        {
            Weapon = weapon;
            Definition = ability;
            Pawn = pawn;
            Target = target;
            Quality = InfusionRules.Quality(weapon);
            EffectiveLevel = InfusionRules.EffectiveLevel(ability);
            CalculationLevel = InfusionRules.CalculationLevel(ability);
        }
    }

    public sealed class PowerModeState : IExposable
    {
        private Dictionary<string, double> numbers = new Dictionary<string, double>();
        private List<string> numberKeys;
        private List<double> numberValues;

        internal PowerModeState Copy() => new PowerModeState
        {
            numbers = new Dictionary<string, double>(numbers)
        };

        public double Get(string key) => numbers.TryGetValue(key, out var value) ? value : 0;

        public void Set(string key, double value)
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentException("State key is required.", nameof(key));
            if (double.IsNaN(value) || double.IsInfinity(value))
                throw new ArgumentOutOfRangeException(nameof(value));
            numbers[key] = value;
        }

        public void ExposeData()
        {
            Scribe_Collections.Look(ref numbers, "numbers", LookMode.Value, LookMode.Value, ref numberKeys, ref numberValues);
            if (numbers == null) numbers = new Dictionary<string, double>();
        }
    }

    public interface IPowerModeProvider
    {
        string Id { get; }
        int StateVersion { get; }
        string Label { get; }
        AcceptanceReport Validate(PowerModeContext context);
        PowerModeState CreateState(PowerModeContext context);
        string Preview(PowerModeContext context, PowerModeState state);
        void Advance(PowerModeContext context, PowerModeState state, int elapsedTicks);
        AcceptanceReport CanCast(PowerModeContext context, PowerModeState state);
        string Warning(PowerModeContext context, PowerModeState state);
        bool TryPay(PowerModeContext context, PowerModeState state, out Action afterEffect);
        PowerModeState Migrate(PowerModeState previous, int version);
    }

    public interface ISynchronizationProfileProvider
    {
        string PowerModeId { get; }
        bool TryGetModifier(PowerModeContext context, float synchronization, StatDef stat, out float offset, out float factor);
    }

    public static partial class PpiApi
    {
        private static readonly Dictionary<string, IPowerModeProvider> PowerModes =
            new Dictionary<string, IPowerModeProvider>(StringComparer.Ordinal);
        private static readonly Dictionary<string, ISynchronizationProfileProvider> Profiles =
            new Dictionary<string, ISynchronizationProfileProvider>(StringComparer.Ordinal);

        public static bool RegisterSynchronizationProfile(ISynchronizationProfileProvider provider)
        {
            if (provider != null && !string.IsNullOrWhiteSpace(provider.PowerModeId)
                && Profiles.TryAdd(provider.PowerModeId, provider))
                return true;
            Log.Error("[PPI] Missing or duplicate synchronization profile ID: " + provider?.PowerModeId);
            return false;
        }

        internal static ISynchronizationProfileProvider Profile(string id) =>
            id != null && Profiles.TryGetValue(id, out var profile) ? profile : null;

        public static bool RegisterPowerMode(IPowerModeProvider provider)
        {
            string id = provider?.Id;
            if (!ValidId(id) || provider.StateVersion < 1)
            {
                Log.Error("[PPI] Power mode registration requires a packageId:modeName ID and a positive state version.");
                return false;
            }
            if (PowerModes.TryAdd(id, provider)) return true;
            Log.Error("[PPI] Duplicate power mode ID: " + id);
            return false;
        }

        internal static IEnumerable<IPowerModeProvider> RegisteredPowerModes => PowerModes.Values;

        internal static IPowerModeProvider PowerMode(string id) =>
            id != null && PowerModes.TryGetValue(id, out var mode) ? mode : null;

        private static bool ValidId(string id) => !string.IsNullOrWhiteSpace(id)
            && id.Count(character => character == ':') == 1 && !id.StartsWith(":") && !id.EndsWith(":");

        internal static void LogFailure(IPowerModeProvider provider, Exception error) =>
            Log.ErrorOnce("[PPI] Power mode " + provider.Id + " failed: " + error, GenText.StableStringHash(provider.Id));
    }
}


