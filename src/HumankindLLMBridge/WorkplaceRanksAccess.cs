using System;
using System.Linq;
using System.Reflection;
using Amplitude;
using Amplitude.Framework.Simulation;
using Amplitude.Mercury.Data.Simulation;
using HarmonyLib;
using HumankindArena.PlayerScope;

namespace HumankindLLMBridge
{
    internal static partial class SandboxLegalityAccess
    {
        private static readonly PropertyInfo AssignmentWeights=AccessTools.TypeByName("Amplitude.Mercury.Simulation.Settlement") is Type type
            ?AccessTools.Property(type,"AssignmentPriorityByWorkplace"):null;

        // A preset may leave the old expert list intact. Only the numerical
        // weights control which vacancy is filled. Sample both arrays twice.
        private static int[] ReadAssignmentWeights(BaseSimulationEntity city,object owner,SettlementL1Facts facts)
        {
            try
            {
                if((int)WorkplaceTypes.Food!=0 || (int)WorkplaceTypes.Industry!=1 ||
                    (int)WorkplaceTypes.Money!=2 || (int)WorkplaceTypes.Science!=3 || (int)WorkplaceTypes.Count!=4 ||
                    AssignmentWeights==null || FiSettlementPopulationAssignmentPolicy==null ||
                    PiSettlementPriorityOrderedWorkplaces==null || !CompleteHumanStateExtractor.OwnsLiveSettlement(city,owner))return null;
                object policy=FiSettlementPopulationAssignmentPolicy.GetValue(city);
                if(!(policy is StaticString label))return null;
                string definition=StaticString.IsNullOrEmpty(label)?string.Empty:label.ToString();
                var raw=AssignmentWeights.GetValue(city,null) as int[];
                var order=PiSettlementPriorityOrderedWorkplaces.GetValue(city,null) as WorkplaceTypes[];
                if(raw==null || raw.Length!=4 || order==null || order.Length!=4 ||
                    definition!=facts.PopulationAssignmentPolicyName)return null;
                var values=(int[])raw.Clone();
                if(!WorkplaceRanks.Values(true,definition,facts.WorkplacePriorityOrder,values) ||
                    !order.Select(x=>x.ToString()).SequenceEqual(facts.WorkplacePriorityOrder) ||
                    !ReferenceEquals(raw,AssignmentWeights.GetValue(city,null)) ||
                    !ReferenceEquals(order,PiSettlementPriorityOrderedWorkplaces.GetValue(city,null)) ||
                    !values.SequenceEqual(raw) || !policy.Equals(FiSettlementPopulationAssignmentPolicy.GetValue(city)) ||
                    !CompleteHumanStateExtractor.OwnsLiveSettlement(city,owner))return null;
                return values;
            }
            catch(Exception){CaptureDiagnostics.Unavailable();return null;}
        }
    }
}
