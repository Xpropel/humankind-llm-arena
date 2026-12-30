using System;
using HumankindArena.Contracts;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AISettlement = Amplitude.Mercury.Interop.AI.Entities.Settlement;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        private static void ExtractCityToggledAffinityStatus(EraAndCultureState ec, AIEmpire me, string orient, Action<string, int> timer)
        {
            bool isBuilder = string.Equals(orient, "Builder", StringComparison.OrdinalIgnoreCase);
            AISettlement chosen = null;
            if (me.Settlements != null)
            {
                for (int i = 0; i < me.Settlements.Length; i++)
                {
                    var s = me.Settlements[i];
                    if (s == null || s.Empire == null || s.Empire.EmpireIndex != me.EmpireIndex || s.SettlementStatus.ToString() != "City") continue;
                    if (chosen == null) chosen = s;
                    bool on = isBuilder ? s.BuilderAffinityInfo.IsToggledOn : s.ScientistAffinityInfo.IsToggledOn;
                    if (on) { chosen = s; break; }
                }
            }
            if (chosen == null) return;
            if (isBuilder)
            {
                var b = chosen.BuilderAffinityInfo;
                WriteToggledModeStatus(ec, timer, b.IsToggledOn, b.RemainingCooldownDuration, b.CooldownDuration, b.ActiveDurationMaximum, b.ActiveDurationMinimum, b.RemainingActiveDuration, b.RemainingMinimumActiveDuration, b.IndustryMode.FailureFlags.ToString());
            }
            else
            {
                var sc = chosen.ScientistAffinityInfo;
                WriteToggledModeStatus(ec, timer, sc.IsToggledOn, sc.RemainingCooldownDuration, sc.CooldownDuration, sc.ActiveDurationMaximum, sc.ActiveDurationMinimum, sc.RemainingActiveDuration, sc.RemainingMinimumActiveDuration, sc.ScienceMode.FailureFlags.ToString());
            }
        }

        private static void WriteToggledModeStatus(EraAndCultureState ec, Action<string, int> timer, bool toggledOn, int remCd, int cdDur, int actMax, int actMin, int remAct, int remMinAct, string flags)
        {
            ec.AffinityStatus["IsToggledOn"] = toggledOn.ToString();
            timer("CooldownTurns", remCd);
            timer("CooldownDuration", cdDur);
            timer("ActiveDurationMaximum", actMax);
            timer("ActiveDurationMinimum", actMin);
            if (toggledOn)
            {
                timer("ActiveTurnsRemaining", remAct);
                timer("MinActiveLockTurns", remMinAct);
            }
            ec.AffinityStatus["FailureFlags"] = flags;
        }
    }
}
