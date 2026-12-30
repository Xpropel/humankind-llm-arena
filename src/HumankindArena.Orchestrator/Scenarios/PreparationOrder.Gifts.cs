using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal sealed partial class PreparationOrder
{
    /// <summary>Explicit operator opt-in to leave a private gift draft open at handoff (never forwarded to game).</summary>
    public bool AllowOpenGiftDraft { get; set; }

    private bool IsGiftAction => Tool=="diplomacy" && Args.GetValueOrDefault("action") is
        "OpenGift" or "SetGiftAmount" or "SetGiftEntity" or "ProposeGift" or "CancelGift" or "AcceptGift" or "RefuseGift";

    internal sealed record GiftStep(int Sender,int Recipient,string Op,string? Currency=null,decimal? Amount=null,
        ulong? EntityGuid=null,bool? Include=null)
    {
        public bool Reply => Op is "accept" or "refuse";
        public int Actor => Reply ? Recipient : Sender;
        public int Peer => Reply ? Sender : Recipient;
        public (int,int) Pair => (Sender,Recipient);
    }

    private GiftStep? ReadGiftStep(int count)
    {
        if (!IsGiftAction || Seat<0 || Seat>=count ||
            !int.TryParse(Args.GetValueOrDefault("empireId"),NumberStyles.None,CultureInfo.InvariantCulture,out int other) ||
            other<0 || other>=count || other==Seat) return null;
        if (Args["action"]=="SetGiftAmount")
        {
            string? currency=Args.GetValueOrDefault("currency");
            string? text=Args.GetValueOrDefault("amount");
            if (Args.Count!=4 || currency is not ("Money" or "Influence") || string.IsNullOrEmpty(text) ||
                !decimal.TryParse(text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out decimal amount) ||
                amount<=0 || !ExperimentFiles.ValidStock(amount))return null;
            // Reject decimal parsing that rounded a longer input before it reached the game.
            static string Canonical(string n) => (n.Contains('.') ? n.TrimEnd('0').TrimEnd('.') : n).TrimStart('0');
            if (Canonical(text)!=Canonical(amount.ToString(CultureInfo.InvariantCulture)))return null;
            return new(Seat,other,"amount",currency,amount);
        }
        if (Args["action"]=="SetGiftEntity")
        {
            string? idText=Args.GetValueOrDefault("giftEntityId");
            string? incText=Args.GetValueOrDefault("include");
            if (Args.Count!=4 || string.IsNullOrEmpty(idText) ||
                !ulong.TryParse(idText,NumberStyles.None,CultureInfo.InvariantCulture,out ulong entityId) || entityId==0 ||
                idText!=entityId.ToString(CultureInfo.InvariantCulture) ||
                incText is not ("true" or "false"))return null;
            return new(Seat,other,"entity",EntityGuid:entityId,Include:incText=="true");
        }
        if (Args.Count!=2)return null;
        return Args["action"] switch
        {
            "OpenGift"=>new(Seat,other,"open"),
            "ProposeGift"=>new(Seat,other,"propose"),
            "CancelGift"=>new(Seat,other,"cancel"),
            "AcceptGift"=>new(other,Seat,"accept"),
            "RefuseGift"=>new(other,Seat,"refuse"),
            _=>null
        };
    }

    private sealed class PlannedGiftDraft
    {
        public bool Proposed;
        public bool HasAmount;
        public bool AllowOpen;
        public HashSet<ulong> Entities { get; } = new();
    }

    // Verify the whole plan before loading the branch. The only way to acquire a
    // reply is to propose a nonempty gift earlier in this very same experiment.
    internal static void ValidateGiftSteps(IEnumerable<PreparationOrder> steps,int count)
    {
        var active=new Dictionary<(int,int),PlannedGiftDraft>();
        foreach (var order in steps.Where(s=>s.IsGiftAction))
        {
            var step=order.ReadGiftStep(count) ?? throw new InvalidDataException("Invalid gift preparation step.");
            var state=active.GetValueOrDefault(step.Pair);
            switch (step.Op)
            {
                case "open" when state==null && !active.ContainsKey((step.Recipient,step.Sender)):
                    active.Add(step.Pair,new PlannedGiftDraft { AllowOpen = order.AllowOpenGiftDraft });break;
                case "amount" when state is { Proposed: false }:
                    state.HasAmount=true;state.AllowOpen=order.AllowOpenGiftDraft;break;
                case "entity" when state is { Proposed: false } && step.EntityGuid is ulong id && step.Include is bool inc &&
                    (inc ? state.Entities.Add(id) : state.Entities.Remove(id)):
                    state.AllowOpen=order.AllowOpenGiftDraft;break;
                case "propose" when state is { Proposed: false } && (state.HasAmount || state.Entities.Count>0):
                    state.Proposed=true;state.AllowOpen=false;break;
                case "cancel" when state is { Proposed: false }:
                case "accept" or "refuse" when state is { Proposed: true }:
                    active.Remove(step.Pair);break;
                default:throw new InvalidDataException("Use a new gift draft and explicit amount or asset before proposing. Only its recipient may reply to that proposal.");
            }
        }
        if (active.Values.Any(s=>!s.Proposed && !s.AllowOpen))
            throw new InvalidDataException("Finish each private gift draft with an explicit ProposeGift or CancelGift.");
    }

    // This object lives for one operator execution only. Never seed it from a save,
    // reuse a prior invocation, forward the peer's snapshot, or submit a second order.
    internal sealed class PreparedGifts
    {
        internal sealed record Gift(string Review,decimal Money,decimal Influence,bool Published,string Entities="")
        {
            internal HashSet<ulong> EntityIds() => string.IsNullOrEmpty(Entities)
                ? new HashSet<ulong>()
                : Entities.Split(',').Select(s=>ulong.Parse(s,CultureInfo.InvariantCulture)).ToHashSet();
        }
        internal sealed record Observation(Gift? Current,int ActorFrame,decimal? SentMoney,decimal? SentInfluence,
            decimal? ReceivedMoney,decimal? ReceivedInfluence);
        internal sealed record Check(GiftStep Step,string CallId,Observation Before);

        private static string CanonicalEntities(IEnumerable<ulong> ids) =>
            string.Join(",",ids.OrderBy(id=>id).Select(id=>id.ToString(CultureInfo.InvariantCulture)));

        private static string? ExpectedEntities(Gift prior,ulong entityId,bool include)
        {
            var ids=prior.EntityIds();
            if (!(include ? ids.Add(entityId) : ids.Remove(entityId)))return null;
            return CanonicalEntities(ids);
        }

        private static bool OwnsAsset(EmpireCompleteHumanView v,ulong id) =>
            v.Settlements.Any(s=>s!=null && s.SettlementGuid==id) ||
            FieldOperationRules.Army(v,id)!=null || FieldOperationRules.Squadron(v,id)!=null;

        private readonly Dictionary<(int,int),Gift> created=new();
        private readonly GameOverviewDto game;
        private readonly int seats;
        internal PreparedGifts(GameOverviewDto game,IEnumerable<PreparationOrder> steps,int seats)
        {
            ValidateGiftSteps(steps,seats);
            this.game=game;
            this.seats=seats;
        }

        private static InvalidDataException Invalid() =>
            new("Gift preparation could not verify this experiment's bilateral state. Stop at the held turn.");

        private async Task<EmpireCompleteHumanView> PeerAsync(BridgeApiClient bridge,int peer,CancellationToken ct)
        {
            var view=await bridge.GetEmpireHumanViewAsync(peer,true,true,ct) ?? throw Invalid();
            PlayerViewBoundary.Check(view,peer,game.GameId,game.Turn);
            return view;
        }

        internal async Task<Check?> ReviewAsync(PreparationOrder order,EmpireCompleteHumanView actor,
            string callId,BridgeApiClient bridge,CancellationToken ct)
        {
            if (!order.IsGiftAction)return null;
            var step=order.ReadGiftStep(seats) ?? throw Invalid();
            var other=await PeerAsync(bridge,step.Peer,ct);
            var (error,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand(callId,order.Tool,new(order.Args),actor);
            if (error!=null || cmd==null)throw Invalid();
            return Review(step,actor,other,callId,cmd);
        }

        internal async Task ConfirmAsync(Check check,ToolProcessOutcome outcome,BridgeApiClient bridge,CancellationToken ct)
        {
            if (!outcome.Succeeded || outcome.AuditedActions.Count!=1 || outcome.ErrorCode=="PendingOrUnverified")throw Invalid();
            var (cmd,res)=outcome.AuditedActions[0];
            var other=await PeerAsync(bridge,check.Step.Peer,ct);
            Confirm(check,outcome.UpdatedView,other,cmd,res);
        }

        private Observation Read(GiftStep step,EmpireCompleteHumanView actor,EmpireCompleteHumanView other)
        {
            var sender=step.Reply?other:actor;
            var recipient=step.Reply?actor:other;
            MajorDiplomaticRelationDto Relation(EmpireCompleteHumanView v,int seat,int peer)
            {
                if (v.Meta.EmpireIndex!=seat || !v.Meta.IsAlive || v.Meta.GameId!=game.GameId ||
                    string.IsNullOrWhiteSpace(game.LoadId) || v.Meta.LoadId!=game.LoadId || v.Meta.Turn!=game.Turn ||
                    !PlayerViewBoundary.SupportsLiveOrders(v.Meta.BridgeVersion) || v.UnavailableSections.Count!=0 ||
                    !DiplomaticViewerRules.KnowsMajor(v.Meta,peer))throw Invalid();
                var matches=v.Diplomacy.MajorRelations.Where(r=>r.OtherEmpireIndex==peer).ToList();
                return matches.Count==1 && matches[0].OtherIsAlive==true ? matches[0] : throw Invalid();
            }
            var sent=Relation(sender,step.Sender,step.Recipient);
            var received=Relation(recipient,step.Recipient,step.Sender);
            if (received.GiftDraft!=null)throw Invalid();
            GiftPropositionDto? Posted(EmpireCompleteHumanView view,bool initiator)
            {
                var offers=view.Diplomacy.PendingGifts.Where(x=>
                    (x.InitiatorEmpireIndex==step.Sender && x.OtherEmpireIndex==step.Recipient) ||
                    (x.InitiatorEmpireIndex==step.Recipient && x.OtherEmpireIndex==step.Sender)).ToList();
                if (offers.Count==0)return null;
                var offer=offers[0];
                if (offers.Count!=1 || !GiftBinding.Current(view.Meta) || !GiftBinding.Posted(view.Meta,offer) || offer.IsInitiator!=initiator ||
                    offer.InitiatorEmpireIndex!=step.Sender || offer.OtherEmpireIndex!=step.Recipient ||
                    offer.ProposedAtTurn!=game.Turn || offer.Status!="Proposed" ||
                    offer.AvailableEntities==null || offer.AvailableEntities.Any(e=>e==null || !e.IsIncluded || e.EntityGuid==0) ||
                    offer.AvailableEntities.Select(e=>e.EntityGuid).Distinct().Count()!=offer.AvailableEntities.Count ||
                    !(offer.MoneyExact>=0) || !(offer.InfluenceExact>=0) ||
                    offer.MoneyCurrent!=(float?)offer.MoneyExact || offer.InfluenceCurrent!=(float?)offer.InfluenceExact ||
                    !initiator && (offer.MoneyMaxExact.HasValue || offer.InfluenceMaxExact.HasValue ||
                        offer.MoneyMax.HasValue || offer.InfluenceMax.HasValue))throw Invalid();
                return offer;
            }
            var outgoing=Posted(sender,true);
            var incoming=Posted(recipient,false);
            Gift? current=null;
            if (sent.GiftDraft is {} d)
            {
                if (outgoing!=null || incoming!=null || !GiftBinding.CanReview(sender,sent) ||
                    d.CancelOnly || d.Entities==null || d.Money is not decimal money ||
                    d.Influence is not decimal influence)throw Invalid();
                current=new(d.Review,money,influence,false,CanonicalEntities(d.Entities));
            }
            else if (outgoing!=null || incoming!=null)
            {
                if (incoming==null || outgoing==null ||
                    outgoing.MoneyExact!=incoming.MoneyExact || outgoing.InfluenceExact!=incoming.InfluenceExact ||
                    incoming.MoneyExact is not decimal money || incoming.InfluenceExact is not decimal influence)throw Invalid();
                string outEntities=CanonicalEntities(outgoing.AvailableEntities.Select(e=>e.EntityGuid));
                string inEntities=CanonicalEntities(incoming.AvailableEntities.Select(e=>e.EntityGuid));
                if (outEntities!=inEntities)throw Invalid();
                var review=BilateralOrderRules.Gift(step.Recipient,step.Sender,incoming);
                if (string.IsNullOrWhiteSpace(review))throw Invalid();
                current=new(review,money,influence,true,inEntities);
            }
            return new(current,actor.Meta.SandboxFrame,sender.Economy.MoneyStockExact,sender.Economy.InfluenceStockExact,
                recipient.Economy.MoneyStockExact,recipient.Economy.InfluenceStockExact);
        }

        private static bool Matches(Check check,GameActionCommandDto cmd)
        {
            var step=check.Step;
            var args=cmd.Parameters;
            if (cmd.ActionId!=check.CallId || cmd.ActionType!="configure_gift" ||
                args.GetValueOrDefault("op")!=step.Op ||
                !int.TryParse(args.GetValueOrDefault("otherEmpireIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int peer) ||
                peer!=step.Peer || args.GetValueOrDefault("review")!=check.Before.Current?.Review)return false;
            if (step.Op=="amount")
                return args.Count==5 && args.GetValueOrDefault("currency")==step.Currency &&
                    decimal.TryParse(args.GetValueOrDefault("amount"),NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture,out decimal n) && n==step.Amount;
            if (step.Op=="entity")
                return args.Count==5 &&
                    ulong.TryParse(args.GetValueOrDefault("entityGuid"),NumberStyles.None,
                        CultureInfo.InvariantCulture,out ulong entityId) && entityId==step.EntityGuid &&
                    bool.TryParse(args.GetValueOrDefault("include"),out bool include) && include==step.Include;
            return args.Count==(step.Op=="open"?2:3);
        }

        internal Check Review(GiftStep step,EmpireCompleteHumanView actor,EmpireCompleteHumanView other,
            string callId,GameActionCommandDto cmd)
        {
            var before=Read(step,actor,other);
            var current=before.Current;
            if (current!=created.GetValueOrDefault(step.Pair) || (step.Op=="open")!=(current==null) ||
                step.Reply!=(current?.Published==true))throw Invalid();
            if (step.Op=="amount")
            {
                decimal? balance=step.Currency=="Money"?before.SentMoney:before.SentInfluence;
                if (!current!.Published && (actor.Economy.FixedPointScale is not int scale ||
                    !ExperimentFiles.ValidStock(step.Amount,scale) || !(step.Amount<=balance) ||
                    step.Amount==(step.Currency=="Money"?current.Money:current.Influence)))throw Invalid();
            }
            if (step.Op=="entity")
            {
                if (step.EntityGuid is not ulong entityId || entityId==0 || step.Include is not bool include)throw Invalid();
                var rel=actor.Diplomacy.MajorRelations.Single(r=>r.OtherEmpireIndex==step.Recipient);
                var ids=current!.EntityIds();
                if (ids.Contains(entityId)==include || include && !GiftOfferRules.CanSelect(actor,rel,entityId))throw Invalid();
            }
            if (step.Op=="propose" && !(current!.Money>0 || current.Influence>0 || current.Entities.Length>0))throw Invalid();
            if (step.Op=="accept" && current!.EntityIds().Any(id=>!OwnsAsset(other,id) || OwnsAsset(actor,id)))throw Invalid();
            var check=new Check(step,callId,before);
            if (!Matches(check,cmd))throw Invalid();
            return check;
        }

        internal void Confirm(Check check,EmpireCompleteHumanView actor,EmpireCompleteHumanView other,
            GameActionCommandDto cmd,GameActionResultDto res)
        {
            var step=check.Step;
            string expectedOrder=step.Op switch
            {
                "amount"=>"OrderUpdateGiftFimsInfo",
                "entity"=>"OrderUpdateGiftInfo",
                _=>"OrderDiplomaticAction"
            };
            if (!Matches(check,cmd) || !res.Succeeded || res.IsTimeout || res.OutcomeKind!=OrderOutcomeKind.Applied ||
                res.OrderType!=expectedOrder ||
                actor.Meta.SandboxFrame<=check.Before.ActorFrame || created.GetValueOrDefault(step.Pair)!=check.Before.Current)
                throw Invalid();
            var after=Read(step,actor,other);
            var now=after.Current;
            var prior=check.Before.Current;
            bool VerifiedTransfer(decimal? from,decimal? to,decimal? sent,decimal? received,decimal value) =>
                value==0 || from-sent==value && received-to==value;
            bool ok=step.Op switch
            {
                "open"=>now is {Published:false,Money:0,Influence:0,Entities:""},
                "amount"=>now is {Published:false} && now.Review!=prior!.Review &&
                    now.Money==(step.Currency=="Money"?step.Amount:prior.Money) &&
                    now.Influence==(step.Currency=="Influence"?step.Amount:prior.Influence) &&
                    now.Entities==prior.Entities,
                "entity"=>now is {Published:false} && now.Review!=prior!.Review &&
                    now.Money==prior.Money && now.Influence==prior.Influence &&
                    step.EntityGuid is ulong entityId && step.Include is bool include &&
                    ExpectedEntities(prior,entityId,include)==now.Entities,
                "propose"=>now?.Published==true && now.Money==prior!.Money && now.Influence==prior.Influence &&
                    now.Entities==prior.Entities,
                "cancel" or "refuse"=>now==null,
                "accept"=>now==null && VerifiedTransfer(check.Before.SentMoney,check.Before.ReceivedMoney,
                    after.SentMoney,after.ReceivedMoney,prior!.Money) &&
                    VerifiedTransfer(check.Before.SentInfluence,check.Before.ReceivedInfluence,
                    after.SentInfluence,after.ReceivedInfluence,prior.Influence) &&
                    prior.EntityIds().All(id=>!OwnsAsset(other,id) && OwnsAsset(actor,id)),
                _=>false
            };
            if (!ok)throw Invalid();
            if (now==null)created.Remove(step.Pair);
            else created[step.Pair]=now;
        }
    }
}
