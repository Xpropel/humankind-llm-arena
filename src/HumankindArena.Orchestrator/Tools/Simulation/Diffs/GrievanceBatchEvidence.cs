using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A demand may be created already marked invalid, with a conversion value.
    // Verify creation by the new bilateral link, never by the validity bit alone.
    private static DemandDto? CreatedTerm(EmpireCompleteHumanView before,EmpireCompleteHumanView after,GrievanceDto g)
    {
        if (g.LinkedDemandIndex<0 || before.Diplomacy.Demands==null || after.Diplomacy.Demands==null ||
            before.Diplomacy.Demands.Any(d=>d==null ||
                d.InitiatorEmpireIndex==g.AggrievedEmpireIndex && d.Index==g.LinkedDemandIndex))return null;
        var terms=after.Diplomacy.Demands.Where(d=>d!=null &&
            d.InitiatorEmpireIndex==g.AggrievedEmpireIndex && d.Index==g.LinkedDemandIndex).Take(2).ToArray();
        return terms.Length==1 && terms[0].Status is "Valid" or "Invalid" &&
            terms[0].TurnCreated==after.Meta.Turn && DiplomaticViewerRules.RelatedTerm(g,terms[0],after.Meta.Turn)
            ? terms[0] : null;
    }

    private static string TermReceipt(DemandDto term)
    {
        string message=$"Demand#{term.Index} created, validity={term.Status}";
        if (term.Status=="Invalid" && term.ConversionGainExact is decimal value)
            message+=FormattableString.Invariant($", conversion quote={value:G29}");
        return message;
    }

    private static (OrderOutcomeKind Outcome,string Feedback) VerifyGrievanceBatch(int viewer,
        GameActionCommandDto cmd,GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        var wait=(OrderOutcomeKind.PendingOrUnverified,"The entire grievance batch is unconfirmed. Reopen this empire in diplomacy before making another change.");
        var selection=GrievanceBatch.Checked(before,cmd.Parameters);
        if(selection==null || before.Meta.EmpireIndex!=viewer || !PlayerViewBoundary.SameFrameScope(before,after) ||
            after.Meta.SandboxFrame<=before.Meta.SandboxFrame || after.UnavailableSections?.Count!=0 ||
            after.Diplomacy?.GrievanceViewerEmpireIndex!=viewer || after.Diplomacy.Grievances==null ||
            after.Diplomacy.Demands==null || before.Diplomacy.Demands==null ||
            !DiplomaticViewerRules.CanReadGrievancePartner(after,selection.Other) ||
            after.Diplomacy.MajorRelations.Count(r=>r.OtherEmpireIndex==selection.Other)!=1 ||
            ticket==null || !ticket.Succeeded || IsTimeoutResult(ticket) || ticket.PostOrderResponse!="Valid" ||
            ticket.OrderResponse!="Valid" || ticket.OrderType!="OrderExecuteGrievanceActionBatch" ||
            ticket.ActionId!=cmd.ActionId || string.IsNullOrWhiteSpace(cmd.ActionId) ||
            ticket.ActionType!=cmd.ActionType)return wait;

        bool create=selection.Action==GrievanceBatch.Demand;
        var demands=new HashSet<int>();
        var createdTerritories=new HashSet<int>();
        bool createdUnknownTerritory=false;
        var receipts=new List<string>();
        for(int i=0;i<selection.Rows.Count;i++)
        {
            var prior=selection.Rows[i];
            var matches=after.Diplomacy.Grievances.Where(g=>g!=null && g.Index==prior.Index).Take(2).ToArray();
            if(matches.Length!=1)return wait;
            var now=matches[0];
            if(now.AggrievedEmpireIndex!=viewer || now.OffenderEmpireIndex!=selection.Other ||
                now.TurnCreated!=prior.TurnCreated || now.GrievanceType!=prior.GrievanceType ||
                now.MaxDuration!=prior.MaxDuration || now.TargetEntityGuid!=prior.TargetEntityGuid ||
                now.TargetGainType!=prior.TargetGainType || now.TargetGainParamName!=prior.TargetGainParamName ||
                now.TargetTerritoryIndex!=prior.TargetTerritoryIndex || now.MoneyValueExact!=prior.MoneyValueExact ||
                now.MoneyValue!=prior.MoneyValue)return wait;
            if(!create)
            {
                if(now.OverridedByDemand!=false || now.Renounced!=true ||
                    now.Status!="Renounced" || now.LinkedDemandIndex>=0)return wait;
                continue;
            }
            if(now.OverridedByDemand==false)
            {
                if(now.Renounced!=false || now.Status is not ("Active" or "Demanded") ||
                    now.LinkedDemandIndex<0 || !demands.Add(now.LinkedDemandIndex) ||
                    CreatedTerm(before,after,now) is not {} term)
                    return wait;
                if(prior.TargetGainType=="Territory")
                {
                    if(prior.TargetTerritoryIndex>=0)
                    {
                        if(!createdTerritories.Add(prior.TargetTerritoryIndex))return wait;
                    }
                    else
                    {
                        createdUnknownTerritory=true;
                    }
                }
                receipts.Add($"Grievance#{prior.Index} → {TermReceipt(term)}.");
                continue;
            }
            // Native CreateDemandAgainst sets OverridedByDemand=true (Status="Superseded",
            // LinkedDemandIndex=-1) on later same-territory grievances against the same offender.
            if(i>0 && prior.TargetGainType=="Territory" && now.OverridedByDemand==true &&
                now.Renounced==false && now.Status=="Superseded" && now.LinkedDemandIndex<0 &&
                (prior.TargetTerritoryIndex>=0
                    ? createdTerritories.Contains(prior.TargetTerritoryIndex)
                    : createdUnknownTerritory))
            {
                receipts.Add($"Grievance#{prior.Index} → superseded by same-territory demand.");
                continue;
            }
            return wait;
        }
        if(create && demands.Count==0)return wait;
        return (OrderOutcomeKind.Applied,$"E{selection.Other} {selection.Action} confirmed for grievance IDs [{selection.Indices}]."+
            (receipts.Count==0?"":" "+string.Join(" ",receipts))+
            (create?"":TrespassReceipt(viewer,selection,ticket,before,after)));
    }
}
