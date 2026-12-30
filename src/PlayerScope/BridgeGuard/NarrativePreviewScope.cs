#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // UI.NarrativeChoiceItem receives the visible, enabled-content list from
    // Synchronize_NarrativeEvent. The simulation preview itself sees the full
    // definition, including content absent from that list.
    public static class NarrativePreviewScope
    {
        public const string AxisEffect="SimulationEventEffect_ModifyIdeologicalAxis";

        private static bool SingleName(NarrativeEffectDto row,string name) =>
            !string.IsNullOrWhiteSpace(name) && row.DefinitionNames?.Count==1 && row.DefinitionNames[0]==name;

        // Never join a preview to a different choice, order of effects or axis.
        // Keep zero deltas in the visible list. They do not imply a movement.
        public static bool SameEffects(NarrativeChoiceDto menu,NarrativeChoiceDetailDto detail)
        {
            if (menu?.Effects==null || detail?.Effects==null || detail.ChoiceIndex!=menu.ChoiceIndex ||
                (detail.FailureFlags!="Disable" && detail.Failure!=null) ||
                (detail.Failure!=null && string.IsNullOrWhiteSpace(detail.Failure)) ||
                menu.FailureFlags!=detail.FailureFlags || menu.Effects.Count!=detail.Effects.Count)return false;
            for (int i=0;i<detail.Effects.Count;i++)
            {
                var row=menu.Effects[i];
                var f=detail.Effects[i];
                if (row==null || f==null || string.IsNullOrWhiteSpace(row.Kind) || f.EffectType!=row.Kind)return false;
                if (row.Kind==AxisEffect)
                {
                    if (!SingleName(row,f.AxisName) || !f.AxisDelta.HasValue || f.AxisDelta!=row.Amount)return false;
                }
                else if (f.AxisName!=null || f.AxisDelta.HasValue)return false;
                bool status=row.Kind=="SimulationEventEffect_ApplyStatus" ||
                    row.Kind=="SimulationEventEffect_AddSettlementEventStatus";
                if (status)
                {
                    if (!SingleName(row,f.StatusName) ||
                        f.StatusDurationIsPermanent==true && f.StatusDuration.HasValue ||
                        f.StatusDurationIsPermanent!=true && f.StatusDuration.HasValue!=(f.StatusDurationIsPermanent==false) ||
                        f.StatusDuration<0 || f.StatusDuration==int.MaxValue ||
                        row.DurationIsPermanent.HasValue && row.DurationIsPermanent!=f.StatusDurationIsPermanent ||
                        row.EffectiveDurationTurns.HasValue && row.EffectiveDurationTurns!=f.StatusDuration)return false;
                }
                else if (f.StatusName!=null || f.StatusDuration.HasValue || f.StatusDurationIsPermanent.HasValue)return false;
            }
            return true;
        }

        // The native tooltip target is bound only after a visible axis effect
        // has contributed text. The full definition cannot grant this access.
        public static bool HasTooltip(NarrativeChoiceDetailDto choice) =>
            choice?.Effects?.Exists(x=>x!=null && x.EffectType==AxisEffect &&
                !string.IsNullOrWhiteSpace(x.AxisName) && x.AxisDelta.HasValue &&
                !string.IsNullOrWhiteSpace(x.Localization))==true;

        private static bool SameRuler(EmpireCompleteHumanView view,NarrativeIdeologyShiftDto shift)
        {
            var axes=view?.CultureAndCivics?.IdeologicalAxes;
            if (axes==null || string.IsNullOrWhiteSpace(shift.AxisName) ||
                string.IsNullOrWhiteSpace(shift.CurrentOrientation) || string.IsNullOrWhiteSpace(shift.PreviewOrientation) ||
                !(shift.CurrentSection>=0) || !(shift.PreviewSection>=0) ||
                !shift.CurrentValue.HasValue || !shift.PreviewValue.HasValue ||
                shift.CurrentValue==shift.PreviewValue)return false;
            IdeologicalAxisDto found=null;
            foreach (var axis in axes)
            {
                if (axis==null || axis.AxisName!=shift.AxisName)continue;
                if (found!=null)return false;
                found=axis;
            }
            return found!=null && found.Value==shift.CurrentValue && found.SectionIndex==shift.CurrentSection &&
                found.OrientationName==shift.CurrentOrientation;
        }

        public static bool Allowed(EmpireCompleteHumanView view,NarrativeChoiceDto menu,NarrativeChoiceDetailDto detail)
        {
            if (!SameEffects(menu,detail) || detail.IdeologyShifts==null ||
                detail.LostEffectLines==null || detail.NewEffectLines==null ||
                detail.LostCostModifierLines==null || detail.NewCostModifierLines==null)return false;
            bool aggregate=detail.LostEffectLines.Count!=0 || detail.NewEffectLines.Count!=0 ||
                detail.LostCostModifierLines.Count!=0 || detail.NewCostModifierLines.Count!=0;
            if (detail.IdeologyShifts.Count==0)return !aggregate;
            if (!HasTooltip(detail))return false;
            bool changedSection=false;
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach (var shift in detail.IdeologyShifts)
            {
                if (shift==null || !SameRuler(view,shift) || !seen.Add(shift.AxisName) ||
                    !detail.Effects.Exists(e=>e.EffectType==AxisEffect && e.AxisName==shift.AxisName && e.AxisDelta!=0))
                    return false;
                if (shift.CurrentOrientation!=shift.PreviewOrientation || shift.CurrentSection!=shift.PreviewSection)
                    changedSection=true;
            }
            return !aggregate || changedSection;
        }
    }
}
