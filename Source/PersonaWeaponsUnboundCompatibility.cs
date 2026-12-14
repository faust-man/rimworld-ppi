using HarmonyLib;
using Verse;

namespace PersonaPsycastInfusion
{
    internal static class PersonaWeaponsUnboundCompatibility
    {
        internal static void Install(Harmony harmony)
        {
            if (!ModsConfig.IsActive("shunter.personaweaponsunbound")) return;
            var type = AccessTools.TypeByName("PersonaWeaponsUnbound.WeaponDefConversion");
            if (type == null) return;
            var transfer = AccessTools.Method(type, "TransferArt", new[] { typeof(Thing), typeof(Thing) });
            if (transfer == null) return;
            harmony.Patch(transfer, postfix: new HarmonyMethod(typeof(PersonaWeaponsUnboundCompatibility), nameof(Transfer)));
        }

        private static void Transfer(Thing __0, Thing __1)
        {
            if (__0 is ThingWithComps previous && __1 is ThingWithComps replacement)
                PpiApi.TryTransferInfusion(previous, replacement);
        }
    }
}
