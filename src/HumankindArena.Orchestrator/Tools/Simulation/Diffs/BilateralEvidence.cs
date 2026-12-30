using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    internal static string ReturnedRefusalDetail(int me,int peer,string reviewed,MajorDiplomaticRelationDto from,
        MajorDiplomaticRelationDto to,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        var start=before.Meta;var finish=after.Meta;
        if(start==null || finish==null || me<0 || peer<0 || me==peer || start.EmpireIndex!=me || finish.EmpireIndex!=me ||
            !start.IsAlive || !finish.IsAlive || start.WorldSeed.HasValue || finish.WorldSeed.HasValue ||
            start.Turn<1 || start.Turn!=finish.Turn || start.SandboxFrame<0 || finish.SandboxFrame<=start.SandboxFrame ||
            start.SeatObservationSequence is not >0 || finish.SeatObservationSequence is not >0 ||
            finish.SeatObservationSequence<=start.SeatObservationSequence || start.CapturedAtUtc==default ||
            finish.CapturedAtUtc<=start.CapturedAtUtc || start.EmpireGuid==0 || start.EmpireGuid!=finish.EmpireGuid ||
            string.IsNullOrEmpty(start.GameId) || start.GameId!=finish.GameId || string.IsNullOrEmpty(start.LoadId) ||
            start.LoadId!=finish.LoadId || start.BridgeVersion!=finish.BridgeVersion ||
            start.NumberOfMajorEmpires!=finish.NumberOfMajorEmpires || Math.Max(me,peer)>=start.NumberOfMajorEmpires ||
            start.KnownFameStandings?.Count(x=>x?.EmpireIndex==peer)!=1 || finish.KnownFameStandings?.Count(x=>x?.EmpireIndex==peer)!=1 ||
            before.Economy==null || after.Economy==null || before.Economy.FixedPointScale is not >0 ||
            before.Economy.FixedPointScale!=after.Economy.FixedPointScale ||
            from.OtherEmpireIndex!=peer || to.OtherEmpireIndex!=peer || from.OtherIsAlive!=true || to.OtherIsAlive!=true ||
            from.IsFullyKnown!=true || to.IsFullyKnown!=true || !DiplomaticViewerRules.ConflictVisible(start,from) ||
            !DiplomaticViewerRules.ConflictVisible(finish,to) || from.DiplomaticState is not ("Peace" or "Alliance") ||
            from.DiplomaticState!=to.DiplomaticState || from.Conflict?.EffectiveState!=from.DiplomaticState ||
            to.Conflict?.EffectiveState!=to.DiplomaticState || from.AvailableActions?.Where(x=>x?.Action=="IgnoreAgreement")
                .Take(2).ToArray() is not [{IsAvailable:true,CanAfford:true} can] || can.FailureFlags is not (null or "" or "None") ||
            from.PendingAgreementProposition is not {Status:"Countered",TurnRefused:null} old ||
            old.InitiatorEmpireIndex!=me || old.SignerEmpireIndex!=me || old.TurnProposed<0 || old.TurnProposed>start.Turn ||
            from.Conflict?.Agreement is not {TurnRefused:null} first || !OutgoingAgreement.Matches(old,first) ||
            string.IsNullOrEmpty(reviewed) || reviewed!=BilateralOrderRules.Reply(me,from,"IgnoreAgreement") ||
            to.PendingAgreementProposition!=null || to.Conflict?.Agreement is not {Status:"Refused",TurnRefused:null} end ||
            end.Category!=old.Category || end.InitiatorEmpireIndex!=me || end.SignerEmpireIndex!=me ||
            end.TurnProposed!=old.TurnProposed || old.BribeExact is not decimal price || price<0 || price>int.MaxValue ||
            price*before.Economy.FixedPointScale.Value>=int.MaxValue ||
            decimal.Truncate(price*before.Economy.FixedPointScale.Value)!=price*before.Economy.FixedPointScale.Value ||
            end.BribeExact!=price || !BalanceReading.Consistent(old.Bribe,price) || !BalanceReading.Consistent(end.Bribe,price))
            return "";
        string category=old.Category;
        if(category is not ("Information" or "Military" or "Cultural" or "Economical") ||
            from.CurrentLevels?.Level(category) is not {Length:>0} level || level=="Unknown" ||
            to.CurrentLevels?.Level(category)!=level)return "";
        return $" Your embassy shows the returned {category} counteroffer as Refused. The current agreement remains {level}. This record does not confirm a payment.";
    }
    // A cleared slot and a different level can also follow a downgrade or
    // a change of relationship. Require the same visible upgrade as the
    // cross-turn receipt, without manufacturing a receipt or reading history.
    private static bool ObservedSignedUpgrade(int me,GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        var m=before.Meta;var n=after.Meta;
        if(!BoundNativeChange(cmd,ticket,"OrderDiplomaticAction",before,after) || !ConsistentNativeResult(ticket) ||
           !IdentifiedObservation(before) || m.EmpireIndex!=me || m.EmpireGuid==0 || m.EmpireGuid!=n.EmpireGuid ||
           !m.IsAlive || !n.IsAlive || m.WorldSeed!=null || n.WorldSeed!=null || m.NumberOfMajorEmpires!=n.NumberOfMajorEmpires ||
           m.SeatObservationSequence is not >0 || n.SeatObservationSequence is not >0 ||
           n.SeatObservationSequence<=m.SeatObservationSequence || m.CapturedAtUtc==default || n.CapturedAtUtc<=m.CapturedAtUtc ||
           cmd.Parameters is not {Count:3} p || p.GetValueOrDefault("review") is not {Length:64} review ||
           !int.TryParse(p.GetValueOrDefault("otherEmpireIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int peer) ||
           peer==me || peer<0 || peer>=m.NumberOfMajorEmpires || p["otherEmpireIndex"]!=peer.ToString(CultureInfo.InvariantCulture) ||
           SignedLevelReceipt.Read(before,peer) is not {} old || SignedLevelReceipt.Read(after,peer) is not {} now ||
           old.PendingAgreementProposition is not {} offer || offer.TurnRefused!=null ||
           offer.Status=="Countered" && offer.InitiatorEmpireIndex!=me ||
           offer.BribeExact<0 || offer.Bribe<0 || !BalanceReading.Consistent(offer.Bribe,offer.BribeExact))return false;
        return SignedLevelReceipt.Confirmed(before,old,now,review,m.Turn)!=null;
    }

    // A successful ticket only proves the engine accepted a request. Verify its
    // effect at the named embassy, even if other players are changing treaties.
    private static (OrderOutcomeKind Outcome,string Feedback)? BilateralEvidence(int me,GameActionCommandDto command,
        GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        var p=command.Parameters;
        bool gift=command.ActionType=="configure_gift";
        if ((!gift && command.ActionType!="diplomatic_action") || !PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion))
            return null;
        string action=p.GetValueOrDefault(gift?"op":"action")??"";
        if (!gift && EnginePanelInspector.IsDemandAction(action))return null;
        var waiting=(OrderOutcomeKind.PendingOrUnverified,
            "Awaiting the selected bilateral change. Review this partner's proposals and active agreements before sending another request.");
        if(!gift && action=="SignAgreement" &&
           (before.Meta.BridgeVersion!=after.Meta.BridgeVersion ||
            ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) &&
            !ObservedSignedUpgrade(me,command,ticket,before,after)))
            return (OrderOutcomeKind.PendingOrUnverified,
                "Agreement upgrade unconfirmed. Check this partner's current diplomacy panel. Do not resubmit automatically.");
        string expected=gift && action=="amount"?"OrderUpdateGiftFimsInfo":
            gift && action=="entity"?"OrderUpdateGiftInfo":"OrderDiplomaticAction";
        if (!ticket.Succeeded || IsTimeoutResult(ticket) || ticket.OrderType!=expected || after.Meta.SandboxFrame<=before.Meta.SandboxFrame ||
            !int.TryParse(p.GetValueOrDefault("otherEmpireIndex"),out int peer) || peer<0 || peer==me ||
            before.UnavailableSections.Count!=0 || after.UnavailableSections.Count!=0)return waiting;
        var from=before.Diplomacy.MajorRelations.FirstOrDefault(x=>x.OtherEmpireIndex==peer);
        var to=after.Diplomacy.MajorRelations.FirstOrDefault(x=>x.OtherEmpireIndex==peer);
        if (from==null || to==null ||
            before.Diplomacy.MajorRelations.Count(x=>x.OtherEmpireIndex==peer)!=1 ||
            after.Diplomacy.MajorRelations.Count(x=>x.OtherEmpireIndex==peer)!=1 ||
            (from.Conflict!=null || to.Conflict!=null) &&
            (!DiplomaticViewerRules.ConflictVisible(before.Meta,from) ||
             !DiplomaticViewerRules.ConflictVisible(after.Meta,to)))return waiting;
        bool Rejected(DiplomaticPropositionDto? result,string category,string oldStatus,int proposer,int turn)
        {
            string terminal=action.StartsWith("Insult",StringComparison.Ordinal)?"Insulted":"Refused";
            return result!=null && result.Category==category && result.InitiatorEmpireIndex==proposer &&
                result.SignerEmpireIndex==me && result.Status==terminal && result.TurnProposed==turn &&
                oldStatus is "Proposed" or "Countered";
        }
        if (gift)
        {
            if (action is "accept" or "refuse" && (ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) ||
                ActionAvailabilityEvaluator.SupportsBridgeVersion(after,0,6,20)) &&
                !ObservableGiftReply(command,ticket,before,after,from,to,peer))
                return (OrderOutcomeKind.PendingOrUnverified,"Gift reply unconfirmed. Check current diplomacy before acting. Do not resubmit automatically.");
            string? result=GiftChange(before,after,p,action,peer);
            return result==null ? waiting : (OrderOutcomeKind.Applied,result);
        }
        bool changed=false;
        string detail="";
        var proposal=to.PendingAgreementProposition;
        string reviewed=p.GetValueOrDefault("review")??"";
        static string Sent(string status)=>status switch
        {
            "Proposed"=>" Your proposal is awaiting their reply.",
            "Countered"=>" The other empire has already countered. Review the current terms before replying.",
            _=>$" Your proposal was sent. The other empire has already responded ({status})."
        };
        bool ChangedLevel(string category)
        {
            string? old=from.CurrentLevels?.Level(category), current=to.CurrentLevels?.Level(category);
            if (string.IsNullOrWhiteSpace(old) || old=="Unknown" || string.IsNullOrWhiteSpace(current) ||
                current=="Unknown" || old==current ||
                action=="SignAgreement" && (from.NextLevels!=null && from.NextLevels.Level(category)!=current ||
                    !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) &&
                    !PendingAgreementLevel.LegacyUpgrade(from,to,category)))return false;
            detail=$" {category} agreement {old} -> {current}.";
            return true;
        }
        switch (action)
        {
            case "DeclareFormalWar":
            case "DeclareSurpriseWar":
                changed=from.IsAtWar==false && to.IsAtWar==true && to.WarStartingTurn==after.Meta.Turn && to.WarInitiatorEmpireIndex==me;
                if (changed) detail=$" War began on T{to.WarStartingTurn}. Your support {DiplomacyNumbers.Support(from.MyWarSupport)} -> {DiplomacyNumbers.Support(to.MyWarSupport)}.";
                break;
            case "DeclareEndOfAlliance":
                changed=from.DiplomaticState=="Alliance" && to.DiplomaticState=="Peace";
                break;
            case "FreeVassal":
                changed=before.Diplomacy.VassalEmpireIndices.Contains(peer) && !after.Diplomacy.VassalEmpireIndices.Contains(peer) &&
                    from.DiplomaticState!=to.DiplomaticState;
                break;
            case "IntroduceYourself":
                changed=DiplomaticViewerRules.Meeting(from)==false && DiplomaticViewerRules.Meeting(to)==true;
                if(changed)detail=ContactTerms(command,ticket,before,after,peer);
                break;
            case "ProposeAllianceTreaty":
            case "ProposeEndWarTreaty":
            case "ProposeEndCrisisTreaty":
            case "ProposeEndRebellionTreaty":
                // The native state has one treaty slot. An already pending or
                // indistinguishable same-turn offer cannot identify a new send.
                if (from.PendingTreatyPropositions.Count!=0 ||
                    from.Conflict?.Treaty is {Status:"Proposed" or "Countered"} ||
                    from.Conflict?.Treaty is {} prior && prior.TurnProposed==before.Meta.Turn &&
                        prior.InitiatorEmpireIndex==me && prior.Category==OutgoingTreaty.Kind(action) ||
                    from.Conflict is {Treaty:null} old && old.TurnWhenLastTreatyProposed==before.Meta.Turn)
                    return waiting;
                string? status=OutgoingTreaty.Status(after.Meta,to,action,before.Meta.Turn);
                if (status==null)return waiting;
                changed=true;
                detail=Sent(status);
                break;
            case "ProposeEconomicalAgreement":
            case "ProposeMilitaryAgreement":
            case "ProposeCulturalAgreement":
            case "ProposeInformationAgreement":
                if (from.PendingAgreementProposition!=null ||
                    from.Conflict?.Agreement is {Status:"Proposed" or "Countered"} ||
                    from.Conflict?.Agreement is {} earlier && earlier.TurnProposed==before.Meta.Turn &&
                        earlier.InitiatorEmpireIndex==me && action=="Propose"+earlier.Category+"Agreement")
                    return waiting;
                string? response=OutgoingAgreement.Status(after.Meta,to,action,before.Meta.Turn);
                if (response==null)return waiting;
                changed=true;
                detail=Sent(response)+(response=="Proposed"?PendingAgreementLevel.SentTerms(before,after,peer,action):"");
                break;
            case "BreakEconomicalAgreement":
            case "BreakMilitaryAgreement":
            case "BreakCulturalAgreement":
            case "BreakInformationAgreement":
                string removed=action["Break".Length..^"Agreement".Length];
                if(ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) &&
                    !ConfirmLowerAgreement(me,peer,action,removed,from,to,command,ticket,before,after))return waiting;
                changed=ChangedLevel(removed);
                break;
            case "SignAgreement":
            case "IgnoreAgreement":
            case "InsultAgreement":
            case "CounterAgreement":
                if (reviewed=="" || reviewed!=BilateralOrderRules.Reply(me,from,action))return waiting;
                var a=from.PendingAgreementProposition!;
                if (from.Conflict?.Agreement is {} first && !OutgoingAgreement.Matches(a,first))return waiting;
                if (action=="CounterAgreement")
                {
                    changed=a.Status=="Proposed" && a.InitiatorEmpireIndex==peer &&
                        proposal is {Status:"Countered"} && proposal.SignerEmpireIndex==peer &&
                        proposal.Category==a.Category && proposal.InitiatorEmpireIndex==a.InitiatorEmpireIndex &&
                        proposal.TurnProposed==a.TurnProposed && a.BribeExact>=0 && proposal.BribeExact==a.BribeExact &&
                        (to.Conflict?.Agreement is not {} second || OutgoingAgreement.Matches(proposal,second));
                    if (changed && proposal?.BribeExact is decimal price && price<=int.MaxValue &&
                        from.Conflict?.Agreement!=null && to.Conflict?.Agreement!=null &&
                        me>=0 && a.SignerEmpireIndex==me && a.TurnRefused==null && proposal.TurnRefused==null &&
                        BalanceReading.Consistent(a.Bribe,price) && BalanceReading.Consistent(proposal.Bribe,price) &&
                        a.Category is "Military" or "Economical" or "Cultural" or "Information" &&
                        from.CurrentLevels?.Level(a.Category) is {Length:>0} active && active!="Unknown" &&
                        active==to.CurrentLevels?.Level(a.Category))
                        detail=FormattableString.Invariant($" {a.Category} offer Countered. Awaiting E{peer}. Counter price {price:G29}. Current agreement remains {active}.");
                }
                else if (proposal==null)
                    changed=action=="SignAgreement" ? to.Conflict?.Agreement==null && ChangedLevel(a.Category) :
                        Rejected(to.Conflict?.Agreement,a.Category,a.Status,a.InitiatorEmpireIndex,a.TurnProposed);
                if(changed && action=="IgnoreAgreement")
                    detail=ReturnedRefusalDetail(me,peer,reviewed,from,to,before,after);
                break;
            case "SignTreaty":
            case "IgnoreTreaty":
            case "InsultTreaty":
            case "CounterTreaty":
                if (reviewed=="" || reviewed!=BilateralOrderRules.Reply(me,from,action))return waiting;
                var treaty=from.PendingTreatyPropositions.Single();
                if(action=="SignTreaty" && treaty.TreatyType=="Alliance" &&
                    ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20)){
                    var receipt=AllianceReadback(me,peer,command,ticket,before,after,from,to);
                    if(receipt==null)return waiting;
                    return (OrderOutcomeKind.Applied,$"Confirmed {action} with E{peer}. State {from.DiplomaticState} -> {to.DiplomaticState}."+receipt);
                }
                if (action=="CounterTreaty")
                    changed=treaty.PropositionStatus=="Proposed" && treaty.InitiatorEmpireIndex==peer &&
                        to.PendingTreatyPropositions is [var x] && x.TreatyType==treaty.TreatyType &&
                        x.PropositionStatus=="Countered" && x.SignerEmpireIndex==peer && x.InitiatorEmpireIndex==treaty.InitiatorEmpireIndex &&
                        x.TurnProposed==treaty.TurnProposed && treaty.BribeExact>=0 && x.BribeExact==treaty.BribeExact;
                else if (to.PendingTreatyPropositions.Count==0)
                    changed=action!="SignTreaty" ? Rejected(to.Conflict?.Treaty,treaty.TreatyType,
                        treaty.PropositionStatus,treaty.InitiatorEmpireIndex,treaty.TurnProposed) :
                        (to.Conflict?.Treaty==null || to.Conflict.Treaty.Status=="Signed" &&
                         to.Conflict.Treaty.Category==treaty.TreatyType &&
                         to.Conflict.Treaty.TurnProposed==treaty.TurnProposed &&
                         to.Conflict.Treaty.InitiatorEmpireIndex==treaty.InitiatorEmpireIndex) && treaty.TreatyType switch
                        {
                            "Alliance"=>from.DiplomaticState!="Alliance" && to.DiplomaticState=="Alliance",
                            "EndWar"=>from.IsAtWar==true && to.IsAtWar==false && to.DiplomaticState=="Peace",
                            "EndCrisis"=>CrisisClosed(before,after,peer),
                            "EndRebellion"=>RebellionClosed(before,after,from,to,peer),
                            _=>false
                        };
                if(changed && action=="SignTreaty" && treaty.TreatyType=="EndWar")
                    detail=SignedPeaceDetails(me,peer,command,ticket,before,after,from,to);
                break;
            case "DeclareInternationalCrisis":
                var oldVotes=before.Diplomacy.InternationalCongress;
                var newVotes=after.Diplomacy.InternationalCongress;
                changed=CongressRules.Scoped(before.Meta,oldVotes) && CongressRules.Scoped(after.Meta,newVotes) &&
                    oldVotes.CrisisDataComplete!=false && newVotes.CrisisDataComplete!=false &&
                    newVotes.ActiveCrisisVotes.Any(x=>x.TurnBegin==before.Meta.Turn && x.DeclaratorEmpireIndex==me &&
                    x.TargetedEmpireIndex==peer && !before.Diplomacy.InternationalCongress.ActiveCrisisVotes.Any(y=>
                        VoteBinding.Selector(before.Meta,y)==VoteBinding.Selector(after.Meta,x) && y.TurnBegin==x.TurnBegin));
                break;
            case "ProposeInternationalCrisisCompliance":
                changed=CrisisClosed(before,after,peer) ||
                    CrisisComplianceRecorded(before,after,from.Conflict,to.Conflict,me,peer);
                break;
        }
        if (!changed)return waiting;
        if(action is "IgnoreTreaty" or "IgnoreAgreement" or "ProposeMilitaryAgreement" &&
            ReviewedOffer(me,peer,command,ticket,before,after) is {} complete)
            return (OrderOutcomeKind.Applied,complete);
        return (OrderOutcomeKind.Applied,$"Confirmed {action} with E{peer}. State {from.DiplomaticState} -> {to.DiplomaticState}."+detail);
    }

    // Append observations only. The existing verdict above remains the sole
    // disposition. Neither a proposed price nor a missing price proves payment.
    private static string SignedPeaceDetails(int seat,int peer,GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,MajorDiplomaticRelationDto prior,MajorDiplomaticRelationDto now)
    {
        var m=before.Meta;var n=after.Meta;var p=cmd.Parameters;
        if(!BoundNativeChange(cmd,ticket,"OrderDiplomaticAction",before,after) || !ConsistentNativeResult(ticket) ||
            !IdentifiedObservation(before) || !IdentifiedObservation(after) || !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) ||
            !m.IsAlive || !n.IsAlive || m.WorldSeed.HasValue || n.WorldSeed.HasValue || m.EmpireIndex!=seat || m.Turn<=0 ||
            m.SeatObservationSequence is not >0 || n.SeatObservationSequence is not >0 || n.SeatObservationSequence<=m.SeatObservationSequence ||
            m.CapturedAtUtc==default || m.CapturedAtUtc>=n.CapturedAtUtc ||
            p.Count!=3 || p.GetValueOrDefault("otherEmpireIndex")!=peer.ToString(CultureInfo.InvariantCulture) ||
            prior.IsFullyKnown!=true || now.IsFullyKnown!=true || prior.OtherIsAlive!=true || now.OtherIsAlive!=true ||
            prior.DiplomaticState!="War" || prior.IsAtWar!=true || prior.WarStartingTurn<0 ||
            prior.TurnWhenStateBegun!=prior.WarStartingTurn || prior.WarInitiatorEmpireIndex!=seat && prior.WarInitiatorEmpireIndex!=peer ||
            now.DiplomaticState!="Peace" || now.IsAtWar!=false || now.TurnWhenStateBegun!=n.Turn ||
            now.WarStartingTurn!=-1 || now.WarInitiatorEmpireIndex!=-1 || now.Conflict is not {Treaty:null} ||
            prior.PendingTreatyPropositions is not [{TreatyType:"EndWar",PropositionStatus:"Proposed"} term] ||
            term.InitiatorEmpireIndex!=peer || term.SignerEmpireIndex!=seat || term.TurnProposed<prior.WarStartingTurn || term.TurnProposed>m.Turn ||
            prior.Conflict?.Treaty is not {Category:"EndWar",Status:"Proposed"} source ||
            p.GetValueOrDefault("review")!=BilateralOrderRules.Offer(seat,peer,source.Category,source.Status,
                source.InitiatorEmpireIndex,source.SignerEmpireIndex,source.TurnProposed,source.Bribe,source.BribeExact) ||
            prior.AvailableActions?.Where(x=>x?.Action=="SignTreaty").Take(2).ToArray() is not
                [{IsAvailable:true,CanAfford:true,FailureFlags:"None",DestinationState:"Peace"}] ||
            now.AvailableActions?.Where(x=>x?.Action=="SignTreaty").Take(2).ToArray() is not [{IsAvailable:false}])return "";

        string terms=FormattableString.Invariant($" E{peer} proposed EndWar on T{term.TurnProposed}. E{seat} signed on T{n.Turn}.");
        var readings=new List<string>(2);
        void Support(int who,float? start,float? end){
            if(start is >=0 and <=100 && end is >=0 and <=100)
                readings.Add(FormattableString.Invariant($"{DiplomacyNumbers.Support(start)} -> {DiplomacyNumbers.Support(end)} for E{who}"));
        }
        Support(seat,prior.MyWarSupport,now.MyWarSupport);
        if(prior.TheirWarSupportKnown==true && now.TheirWarSupportKnown==true)
            Support(peer,prior.TheirWarSupport,now.TheirWarSupport);
        return readings.Count==0?terms:terms+FormattableString.Invariant($" War support from F{m.SandboxFrame} to F{n.SandboxFrame} was {string.Join(" and ",readings)}.");
    }

    private static bool CrisisComplianceRecorded(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        EmbassyConflictDto? source,EmbassyConflictDto? result,int me,int peer)
    {
        if (source?.CrisisStatus is null or "" or "None" or "InternationalCrisisVoteEnded" ||
            result?.CrisisStatus != "InternationalCrisisVoteEnded" ||
            result.MustAnswerEnforcedDemand == true)
            return false;
        return source.MustAnswerEnforcedDemand == true && result.MustAnswerEnforcedDemand == false;
    }

    private static bool CrisisClosed(EmpireCompleteHumanView before,EmpireCompleteHumanView after,int peer)
    {
        int me=before.Meta.EmpireIndex;
        var source=before.Diplomacy.MajorRelations.Find(x=>x.OtherEmpireIndex==peer)?.Conflict;
        var result=after.Diplomacy.MajorRelations.Find(x=>x.OtherEmpireIndex==peer)?.Conflict;
        if (source!=null || result!=null)
            return !string.IsNullOrEmpty(source?.CrisisStatus) && source.CrisisStatus!="None" &&
                result?.CrisisStatus=="None";
        bool Matching(DemandDto x)=>x.InitiatorEmpireIndex==me && x.TargetEmpireIndex==peer ||
            x.InitiatorEmpireIndex==peer && x.TargetEmpireIndex==me;
        bool Active(EmpireCompleteHumanView v)=>v.Diplomacy.Demands.Any(x=>Matching(x) && EnginePanelInspector.IsLiveDemandTerm(x));
        return Active(before) && !Active(after);
    }

    private static bool RebellionClosed(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        MajorDiplomaticRelationDto from,MajorDiplomaticRelationDto to,int peer)
    {
        if (to.Conflict?.Treaty is { Status: "Signed", Category: "EndRebellion" })
            return true;
        if (from.Conflict != null || to.Conflict != null)
            return false;
        bool vassalRestored = !before.Diplomacy.VassalEmpireIndices.Contains(peer) &&
            after.Diplomacy.VassalEmpireIndices.Contains(peer);
        bool liegeRestored = before.Diplomacy.LiegeEmpireIndex != peer &&
            after.Diplomacy.LiegeEmpireIndex == peer;
        bool warEndedToPeaceOrVassal = from.IsAtWar == true && to.IsAtWar == false &&
            (vassalRestored || liegeRestored ||
             string.Equals(to.DiplomaticState, "VassalToLiege", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(to.DiplomaticState, "LiegeToVassal", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(to.DiplomaticState, "Peace", StringComparison.OrdinalIgnoreCase));
        return warEndedToPeaceOrVassal || vassalRestored || liegeRestored;
    }

    private static string? GiftChange(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        Dictionary<string,string> p,string action,int peer)
    {
        int me=before.Meta.EmpireIndex;
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,17) && action is not ("accept" or "refuse"))
        {
            var a=before.Diplomacy.MajorRelations.First(r=>r.OtherEmpireIndex==peer);
            var b=after.Diplomacy.MajorRelations.First(r=>r.OtherEmpireIndex==peer);
            var draft=a.GiftDraft;
            var next=b.GiftDraft;
            if (action=="open")
                return draft==null && GiftOfferRules.CanStart(before,a) && GiftOfferRules.CanReview(after,b)?
                    $"Private gift editor opened for E{peer}.":null;
            if (!GiftOfferRules.CanReview(before,a) || draft==null || p.GetValueOrDefault("review")!=draft.Review)return null;
            bool Sent(GiftPropositionDto g)=>g.InitiatorEmpireIndex==me && g.OtherEmpireIndex==peer && g.IsInitiator &&
                GiftBinding.Posted(after.Meta,g) && g.Status=="Proposed";
            if (before.Diplomacy.PendingGifts.Any(Sent))return null;
            var pending=after.Diplomacy.PendingGifts.Where(Sent).ToList();
            if (action=="cancel")return next==null && pending.Count==0 &&
                !after.Diplomacy.PendingGifts.Any(g=>g.InitiatorEmpireIndex==me && g.OtherEmpireIndex==peer)?
                $"Private draft for E{peer} cancelled.":null;
            if (draft.CancelOnly)return null;
            if (action=="propose")
            {
                if (next!=null)return null;
                if (pending.Count==1)
                {
                    var g=pending[0];
                    if (g.ProposedAtTurn!=before.Meta.Turn || g.MoneyExact!=draft.Money ||
                        g.InfluenceExact!=draft.Influence || g.AvailableEntities.Any(e=>!e.IsIncluded) ||
                        !g.AvailableEntities.Select(e=>e.EntityGuid).Order().SequenceEqual(draft.Entities.Order()))return null;
                    return $"Gift proposed to E{peer}. Money {draft.Money}, Influence {draft.Influence}, assets {draft.Entities.Count}. Awaiting acceptance.";
                }
                if (pending.Count!=0 || after.Meta.Turn!=before.Meta.Turn ||
                    after.Diplomacy.PendingGifts.Any(g=>g.InitiatorEmpireIndex==me && g.OtherEmpireIndex==peer))
                    return null;
                // GiftOfferRules.CanReview normally guarantees both amounts are present.
                // Keep the verification fail-closed if a malformed snapshot bypasses that contract.
                if (draft.Money is not decimal giftMoney || draft.Influence is not decimal giftInf)
                    return null;
                if (giftMoney<=0m && giftInf<=0m && draft.Entities.Count==0)return null;
                var prevNotes=before.EventsAndNotifications?.RecentNotifications;
                var afterNotes=after.EventsAndNotifications?.RecentNotifications;
                bool HasSingleNewGiftNotice(string category,string peerField)
                {
                    if (afterNotes==null)return false;
                    string peerText=peer.ToString(CultureInfo.InvariantCulture);
                    var found=afterNotes.Where(n=>n!=null && n.Category==category &&
                        (string.IsNullOrEmpty(n.DataType) || n.DataType==category+"NotificationData") &&
                        n.FirstSeenTurn==after.Meta.Turn && (n.ObservedAtTurn??n.Turn)==after.Meta.Turn &&
                        (n.ViewerEmpireIndex==null || n.ViewerEmpireIndex==me) && n.IsNewThisTurn &&
                        n.Fields!=null && n.Fields.GetValueOrDefault(peerField)==peerText).Take(2).ToList();
                    return found.Count==1 &&
                        (prevNotes==null || !prevNotes.Any(n=>n!=null && n.NotificationId==found[0].NotificationId)) &&
                        afterNotes.Count(n=>n!=null && n.NotificationId==found[0].NotificationId)==1;
                }
                bool acceptedNotice=HasSingleNewGiftNotice("GiftAccepted","EmpireWhoAccepted");
                bool refusedNotice=HasSingleNewGiftNotice("GiftRefused","EmpireWhoRefused");
                if (acceptedNotice==refusedNotice)return null;
                if ((ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) ||
                     ActionAvailabilityEvaluator.SupportsBridgeVersion(after,0,6,20)) &&
                    !SingleFreshGiftReply(before,after,peer))return null;
                static bool OwnsAsset(EmpireCompleteHumanView v,ulong id)=>v.Settlements.Any(s=>s.SettlementGuid==id) ||
                    FieldOperationRules.Army(v,id)!=null || FieldOperationRules.Squadron(v,id)!=null;
                if (acceptedNotice)
                {
                    static bool Paid(decimal? start,decimal? end,decimal amount)=>amount==0m ||
                        (amount>0m && start.HasValue && end.HasValue && start.Value-end.Value>=amount);
                    if (!Paid(BalanceReading.Money(before.Economy),BalanceReading.Money(after.Economy),giftMoney) ||
                        !Paid(BalanceReading.Influence(before.Economy),BalanceReading.Influence(after.Economy),giftInf) ||
                        draft.Entities.Any(id=>!OwnsAsset(before,id) || OwnsAsset(after,id)))
                        return null;
                    return $"Gift proposed to E{peer} and accepted immediately. Money {draft.Money}, Influence {draft.Influence}, assets {draft.Entities.Count}.";
                }
                if (draft.Entities.Any(id=>!OwnsAsset(after,id)))return null;
                return $"Gift proposed to E{peer} and refused immediately. Money {draft.Money}, Influence {draft.Influence}, assets {draft.Entities.Count}.";
            }
            if (next==null || !GiftOfferRules.CanEdit(after,b) || pending.Count!=0 || next.Review==draft.Review)return null;
            var items=draft.Entities.ToHashSet();
            decimal? money=draft.Money, influence=draft.Influence;
            if (action=="amount" && decimal.TryParse(p.GetValueOrDefault("amount"),NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,out decimal amount))
            {
                if (p.GetValueOrDefault("currency")=="Money" && money!=amount)money=amount;
                else if (p.GetValueOrDefault("currency")=="Influence" && influence!=amount)influence=amount;
                else return null;
            }
            else if (action=="entity" && ulong.TryParse(p.GetValueOrDefault("entityGuid"),out var id) &&
                bool.TryParse(p.GetValueOrDefault("include"),out var include))
            {
                if (!(include?items.Add(id):items.Remove(id)))return null;
            }
            else return null;
            return money==next.Money && influence==next.Influence && items.SetEquals(next.Entities)?
                $"Private draft updated for E{peer}. Money {money}, Influence {influence}, included IDs [{string.Join(",",next.Entities)}]. No gift sent.":null;
        }
        if (action=="propose")
        {
            bool Amount(string key,out decimal amount) { amount=0m; return p.TryGetValue(key,out var raw) &&
                decimal.TryParse(raw,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out amount) &&
                amount>=0 && ExperimentFiles.ValidStock(amount); }
            if (!Amount("money",out decimal cash) || !Amount("influence",out decimal inf))return null;
            ulong? item=null;
            if (p.TryGetValue("entityGuid",out var rawItem))
            {
                if (!ulong.TryParse(rawItem,out var parsedItem) || parsedItem==0)return null;
                item=parsedItem;
            }
            if (cash==0 && inf==0 && !item.HasValue)return null;
            bool Matches(GiftPropositionDto x)=>x.InitiatorEmpireIndex==me && x.OtherEmpireIndex==peer &&
                x.IsInitiator && GiftBinding.Posted(after.Meta,x) && x.ProposedAtTurn==before.Meta.Turn && x.Status=="Proposed" &&
                DiplomacyNumbers.Read(x.MoneyExact,x.MoneyCurrent)==cash &&
                DiplomacyNumbers.Read(x.InfluenceExact,x.InfluenceCurrent)==inf &&
                (!item.HasValue ? x.AvailableEntities.Count==0 : x.AvailableEntities.Count==1 &&
                    x.AvailableEntities[0].EntityGuid==item.Value && x.AvailableEntities[0].IsIncluded);
            if (before.Diplomacy.PendingGifts.Any(Matches) || after.Diplomacy.PendingGifts.Count(Matches)!=1)return null;
            return $"Gift proposed to E{peer}. Money {cash}, Influence {inf}."+(item==0?"":$" Included own asset {item}.")+" Awaiting acceptance.";
        }
        var old=BilateralOrderRules.Incoming(before,peer);
        if (old==null || action is not ("accept" or "refuse") ||
            p.GetValueOrDefault("review")!=BilateralOrderRules.Gift(me,peer,old) ||
            after.Diplomacy.PendingGifts.Any(x=>x.InitiatorEmpireIndex==peer && x.OtherEmpireIndex==me))return null;
        if (action=="refuse")return $"Declined the current gift from E{peer}. This proposal has closed.";
        if (!GiftBinding.HasContents(old))return null;
        // Verify the reviewed incoming gift closed and at least the gifted amounts reached this seat
        // (tolerating same-frame concurrent income while rejecting uncredited or decreased balances).
        bool Received(decimal? start,decimal? end,decimal amount)=>amount==0 || (amount>0 && end-start>=amount);
        bool Owns(EmpireCompleteHumanView v,ulong id)=>v.Settlements.Any(s=>s.SettlementGuid==id) ||
            FieldOperationRules.Army(v,id)!=null || FieldOperationRules.Squadron(v,id)!=null;
        if (DiplomacyNumbers.Read(old.MoneyExact,old.MoneyCurrent) is not decimal receivedMoney ||
            DiplomacyNumbers.Read(old.InfluenceExact,old.InfluenceCurrent) is not decimal receivedInfluence ||
            !Received(BalanceReading.Money(before.Economy),BalanceReading.Money(after.Economy),receivedMoney) ||
            !Received(BalanceReading.Influence(before.Economy),BalanceReading.Influence(after.Economy),receivedInfluence) ||
            old.AvailableEntities.Any(x=>Owns(before,x.EntityGuid) || !Owns(after,x.EntityGuid)))return null;
        return $"Accepted gift from E{peer}. Received {receivedMoney:G29} Money, {receivedInfluence:G29} Influence and {old.AvailableEntities.Count} assets.";
    }
}
