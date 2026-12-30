using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// Only Bridge 0.6.3 omits formally delivered demands from the recipient's own view.
/// Legacy reconstruction requires two matching snapshots and a live response option on the recipient.
/// All other versions use only the recipient's native rows. Outgoing proposals are private to the sender.
/// </summary>
public sealed class IncomingDemandProjector
{
    private readonly object _sync = new();

    private sealed record LegacyBundle(string GameId, int Turn, List<DemandDto> Demands);
    private readonly Dictionary<int, LegacyBundle> _outboundActiveByInitiator = new();

    private static bool IsLegacyView(EmpireCompleteHumanView view) =>
        view.Meta.BridgeVersion == "0.6.3" && !string.IsNullOrWhiteSpace(view.Meta.GameId);

    // Patrol #113 (FB#98/#99): Strictly viewer-own-only outgoing diplomatic proposal ledger.
    // Records ONLY proposals that SenderEmpireIndex itself dispatched via diplomacy(action="Propose*"),
    // and evaluates live status (PENDING / ACCEPTED / REFUSED-OR-EXPIRED) purely against SenderEmpireIndex's
    // OWN live MajorRelations (zero cross-empire peeking, zero private rival state).
    public sealed record OutgoingProposalRecord(
        int SenderEmpireIndex,
        int TargetEmpireIndex,
        string ActionName,
        int TurnSent,
        decimal? InfluenceCost,
        decimal? MoneyCost,
        string BaselineState,
        string BaselineAgreements);

    private readonly Dictionary<(int Sender, string GameId, string LoadId), List<OutgoingProposalRecord>> _outgoingProposalsBySender = new();

    public void RecordOutgoingProposal(
        int senderEmpireIndex,
        int targetEmpireIndex,
        string actionName,
        int turnSent,
        EmpireCompleteHumanView? beforeView)
    {
        if (beforeView?.Meta?.EmpireIndex != senderEmpireIndex || senderEmpireIndex < 0 || targetEmpireIndex < 0 || senderEmpireIndex == targetEmpireIndex || string.IsNullOrWhiteSpace(actionName))
            return;
        string act = actionName.Trim();
        if (!act.StartsWith("Propose", StringComparison.OrdinalIgnoreCase) ||
            (!act.EndsWith("Treaty", StringComparison.OrdinalIgnoreCase) && !act.EndsWith("Agreement", StringComparison.OrdinalIgnoreCase)))
            return;

        var rel = beforeView.Diplomacy?.MajorRelations?.FirstOrDefault(r => r.OtherEmpireIndex == targetEmpireIndex);
        if (rel == null) return;
        var senderKey = (senderEmpireIndex, beforeView.Meta.GameId ?? string.Empty, beforeView.Meta.LoadId ?? string.Empty);
        var opt = rel.AvailableActions?.FirstOrDefault(a => string.Equals(a?.Action, act, StringComparison.OrdinalIgnoreCase));
        var rec = new OutgoingProposalRecord(
            SenderEmpireIndex: senderEmpireIndex,
            TargetEmpireIndex: targetEmpireIndex,
            ActionName: act,
            TurnSent: turnSent,
            InfluenceCost: DiplomacyNumbers.Read(opt?.InfluenceCostExact,opt?.InfluenceCost),
            MoneyCost: DiplomacyNumbers.Read(opt?.MoneyCostExact,opt?.MoneyCost),
            BaselineState: rel.DiplomaticState ?? string.Empty,
            BaselineAgreements: rel.ActiveAgreements ?? string.Empty);

        lock (_sync)
        {
            if (!_outgoingProposalsBySender.TryGetValue(senderKey, out var list))
            {
                list = new List<OutgoingProposalRecord>();
                _outgoingProposalsBySender[senderKey] = list;
            }
            list.RemoveAll(r => r.TargetEmpireIndex == targetEmpireIndex &&
                                string.Equals(r.ActionName, act, StringComparison.OrdinalIgnoreCase));
            if (IsLegacyView(beforeView))
                list.RemoveAll(r => turnSent - r.TurnSent > 12);
            else if (PlayerViewBoundary.SupportsLiveOrders(beforeView.Meta.BridgeVersion) && turnSent > 0)
                PruneResolvedCurrentProposalsLocked(list, beforeView.Meta, beforeView.Diplomacy?.MajorRelations);
            list.Add(rec);
        }
    }

    internal OutgoingProposalRecord[] CaptureOwn(int seat,string game,string load)
    {
        lock (_sync)
            return _outgoingProposalsBySender.TryGetValue((seat,game,load),out var entries)
                ? entries.ToArray():Array.Empty<OutgoingProposalRecord>();
    }

    internal void RestoreOwn(int seat,string game,string load,int turn,OutgoingProposalRecord[] entries)
    {
        if (entries.Any(e=>e.SenderEmpireIndex!=seat || e.TargetEmpireIndex==seat || e.TurnSent>=turn))
            throw new InvalidDataException("Proposal history did not match this player.");
        lock (_sync) _outgoingProposalsBySender.Add((seat,game,load),entries.ToList());
    }

    public string FormatViewerOutgoingProposalsSection(
        int viewerEmpireIndex,
        EmpireCompleteHumanView? liveView,
        int? filterTargetEmpire = null)
    {
        if (liveView?.Diplomacy == null || viewerEmpireIndex < 0 || liveView.Meta?.EmpireIndex != viewerEmpireIndex)
            return string.Empty;

        int currentTurn = liveView.Meta.Turn;
        List<OutgoingProposalRecord> ownRecs;
        lock (_sync)
        {
            if (!_outgoingProposalsBySender.TryGetValue((viewerEmpireIndex, liveView.Meta.GameId ?? string.Empty, liveView.Meta.LoadId ?? string.Empty), out var list) || list.Count == 0)
                return string.Empty;
            bool current=PlayerViewBoundary.SupportsLiveOrders(liveView.Meta.BridgeVersion);
            if (!current && currentTurn > 0)
                list.RemoveAll(r => currentTurn - r.TurnSent > 12);
            else if (current && currentTurn > 0)
                PruneResolvedCurrentProposalsLocked(list, liveView.Meta, liveView.Diplomacy.MajorRelations);
            ownRecs = list
                .Where(r => r.TurnSent<=currentTurn && (current || currentTurn-r.TurnSent<=3) &&
                            liveView.Diplomacy.MajorRelations.Any(rel => rel.OtherEmpireIndex == r.TargetEmpireIndex) &&
                            (!filterTargetEmpire.HasValue || r.TargetEmpireIndex == filterTargetEmpire.Value))
                .OrderByDescending(r => r.TurnSent)
                .ThenBy(r => r.TargetEmpireIndex)
                .ToList();
        }
        if (ownRecs.Count == 0)
            return string.Empty;

        var lines = new List<string>(ownRecs.Count + 1)
        {
            "### Your Recent Outgoing Diplomatic Proposals (Viewer-Owned Ledger)"
        };
        foreach (var rec in ownRecs)
        {
            var rel = liveView.Diplomacy.MajorRelations?.FirstOrDefault(r => r.OtherEmpireIndex == rec.TargetEmpireIndex);
            string? statusTag = ResolveOutgoingProposalStatus(liveView.Meta, rec, rel);
            if (statusTag==null)continue;
            static string Cost(decimal? n) => DiplomacyNumbers.Amount(n,null);
            string costTag = $" (quoted: {Cost(rec.InfluenceCost)} Inf, {Cost(rec.MoneyCost)} Money)";
            lines.Add($"- T{rec.TurnSent} -> Empire #{rec.TargetEmpireIndex}: `{rec.ActionName}`{costTag} | **Status**: {statusTag}");
        }
        return lines.Count==1 ? string.Empty : string.Join("\n", lines);
    }

    // On modern Bridge (>= 0.6.17 / 0.6.20+), prune outgoing proposals from prior turns that are
    // permanently resolved (no longer reported by native OutgoingTreaty/OutgoingAgreement, missing partner,
    // or terminal Refused/Insulted older than 12 turns), while keeping live Proposed/Countered offers
    // and same-turn entries intact.
    private static void PruneResolvedCurrentProposalsLocked(
        List<OutgoingProposalRecord> list,
        TurnMetaAndVictoryState viewer,
        List<MajorDiplomaticRelationDto>? relations)
    {
        int currentTurn = viewer.Turn;
        list.RemoveAll(rec =>
        {
            if (rec.TurnSent >= currentTurn)
                return false;
            var rel = relations?.FirstOrDefault(r => r != null && r.OtherEmpireIndex == rec.TargetEmpireIndex);
            if (rel == null)
                return true;
            bool treatyAction = rec.ActionName.EndsWith("Treaty", StringComparison.OrdinalIgnoreCase);
            var outcome = treatyAction
                ? OutgoingTreaty.Status(viewer, rel, rec.ActionName, rec.TurnSent)
                : OutgoingAgreement.Status(viewer, rel, rec.ActionName, rec.TurnSent);
            if (outcome == null)
                return true;
            if (outcome is "Proposed" or "Countered")
                return false;
            return currentTurn - rec.TurnSent > 12;
        });
    }

    private static string? ResolveOutgoingProposalStatus(
        TurnMetaAndVictoryState viewer,
        OutgoingProposalRecord rec,
        MajorDiplomaticRelationDto? rel)
    {
        int viewerEmpireIndex=viewer.EmpireIndex, currentTurn=viewer.Turn;
        if (rel == null)
            return "`UNKNOWN` (no relation row)";

        // A different proposal with this partner can be pending or resolved simultaneously.
        // The current signer of a counteroffer can be the original sender.
        string Status(string? status, int signer)
        {
            if (string.Equals(status, "Proposed", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(status, "Countered", StringComparison.OrdinalIgnoreCase))
            {
                if (signer == viewerEmpireIndex)
                    return $"`PENDING` ({status}, awaiting YOUR response)";
                if (signer == rec.TargetEmpireIndex)
                    return $"`PENDING` ({status}, awaiting Empire #{signer}'s response)";
                return "`PENDING` (signer unknown)";
            }
            if (string.Equals(status, "Refused", StringComparison.OrdinalIgnoreCase))
                return "`REFUSED`";
            if (string.Equals(status, "Accepted", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(status, "Signed", StringComparison.OrdinalIgnoreCase))
                return "`ACCEPTED`";
            return "`UNKNOWN` (no result reported)";
        }

        bool treatyAction=rec.ActionName.EndsWith("Treaty",StringComparison.OrdinalIgnoreCase);
        if (PlayerViewBoundary.SupportsLiveOrders(viewer.BridgeVersion))
        {
            var outcome=treatyAction ? OutgoingTreaty.Status(viewer,rel,rec.ActionName,rec.TurnSent) :
                OutgoingAgreement.Status(viewer,rel,rec.ActionName,rec.TurnSent);
            // Keep a live native offer however old. Do not carry unsupported conclusions forward.
            if (outcome==null && currentTurn!=rec.TurnSent)return null;
            if (outcome=="Insulted")return "`INSULTED`";
            return Status(outcome,outcome=="Countered"?viewerEmpireIndex:rec.TargetEmpireIndex);
        }
        if (treatyAction)
        {
            var treaty = rel.PendingTreatyPropositions?.FirstOrDefault(tp =>
                tp != null && tp.InitiatorEmpireIndex == viewerEmpireIndex && tp.TurnProposed == rec.TurnSent &&
                tp.TreatyType==OutgoingTreaty.Kind(rec.ActionName));
            if (treaty != null) return Status(treaty.PropositionStatus, treaty.SignerEmpireIndex);
            if (rec.ActionName.Equals("ProposeEndWarTreaty", StringComparison.OrdinalIgnoreCase) &&
                rec.BaselineState.Equals("War", StringComparison.OrdinalIgnoreCase) &&
                rel.IsAtWar==false && string.Equals(rel.DiplomaticState, "Peace", StringComparison.OrdinalIgnoreCase))
                return "`ACCEPTED` (inferred from War -> Peace)";
            if (rec.ActionName.Equals("ProposeAllianceTreaty", StringComparison.OrdinalIgnoreCase) &&
                rec.BaselineState.Equals("Peace", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(rel.DiplomaticState, "Alliance", StringComparison.OrdinalIgnoreCase))
                return "`ACCEPTED` (inferred from Peace -> Alliance)";
            if (currentTurn > rec.TurnSent && rec.BaselineState.Equals(rel.DiplomaticState, StringComparison.OrdinalIgnoreCase))
                return $"`REFUSED / EXPIRED` (no matching pending treaty, `State={rel.DiplomaticState}` unchanged)";
            return "`UNKNOWN` (no matching treaty result)";
        }

        var prop = rel.PendingAgreementProposition;
        if (prop != null && prop.InitiatorEmpireIndex == viewerEmpireIndex && prop.TurnProposed == rec.TurnSent &&
            rec.ActionName.Equals($"Propose{prop.Category}Agreement", StringComparison.OrdinalIgnoreCase))
            return Status(prop.Status, prop.SignerEmpireIndex);

        // A combined agreement string also changes after breaks, wars, or changes on unrelated tracks.
        if (!string.Equals(rel.ActiveAgreements ?? string.Empty, rec.BaselineAgreements, StringComparison.OrdinalIgnoreCase))
            return $"`UNKNOWN` (agreements changed from `{rec.BaselineAgreements}` to `{rel.ActiveAgreements}`, no matching result)";
        return "`UNKNOWN` (no matching pending proposal or result)";
    }

    public void UpdateFromOutboundView(int sourceEmpireIndex, EmpireCompleteHumanView? sourceView)
    {
        if (sourceEmpireIndex < 0 || sourceView?.Meta?.EmpireIndex != sourceEmpireIndex ||
            sourceView.Diplomacy?.Demands == null || !IsLegacyView(sourceView))
            return;

        lock (_sync)
        {
            var outbound = new List<DemandDto>();
            foreach (var demand in sourceView.Diplomacy.Demands)
            {
                if (demand == null || demand.InitiatorEmpireIndex != sourceEmpireIndex ||
                    demand.TargetEmpireIndex < 0 || demand.TargetEmpireIndex == sourceEmpireIndex ||
                    demand.TurnCreated > sourceView.Meta.Turn || !EnginePanelInspector.IsLiveDemandTerm(demand))
                    continue;
                TryEnrichDiplomaticActionDemandParamLocked(demand, sourceView.Meta.GameId, sourceView.Meta.LoadId ?? string.Empty);
                outbound.Add(CloneDemand(demand));
            }
            _outboundActiveByInitiator[sourceEmpireIndex] =
                new LegacyBundle(sourceView.Meta.GameId, sourceView.Meta.Turn, outbound);
        }
    }

    /// <summary>
    /// Patrol #116 (FB#112/#114): Bridge v0.6.3 omits <c>DemandGain.GainParam</c> when
    /// <c>DemandGainType == DiplomaticAction</c> (<c>RefusedMyTreaty</c>/<c>RefusedMyAgreement</c>/<c>NotJoiningWar</c>).
    /// Uses ONLY mutually-known bilateral proposal history already formally sent from <c>d.InitiatorEmpireIndex</c>
    /// to <c>d.TargetEmpireIndex</c> on <c>Turn &lt;= d.TurnCreated</c> (100% public to both empires, zero FoW leak!)
    /// to populate the forced <c>DiplomaticAction</c> name when empty.
    /// </summary>
    private void TryEnrichDiplomaticActionDemandParamLocked(DemandDto d, string gameId, string loadId)
    {
        if (d == null || !string.IsNullOrWhiteSpace(d.TargetGainParamName))
            return;
        if (!string.Equals(d.TargetGainType, "DiplomaticAction", StringComparison.OrdinalIgnoreCase))
            return;
        if (string.Equals(d.GrievanceType, "NotJoiningWar", StringComparison.OrdinalIgnoreCase))
        {
            d.TargetGainParamName = "DeclareForcedWar";
            return;
        }
        bool isRefusedTreaty = string.Equals(d.GrievanceType, "RefusedMyTreaty", StringComparison.OrdinalIgnoreCase);
        bool isRefusedAgreement = string.Equals(d.GrievanceType, "RefusedMyAgreement", StringComparison.OrdinalIgnoreCase);
        if (!isRefusedTreaty && !isRefusedAgreement)
            return;
        if (!_outgoingProposalsBySender.TryGetValue((d.InitiatorEmpireIndex, gameId, loadId), out var sentList) || sentList.Count == 0)
            return;

        var matches = sentList
            .Where(r => r.TargetEmpireIndex == d.TargetEmpireIndex &&
                        r.TurnSent <= d.TurnCreated && d.TurnCreated - r.TurnSent <= 10 &&
                        (isRefusedTreaty
                            ? r.ActionName.EndsWith("Treaty", StringComparison.OrdinalIgnoreCase)
                            : r.ActionName.EndsWith("Agreement", StringComparison.OrdinalIgnoreCase)))
            .Take(2).ToList();
        if (matches.Count != 1)
            return;

        d.TargetGainParamName = matches[0].ActionName switch
        {
            "ProposeAllianceTreaty" => "ForceSignAlliance",
            "ProposeEndWarTreaty" => "ForceSignEndWar",
            "ProposeEndCrisisTreaty" => "ForceSignEndCrisis",
            "ProposeEconomicalAgreement" => "ForceSignEconomicalAgreement",
            "ProposeCulturalAgreement" => "ForceSignCulturalAgreement",
            "ProposeInformationAgreement" => "ForceSignInformationAgreement",
            "ProposeMilitaryAgreement" => "ForceSignMilitaryAgreement",
            _ => string.Empty
        };
    }

    /// <summary>
    /// Synchronizes all empires' outbound delivered demands, then projects incoming demands onto each
    /// recipient's <see cref="EmpireCompleteHumanView"/>. Returns total injected demand rows.
    /// </summary>
    public int SyncAndProjectAll(IReadOnlyDictionary<int, EmpireCompleteHumanView> viewsByEmpire)
    {
        if (viewsByEmpire == null || viewsByEmpire.Count == 0)
            return 0;

        foreach (var kv in viewsByEmpire)
            UpdateFromOutboundView(kv.Key, kv.Value);

        int injectedTotal = 0;
        foreach (var kv in viewsByEmpire)
            injectedTotal += InjectIncomingDemands(kv.Key, kv.Value);

        return injectedTotal;
    }

    /// <summary>
    /// Injects formally delivered incoming demands targeting <paramref name="viewerEmpireIndex"/> into
    /// <paramref name="targetView"/>'s <c>Diplomacy.Demands</c>, while evicting any cached demand that
    /// <paramref name="targetView"/>'s live <c>AvailableActions</c> proves has already been resolved.
    /// </summary>
    public int InjectIncomingDemands(int viewerEmpireIndex, EmpireCompleteHumanView? targetView)
    {
        if (viewerEmpireIndex < 0 || targetView?.Meta?.EmpireIndex != viewerEmpireIndex ||
            targetView.Diplomacy?.MajorRelations == null || !IsLegacyView(targetView))
            return 0;

        var existing = targetView.Diplomacy.Demands ??= new List<DemandDto>();
        var candidates = new List<DemandDto>();
        lock (_sync)
        {
            foreach (var relation in targetView.Diplomacy.MajorRelations)
            {
                if (relation == null || relation.OtherEmpireIndex == viewerEmpireIndex ||
                    !_outboundActiveByInitiator.TryGetValue(relation.OtherEmpireIndex, out var source) ||
                    source.GameId != targetView.Meta.GameId || source.Turn != targetView.Meta.Turn)
                    continue;

                var state = EnginePanelInspector.InspectIncomingDemandResponseState(relation);
                if (!state.CanAccept && !state.CanRefuse && !state.CanStall)
                {
                    source.Demands.RemoveAll(d => d.TargetEmpireIndex == viewerEmpireIndex);
                    continue;
                }
                // A native row wins even if the sender's snapshot contains more or older terms.
                if (existing.Any(d => d?.InitiatorEmpireIndex == relation.OtherEmpireIndex &&
                    d.TargetEmpireIndex == viewerEmpireIndex)) continue;
                foreach (var demand in source.Demands)
                    if (demand.TargetEmpireIndex == viewerEmpireIndex)
                        candidates.Add(CloneDemand(demand));
            }
        }

        int injected = 0;
        foreach (var cand in candidates)
        {
            if (ContainsEquivalentDemand(existing, cand))
                continue;
            existing.Add(cand);
            injected++;
        }

        return injected;
    }

    private static bool ContainsEquivalentDemand(List<DemandDto> existing, DemandDto candidate)
    {
        foreach (var e in existing)
        {
            if (e == null) continue;
            if (e.InitiatorEmpireIndex != candidate.InitiatorEmpireIndex ||
                e.TargetEmpireIndex != candidate.TargetEmpireIndex)
                continue;
            if (e.Index == candidate.Index &&
                string.Equals(e.GrievanceType, candidate.GrievanceType, StringComparison.OrdinalIgnoreCase))
                return true;
            if (string.Equals(e.GrievanceType, candidate.GrievanceType, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(e.TargetGainType, candidate.TargetGainType, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(e.TargetGainParamName, candidate.TargetGainParamName, StringComparison.OrdinalIgnoreCase) &&
                e.TargetTerritoryIndex == candidate.TargetTerritoryIndex &&
                e.MoneyValueExact==candidate.MoneyValueExact && e.MoneyValue==candidate.MoneyValue &&
                e.TurnCreated == candidate.TurnCreated)
                return true;
        }
        return false;
    }

    private static DemandDto CloneDemand(DemandDto src) => new()
    {
        Index = src.Index,
        InitiatorEmpireIndex = src.InitiatorEmpireIndex,
        TargetEmpireIndex = src.TargetEmpireIndex,
        GrievanceType = src.GrievanceType,
        Status = src.Status,
        TargetTerritoryIndex = src.TargetTerritoryIndex,
        TargetGainType = src.TargetGainType,
        TargetGainParamName = src.TargetGainParamName,
        MoneyValue = src.MoneyValue, MoneyValueExact=src.MoneyValueExact,
        GrievanceCount = src.GrievanceCount,
        ConversionGain=src.ConversionGain, ConversionGainExact=src.ConversionGainExact,
        WarScoreCost = src.WarScoreCost, WarScoreCostExact=src.WarScoreCostExact,
        TurnCreated = src.TurnCreated
    };
}
