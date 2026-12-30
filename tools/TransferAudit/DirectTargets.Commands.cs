using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static TargetAssessment CommandTarget(ActionWitness w,SimulationWitness a,SimulationWitness b)
    {
        var p=w.Parameters;
        if(a.Actual.I("CommandReadback")!=1 || b.Actual.I("CommandReadback")!=1)
            return Unread("NoCommandChannel");
        if(w.Kind is "evolve_culture" or "adopt_culture" or "cancel_culture_change" or "confirm_culture_change"){
            var old=a.Actual.P("Progression");var now=b.Actual.P("Progression");
            if(!old.Known() || !now.Known())return Unread("UnknownEra");
            if(!CultureStatus(old,w.Before.P("EraAndCulture")) || !CultureStatus(now,w.After.P("EraAndCulture")))
                return Observed(false,"ReservationConflict");
            return PendingFaction(w.Kind,p,old,now);
        }
        if(w.Kind=="set_assignment_policy"){
            string city=p.S("settlementGuid");
            var old=Identified(a.Actual,"Settlements",city);var now=Identified(b.Actual,"Settlements",city);
            if(old.S("Status")!="City" || now.S("Status")!="City" || TileOf(old,a)<0 || TileOf(old,a)!=TileOf(now,b))
                return Unread("NoCityForPolicy");
            if(a.Actual.I("AssignmentReadback")==1 || b.Actual.I("AssignmentReadback")==1)
                return VerifiedPriorityTarget(w,a,b,old,now);
            var first=JobOrder(old,"Priority");var last=JobOrder(now,"Priority");
            if(first.Length==0 || last.Length==0)return Unread("NoAssignmentPriorities");
            if(string.Join(",",last)!=p.S("priorityOrder"))return Observed(false,"DifferentPriorities");
            return first.SequenceEqual(last)?new("ContextOnly","AlreadyAtPriority"):Observed(true,"AssignmentPriorities");
        }
        string id=p.S("battleGuid");
        var firstBattle=Identified(a.Actual,"Battles",id);var lastBattle=Identified(b.Actual,"Battles",id);
        string op=w.Kind switch{
            "battle_tactical"=>p.S("operation"),"manage_siege"=>p.S("decision"),_=>w.Kind};
        return PhaseTarget(op,p,firstBattle,lastBattle,w.Seat);
    }

    static TargetAssessment PendingFaction(string kind,J p,J old,J now)
    {
        bool cancel=kind=="cancel_culture_change",ready=kind=="confirm_culture_change";
        bool edited=cancel||ready,confirmed=ready;
        if(!edited && !bool.TryParse(p.S("confirm"),out confirmed))return Unread("NoCultureCommitment");
        string expected=p.S(edited?"expectedCulture":"factionName");
        bool match=expected!="" && old.S("Current")!="" && old.S("Current")==now.S("Current") &&
            old.I("Era")>=0 && old.I("Era")==now.I("Era") && old.P("Confirmed").ValueKind==JsonValueKind.False &&
            old.P("Next").ValueKind==JsonValueKind.String && old.S("Next")== (edited?expected:"") &&
            now.P("Next").ValueKind==JsonValueKind.String && now.S("Next")== (cancel?"":expected) &&
            IsReadyFlag(now,"Confirmed") && now.B("Confirmed")==confirmed;
        return Observed(match,cancel?"ReservationCleared":confirmed?"CultureConfirmedPendingActivation":"CultureReservedOnly");
    }

    static TargetAssessment PhaseTarget(string op,J p,J first,J last,int seat)
    {
        var old=first.P("Controls");var now=last.P("Controls");
        if(!OwnCommandState(first,old,seat) || !OwnCommandState(last,now,seat))return Unread("NoRetainedContender");
        if(first.P("Id").Value()!=p.S("battleGuid") || last.P("Id").Value()!=p.S("battleGuid") ||
            first.S("Role")!=last.S("Role") || old.B("Automatic") || now.B("Automatic") || old.I("Turn")>now.I("Turn"))
            return Observed(false,"DifferentBattleParticipant");
        string start=first.S("State"),end=last.S("State");
        if(op=="end_round"){
            if(old.I("EndRoundCount")<0 || now.I("EndRoundCount")<0 || !IsReadyFlag(old,"Acting"))
                return Unread("NoRoundEventOrControl");
            bool released=end is "ContenderRoundAcknowledge" or "WaitingSandboxTurnBegin" or "Result" or "ResultAcknowledge" ||
                end=="ContenderRound" && now.P("Acting").ValueKind==JsonValueKind.False ||
                now.I("Turn")>old.I("Turn") || last.I("Round")>first.I("Round");
            return Observed(start=="ContenderRound" && old.B("Acting") && released &&
                p.S("phase")==start && p.S("battleTurn")==old.P("Turn").Value() &&
                p.S("round")==first.P("Round").Value() && first.I("Round")>=0 &&
                (long)old.I("EndRoundCount")+1==now.I("EndRoundCount"),"OwnEndRoundAndRelease");
        }
        bool Switched(string key)=>old.P(key).ValueKind==JsonValueKind.False && now.B(key);
        if(op=="confirm_battle")return Observed(start=="Confirmation" && Switched("Confirmation"),"OwnBattleConfirmation");
        if(op=="end_deployment")return Observed(start=="Deployment" && Switched("Deployment"),"OwnDeploymentConfirmed");
        if(op=="continue")return Observed(start is "Siege" or "SiegeContinued" && end is "Siege" or "SiegeContinued" &&
            Switched("WantsSiege"),"OwnSiegeChoice");
        if(op=="retreat_battle"){
            if(start is not ("Confirmation" or "Deployment" or "ContenderRound"))
                return Observed(false,"RetreatOrigin");
            if(end==last.S("Role")+"Retreat")return Observed(true,"OwnWithdrawalStarted");
            // A retreat victory marker alone does not identify who withdrew.
            if(end is "Result" or "ResultAcknowledge" && now.S("Victory")=="Retreat")
                return new("ContextOnly","RetreatWithoutActor");
            return new("ContextOnly","NoVerifiedWithdrawal");
        }
        return new("OutsideScope","NoDirectBattleRule");
    }
}
