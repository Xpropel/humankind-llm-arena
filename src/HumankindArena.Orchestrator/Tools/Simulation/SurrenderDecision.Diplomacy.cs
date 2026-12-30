using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

// The translator seals the execution view. Compare it with what this seat could
// review before the model call, without retaining the view or changing the wire.
internal sealed partial class SurrenderDecision
{
    private readonly record struct DemandDuty(bool? Required,bool? EndTurnBlocker);
    private sealed record ReplyTerms(string Review,float? Money,decimal? MoneyExact,
        float? Influence,decimal? InfluenceExact,string? Level,string? Next,int? WarStart,int? Initiator,DemandDuty? Duty);
    private sealed record ReplyChoice(Stamp At,ReplyTerms Terms,string? AfterOwnWithdrawal);
    private readonly Dictionary<(int Peer,string Action),ReplyChoice> replies=new();
    private sealed record Selection(string Id,int Peer,string Action,Stamp At);
    private Selection? dispatching;

    // A response may contain several embassy calls. A lost ticket does not
    // make a still-visible proposal safe to accept, counter or decline again.
    [Flags] private enum Subject { Incoming=1, Outgoing=2, Treaty=4, Agreement=8 }
    private readonly Dictionary<int,Subject> pendingReplies=new();
    private static Subject Subjects(string action)=>action switch
    {
        "WithdrawDemands"=>Subject.Outgoing,
        "AcceptDemands"=>Subject.Incoming|Subject.Outgoing,
        "RefuseDemands" or "StallForTime"=>Subject.Incoming,
        _=>action.EndsWith("Agreement",StringComparison.Ordinal)?Subject.Agreement:Subject.Treaty
    };

    private static bool ReviewedReply(string action)=>DemandBundle.IsResponse(action) || BilateralOrderRules.IsReply(action);

    private static ReplyTerms? ReadReply(EmpireCompleteHumanView v,int peer,string action)
    {
        var m=v.Meta;
        if(peer==m.EmpireIndex || peer<0 || peer>=m.NumberOfMajorEmpires ||
            m.KnownFameStandings?.Count(x=>x?.EmpireIndex==peer)!=1 ||
            v.Diplomacy?.MajorRelations?.Where(x=>x?.OtherEmpireIndex==peer).Take(2).ToArray() is not
                [{IsFullyKnown:true,OtherIsAlive:true,AvailableActions:{} buttons} rel] ||
            buttons.Where(x=>x?.Action==action).Take(2).ToArray() is not [var selected] ||
            rel.Conflict is {} conflict && (conflict.ViewerEmpireIndex!=m.EmpireIndex ||
                conflict.PartnerEmpireIndex!=peer))return null;

        string review;
        string? level=null,next=null;
        int? warStart=null,initiator=null;
        DemandDuty? duty=null;
        if(DemandBundle.IsResponse(action))
        {
            if(rel.Conflict?.DemandSourcesRead!=true || v.Diplomacy.Demands is not {} rows ||
                rows.Any(x=>x==null))return null;
            review=DemandBundle.Review(m,rows,peer,action);
            // Enforcement changes the right to defer or answer in a wake window
            // without changing the terms hash. Only the incoming side is affected.
            if(action!="WithdrawDemands")
                duty=new(rel.Conflict.MustAnswerEnforcedDemand,m.MandatoryTurnBlockers?.Any(b=>
                    string.Equals(b?.Category,"EnforcedDemand",StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(b?.ReferenceId,out int other) && other==peer));
        }
        else
        {
            review=BilateralOrderRules.Reply(m.EmpireIndex,rel,action);
            if(action.EndsWith("Agreement",StringComparison.Ordinal))
            {
                if(rel.PendingAgreementProposition is not {} a || a.TurnProposed>m.Turn)return null;
                level=rel.CurrentLevels?.Level(a.Category);
                next=rel.NextLevels?.Level(a.Category);
            }
            else
            {
                if(rel.PendingTreatyPropositions is not [{ } treaty] || treaty.TurnProposed>m.Turn)return null;
                if(treaty.TreatyType=="EndWar")
                {
                    warStart=rel.WarStartingTurn;
                    initiator=rel.WarInitiatorEmpireIndex;
                }
            }
        }
        // Live availability is still checked at dispatch. A change in cash on
        // hand, war support or another button does not change this quote.
        return review.Length!=64?null:new(review,selected.MoneyCost,selected.MoneyCostExact,
            selected.InfluenceCost,selected.InfluenceCostExact,level,next,warStart,initiator,duty);
    }

    private void CaptureReplies(EmpireCompleteHumanView view,Stamp stamp)
    {
        foreach(var rel in view.Diplomacy.MajorRelations)
        {
            if(rel?.AvailableActions is not {} actions)continue;
            int peer=rel.OtherEmpireIndex;
            foreach(var a in actions)
            {
                if(a?.Action is not {} action || !ReviewedReply(action) ||
                    ReadReply(view,peer,action) is not {} terms)continue;
                string? remainder=null;
                if(action=="AcceptDemands" && view.Diplomacy.Demands.Any(d=>
                    d.InitiatorEmpireIndex==stamp.Scope.Seat && d.TargetEmpireIndex==peer))
                    remainder=DemandBundle.Review(view.Meta,view.Diplomacy.Demands.Where(d=>
                        d.InitiatorEmpireIndex==peer && d.TargetEmpireIndex==stamp.Scope.Seat),peer,action);
                replies[(peer,action)]=new(stamp,terms,remainder);
            }
        }
    }

    private ToolProcessOutcome? CheckReply(GameActionCommandDto cmd,EmpireCompleteHumanView view)
    {
        var p=cmd.Parameters;
        if(p?.GetValueOrDefault("action") is not {} action || !ReviewedReply(action) ||
            !current && !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))return null;
        dispatching=null;
        bool identified=int.TryParse(p.GetValueOrDefault("otherEmpireIndex"),NumberStyles.None,
            CultureInfo.InvariantCulture,out int peer);
        string target=identified?peer.ToString(CultureInfo.InvariantCulture):"";
        if(p.Count!=3 || !identified || !replies.TryGetValue((peer,action),out var choice) ||
            Stamp.Read(view) is not {} now || !choice.At.Covers(now) ||
            choice.Terms.Review!=p.GetValueOrDefault("review") || choice.Terms!=ReadReply(view,peer,action))
            return new(false,"ERROR [DiplomacyReviewChanged] No order sent. Terms, price or reply requirement could not be confirmed. "+
                "Check view_panel(tab=\"diplomacy\") before deciding again.",[],view,"DiplomacyReviewChanged",target);
        if((pendingReplies.GetValueOrDefault(peer)&Subjects(action))!=0)
            return new(false,"ERROR [DiplomacyReplyPending] No order sent for this call. An earlier reply is unverified. "+
                "Do not resubmit. Check view_panel(tab=\"diplomacy\").",[],view,"DiplomacyReplyPending",target);
        dispatching=new(cmd.ActionId,peer,action,now);
        return null;
    }

    private void ObserveReply(LlmToolCall call,ToolProcessOutcome result)
    {
        if(dispatching is not {} selected)return;
        dispatching=null;
        int peer=selected.Peer;
        if(call.Name!="diplomacy" || string.IsNullOrWhiteSpace(selected.Id) || call.Id!=selected.Id ||
            result.AuditedActions is not [var pair] ||
            pair.Cmd.ActionId!=call.Id || pair.Cmd.ActionType!="diplomatic_action" ||
            pair.Cmd.Parameters is not {Count:3} p || p.GetValueOrDefault("action")!=selected.Action ||
            p.GetValueOrDefault("otherEmpireIndex")!=peer.ToString(CultureInfo.InvariantCulture) ||
            p.GetValueOrDefault("review")!=replies[(peer,selected.Action)].Terms.Review ||
            pair.Res.ActionId!=call.Id || pair.Res.ActionType!=pair.Cmd.ActionType ||
            pair.Res.OrderType=="PreFlightValidation")return;
        if(result.ErrorCode=="PendingOrUnverified" && pair.Res.OutcomeKind==OrderOutcomeKind.PendingOrUnverified)
        {
            pendingReplies[peer]=pendingReplies.GetValueOrDefault(peer)|Subjects(selected.Action);
            return;
        }
        // AcceptDemands dismisses our own claims too. Only a confirmed withdrawal
        // from this same response permits the precomputed incoming-only remainder.
        // Never learn a new offer, claim or price from a later observation.
        if(selected.Action!="WithdrawDemands" || !result.Succeeded ||
            pair.Res is not {Succeeded:true,IsTimeout:false,OrderType:"OrderDiplomaticAction",
                OrderResponse:"Valid",PostOrderResponse:"Valid",PostOrderResponseValue:1,OutcomeKind:OrderOutcomeKind.Applied} ||
            !string.IsNullOrEmpty(pair.Res.FailureCode) || pair.Res.EngineFailureFlags is {Count:>0} ||
            !replies.TryGetValue((peer,"AcceptDemands"),out var old) || old.AfterOwnWithdrawal is not {Length:64} rest ||
            Stamp.Read(result.UpdatedView) is not {} now || !selected.At.Covers(now) || now.Frame<=selected.At.Frame)return;
        var expected=old.Terms with {Review=rest};
        if(ReadReply(result.UpdatedView,peer,"AcceptDemands")==expected)
            replies[(peer,"AcceptDemands")]=new(now,expected,null);
    }
}
