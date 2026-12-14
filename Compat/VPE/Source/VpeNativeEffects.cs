using System;
using System.Collections.Generic;
using System.Linq;
using VanillaPsycastsExpanded;
using VEF.Abilities;
using Verse;

using VefAbilityDef = VEF.Abilities.AbilityDef;

namespace PersonaPsycastInfusion
{
    internal static class VpeNativeEffects
    {
        private const string ApproachJob = "VFEA_GotoTargetAndUseAbility";

        // These effects can run with a weapon-owned ability. Their gameplay state
        // lives on the affected pawns, objects or map after Cast returns.
        private static readonly Dictionary<string, string> Reviewed = new Dictionary<string, string>
        {
            { "VPE_GroupLink", "Ability_GroupLink" },
            { "VPE_PsychicShock", "Ability_PsychicShock" },
            { "VPE_BerserkPulse", "Ability_BerserkPulse" },
            { "VPE_PlantTimeskip", "Ability_MaturePlants" },
            { "VPE_TimeSphere", "Ability_TimeSphere" },
            { "VPE_Flameball", "Ability_ShootProjectile" },
            { "VPE_BreatheFlame", "Ability_ShootProjectile" },
            { "VPE_MeteorShower", "Ability_Skyfallers" },
            { "VPE_FireBeam", "Ability_OrbitalStrike" },
            { "VPE_FlameTornado", "Ability_FireTornado" },
            { "VPE_IceBlock", "Ability_IceBlock" },
            { "VPE_IceWall", "Ability_IceWall" },
            { "VPE_IceCrystal", "Ability_SpawnBuilding" },
            { "VPE_HeatFocus", "Ability_HeatFocus" },
            { "VPE_BendProbability", "Ability_RandomEvent" },
            { "VPE_LocationSwap", "Ability_LocationSwap" },
            { "VPE_HealthSwap", "Ability_HealthSwap" },
            { "VPE_LuckTransfer", "Ability_LuckTransfer" },
            { "VPE_StealVitality", "Ability_StealVitality" },
            { "VPE_Enthrall", "Ability_SpawnSkeleton" },
            { "VPE_ParalysisPulse", "Ability_ParalysisPulse" },
            { "VPE_Darkness", "Ability_Spawn" },
            { "VPE_Skipshield", "Ability_Spawn" },
            { "VPE_SolarPinhole", "Ability_Spawn" },
            { "VPE_Chunkskip", "Ability_Chunkskip" },
            { "VPE_Skip", "Ability_Teleport" },
            { "VPE_Waterskip", "Ability_Waterskip" },
            { "VPE_Wallraise", "Ability_Wallraise" },
            { "VPE_Smokepop", "Ability_Smokepop" },
            { "VPE_Thunderbolt", "Ability_Thunderbolt" },
            { "VPE_Vortex", "Ability_SpawnBuilding" },
            { "VPE_Flashstorm", "Ability_Flashstorm" },
            { "VPE_Haywire", "Ability_AffectMechs" },
            { "VPE_BrambleMaze", "Ability_Spawn" },
            { "VPE_TreeSprout", "Ability_Spawn" },
            { "VPE_Shrineshield", "Ability_ShrineShield" },
            { "VPE_SummonPack", "Ability_SummonPack" },
            { "VPE_WordofTrust", "Ability_WordOf" },
            { "VPE_WordofProductivity", "Ability_WordOf" },
            { "VPE_WordofAlliance", "Ability_GoodwillImpact" },
            { "VPE_WordofPain", "Ability_WordOf" },
            { "VPE_WordofProtection", "Ability_WordOf" },
            { "VPE_WordofForetelling", "Ability_WordOf" },
            { "VPE_CraftTimeskip", "Ability_Finish" },
            { "VPE_TimeReversal", "Ability_Blank" },
            { "VPE_WordofJoy", "Ability_WordOf" },
            { "VPE_WordofLove", "Ability_WordOf" },
            { "VPE_WordofInspiration", "Ability_WordOf" },
            { "VPE_Bliss", "Ability_Blank" },
            { "VPE_EnergyDump", "Ability_Blank" },
            { "VPE_SkillRoll", "Ability_Skillroll" },
            { "VPE_WordofFear", "Ability_WordOf" },
            { "VPE_Deathshield", "Ability_Blank" },
            { "VPE_WordofHealing", "Ability_WordOf" },
            { "VPE_Stabilize", "Ability_Blank" },
            { "VPE_WordofImmunity", "Ability_WordOf" },
            { "VPE_RegrowLimbs", "Ability_Blank" },
            { "VPE_Recharge", "Ability_Recharge" },
            { "VPE_EnchantQuality", "Ability_IncreaseQuality" },
            { "VPE_Mend", "Ability_Mend" },
            { "VPE_Power", "Ability_Power" },
            { "VPE_WordofProgress", "Ability_WordOf" },
            { "VPE_ReverseEngineer", "Ability_ReverseEngineer" },
            { "VPE_WordofAnimals", "Ability_Animal" },
        };

        internal static bool IsReviewed(VefAbilityDef def)
        {
            Type type = def.abilityClass;
            return type != null && Reviewed.TryGetValue(def.defName, out string expected)
                && type.Name == expected
                && (type.Assembly == typeof(Ability_Blank).Assembly
                    || type.Assembly == typeof(AbilityExtension_Psycast).Assembly)
                && !def.needsTickingInterval
                && (!def.needsTicking || def.defName == "VPE_IceCrystal" || def.defName == "VPE_SolarPinhole"
                    || def.defName == "VPE_Chunkskip" || def.defName == "VPE_Waterskip" || def.defName == "VPE_Skip"
                    || def.defName == "VPE_Wallraise" || def.defName == "VPE_Smokepop")
                && (def.jobDef == null || ApproachesTarget(def));
        }

        internal static bool ApproachesTarget(VefAbilityDef def) => def.jobDef?.defName == ApproachJob;

        internal static bool PlacementInBounds(VefAbilityDef def, IntVec3 cell, Map map)
        {
            switch (def.defName)
            {
                case "VPE_IceBlock": return CellRect.CenteredOn(cell, 5, 5).Cells.All(position => position.InBounds(map));
                case "VPE_IceWall": return GenRadial.RadialCellsAround(cell, 5, 5.9f).All(position => position.InBounds(map));
                default: return true;
            }
        }
    }
}
