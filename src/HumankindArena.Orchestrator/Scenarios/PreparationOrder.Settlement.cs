using System.Globalization;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal sealed partial class PreparationOrder
{
    // These are experimental price checks and explicit operator opt-ins only. They are never forwarded to the game.
    public decimal? ExpectedClaimMoney { get; set; }
    public decimal? ExpectedReparations { get; set; }
    public bool UseExistingDraft { get; set; }
    public bool AllowWinnerSurrender { get; set; }

    private static readonly HashSet<string> SurrenderEditKeys = new(StringComparer.Ordinal)
    {
        "territories", "excludeTerritories", "demands", "excludeDemands", "vassalize"
    };

    internal sealed record SettlementStep(
        int Seat, int Peer, string Op, bool? Submit, decimal? Claims, decimal? Reparations,
        bool UseExistingDraft = false, bool AllowWinner = false, bool HasTermEdit = false)
    {
        internal bool IsWinnerForce => Op == "force";
        internal bool IsAllowAlly => Op == "allow_ally";
        internal bool IsWinnerSide => IsWinnerForce || IsAllowAlly || (Op == "cancel" && AllowWinner);
        internal bool Opening => (Op is "propose" or "force") && Submit == false && !HasTermEdit;
        internal bool Editing => Op == "force" && Submit == false && HasTermEdit;
        internal bool Sending => (Op is "propose" or "force") && Submit == true;
        internal bool Replying => Op is "accept" or "refuse";
        internal int Winner => IsWinnerSide ? Seat : (Replying ? Seat : Peer);
        internal int Loser => IsWinnerSide ? Peer : (Replying ? Peer : Seat);
        internal (int, int) Pair => (Winner, Loser);
        internal string Action => Op switch
        {
            "propose" when Opening => "StartToFillSurrenderProposition",
            "propose" when Sending => "ProposeToSurrender",
            "force" when Opening => "AllowToForceOtherToSurrender",
            "force" when Sending => "DeclareSurrender",
            "allow_ally" => "AllowToForceOtherToSurrenderToAlly",
            "cancel" => "CancelSurrenderProposition",
            "accept" => "AcceptSurrender",
            "refuse" => "RefuseSurrender",
            _ => throw new InvalidDataException("Unknown surrender operation.")
        };
    }

    private SettlementStep? ReadSettlement(int count)
    {
        if (Tool != "surrender_terms" || Seat < 0 || Seat >= count ||
            !int.TryParse(Args.GetValueOrDefault("empireId"), NumberStyles.None, CultureInfo.InvariantCulture, out int peer) ||
            peer == Seat || peer >= count)
            return null;
        string op = Args.GetValueOrDefault("op") ?? "";
        bool? send = null;
        bool hasTermEdit = false;

        if (op == "propose")
        {
            if (AllowWinnerSurrender || Args.Count != 3 || Args.GetValueOrDefault("submit") is not ("true" or "false"))
                return null;
            send = Args["submit"] == "true";
            if (send == false && UseExistingDraft) return null;
        }
        else if (op == "force")
        {
            if (!AllowWinnerSurrender || Args.GetValueOrDefault("submit") is not ("true" or "false"))
                return null;
            send = Args["submit"] == "true";
            if (send == false)
            {
                if (Args.Count == 3)
                {
                    if (UseExistingDraft) return null;
                }
                else if (Args.Count == 4 && Args.Keys.Count(SurrenderEditKeys.Contains) == 1)
                {
                    hasTermEdit = true;
                }
                else
                {
                    return null;
                }
            }
            else if (Args.Count != 3)
            {
                return null;
            }
        }
        else if (op == "allow_ally")
        {
            if (!AllowWinnerSurrender || UseExistingDraft || Args.Count != 2 ||
                ExpectedClaimMoney.HasValue || ExpectedReparations.HasValue)
                return null;
            return new(Seat, peer, op, null, null, null, false, true, false);
        }
        else if (Args.Count != 2 || op is not ("cancel" or "accept" or "refuse"))
        {
            return null;
        }

        if (op is "accept" or "refuse" && (UseExistingDraft || AllowWinnerSurrender))
            return null;

        if (op == "cancel" || send == false)
        {
            if (ExpectedClaimMoney.HasValue || ExpectedReparations.HasValue) return null;
        }
        else if (op == "force" && send == true)
        {
            if (ExpectedClaimMoney.HasValue != ExpectedReparations.HasValue) return null;
            if (ExpectedClaimMoney.HasValue &&
                (!(ExpectedClaimMoney >= 0 && ExpectedReparations >= 0) ||
                 !ExperimentFiles.ValidStock(ExpectedClaimMoney) || !ExperimentFiles.ValidStock(ExpectedReparations) ||
                 !ExperimentFiles.ValidStock(ExpectedClaimMoney + ExpectedReparations)))
                return null;
        }
        else if (!(ExpectedClaimMoney >= 0 && ExpectedReparations >= 0) ||
            !ExperimentFiles.ValidStock(ExpectedClaimMoney) || !ExperimentFiles.ValidStock(ExpectedReparations) ||
            !ExperimentFiles.ValidStock(ExpectedClaimMoney + ExpectedReparations))
        {
            return null;
        }

        return new(Seat, peer, op, send, ExpectedClaimMoney, ExpectedReparations, UseExistingDraft, AllowWinnerSurrender, hasTermEdit);
    }

    internal static void ValidateSettlementSteps(IEnumerable<PreparationOrder> steps, int count)
    {
        var chain = new Dictionary<(int, int), SettlementStep>();
        foreach (var order in steps.Where(x => x.Tool == "surrender_terms"))
        {
            var step = order.ReadSettlement(count) ?? throw new InvalidDataException("Invalid surrender preparation.");
            var previous = chain.GetValueOrDefault(step.Pair);
            if (step.IsAllowAlly)
            {
                if (previous != null || chain.ContainsKey((step.Loser, step.Winner)))
                    throw new InvalidDataException("Cannot combine allow_ally with an active surrender draft for the same pair.");
                continue;
            }
            if (step.IsWinnerSide)
            {
                if (step.Opening && previous == null && !chain.ContainsKey((step.Loser, step.Winner)))
                    chain.Add(step.Pair, step);
                else if (step.Editing && (previous is { IsWinnerForce: true, Submit: false } ||
                    (previous == null && step.UseExistingDraft && !chain.ContainsKey((step.Loser, step.Winner)))))
                    chain[step.Pair] = step;
                else if (step.Sending && (previous is { IsWinnerForce: true, Submit: false } ||
                    (previous == null && step.UseExistingDraft && !chain.ContainsKey((step.Loser, step.Winner)))))
                    chain.Remove(step.Pair);
                else if (step.Op == "cancel" && (previous is { IsWinnerForce: true, Submit: false } ||
                    (previous == null && step.UseExistingDraft && !chain.ContainsKey((step.Loser, step.Winner)))))
                    chain.Remove(step.Pair);
                else
                    throw new InvalidDataException("Invalid winner-side forced surrender preparation sequence.");
                continue;
            }
            if (step.Opening && previous == null && !chain.ContainsKey((step.Loser, step.Winner)))
                chain.Add(step.Pair, step);
            else if (previous == null && step.UseExistingDraft && !chain.ContainsKey((step.Loser, step.Winner)) &&
                     (step.Sending || step.Op == "cancel"))
            {
                if (step.Sending) chain[step.Pair] = step;
            }
            else if (previous?.Opening == true && step.Sending) chain[step.Pair] = step;
            else if (previous?.Opening == true && step.Op == "cancel" || previous?.Sending == true && step.Replying &&
                previous.Claims == step.Claims && previous.Reparations == step.Reparations) chain.Remove(step.Pair);
            else throw new InvalidDataException("Use only a new voluntary draft (or explicit UseExistingDraft) and matching claim and reparation amounts on both sides.");
        }
    }

    internal sealed partial class PreparedOffers
    {
        // Independent party views can have unrelated private identifiers. Match
        // each seal only on its own seat and compare the disclosed terms separately.
        internal sealed record Bill(decimal Claims, decimal Reparations, bool IncludesReparations, int? Count, decimal? Unit,
            decimal? Cost, decimal? WarScore, decimal? ClaimsCost, string PublicClaims);
        internal sealed record Settlement(string LoserId, string LoserReview, string? WinnerReview, Bill? Price);
        internal sealed record SettlementState(Settlement? Current, decimal Won, decimal Lost, (int Initiator, int Start)? War, int ActorFrame);
        internal sealed record SettlementCheck(SettlementStep Step, string Call, SettlementState Before, string? Review);
        private readonly Dictionary<(int, int), SettlementState> settlements = new();

        private static InvalidDataException Disputed() => new(
            "The held war, private draft, public terms, expected payment, or reciprocal settlement changed. Inspect the branch without retrying.");

        private static bool IsCurrentClaim(EmpireCompleteHumanView v, SurrenderPropositionDto row, SurrenderDemandTermDto term)
        {
            if (!DemandIdentity.ValidTerm(v.Meta, row, term, v.Diplomacy.Demands)) return false;
            var matches = v.Diplomacy.Demands.Where(x => x.Index == term.DemandIndex &&
                x.InitiatorEmpireIndex == row.WinnerEmpireIndex && x.TargetEmpireIndex == row.LoserEmpireIndex).ToArray();
            return matches is [var d] && d.TurnCreated == term.ClaimCreated && d.GrievanceType == term.GrievanceType &&
                d.GrievanceCount == term.NumberOfGrievances && d.Status == "Valid" && d.TargetGainType == term.DemandGainType &&
                d.MoneyValueExact == term.MoneyPerGrievanceExact;
        }

        private static Bill? ExactBill(EmpireCompleteHumanView v, SurrenderPropositionDto row)
        {
            if (row.IncludedTermsComplete != true || !SurrenderSelection.Confirmed(v, row) || row.SubmissionIncluded ||
                row.IncludedTerritoriesCostExact != 0 || row.IncludedTerritoryIndices.Count != 0 ||
                row.TerritoryTerms.Any(t => t.Included) || !row.IncludedDemandCostExact.HasValue ||
                row.MoneyRetributionIncluded && (!(row.MoneyRetributionCount >= 0) || !(row.MoneyRetributionGainPerExact >= 0) ||
                    !(row.MoneyRetributionWarCostPerExact >= 0))) return null;
            var claims = row.DemandTerms.Where(x => x.Included).ToArray();
            // UI.SurrenderDemandTermItem.Bind reads the current claim. The obsolete
            // bit copied while the editor opened is not an acceptance condition.
            if (claims.Any(x => x.DemandGainType != "Money" || x.CurrentValidity != true ||
                !(x.MoneyPerGrievanceExact >= 0) || !(x.WarCostPerGrievanceExact >= 0) ||
                x.NumberOfGrievances < 1 || x.ClaimCreated < 0 || !IsCurrentClaim(v, row, x)))
                return null;
            var amount = SurrenderLedger.Read(row);
            if (amount.Unresolved || !amount.KnownDebit.HasValue || !amount.Reparations.HasValue) return null;
            var joined = claims.Select(x => JsonSerializer.Serialize(new
            {
                x.ClaimCreated, x.GrievanceType, x.NumberOfGrievances,
                x.DemandGainType, x.MoneyPerGrievanceExact, x.WarCostPerGrievanceExact, x.CurrentStatus
            })).Order(StringComparer.Ordinal);
            return new(amount.Claims, amount.Reparations.Value, row.MoneyRetributionIncluded,
                row.MoneyRetributionCount, row.MoneyRetributionGainPerExact, row.MoneyRetributionWarCostPerExact,
                row.WinnerWarScoreExact, row.IncludedDemandCostExact, string.Join("\n", joined));
        }

        private SettlementState ReadSettlementState(SettlementStep step, EmpireCompleteHumanView actor, EmpireCompleteHumanView peer)
        {
            var one = Embassy(actor, step.Seat, step.Peer);
            var two = Embassy(peer, step.Peer, step.Seat);
            if (!PlayerViewBoundary.OwnNegotiations(actor) || !PlayerViewBoundary.OwnNegotiations(peer) ||
                actor.Meta.BridgeVersion != peer.Meta.BridgeVersion || DemandIdentity.ActiveList(actor.Meta) &&
                (one.Conflict?.DemandSourcesRead != true || two.Conflict?.DemandSourcesRead != true) ||
                one.PendingTreatyPropositions.Count != 0 || two.PendingTreatyPropositions.Count != 0) throw Disputed();
            var victor = step.Seat == step.Winner ? actor : peer;
            var payer = step.Seat == step.Loser ? actor : peer;
            if (victor.Economy.MoneyStockExact is not decimal won || payer.Economy.MoneyStockExact is not decimal lost)
                throw Disputed();
            (int Initiator, int Start)? war = null;
            if (one.IsAtWar == true) war = DirectWar(actor, one, peer, two);
            else if (one.IsAtWar != false || two.IsAtWar != false || one.DiplomaticState != "Peace" || two.DiplomaticState != "Peace")
                throw Disputed();

            var onPayer = TermsFor(payer, step.Winner);
            var onVictor = TermsFor(victor, step.Loser);
            int frame = actor.Meta.SandboxFrame;
            if (onPayer.Length == 0 && onVictor.Length == 0) return new(null, won, lost, war, frame);

            if (step.IsWinnerSide)
            {
                if (war == null || onVictor is not [var offer] || offer.WinnerEmpireIndex != step.Winner ||
                    offer.LoserEmpireIndex != step.Loser || !SurrenderBinding.IsPrivateOffer(offer)) throw Disputed();
                var price = ExactBill(victor, offer);
                if (SurrenderBinding.IsDraft(offer))
                {
                    if (onPayer.Length != 0 || !SurrenderBinding.ForceSlot(offer) ||
                        offer.EditorSlot != "ForcedOtherToSurrenderProposition" ||
                        offer.EmpireToFill != step.Winner || offer.ReceivesEdits != true) throw Disputed();
                    return new(new(offer.OfferReference, "", SurrenderBinding.Review(offer), price), won, lost, war, frame);
                }
                if (onPayer is not [var loserCopy] || offer.Status != "Proposed" || offer.IsForced != true ||
                    loserCopy.Status != "Proposed" || loserCopy.IsForced != true ||
                    offer.OfferReference == loserCopy.OfferReference) throw Disputed();
                return new(new(loserCopy.OfferReference, SurrenderBinding.Review(loserCopy), SurrenderBinding.Review(offer), price), won, lost, war, frame);
            }

            if (war == null || onPayer is not [var vOffer] || vOffer.WinnerEmpireIndex != step.Winner ||
                vOffer.LoserEmpireIndex != step.Loser || !SurrenderBinding.IsPrivateOffer(vOffer)) throw Disputed();
            string? received = null;
            var vPrice = ExactBill(payer, vOffer);
            bool SentHere(SurrenderPropositionDto t) => t.Status == "Proposed" && t.IsForced == false &&
                t.ProposedAtTurn == game.Turn && t.WinnerEmpireIndex == step.Winner && t.LoserEmpireIndex == step.Loser &&
                SurrenderBinding.ReplyEmpire(t) == step.Winner && SurrenderBinding.IsPrivateOffer(t);
            if (SurrenderBinding.IsDraft(vOffer))
            {
                if (onVictor.Length != 0 || SurrenderBinding.ForceSlot(vOffer) ||
                    vOffer.EditorSlot != "CurrentSurrenderToOtherProposition" ||
                    vOffer.EmpireToFill != step.Loser || vOffer.ReceivesEdits != true) throw Disputed();
            }
            else
            {
                if (onVictor is not [var copy] || !SentHere(vOffer) || !SentHere(copy) ||
                    vOffer.OfferReference == copy.OfferReference || vPrice == null || vPrice != ExactBill(victor, copy))
                    throw Disputed();
                received = SurrenderBinding.Review(copy);
            }
            return new(new(vOffer.OfferReference, SurrenderBinding.Review(vOffer), received, vPrice), won, lost, war, frame);
        }

        internal SettlementCheck CheckSettlement(SettlementStep step, EmpireCompleteHumanView actor,
            EmpireCompleteHumanView peer, string id)
        {
            var prior = settlements.GetValueOrDefault(step.Pair);
            var now = ReadSettlementState(step, actor, peer);
            if (!now.War.HasValue) throw Disputed();

            if (step.IsAllowAlly)
            {
                if (prior != null || now.Current != null) throw Disputed();
                var ownEmb = Embassy(actor, step.Seat, step.Peer);
                if (ownEmb.AvailableActions.Where(a => a.Action == step.Action).ToArray() is not
                    [{ IsAvailable: true, CanAfford: true, FailureFlags: "None" }]) throw Disputed();
                var allowChoice = new SurrenderSelection { Op = "allow_ally", Other = step.Peer };
                if (allowChoice.Check(actor) != null) throw Disputed();
                return new(step, id, now, null);
            }

            bool existingOptIn = prior == null && step.UseExistingDraft && !step.Opening;
            if (existingOptIn)
            {
                if (now.Current == null) throw Disputed();
                if (step.IsWinnerSide && string.IsNullOrEmpty(now.Current.WinnerReview)) throw Disputed();
                if (!step.IsWinnerSide && (string.IsNullOrEmpty(now.Current.LoserReview) || now.Current.WinnerReview != null))
                    throw Disputed();
            }
            else
            {
                if ((prior == null) != step.Opening || now.Current != prior?.Current ||
                    prior != null && (prior.War != now.War || prior.Won != now.Won || prior.Lost != now.Lost))
                    throw Disputed();
            }

            var own = Embassy(actor, step.Seat, step.Peer);
            if (!step.Editing && own.AvailableActions.Where(a => a.Action == step.Action).ToArray() is not
                [{ IsAvailable: true, CanAfford: true, FailureFlags: "None" }]) throw Disputed();
            if (!step.Editing)
            {
                var choice = new SurrenderSelection { Op = step.Op, Other = step.Peer, Submit = step.Sending };
                if (choice.Check(actor) != null) throw Disputed();
            }
            if (step.Opening) return new(step, id, now, null);

            var current = now.Current;
            if (current == null) throw Disputed();
            if (step.IsWinnerSide)
            {
                if (step.Sending && step.Claims.HasValue && step.Reparations.HasValue &&
                    (current.Price == null || current.Price.Claims != step.Claims || current.Price.Reparations != step.Reparations))
                    throw Disputed();
                return new(step, id, now, current.WinnerReview);
            }

            if (step.Replying != (current.WinnerReview != null) ||
                (step.Sending || step.Replying) && (current.Price == null || current.Price.Claims != step.Claims ||
                    current.Price.Reparations != step.Reparations)) throw Disputed();
            return new(step, id, now, step.Replying ? current.WinnerReview : current.LoserReview);
        }

        internal async Task ConfirmSettlementAsync(SettlementCheck check, ToolProcessOutcome outcome, BridgeApiClient bridge,
            SettlementJournal ledger, CancellationToken ct)
        {
            if (check.Step.IsAllowAlly)
            {
                if (outcome.AuditedActions.Count != 1) throw Disputed();
                var (allowCmd, allowTicket) = outcome.AuditedActions[0];
                var allowSides = await CaptureSettlementAsync(check.Step, bridge, ct);
                RecordSettlement(ledger, check, allowSides, outcome.UpdatedView, allowCmd, allowTicket);
                return;
            }
            if (!outcome.Succeeded || outcome.AuditedActions.Count != 1 || outcome.ErrorCode == "PendingOrUnverified") throw Disputed();
            var (cmd, ticket) = outcome.AuditedActions[0];
            var sides = await CaptureSettlementAsync(check.Step, bridge, ct);
            RecordSettlement(ledger, check, sides, outcome.UpdatedView, cmd, ticket);
        }

        internal void ConfirmSettlement(SettlementCheck check, EmpireCompleteHumanView actor,
            EmpireCompleteHumanView peer, GameActionCommandDto cmd, GameActionResultDto ticket)
        {
            var step = check.Step;
            var p = cmd.Parameters;
            string? submit = step.Submit is bool send ? (send ? "true" : "false") : null;
            bool trackedMatches = settlements.TryGetValue(step.Pair, out var tracked)
                ? tracked.Current == check.Before.Current
                : (step.Opening || step.IsAllowAlly || (step.UseExistingDraft && check.Before.Current != null));
            bool validOrderType = step.Editing
                ? ticket.OrderType is "OrderChangeSurrenderTerritoryState" or "OrderChangeSurrenderDemandState" or "OrderChangeSurrenderSubmissionState"
                : ticket.OrderType == "OrderDiplomaticAction";
            bool validOutcome = step.IsAllowAlly
                ? ticket.OutcomeKind is OrderOutcomeKind.Applied or OrderOutcomeKind.PendingOrUnverified
                : ticket.OutcomeKind == OrderOutcomeKind.Applied;

            if (!ticket.Succeeded || ticket.IsTimeout || !validOutcome || !validOrderType ||
                cmd.ActionType != "configure_surrender_terms" || cmd.ActionId != check.Call ||
                (!step.Editing && p.Count != 2 + (submit == null ? 0 : 1) + (check.Review == null ? 0 : 1)) ||
                p.GetValueOrDefault("op") != step.Op || p.GetValueOrDefault("submit") != submit ||
                p.GetValueOrDefault("otherEmpireIndex") != step.Peer.ToString(CultureInfo.InvariantCulture) ||
                p.GetValueOrDefault("review") != check.Review || actor.Meta.SandboxFrame <= check.Before.ActorFrame ||
                !trackedMatches) throw Disputed();

            var result = ReadSettlementState(step, actor, peer);
            var old = check.Before;
            if (step.IsAllowAlly)
            {
                if (result.War != old.War) throw Disputed();
                return;
            }
            if (step.IsWinnerSide)
            {
                if (step.Op == "cancel")
                {
                    if (result.War != old.War || result.Current != null) throw Disputed();
                    settlements.Remove(step.Pair);
                    return;
                }
                if (step.Sending)
                {
                    // Winner forced surrender either settles the war immediately (Peace, no proposition)
                    // or creates a Proposed IsForced=true proposition awaiting loser confirmation.
                    bool settledNow = !result.War.HasValue && result.Current == null;
                    bool proposedNow = result.War == old.War && result.Current != null && !string.IsNullOrEmpty(result.Current.LoserReview);
                    if (!settledNow && !proposedNow) throw Disputed();
                    settlements.Remove(step.Pair);
                    return;
                }
                if (result.War != old.War || result.Current == null || string.IsNullOrEmpty(result.Current.WinnerReview))
                    throw Disputed();
                settlements[step.Pair] = result;
                return;
            }

            if (step.Op == "accept")
            {
                var amount = old.Current?.Price;
                bool Remaining(EmpireCompleteHumanView v) => v.Diplomacy.Demands.Any(d =>
                    (DemandIdentity.ActiveList(v.Meta) || d.Status == "Valid") &&
                    (d.InitiatorEmpireIndex == step.Winner && d.TargetEmpireIndex == step.Loser ||
                    d.InitiatorEmpireIndex == step.Loser && d.TargetEmpireIndex == step.Winner));
                if (result.Current != null || result.War.HasValue || amount == null || Remaining(actor) || Remaining(peer) ||
                    result.Won - old.Won != amount.Claims + amount.Reparations ||
                    old.Lost - result.Lost != amount.Claims + amount.Reparations) throw Disputed();
                settlements.Remove(step.Pair);
                return;
            }
            if (result.War != old.War || result.Won != old.Won || result.Lost != old.Lost) throw Disputed();
            if (step.Op is "cancel" or "refuse")
            {
                if (result.Current != null) throw Disputed();
                settlements.Remove(step.Pair);
                return;
            }
            var current = result.Current;
            if (current == null || step.Sending != (current.WinnerReview != null) ||
                step.Sending && (current.LoserId != old.Current?.LoserId || current.Price != old.Current.Price)) throw Disputed();
            settlements[step.Pair] = result;
        }
    }
}
