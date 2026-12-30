using System;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Interop.AI.Data;
using HarmonyLib;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        private static class Upgrade
        {
            private static readonly Type Helper=AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticAgreementHelper");
            internal static readonly System.Reflection.MethodInfo Fill=Helper==null?null:
                AccessTools.Method(Helper,"FillUpgradedAgreements");
        }

        // The game's public agreement levels are value types. Upgrade a copy in
        // each category and let the installed rules clamp it to this relationship.
        internal static AgreementLevelsDto ReadUpgrades(DiplomaticAgreementInfo a)
        {
            if (Upgrade.Fill==null || !typeof(Agreements).IsValueType)return null;
            try
            {
                string Next(AgreementCategory category)
                {
                    object[] args={category,a.CurrentAgreements,a.LowestAgreementsForCurrentState,a.HighestAgreementForCurrentState};
                    Upgrade.Fill.Invoke(null,args);
                    var result=(Agreements)args[1];
                    int now=a.CurrentAgreements.GetLevel(category);
                    if (result.GetLevel(category)<=now || result.GetLevel(category)>a.HighestAgreementForCurrentState.GetLevel(category))return "";
                    string label=ReadAgreementLevels(result).Level(category.ToString());
                    return label=="Unknown" || label=="Count"?"":label;
                }
                return new AgreementLevelsDto
                {
                    Military=Next(AgreementCategory.Military),Economical=Next(AgreementCategory.Economical),
                    Cultural=Next(AgreementCategory.Cultural),Information=Next(AgreementCategory.Information)
                };
            }
            catch { CaptureDiagnostics.Unavailable(); return null; }
        }
    }
}
