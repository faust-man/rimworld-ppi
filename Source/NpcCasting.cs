using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace PersonaPsycastInfusion
{
    [HarmonyPatch(typeof(JobGiver_AIFightEnemy), "TryGiveJob")]
    internal static class NpcCasting
    {
        private static void Postfix(Pawn pawn, ref Job __result)
        {
            if (!InfusionRules.Settings.allowNpcCasting || __result?.def != JobDefOf.AttackMelee) return;
            var item = pawn.equipment?.Primary?.GetComp<InfusionComp>();
            var cast = item?.TryNpcCast(pawn, __result.targetA.Pawn);
            if (cast != null) __result = cast;
        }
    }
}
