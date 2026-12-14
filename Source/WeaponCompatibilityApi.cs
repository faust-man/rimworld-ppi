using System;
using System.Collections.Generic;
using Verse;

namespace PersonaPsycastInfusion
{
    public readonly struct WeaponCompatibility
    {
        public bool Convertible { get; }
        public bool HasExternalPsycast { get; }
        public bool CompatibleExternalPsycast { get; }

        public WeaponCompatibility(bool convertible, bool hasExternalPsycast, bool compatibleExternalPsycast)
        {
            Convertible = convertible;
            HasExternalPsycast = hasExternalPsycast;
            CompatibleExternalPsycast = compatibleExternalPsycast;
        }
    }

    public interface IWeaponCompatibilityProvider
    {
        string Id { get; }
        WeaponCompatibility Check(ThingWithComps weapon);
    }

    public static partial class PpiApi
    {
        private static readonly Dictionary<string, IWeaponCompatibilityProvider> Weapons =
            new Dictionary<string, IWeaponCompatibilityProvider>(StringComparer.Ordinal);
        private static readonly HashSet<string> FailedWeaponProviders = new HashSet<string>(StringComparer.Ordinal);

        public static bool RegisterWeaponCompatibility(IWeaponCompatibilityProvider provider)
        {
            if (ValidId(provider?.Id) && Weapons.TryAdd(provider.Id, provider)) return true;
            Log.Error("[PPI] Invalid or duplicate weapon provider: " + provider?.Id);
            return false;
        }

        internal static bool ResolveWeaponCompatibility(ThingWithComps weapon, ref bool convertible, bool approved)
        {
            foreach (var provider in Weapons.Values)
            {
                if (FailedWeaponProviders.Contains(provider.Id)) continue;
                try
                {
                    var decision = provider.Check(weapon);
                    convertible |= decision.Convertible;
                    if (decision.HasExternalPsycast && !decision.CompatibleExternalPsycast && !approved) return false;
                }
                catch (Exception error)
                {
                    Log.ErrorOnce("[PPI] Weapon provider " + provider.Id + " failed: " + error, GenText.StableStringHash(provider.Id));
                    FailedWeaponProviders.Add(provider.Id);
                }
            }
            return true;
        }

        public static bool TryTransferInfusion(ThingWithComps previous, ThingWithComps replacement)
        {
            var infusion = previous?.GetComp<InfusionComp>();
            var candidate = replacement?.GetComp<InfusionComp>();
            return infusion != null && candidate != null && infusion.TransferTo(candidate);
        }
    }
}
