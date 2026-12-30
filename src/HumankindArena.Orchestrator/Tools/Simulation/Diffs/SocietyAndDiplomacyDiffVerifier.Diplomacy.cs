using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Concurrent income, resources or another partner's changes never verify this license.
    private static string VerifiedPartnerLicenses(EmpireCompleteHumanView before, EmpireCompleteHumanView after,
        int partner, Dictionary<string, string> p, bool cancel)
    {
        var previous = before.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == partner)?.ExternalTrade?.Offers
            ?? (DiplomaticViewerRules.KnowsMinor(before, partner) ? before.Diplomacy.KnownMinorFactions?.FirstOrDefault(m => m.MinorEmpireIndex == partner)?.ExternalTrade?.Offers : null);
        var updated = after.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == partner)?.ExternalTrade?.Offers
            ?? (DiplomaticViewerRules.KnowsMinor(after, partner) ? after.Diplomacy.KnownMinorFactions?.FirstOrDefault(m => m.MinorEmpireIndex == partner)?.ExternalTrade?.Offers : null);
        if (previous == null || updated == null) return "";
        var requested = (p.GetValueOrDefault("resourceType") ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        string category = p.GetValueOrDefault("buyAllCategory") ?? "";
        bool liveTrade = PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion);
        if (liveTrade && (cancel && requested.Count == 0 || !cancel && category.Length == 0 && !p.ContainsKey("count"))) return "";
        if (!cancel && category.Length == 0 && requested.Count != 1) return "";
        var rows = new List<string>();
        foreach (var old in previous)
        {
            if (category.Length > 0)
            {
                if (!category.Equals(old.IsStrategic ? "Strategic" : "Luxury", StringComparison.OrdinalIgnoreCase)) continue;
            }
            else if (requested.Count > 0 && !requested.Contains(old.ResourceType)) continue;
            var fresh = updated.FirstOrDefault(r => r.ResourceType == old.ResourceType && r.ResourceName == old.ResourceName);
            if (fresh == null || old.PurchasedCount == fresh.PurchasedCount) continue;
            if (cancel && fresh.PurchasedCount != 0) continue;
            if (!cancel && category.Length > 0 && fresh.PurchasedCount < old.PurchasedCount) continue;
            if (!cancel && category.Length == 0)
            {
                // Historical records sometimes omitted a first purchase. Never
                // infer a live order quantity from the observed change.
                string? recorded = p.GetValueOrDefault("count");
                if (recorded == null) continue;
                if (!int.TryParse(recorded, NumberStyles.None, CultureInfo.InvariantCulture, out int count) ||
                    count != fresh.PurchasedCount) continue;
            }
            rows.Add(TradeDelta(before, after, old, fresh));
        }
        if (cancel && requested.Count == 0 && rows.Count != previous.Count(r => r.PurchasedCount > 0)) return "";
        if (category.Length == 0 && requested.Count > 0 && rows.Count != requested.Count) return "";
        return string.Join(", ", rows);
    }

    private static (bool VerifiedOk, string Feedback)? TryVerifyLegacyDiplomacyDiff(
        int empireIndex,
        GameActionCommandDto cmd,
        GameActionResultDto bridgeRes,
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,
        Dictionary<string, string> p,
        string act)
    {
        switch (act)
        {
            case "configure_gift":
            {
                string gOp = p.GetValueOrDefault("op")?.Trim().ToLowerInvariant() ?? "unknown";
                if (!int.TryParse(p.GetValueOrDefault("otherEmpireIndex"), out int gOther) || gOther < 0 || gOther == empireIndex)
                    return p.ContainsKey("entityGuid") ? (false, "Invalid gift request.") : null;
                bool GiftAmountMatches(string key, float? actual, decimal? exact) =>
                    p.ContainsKey(key) &&
                    decimal.TryParse(p.GetValueOrDefault(key), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal expected) &&
                    DiplomacyNumbers.Read(exact, actual) is decimal observed &&
                    (exact.HasValue ? observed == expected : actual is float raw && float.IsFinite(raw) && raw == (float)expected);
                if (p.TryGetValue("entityGuid", out var rawId))
                {
                    if (gOp != "propose" || !ulong.TryParse(rawId, out var giftId) || giftId == 0)
                        return (false, "Invalid gift request.");
                    bool Matches(GiftPropositionDto g) =>
                        GiftBinding.Posted(after.Meta, g) && g.IsInitiator && g.InitiatorEmpireIndex == empireIndex &&
                        g.OtherEmpireIndex == gOther && g.Status == "Proposed" && g.ProposedAtTurn == before.Meta.Turn &&
                        g.AvailableEntities.Count == 1 && g.AvailableEntities[0].IsIncluded &&
                        g.AvailableEntities[0].EntityGuid == giftId &&
                        GiftAmountMatches("money", g.MoneyCurrent, g.MoneyExact) &&
                        GiftAmountMatches("influence", g.InfluenceCurrent, g.InfluenceExact);
                    var offer = after.Diplomacy.PendingGifts.FirstOrDefault(Matches);
                    if (offer == null || before.Diplomacy.PendingGifts.Any(Matches))
                        return null; // Await matching proposal. A Valid ticket doesn't confirm the exact asset.
                    return (true, $"Gift proposed to E{gOther} with entity {giftId}. Ownership transfer requires acceptance.");
                }
                // Legacy configure_gift without entityGuid must match a target-empire pending-gift transition;
                // never accept unrelated treasury drift or global pending-gift counts.
                static bool IsPeerGift(GiftPropositionDto gf, int self, int peer) =>
                    (gf.InitiatorEmpireIndex == self && gf.OtherEmpireIndex == peer) ||
                    (gf.InitiatorEmpireIndex == peer && gf.OtherEmpireIndex == self);
                if (gOp == "propose")
                {
                    bool hasMoney = p.ContainsKey("money");
                    bool hasInf = p.ContainsKey("influence");
                    bool MatchesProposal(GiftPropositionDto g) =>
                        g.IsInitiator && g.InitiatorEmpireIndex == empireIndex && g.OtherEmpireIndex == gOther &&
                        string.Equals(g.Status, "Proposed", StringComparison.OrdinalIgnoreCase) &&
                        (!hasMoney || GiftAmountMatches("money", g.MoneyCurrent, g.MoneyExact)) &&
                        (!hasInf || GiftAmountMatches("influence", g.InfluenceCurrent, g.InfluenceExact));
                    bool created = after.Diplomacy.PendingGifts.Any(g =>
                        MatchesProposal(g) &&
                        !before.Diplomacy.PendingGifts.Any(bg =>
                            bg.GiftPropositionIndex == g.GiftPropositionIndex && MatchesProposal(bg)));
                    if (!created) return null;
                    return (true, $"Diplomatic gift `{gOp}` proposal bound to Empire #{gOther} observed in PendingGifts.");
                }
                if (gOp is "cancel" or "refuse" or "accept")
                {
                    if (PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion) ||
                        string.IsNullOrWhiteSpace(bridgeRes.OrderType))
                        return null;
                    int bPeerGifts = before.Diplomacy.PendingGifts.Count(gf =>
                        IsPeerGift(gf, empireIndex, gOther) &&
                        (gOp == "cancel" ? gf.IsInitiator : !gf.IsInitiator) &&
                        ActionAvailabilityEvaluator.IsActionablePendingGift(before, gf));
                    int aPeerGifts = after.Diplomacy.PendingGifts.Count(gf =>
                        IsPeerGift(gf, empireIndex, gOther) &&
                        (gOp == "cancel" ? gf.IsInitiator : !gf.IsInitiator) &&
                        ActionAvailabilityEvaluator.IsActionablePendingGift(after, gf));
                    if (aPeerGifts < bPeerGifts)
                        return (true, $"Diplomatic gift `{gOp}` with Empire #{gOther} transitioned (`PeerPendingGifts={bPeerGifts} -> {aPeerGifts}`).");
                    return null;
                }
                return null;
            }

            case "configure_surrender_terms":
            {
                string sOp = (p.GetValueOrDefault("op") ?? "unknown").Trim().ToLowerInvariant();
                if (!int.TryParse(p.GetValueOrDefault("otherEmpireIndex"), out int sOther) || sOther < 0 || sOther == empireIndex)
                    return null;
                var bRel = before.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == sOther);
                var aRel = after.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == sOther);
                bool warEnded = bRel != null && aRel != null &&
                                EnginePanelInspector.IsRelationAtWar(bRel) && !EnginePanelInspector.IsRelationAtWar(aRel);
                static bool IsPeerSurrender(SurrenderPropositionDto sp, int self, int peer) =>
                    (sp.WinnerEmpireIndex == self && sp.LoserEmpireIndex == peer) ||
                    (sp.WinnerEmpireIndex == peer && sp.LoserEmpireIndex == self);
                static (int Winner, int Loser, string Ref, int? Slot, string Status) PropKey(SurrenderPropositionDto sp) =>
                    (sp.WinnerEmpireIndex, sp.LoserEmpireIndex, sp.OfferReference ?? string.Empty,
                        sp.PoolAllocationIndex, (sp.Status ?? string.Empty).ToUpperInvariant());
                static bool IsTerminalRejection(SurrenderPropositionDto sp) =>
                    sp.Status != null &&
                    (sp.Status.Equals("Refused", StringComparison.OrdinalIgnoreCase) ||
                     sp.Status.Equals("Canceled", StringComparison.OrdinalIgnoreCase) ||
                     sp.Status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase));
                static bool IsAcceptedStatus(SurrenderPropositionDto sp) =>
                    sp.Status != null &&
                    (sp.Status.Equals("Accepted", StringComparison.OrdinalIgnoreCase) ||
                     sp.Status.Equals("Resolved", StringComparison.OrdinalIgnoreCase));
                var beforePeer = before.Diplomacy.SurrenderPropositions
                    .Where(sp => IsPeerSurrender(sp, empireIndex, sOther) && ActionAvailabilityEvaluator.IsAllocatedSurrenderProposition(sp))
                    .ToList();
                var afterPeer = after.Diplomacy.SurrenderPropositions
                    .Where(sp => IsPeerSurrender(sp, empireIndex, sOther) && ActionAvailabilityEvaluator.IsAllocatedSurrenderProposition(sp))
                    .ToList();
                int bProps = beforePeer.Count;
                int aProps = afterPeer.Count;
                var beforeKeys = beforePeer.Select(PropKey).ToHashSet();
                var afterKeys = afterPeer.Select(PropKey).ToHashSet();
                // Require an op-bound peer proposition/status transition (or war termination for surrender resolution ops);
                // never accept unbound proposition count churn.
                bool propTransition = sOp switch
                {
                    "force" => aProps >= bProps && afterPeer.Any(sp =>
                        sp.WinnerEmpireIndex == empireIndex && sp.LoserEmpireIndex == sOther &&
                        !IsTerminalRejection(sp) && !beforeKeys.Contains(PropKey(sp))),
                    "propose" => aProps >= bProps && afterPeer.Any(sp =>
                        sp.LoserEmpireIndex == empireIndex && sp.WinnerEmpireIndex == sOther &&
                        !IsTerminalRejection(sp) && !beforeKeys.Contains(PropKey(sp))),
                    "accept" => bProps > 0 && aProps <= bProps &&
                        ((aProps < bProps && beforePeer.Any(sp => !afterKeys.Contains(PropKey(sp)))) ||
                         afterPeer.Any(sp => IsAcceptedStatus(sp) && !beforeKeys.Contains(PropKey(sp)))),
                    "cancel" or "refuse" => bProps > 0 && aProps <= bProps &&
                        ((aProps < bProps && beforePeer.Any(sp => !afterKeys.Contains(PropKey(sp)))) ||
                         afterPeer.Any(sp => IsTerminalRejection(sp) && !beforeKeys.Contains(PropKey(sp)))),
                    _ => false
                };
                bool warEndedMatchesOp = warEnded && (sOp is "accept" or "force" or "propose");
                if (warEndedMatchesOp || propTransition)
                {
                    return (true, $"Surrender terms `{sOp}` with Empire #{sOther} applied! State=`{bRel?.DiplomaticState ?? "?"} -> {aRel?.DiplomaticState ?? "?"}`, PeerSurrenderProps=`{bProps} -> {aProps}`.");
                }
                return null;
            }

            case "change_state_religion":
            {
                int.TryParse(p.GetValueOrDefault("religionIndex"), out int rIdx);
                if (after.Religion.StateReligionIndex == rIdx)
                    return (true, $"Converted State Religion to `religionId={rIdx}` (`{after.Religion.StateReligionName}`)!"+AdoptionDetails(cmd,bridgeRes,before,after));
                return (false, $"State Religion conversion to `religionId={rIdx}` was rejected by Sandbox (inspect `CanAdopt` and `ConvertFailureFlags` in `view_panel(tab='religion')`).");
            }

            case "trade_resource":
            {
                if (ActionAvailabilityEvaluator.SupportsBridgeVersion(before, 0, 6, 19))
                    return TradeEvidence(cmd, bridgeRes, before, after);
                if (!int.TryParse(p.GetValueOrDefault("otherEmpireIndex"), out int otherIdx)) return null;
                string licenses = VerifiedPartnerLicenses(before, after, otherIdx, p, cancel: false);
                if (licenses.Length == 0) return null;
                decimal? bPartnerUpkeep = DiplomacyNumbers.Link(before, otherIdx);
                decimal? aPartnerUpkeep = DiplomacyNumbers.Link(after, otherIdx);
                decimal? bTotalUpkeep = EnginePanelInspector.ExactTotalTradeUpkeep(before);
                decimal? aTotalUpkeep = EnginePanelInspector.ExactTotalTradeUpkeep(after);
                string upkeepPart = (aPartnerUpkeep.HasValue || bPartnerUpkeep.HasValue || aTotalUpkeep.HasValue || bTotalUpkeep.HasValue)
                    ? $", PartnerLinkUpkeep(E{otherIdx})=`{DiplomacyNumbers.UpkeepChange(bPartnerUpkeep, aPartnerUpkeep, !LiveSocietyReadout.Current(before))}`, EmpireTotalTradeUpkeep=`{DiplomacyNumbers.UpkeepChange(bTotalUpkeep, aTotalUpkeep, !LiveSocietyReadout.Current(before))}`"
                    : string.Empty;
                return (true, $"Trade licenses with Empire #{otherIdx}: {licenses}. Treasury=`{TradeBalance(before)} -> {TradeBalance(after)}`, MoneyNet=`{DiplomacyNumbers.Signed(DiplomacyNumbers.Money(before))} -> {DiplomacyNumbers.Signed(DiplomacyNumbers.Money(after))}/t`{upkeepPart}.");
            }

            case "patronize_minor":
            case "set_patronage_levels":
            {
                if (!int.TryParse(p.GetValueOrDefault("minorEmpireIndex"), out int id)) return null;
                var old = before.Diplomacy.KnownMinorFactions.FirstOrDefault(m => m.MinorEmpireIndex == id);
                var current = after.Diplomacy.KnownMinorFactions.FirstOrDefault(m => m.MinorEmpireIndex == id);
                if (old == null || current == null) return null;
                static int Level(string? name) => name?.ToLowerInvariant() switch
                {
                    "none" => 0, "low" => 1, "medium" => 2, "high" => 3, _ => -1
                };
                bool both = act == "set_patronage_levels";
                var currency = p.GetValueOrDefault("currency");
                bool money = both || string.Equals(currency, "Money", StringComparison.OrdinalIgnoreCase);
                bool influence = both || string.Equals(currency, "Influence", StringComparison.OrdinalIgnoreCase);
                int wantMoney = Level(p.GetValueOrDefault(both ? "moneyInvestment" : "investment"));
                int wantInfluence = Level(p.GetValueOrDefault(both ? "influenceInvestment" : "investment"));
                if ((money && (wantMoney < 0 || current.MoneyInvestmentLevel != wantMoney)) ||
                    (influence && (wantInfluence < 0 || current.InfluenceInvestmentLevel != wantInfluence))) return null;
                bool changed = money && old.MoneyInvestmentLevel >= 0 && old.MoneyInvestmentLevel != wantMoney ||
                    influence && old.InfluenceInvestmentLevel >= 0 && old.InfluenceInvestmentLevel != wantInfluence;
                if (!changed) return null;
                string Tier(int? value) => value is null or < 0 ? "unknown" : value.Value.ToString(CultureInfo.InvariantCulture);
                return (true, $"Patronage minorId={id} | Money L{Tier(old.MoneyInvestmentLevel)} -> L{Tier(current.MoneyInvestmentLevel)}, " +
                    $"Influence L{Tier(old.InfluenceInvestmentLevel)} -> L{Tier(current.InfluenceInvestmentLevel)}, " +
                    $"MyPatronageNet={DiplomacyNumbers.Signed(DiplomacyNumbers.Read(old.MyPatronageNetExact, old.MyPatronageNet, true))} -> {DiplomacyNumbers.Signed(DiplomacyNumbers.Read(current.MyPatronageNetExact, current.MyPatronageNet, true))}/t.");
            }

            case "minor_treaty":
            {
                if (!int.TryParse(p.GetValueOrDefault("minorEmpireIndex"), out int id)) return null;
                string treaty = p.GetValueOrDefault("treaty") ?? "";
                var old = before.Diplomacy.KnownMinorFactions.FirstOrDefault(m => m.MinorEmpireIndex == id);
                var current = after.Diplomacy.KnownMinorFactions.FirstOrDefault(m => m.MinorEmpireIndex == id);
                if (old == null || old.EnactedTreaties.Contains(treaty, StringComparer.OrdinalIgnoreCase)) return null;
                bool enacted = old.EnactedTreatiesKnown && current?.EnactedTreatiesKnown == true &&
                    current.EnactedTreaties.Contains(treaty, StringComparer.OrdinalIgnoreCase);
                bool assimilated = treaty.Equals("Assimilate", StringComparison.OrdinalIgnoreCase) && current == null &&
                    bridgeRes.Succeeded && old.TerritoryIndices.Any(territory =>
                        after.Settlements.Any(c => c.MainTerritoryIndex == territory && c.Status == "City") &&
                        !before.Settlements.Any(c => c.MainTerritoryIndex == territory && c.Status == "City"));
                if (!enacted && !assimilated) return null;
                string removed = enacted ? old.ReplacedBy(treaty) : "";
                if (removed.Length > 0 && current!.EnactedTreaties.Contains(removed)) return null;
                int slot = old.EnactTreatyFailures.FindIndex(row => row.StartsWith(treaty + "=", StringComparison.OrdinalIgnoreCase));
                var quote = old.TreatyInfluenceCostExact(slot);
                string price = quote.HasValue ? $"Quoted=`{quote:G29}` Inf, " : "";
                string note = assimilated ? " The city joined your empire and all active Money/Influence patronage streams ended automatically." : "";
                if (removed.Length > 0) note += $" Replaced `{removed}` in the same treaty group.";
                return (true, $"Enacted `{treaty}` with `minorId={id}`. {price}Influence={LiveSocietyReadout.Influence(before)} -> {LiveSocietyReadout.Influence(after)}.{note}");
            }

            case "diplomatic_action":
            {
                if (!int.TryParse(p.GetValueOrDefault("otherEmpireIndex"), out int otherIdx) || otherIdx < 0 || otherIdx == empireIndex)
                    return null;
                string dAct = p.GetValueOrDefault("action") ?? string.Empty;
                var bRel = before.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == otherIdx);
                var aRel = after.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == otherIdx);
                bool pendingAgreementChanged = bRel != null && aRel != null && (
                    (bRel.PendingAgreementProposition == null) != (aRel.PendingAgreementProposition == null) ||
                    (bRel.PendingAgreementProposition != null && aRel.PendingAgreementProposition != null && (
                        !string.Equals(bRel.PendingAgreementProposition.Category, aRel.PendingAgreementProposition.Category, StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(bRel.PendingAgreementProposition.Status, aRel.PendingAgreementProposition.Status, StringComparison.OrdinalIgnoreCase) ||
                        bRel.PendingAgreementProposition.InitiatorEmpireIndex != aRel.PendingAgreementProposition.InitiatorEmpireIndex ||
                        bRel.PendingAgreementProposition.SignerEmpireIndex != aRel.PendingAgreementProposition.SignerEmpireIndex)));
                bool pendingTreatyChanged = bRel != null && aRel != null &&
                    bRel.PendingTreatyPropositions != null && aRel.PendingTreatyPropositions != null && (
                        bRel.PendingTreatyPropositions.Count != aRel.PendingTreatyPropositions.Count ||
                        (bRel.PendingTreatyPropositions.Count > 0 &&
                         !bRel.PendingTreatyPropositions.Select(t => (t.TreatyType, t.PropositionStatus, t.InitiatorEmpireIndex, t.SignerEmpireIndex))
                             .SequenceEqual(aRel.PendingTreatyPropositions.Select(t => (t.TreatyType, t.PropositionStatus, t.InitiatorEmpireIndex, t.SignerEmpireIndex)))));
                bool peerLiegeChanged = (before.Diplomacy.LiegeEmpireIndex == otherIdx) != (after.Diplomacy.LiegeEmpireIndex == otherIdx);
                bool peerVassalChanged = before.Diplomacy.VassalEmpireIndices.Contains(otherIdx) != after.Diplomacy.VassalEmpireIndices.Contains(otherIdx);
                // Strictly require target-empire state transitions; never accept AvailableActions count churn,
                // third-party war/alliance counters, unrelated MyWarSupport fluctuations, or empire treasury drift.
                bool actionAllowsWarSupportDelta =
                    dAct.Equals("AcceptDemands", StringComparison.OrdinalIgnoreCase) ||
                    dAct.Equals("RefuseDemands", StringComparison.OrdinalIgnoreCase) ||
                    dAct.Equals("WithdrawDemands", StringComparison.OrdinalIgnoreCase) ||
                    dAct.Equals("StallForTime", StringComparison.OrdinalIgnoreCase);
                bool targetWarSupportChanged = actionAllowsWarSupportDelta &&
                    bRel != null && aRel != null &&
                    bRel.OtherEmpireIndex == otherIdx && aRel.OtherEmpireIndex == otherIdx &&
                    bRel.MyWarSupport is float bWs && float.IsFinite(bWs) &&
                    aRel.MyWarSupport is float aWs && float.IsFinite(aWs) &&
                    aWs != bWs;
                bool stateChanged = (bRel != null && aRel != null && (
                                        !string.Equals(aRel.DiplomaticState, bRel.DiplomaticState, StringComparison.OrdinalIgnoreCase) ||
                                        !string.Equals(aRel.ActiveAgreements, bRel.ActiveAgreements, StringComparison.OrdinalIgnoreCase) ||
                                        aRel.IsAtWar != bRel.IsAtWar ||
                                        aRel.IsFullyKnown != bRel.IsFullyKnown ||
                                        targetWarSupportChanged ||
                                        pendingAgreementChanged ||
                                        pendingTreatyChanged)) ||
                                    peerLiegeChanged ||
                                    peerVassalChanged;
                if (stateChanged)
                {
                    bool agrChanged = !string.Equals(bRel?.ActiveAgreements, aRel?.ActiveAgreements, StringComparison.OrdinalIgnoreCase);
                    string agrDelta = agrChanged
                        ? $" (Agreements changed: `{bRel?.ActiveAgreements}` -> `{aRel?.ActiveAgreements}` — permanent until broken, `0` ongoing Money upkeep)"
                        : string.Empty;
                    string proposalNote = string.Empty;
                    if (!agrChanged && aRel?.PendingAgreementProposition != null &&
                        !string.Equals(aRel.PendingAgreementProposition.Status, "None", StringComparison.OrdinalIgnoreCase) &&
                        aRel.PendingAgreementProposition.InitiatorEmpireIndex == empireIndex)
                    {
                        var prop = aRel.PendingAgreementProposition;
                        proposalNote = $" | OutboundProposalSent=[Category=`{prop.Category}`, Status=`{prop.Status}` -> awaits Empire #{otherIdx}'s `SignAgreement` on their turn; `ActiveTreaties` updates only after acceptance]";
                    }
                    else if (!agrChanged && dAct.StartsWith("Propose", StringComparison.OrdinalIgnoreCase))
                    {
                        proposalNote = $" | Outbound proposal dispatched to Empire #{otherIdx} — `ActiveTreaties` updates only after Empire #{otherIdx} accepts (`SignAgreement` / `SignTreaty`) on their turn";
                    }
                    decimal? moneyDelta = BalanceReading.Money(after.Economy) - BalanceReading.Money(before.Economy);
                    bool isSigningOrGift = dAct.Equals("SignTreaty", StringComparison.OrdinalIgnoreCase) ||
                                           dAct.Equals("SignAgreement", StringComparison.OrdinalIgnoreCase) ||
                                           dAct.Equals("AcceptGift", StringComparison.OrdinalIgnoreCase) ||
                                           dAct.Equals("ProposeGift", StringComparison.OrdinalIgnoreCase);
                    string moneyPart = moneyDelta is < 0 or > 0
                        ? $", Money=`{before.Economy.MoneyStock:F1} -> {after.Economy.MoneyStock:F1}` (`{moneyDelta:+0.0##;-0.0##}`)"
                        : (isSigningOrGift
                            ? $", Money=`{before.Economy.MoneyStock:F1} -> {after.Economy.MoneyStock:F1}` (`0` Money transfer — signing a standard `Proposed` offer transfers 0 Money; Counter-Offer Money settles immediately ONLY on `Status=Countered` offers)"
                            : string.Empty);
                    return (true,
                        $"Diplomatic action `{dAct}` with Empire #{otherIdx} committed! State=`{bRel?.DiplomaticState} -> {aRel?.DiplomaticState}`, ActiveTreaties=`[{aRel?.ActiveAgreements}]`{agrDelta}{proposalNote}, Alliances=`{after.Diplomacy.NumberOfAlliances}`, Wars=`{after.Diplomacy.NumberOfWars}`, Influence=`{before.Economy.InfluenceStock:F1} -> {after.Economy.InfluenceStock:F1}`{moneyPart}.");
                }
                return null;
            }

            case "clear_bought_trade":
            {
                if (ActionAvailabilityEvaluator.SupportsBridgeVersion(before, 0, 6, 19))
                    return null;
                if (!int.TryParse(p.GetValueOrDefault("otherEmpireIndex"), out int otherIdx)) return null;
                decimal? bPartnerUpkeep = DiplomacyNumbers.Link(before, otherIdx);
                decimal? aPartnerUpkeep = DiplomacyNumbers.Link(after, otherIdx);
                decimal? bUpkeep = EnginePanelInspector.ExactTotalTradeUpkeep(before);
                decimal? aUpkeep = EnginePanelInspector.ExactTotalTradeUpkeep(after);
                string partnerPart = (aPartnerUpkeep.HasValue || bPartnerUpkeep.HasValue)
                    ? $", PartnerLinkUpkeep(E{otherIdx})=`{DiplomacyNumbers.UpkeepChange(bPartnerUpkeep, aPartnerUpkeep, !LiveSocietyReadout.Current(before))}`"
                    : string.Empty;
                string totalPart = (aUpkeep.HasValue || bUpkeep.HasValue)
                    ? $", EmpireTotalTradeUpkeep=`{DiplomacyNumbers.UpkeepChange(bUpkeep, aUpkeep, !LiveSocietyReadout.Current(before))}`"
                    : string.Empty;
                bool moneyNetDecreased = DiplomacyNumbers.Money(after) is decimal afterMoneyNet &&
                                         DiplomacyNumbers.Money(before) is decimal beforeMoneyNet &&
                                         afterMoneyNet < beforeMoneyNet;
                string bonusNote = !LiveSocietyReadout.Current(before) && moneyNetDecreased
                    ? " (Note: Cancelling removes ONLY the cancelled copies' stacking per-copy bonuses — own extracted copies & other partners' licenses remain 100% intact. Under simultaneous turns, a drop in `SettlementsIncome`/Trade Route bonuses while link upkeep decreased can also reflect another empire simultaneously cancelling its imports from you.)"
                    : string.Empty;
                string licenses = VerifiedPartnerLicenses(before, after, otherIdx, p, cancel: true);
                if (licenses.Length == 0) return null;
                return (true, $"Cancelled licenses with Empire #{otherIdx}: {licenses}. MoneyNet=`{DiplomacyNumbers.Signed(DiplomacyNumbers.Money(before))} -> {DiplomacyNumbers.Signed(DiplomacyNumbers.Money(after))}/t`{partnerPart}{totalPart}.{bonusNote}");
            }

            default:
                return null;
        }
    }
}
