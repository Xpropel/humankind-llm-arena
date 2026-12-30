using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static (OrderOutcomeKind Outcome,string Feedback) ConsulateEvidence(int me,GameActionCommandDto cmd,
        GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        var args=cmd.Parameters;
        string token=ConsulateChoice.Review(before,cmd.ActionType,args);
        var wait=(OrderOutcomeKind.PendingOrUnverified,
            "No matching change in your current consulate records. Check diplomacy before retrying.");
        if (!ticket.Succeeded && !IsTimeoutResult(ticket))return (OrderOutcomeKind.Failed,"Consulate choice rejected.");
        if (!ticket.Succeeded || token.Length==0 || args.GetValueOrDefault("review")!=token ||
            before.UnavailableSections.Count!=0 || after.UnavailableSections.Count!=0 ||
            after.Meta.SandboxFrame<=before.Meta.SandboxFrame || !ConsulateChoice.Scoped(after))return wait;
        if (cmd.ActionType=="demilitarize_territory")
        {
            if (ticket.OrderType!="OrderDemilitarizeTerritory" || !int.TryParse(args.GetValueOrDefault("territoryIndex"),out int t) ||
                before.Diplomacy.Demilitarization?.ActiveTerritory==t ||
                after.Diplomacy.Demilitarization?.ActiveTerritory!=t ||
                !after.Map.ExploredTerritories.Any(x=>x.TerritoryIndex==t && x.DemilitarizedByEmpireIndex==me))return wait;
            return (OrderOutcomeKind.Applied,$"Territory {t} now shows your demilitarization. Check its active duration.");
        }
        if (!int.TryParse(args.GetValueOrDefault("otherEmpireIndex"),out int peer))return wait;
        string action=args.GetValueOrDefault("action")??"";
        var a=before.Diplomacy.MajorRelations.Find(r=>r.OtherEmpireIndex==peer);
        var b=after.Diplomacy.MajorRelations.Find(r=>r.OtherEmpireIndex==peer);
        if (a==null || b==null || b.OtherIsAlive!=true || !DiplomaticViewerRules.KnowsMajor(after.Meta,peer))return wait;
        if (cmd.ActionType=="leverage_action")
        {
            var old=a.LeverageActions.Find(x=>x.Name==action);
            var now=b.LeverageActions.Find(x=>x.Name==action);
            if (ticket.OrderType!="OrderUseLeverageAction" || old==null || now==null ||
                now.LastUsedTurn!=after.Meta.Turn || old.LastUsedTurn==now.LastUsedTurn ||
                !now.FailureFlags.Contains("ActionNotReady",StringComparison.Ordinal))return wait;
            return (OrderOutcomeKind.Applied,$"Verified {action} with E{peer}. Leverage {ConsulateChoice.LeverageStock(a)?.ToString() ?? "unknown"} → {ConsulateChoice.LeverageStock(b)?.ToString() ?? "unknown"}. "+
                "This embassy has used its leverage action this turn.");
        }
        if (ticket.OrderType!="OrderMakeConsulatAgreementAction")return wait;
        var kind=args.GetValueOrDefault("agreement");
        var prev=a.PendingConsulateProposition;
        var p=b.PendingConsulateProposition;
        bool Sent(string status)=>p!=null && p.AgreementType==kind && p.Status==status && p.SignerEmpireIndex==peer &&
            DiplomaticViewerRules.IsBilateralProposal(me,peer,p.InitiatorEmpireIndex,p.SignerEmpireIndex);
        bool Active(MajorDiplomaticRelationDto r)=>r.ConsulateAgreements.Any(x=>x.AgreementType==kind &&
            x.State is "Accepted" or "Frozen");
        bool priorSameTurnRefused=prev!=null && prev.AgreementType==kind && prev.Status=="Refused" &&
            prev.InitiatorEmpireIndex==me && prev.SignerEmpireIndex==peer && prev.TurnProposed==after.Meta.Turn;
        bool immediateAccepted=action=="Propose" && !Active(a) && Active(b) &&
            b.ConsulateAgreements.Any(x=>x.AgreementType==kind && x.InitiatorEmpireIndex==me &&
                x.TurnActivated==after.Meta.Turn && x.State is "Accepted" or "Frozen");
        bool immediateRefused=action=="Propose" && !priorSameTurnRefused && Sent("Refused") &&
            p!.TurnProposed==after.Meta.Turn && p.InitiatorEmpireIndex==me;
        bool seen=action switch
        {
            "Propose"=>(Sent("Proposed") && p!.TurnProposed==after.Meta.Turn && p.InitiatorEmpireIndex==me) ||
                immediateAccepted || immediateRefused,
            "Refuse"=>prev?.SignerEmpireIndex==me && p!=null && p.AgreementType==kind && p.Status=="Refused" &&
                p.InitiatorEmpireIndex==peer && p.SignerEmpireIndex==me && p.TurnProposed==prev.TurnProposed && !Active(b),
            "Accept"=>prev?.SignerEmpireIndex==me && !Active(a) && Active(b) &&
                b.ConsulateAgreements.Any(x=>x.AgreementType==kind && x.InitiatorEmpireIndex==peer &&
                    x.TurnActivated==after.Meta.Turn && x.State is "Accepted" or "Frozen"),
            "Cancel"=>Active(a) && !Active(b) && b.ConsulateOptions.Any(x=>x.Agreement==kind && x.Action=="Propose"),
            _=>false
        };
        string suffix=immediateAccepted ? " (accepted immediately)" : immediateRefused ? " (refused immediately)" : "";
        return seen?(OrderOutcomeKind.Applied,$"Verified {action} · {kind} with E{peer}{suffix}."):wait;
    }
}
