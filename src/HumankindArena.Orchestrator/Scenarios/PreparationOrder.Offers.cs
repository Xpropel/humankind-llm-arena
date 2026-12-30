using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal sealed partial class PreparationOrder
{
    // Operator-only price pin for a signed counteroffer. Never forwarded as an order argument.
    public decimal? ExpectedTransfer { get; set; }
    private string? ProposalAction => Tool=="diplomacy" ? Args.GetValueOrDefault("action") : null;
    private bool IsProposalReply => ProposalAction is "SignTreaty" or "SignAgreement" or "CounterTreaty" or "CounterAgreement";
    private bool IsProposalTrial => IsProposalReply || ProposalAction is "ProposeAllianceTreaty" or "ProposeEndWarTreaty" or "ProposeEconomicalAgreement" or
        "ProposeCulturalAgreement" or "ProposeMilitaryAgreement" or "ProposeInformationAgreement";

    internal sealed record OfferStep(int Seat,int Peer,string Action,decimal? Transfer)
    {
        internal bool Treaty=>Action.EndsWith("Treaty",StringComparison.Ordinal);
        internal bool Propose=>Action.StartsWith("Propose",StringComparison.Ordinal);
        internal bool Counter=>Action.StartsWith("Counter",StringComparison.Ordinal);
        internal string Category=>Propose ? Treaty ? OutgoingTreaty.Kind(Action)??"" : Action["Propose".Length..^"Agreement".Length] : "";
        internal (int,int,bool) Pair=>(Math.Min(Seat,Peer),Math.Max(Seat,Peer),Treaty);
    }

    private OfferStep? ReadOfferStep(int count)
    {
        if (!IsProposalTrial || Seat<0 || Seat>=count || Args.Count!=2 ||
            !int.TryParse(Args.GetValueOrDefault("empireId"),NumberStyles.None,CultureInfo.InvariantCulture,out int peer) ||
            peer>=count || peer==Seat || ExpectedTransfer<0 || ExpectedTransfer.HasValue &&
                (ProposalAction is not ("SignAgreement" or "SignTreaty") || !ExperimentFiles.ValidStock(ExpectedTransfer)))
            return null;
        return new(Seat,peer,ProposalAction!,ExpectedTransfer);
    }

    internal static void ValidateOfferSteps(IEnumerable<PreparationOrder> steps,int count)
    {
        var open=new Dictionary<(int,int,bool),(int Signer,bool Countered)>();
        foreach(var item in steps.Where(s=>s.IsProposalTrial))
        {
            var step=item.ReadOfferStep(count) ?? throw new InvalidDataException("Malformed bilateral proposal.");
            if (step.Propose && open.TryAdd(step.Pair,(step.Peer,false)))continue;
            if (!step.Propose && open.TryGetValue(step.Pair,out var pending) && step.Seat==pending.Signer)
            {
                if (step.Counter && !pending.Countered) {open[step.Pair]=(step.Peer,true);continue;}
                if (!step.Counter && step.Transfer.HasValue==pending.Countered) {open.Remove(step.Pair);continue;}
            }
            throw new InvalidDataException("Reply only to an offer from this preparation. Sign a counteroffer with its exact ExpectedTransfer.");
        }
    }

    internal sealed partial class PreparedOffers
    {
        internal sealed record Offer(string Category,string Status,int Proposer,int Signer,int Turn,decimal? Quote);
        internal sealed record Reading(Offer? Current,string? Level,string? Next,decimal? ActorMoney,decimal? PeerMoney,int ActorFrame,
            (int Initiator,int Start)? War=null);
        internal sealed record Check(OfferStep Step,Reading Before,string Id,string? Review);

        private readonly GameOverviewDto game;
        private readonly int count;
        private readonly Dictionary<(int,int,bool),Offer> sent=new();
        private readonly Dictionary<(int,int,bool),(int Initiator,int Start)> wars=new();

        internal PreparedOffers(GameOverviewDto game,ScenarioPlan plan)
        {
            ValidateOfferSteps(plan.AtHandoff,plan.SeatCount);
            ValidateSettlementSteps(plan.AtHandoff,plan.SeatCount);
            this.game=game;
            count=plan.SeatCount;
        }

        private static InvalidDataException Invalid()=>new(
            "The two current embassies did not confirm this preparation's selected offer, signer, price or result. Keep the branch held.");
        private async Task<EmpireCompleteHumanView> Peer(BridgeApiClient bridge,int peer,CancellationToken token)
        {
            var v=await bridge.GetEmpireHumanViewAsync(peer,true,true,token) ?? throw Invalid();
            PlayerViewBoundary.Check(v,peer,game.GameId,game.Turn);
            return v;
        }

        private MajorDiplomaticRelationDto Embassy(EmpireCompleteHumanView v,int me,int peer)
        {
            if (v.Meta.EmpireIndex!=me || v.Meta.Turn!=game.Turn || v.Meta.GameId!=game.GameId || v.Meta.LoadId!=game.LoadId ||
                string.IsNullOrEmpty(game.LoadId) || !v.Meta.IsAlive || v.UnavailableSections.Count!=0 ||
                !DiplomaticViewerRules.KnowsMajor(v.Meta,peer) || !ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,19))
                throw Invalid();
            var records=v.Diplomacy.MajorRelations.Where(r=>r.OtherEmpireIndex==peer).ToList();
            return records is [{OtherIsAlive:true}] ? records[0] : throw Invalid();
        }

        private static Offer? Current(MajorDiplomaticRelationDto r,bool treaty)
        {
            Offer? offer;
            var list=r.PendingTreatyPropositions;
            if (treaty)
            {
                if (list==null || list.Count>1)throw Invalid();
                offer=list is [var t] ? new(t.TreatyType,t.PropositionStatus,t.InitiatorEmpireIndex,t.SignerEmpireIndex,t.TurnProposed,t.BribeExact) : null;
            }
            else offer=r.PendingAgreementProposition is {} p ?
                new(p.Category,p.Status,p.InitiatorEmpireIndex,p.SignerEmpireIndex,p.TurnProposed,p.BribeExact) : null;
            var evidence=treaty?r.Conflict?.Treaty:r.Conflict?.Agreement;
            if (evidence is {} e && (offer!=null || e.Status is "Proposed" or "Countered") &&
                new Offer(e.Category,e.Status,e.InitiatorEmpireIndex,e.SignerEmpireIndex,e.TurnProposed,e.BribeExact)!=offer)
                throw Invalid();
            return offer;
        }

        // A linked vassal conflict cannot be settled as a separate direct war.
        private static (int Initiator,int Start) DirectWar(EmpireCompleteHumanView one,MajorDiplomaticRelationDto left,
            EmpireCompleteHumanView two,MajorDiplomaticRelationDto right)
        {
            bool Direct(EmpireCompleteHumanView v,MajorDiplomaticRelationDto row) =>
                row.IsAtWar==true && row.DiplomaticState=="War" && row.WarScoreStatus=="Direct" &&
                row.Conflict?.SurrenderSlotsRead==true && DiplomaticViewerRules.ConflictVisible(v.Meta,row) &&
                row.WarStartingTurn>=0 && row.WarStartingTurn<=v.Meta.Turn &&
                (row.WarInitiatorEmpireIndex==v.Meta.EmpireIndex || row.WarInitiatorEmpireIndex==row.OtherEmpireIndex);
            if (!Direct(one,left) || !Direct(two,right) || left.WarStartingTurn!=right.WarStartingTurn ||
                left.WarInitiatorEmpireIndex!=right.WarInitiatorEmpireIndex)throw Invalid();
            return (left.WarInitiatorEmpireIndex,left.WarStartingTurn);
        }

        private static SurrenderPropositionDto[] TermsFor(EmpireCompleteHumanView v,int peer)
        {
            int seat=v.Meta.EmpireIndex;
            return v.Diplomacy.SurrenderPropositions.Where(s=>(s.WinnerEmpireIndex==seat && s.LoserEmpireIndex==peer) ||
                (s.LoserEmpireIndex==seat && s.WinnerEmpireIndex==peer)).ToArray();
        }

        private Reading Read(OfferStep step,EmpireCompleteHumanView actor,EmpireCompleteHumanView peer,string category)
        {
            var own=Embassy(actor,step.Seat,step.Peer);
            var theirs=Embassy(peer,step.Peer,step.Seat);
            string? Level(MajorDiplomaticRelationDto row)=>step.Treaty?row.DiplomaticState:row.CurrentLevels?.Level(category);
            // SignTreaty changes the diplomatic state, not an agreement track.
            // Do not fabricate an alliance upgrade for an arbitrary treaty.
            string? Next(MajorDiplomaticRelationDto row)=>step.Treaty?null:row.NextLevels?.Level(category);
            (int Initiator,int Start)? war=null;
            if (step.Treaty && category=="EndWar")
            {
                if (TermsFor(actor,step.Peer).Length!=0 || TermsFor(peer,step.Seat).Length!=0)throw Invalid();
                if (own.IsAtWar==true)war=DirectWar(actor,own,peer,theirs);
                else if (own.IsAtWar!=false || theirs.IsAtWar!=false || own.DiplomaticState!="Peace")throw Invalid();
            }
            var now=Current(own,step.Treaty);
            if (now!=Current(theirs,step.Treaty) || Level(own)!=Level(theirs) ||
                string.IsNullOrWhiteSpace(Level(own)) || Level(own)=="Unknown" || Next(own)!=Next(theirs))throw Invalid();
            return new(now,Level(own),Next(own),actor.Economy.MoneyStockExact,peer.Economy.MoneyStockExact,actor.Meta.SandboxFrame,war);
        }

        internal async Task<Check?> ReviewAsync(PreparationOrder order,EmpireCompleteHumanView v,string id,
            BridgeApiClient bridge,CancellationToken ct)
        {
            if (!order.IsProposalTrial)return null;
            var step=order.ReadOfferStep(count) ?? throw Invalid();
            return Review(step,v,await Peer(bridge,step.Peer,ct),id);
        }

        internal Check Review(OfferStep step,EmpireCompleteHumanView actor,EmpireCompleteHumanView peer,string id)
        {
            var prior=sent.GetValueOrDefault(step.Pair);
            var current=Read(step,actor,peer,prior?.Category??step.Category);
            if ((prior==null)!=step.Propose || prior!=current.Current ||
                prior?.Category=="EndWar" && (!wars.TryGetValue(step.Pair,out var war) || current.War!=war))
                throw Invalid();
            var own=Embassy(actor,step.Seat,step.Peer);
            if (own.AvailableActions.Where(a=>a.Action==step.Action).ToArray() is not [{IsAvailable:true,CanAfford:true,FailureFlags:"None"}])
                throw Invalid();
            if (step.Propose)
            {
                if (step.Transfer.HasValue || step.Treaty && (step.Category=="EndWar" ? current.War==null :
                    step.Category!="Alliance" || current.Level=="Alliance") ||
                    !step.Treaty && (current.Level==current.Next || string.IsNullOrWhiteSpace(current.Next) || current.Next=="Unknown"))
                    throw Invalid();
                return new(step,current,id,null);
            }
            if (prior==null || prior.Signer!=step.Seat || prior.Turn!=game.Turn ||
                step.Counter && prior.Status!="Proposed" || !step.Counter && (prior.Status=="Countered")!=step.Transfer.HasValue)
                throw Invalid();
            if (step.Transfer.HasValue && (prior.Quote!=step.Transfer || !(step.Transfer<=current.ActorMoney) ||
                !current.PeerMoney.HasValue || EmbassyBinding.SigningTransfer(actor.Meta,own,step.Action)!=step.Transfer))
                throw Invalid();
            string review=BilateralOrderRules.Reply(step.Seat,own,step.Action);
            if (string.IsNullOrEmpty(review))throw Invalid();
            return new(step,current,id,review);
        }

        internal async Task ConfirmAsync(Check check,ToolProcessOutcome outcome,BridgeApiClient bridge,CancellationToken ct)
        {
            if (!outcome.Succeeded || outcome.AuditedActions.Count!=1 || outcome.ErrorCode=="PendingOrUnverified")throw Invalid();
            var (cmd,res)=outcome.AuditedActions[0];
            Confirm(check,outcome.UpdatedView,await Peer(bridge,check.Step.Peer,ct),cmd,res);
        }

        internal void Confirm(Check check,EmpireCompleteHumanView actor,EmpireCompleteHumanView peer,
            GameActionCommandDto cmd,GameActionResultDto res)
        {
            var step=check.Step;
            var prior=sent.GetValueOrDefault(step.Pair);
            if (!res.Succeeded || res.IsTimeout || res.OutcomeKind!=OrderOutcomeKind.Applied || res.OrderType!="OrderDiplomaticAction" ||
                cmd.ActionId!=check.Id || cmd.ActionType!="diplomatic_action" || cmd.Parameters.Count!=(step.Propose?2:3) ||
                cmd.Parameters.GetValueOrDefault("otherEmpireIndex")!=step.Peer.ToString(CultureInfo.InvariantCulture) ||
                cmd.Parameters.GetValueOrDefault("action")!=step.Action || cmd.Parameters.GetValueOrDefault("review")!=check.Review ||
                actor.Meta.SandboxFrame<=check.Before.ActorFrame || prior!=check.Before.Current)throw Invalid();
            var result=Read(step,actor,peer,prior?.Category??step.Category);
            if (step.Propose || step.Counter)
            {
                if (result.Current is not {} offer || offer.Signer!=step.Peer || offer.Turn!=game.Turn ||
                    check.Before.Level!=result.Level || check.Before.Next!=result.Next || check.Before.War!=result.War ||
                    (step.Propose ? offer.Proposer!=step.Seat || offer.Status!="Proposed" || offer.Category!=step.Category :
                        prior==null || offer!=prior with {Status="Countered",Signer=step.Peer} || !offer.Quote.HasValue))
                    throw Invalid();
                sent[step.Pair]=offer;
                if (result.War is {} war)wars[step.Pair]=war;
                return;
            }
            bool completed=step.Treaty ? prior?.Category switch
            {
                "Alliance"=>result.Level=="Alliance",
                "EndWar"=>check.Before.War!=null && result.War==null && result.Level=="Peace",
                _=>false
            } : result.Level==check.Before.Next;
            if (prior==null || result.Current!=null || result.Level==check.Before.Level || !completed ||
                step.Transfer.HasValue && (check.Before.ActorMoney-result.ActorMoney!=step.Transfer ||
                    result.PeerMoney-check.Before.PeerMoney!=step.Transfer))throw Invalid();
            sent.Remove(step.Pair);
            wars.Remove(step.Pair);
        }
    }
}
