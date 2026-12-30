using System;
using System.Collections.Generic;
using System.Linq;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;
using AIEmbassy=Amplitude.Mercury.Interop.AI.Data.DiplomaticEmbassy;

namespace HumankindLLMBridge
{
    internal static partial class SandboxOrderDiagnostics
    {
        private static readonly Type ConsulateHelper=AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticConsulatHelper");
        private static readonly Type AffinityHelper=AccessTools.TypeByName("Amplitude.Mercury.Simulation.AffinityActionHelper");
        private static readonly Type MajorType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");

        private static AIEmbassy ReviewedEmbassy(int seat,int other)
        {
            if (other<0 || other==seat)return null;
            var majors=AISnapshots.Game?.MajorEmpires;
            var actor=majors?.SingleOrDefault(x=>x!=null && x.EmpireIndex==seat);
            if (actor?.EmbassiesByEmpireIndex==null || !actor.IsAlive || other>=actor.EmbassiesByEmpireIndex.Length)return null;
            var embassy=actor.EmbassiesByEmpireIndex[other];
            return embassy?.Relation!=null && embassy.IsKnown && embassy.OwnerEmpireIndex==seat &&
                embassy.OtherEmpireIndex==other && embassy.OtherEmpire?.EmpireIndex==other &&
                embassy.OtherEmpire.IsAlive ? embassy : null;
        }

        // Only reached after the original seat's review callback has verified
        // the same public selection, including the active editor and demand slot.
        private static void ReadReviewedDiplomacy(List<OrderValidationReading> rows,int seat,Order order)
        {
            void Mask(string source,object raw)
            {
                var mask=NativeFlags.Read(raw);
                if (mask!=null)Record(rows,source,new List<EngineFlags>{mask});
            }

            var me=SandboxAccess.TryGetSimMajorEmpire(seat);
            if (me==null || MajorType==null)return;
            switch (order)
            {
                case OrderDemilitarizeTerritory site:
                {
                    // The dispatch callback checked ownership/visibility and
                    // the exact zone. Do not enumerate other territories.
                    var global=Lookup(AffinityHelper,"GetDemilitarizeTerritoryActionInfos",MajorType,
                        typeof(AffinityActionFailureFlags).MakeByRefType(),typeof(int).MakeByRefType(),typeof(int).MakeByRefType());
                    if (global!=null)
                    {
                        object[] args={me,default(AffinityActionFailureFlags),null,null};
                        if (TryInvokeSync(global,null,args,out _))
                            Mask("AffinityActionHelper.GetDemilitarizeTerritoryActionInfos",args[1]);
                    }
                    var at=Lookup(AffinityHelper,"GetDemilitarizeTerritoryActionTerritoryFailureFlags",MajorType,typeof(int));
                    Mask("AffinityActionHelper.GetDemilitarizeTerritoryActionTerritoryFailureFlags",
                        InvokeSync(at,null,new object[]{me,site.TerritoryIndex}));
                    return;
                }
                case OrderMakeConsulatAgreementAction contract:
                {
                    int peer=contract.OtherEmpireIndex;
                    if (ReviewedEmbassy(seat,peer)==null || SandboxAccess.TryGetSimMajorEmpire(peer) is not {} other)return;
                    var native=Lookup(ConsulateHelper,"GetConsulatAgreementFailureFlags",MajorType,MajorType,
                        typeof(DiplomaticConsulatAgreement),typeof(ConsulatAgreementAction));
                    Mask("DiplomaticConsulatHelper.GetConsulatAgreementFailureFlags",
                        native?.Invoke(null,new object[]{me,other,contract.Agreement,contract.Action}));
                    return;
                }
                case OrderUseLeverageAction choice:
                {
                    int peer=choice.OtherEmpireIndex;
                    if (ReviewedEmbassy(seat,peer)==null)return;
                    var compute=Lookup(ConsulateHelper,"ComputeLeverageActionInfos",typeof(int),typeof(int),
                        typeof(DiplomaticConsulatAction),typeof(LeverageActionInfo).MakeByRefType());
                    if (compute==null)return;
                    object[] args={seat,peer,choice.Action,default(LeverageActionInfo)};
                    compute.Invoke(null,args);
                    if (args[3] is LeverageActionInfo row && row.DiplomaticAction==choice.Action)
                        Mask("DiplomaticConsulatHelper.ComputeLeverageActionInfos",row.ConsulatActionFailureFlags);
                    return;
                }
                case OrderDiplomaticAction choice:
                {
                    // This is the same action in the submitting player's own embassy.
                    var embassy=ReviewedEmbassy(seat,choice.OtherEmpireIndex);
                    if (embassy?.AvailableDiplomaticActions==null ||
                        embassy.AvailableDiplomaticActions.Count(x=>x.Action==choice.DiplomaticAction)!=1)return;
                    var department=OwnAgency(seat,"DepartmentOfForeignAffairs");
                    var native=Lookup(department?.GetType(),"GetDiplomaticActionFailureFlags",typeof(int),typeof(DiplomaticAction));
                    Mask("DepartmentOfForeignAffairs.GetDiplomaticActionFailureFlags",
                        native?.Invoke(department,new object[]{choice.OtherEmpireIndex,choice.DiplomaticAction}));
                    return;
                }
            }
            int counterpart;
            switch(order)
            {
                case OrderChangeSurrenderMoneyState x: counterpart=x.OtherEmpireIndex;break;
                case OrderChangeSurrenderSubmissionState x: counterpart=x.OtherEmpireIndex;break;
                case OrderChangeSurrenderDemandState x: counterpart=x.OtherEmpireIndex;break;
                case OrderChangeSurrenderTerritoryState x: counterpart=x.OtherEmpireIndex;break;
                default:return;
            }
            if (ReviewedEmbassy(seat,counterpart)==null || !DiplomacyL1Access.TryTerms(seat,counterpart,out var terms))return;
            var active=terms.Where(x=>x.Receives==true && x.Row.EmpireToFill==seat &&
                x.Row.CurrentPropositionStatus==TreatyStatus.None).Take(2).ToArray();
            if (active.Length!=1)return;
            var draft=active[0].Row;
            if (order is OrderChangeSurrenderTerritoryState land)
            {
                int region=land.TerritoryIndex;
                if (draft.SurrenderTerritories==null || region<0 || region>=draft.SurrenderTerritories.Length ||
                    draft.SurrenderTerritories[region].TerritoryIndex!=region)return;
                Mask("SurrenderTerritoryInfo.FailureFlags",draft.SurrenderTerritories[region].FailureFlags);
            }
            if (order is OrderChangeSurrenderSubmissionState)
            {
                Mask("SurrenderSubmissionDemand.FailureFlags",draft.SubmissionDemand.FailureFlags);
            }
            if (order is OrderChangeSurrenderDemandState demand)
            {
                int position=demand.SurrenderDemandIndex;
                if (draft.IncludedDemands==null || position<0 || position>=draft.IncludedDemands.Length ||
                    draft.IncludedDemands[position].DemandIndex<0)return;
            }
            // The native term validators return booleans. Never manufacture an
            // enum from the price difference, term count or another editor.
            NativeVerdict(rows,seat,"DepartmentOfForeignAffairs",order);
        }
    }
}
