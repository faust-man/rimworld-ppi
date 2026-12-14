using System;
using RimWorld;
using UnityEngine;
using Verse;

namespace PersonaPsycastInfusion
{
    [StaticConstructorOnStartup]
    internal sealed class FocusDisplay : Gizmo
    {
        private static readonly Texture2D Full = SolidColorMaterials.NewSolidColorTexture(new Color(0.52f, 0.32f, 0.68f));
        private static readonly Texture2D Empty = SolidColorMaterials.NewSolidColorTexture(new Color(0.11f, 0.10f, 0.13f));
        private readonly InfusionComp infusion;

        internal FocusDisplay(InfusionComp infusion) => this.infusion = infusion;
        public override float GetWidth(float maxWidth) => Math.Min(146, maxWidth);

        public override GizmoResult GizmoOnGUI(Vector2 topLeft, float maxWidth, GizmoRenderParms parms)
        {
            var outer = new Rect(topLeft.x, topLeft.y, GetWidth(maxWidth), 75);
            Widgets.DrawWindowBackground(outer);
            var contents = outer.ContractedBy(5);
            var bar = new Rect(contents.x, contents.y + 23, contents.width, 22);
            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(new Rect(contents.x, contents.y, contents.width, 22), "PPI_WeaponFocus".Translate());
            Widgets.FillableBar(bar, infusion.FocusStored / infusion.FocusCapacity, Full, Empty, false);
            Widgets.Label(bar, infusion.FocusStored.ToString("0.#") + " / " + infusion.FocusCapacity);
            Text.Anchor = TextAnchor.UpperLeft;
            var button = new Rect(contents.x, contents.yMax - 19, contents.width, 19);
            if (Widgets.ButtonText(button, (infusion.FocusPaused ? "PPI_Resume" : "PPI_Pause").Translate()))
                infusion.ToggleFocus();
            Text.Font = GameFont.Small;
            return new GizmoResult(GizmoState.Clear);
        }
    }

    public sealed class FocusRechargeLock : HediffWithComps
    {
        private const string Name = "PPI_FocusRechargeLock";
        private ThingWithComps source;
        private InfusionComp Infusion => source?.GetComp<InfusionComp>();
        public override bool ShouldRemove => Infusion?.Wearer != pawn || Infusion.FocusLockRemaining <= 0;
        public override string LabelInBrackets => Infusion == null ? "" : Infusion.FocusLockRemaining.ToStringTicksToPeriod();

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref source, "infusedWeapon");
        }

        internal static void Refresh(Pawn pawn, InfusionComp weapon)
        {
            if (pawn == null || pawn.Dead) return;
            var indicator = InfusionHealth.Find<FocusRechargeLock>(pawn, Name);
            if (weapon.FocusLockRemaining <= 0 || weapon.Wearer != pawn)
            {
                if (indicator?.source == weapon.parent) pawn.health.RemoveHediff(indicator);
                return;
            }
            if (indicator == null) indicator = InfusionHealth.Add<FocusRechargeLock>(pawn, Name);
            indicator.source = weapon.parent;
        }

        internal static void Remove(Pawn pawn, InfusionComp weapon)
        {
            var indicator = InfusionHealth.Find<FocusRechargeLock>(pawn, Name);
            if (indicator?.source == weapon.parent) pawn.health.RemoveHediff(indicator);
        }
    }
}

