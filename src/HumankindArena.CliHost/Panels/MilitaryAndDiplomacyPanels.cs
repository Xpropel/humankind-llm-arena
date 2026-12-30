using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static string RenderDiplomacyPanel(
        EmpireCompleteHumanView view,
        string? targetId,
        IReadOnlyDictionary<int, (int EraStarsCount, int EraStarsRequired)>? publicFameEraStars = null)
    {
        if (string.Equals(targetId?.Trim(),"pings",StringComparison.OrdinalIgnoreCase))
            return MapPingPanel.Read(view);
        if (string.Equals(targetId?.Trim(),"congress",StringComparison.OrdinalIgnoreCase))
            return LateSocietyEconomyPanels.FormatInternationalCongressPanel(view);
        var dip = view.Diplomacy;
        var sb = new StringBuilder(4096);
        sb.AppendLine($"## Diplomacy, Foreign Trade, Grievances & Independent Peoples (Wars=`{dip.NumberOfWars}`, Alliances=`{dip.NumberOfAlliances}`)");
        if (string.IsNullOrEmpty(targetId) && MapPingPanel.Summary(view) is {Length:>0} pins)
            sb.AppendLine(pins);
        string participants=WarParticipation(view);
        if(participants.Length!=0 && string.IsNullOrEmpty(targetId))sb.AppendLine(participants);
        string reputation=ReputationLine(view);
        if (reputation.Length>0)sb.AppendLine(reputation);
        string zones=DiplomaticZones(view);
        if (zones.Length>0)sb.AppendLine(zones);
        string liegeVassalLine = FormatLiegeVassalStatusLine(dip);
        if (!string.IsNullOrEmpty(liegeVassalLine))
            sb.AppendLine(liegeVassalLine);

        int targetPartnerId = -1;
        bool isPartnerTarget = !string.IsNullOrWhiteSpace(targetId) && int.TryParse(targetId.Trim(), out targetPartnerId);
        bool emittedTradeInstruction = false;
        bool emittedTradeLegend = false;
        var seenEmpireResourceAccessIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenLuxuryBonusResourceIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var r in dip.MajorRelations)
        {
            if (dip.GrievanceViewerEmpireIndex >= 0 &&
                (dip.GrievanceViewerEmpireIndex != view.Meta.EmpireIndex ||
                 !DiplomaticViewerRules.KnowsMajor(view.Meta, r.OtherEmpireIndex))) continue;
            if (isPartnerTarget && r.OtherEmpireIndex != targetPartnerId)
                continue;
            string eName = OfficialEnglishLocalization.ToPureEnglishName(r.OtherEmpireName, $"Empire_{r.OtherEmpireIndex}");
            string rivalStarsTag = string.Empty;
            if (publicFameEraStars != null && publicFameEraStars.TryGetValue(r.OtherEmpireIndex, out var pubStars))
                rivalStarsTag = pubStars.EraStarsRequired > 0
                    ? $", EraStars `{EraDisplay.StarProgress(pubStars.EraStarsCount,pubStars.EraStarsRequired)}`"
                    : $", EraStars `{pubStars.EraStarsCount}`";
            sb.AppendLine($"### Empire #{r.OtherEmpireIndex} {eName} ({OfficialEnglishLocalization.FormatDefinitionLabel(null, r.OtherFactionName)}, Era {r.OtherEraIndex?.ToString() ?? "Unknown"}{rivalStarsTag}){FormatLiegeVassalRelationTag(dip, r.OtherEmpireIndex)}{PeerLifeLabel(view,r)}");
            string badges=ReputationLine(view,r);
            if (badges.Length>0)sb.AppendLine(badges);
            string warScoreMeaningTag = WarScoreLabel(r);
            string leverageTag = dip.ExpansionActive == false ? string.Empty : $", Leverage `{ConsulateChoice.LeverageStock(r)?.ToString() ?? "unknown"}`";
            sb.AppendLine($"- **Contact & State**: `Contact={ContactLabel(r)}`{ContactNote(r,view)}, `State={r.DiplomaticState}`, `IsAtWar={r.IsAtWar?.ToString() ?? "Unknown"}`{(r.TurnWhenStateBegun is int since && since>=0 ? $" (since T{since})" : "")} | **War Support**: Mine `{DiplomacyNumbers.Support(r.MyWarSupport)}` vs Theirs `{OtherSupport(r)}` (WarScore `{CurrentWarScore(r)}`{warScoreMeaningTag}{leverageTag})");
            string permissions = FormatEmbassyAccess(view, r, compact: false);
            if (permissions.Length > 0) sb.AppendLine($"- Your embassy | {permissions} (individual orders have separate checks)");
            string warSupportDetail = FormatWarSupportPanelDetail(r);
            string conflict = ConflictLine(view, r, true, omitSurrenderGloss: IsRelationAtWar(r));
            if (conflict.Length>0)sb.AppendLine(conflict);
            if (!string.IsNullOrEmpty(warSupportDetail))
                sb.AppendLine(warSupportDetail);
            string preWarImpact = FormatPreWarImpactLine(view, r);
            if (preWarImpact.Length > 0)
                sb.AppendLine(preWarImpact);
            string lateDipLine = FormatDiplomacyLateTelemetryLine(view, r);
            if (lateDipLine.Length > 0) sb.AppendLine(lateDipLine);
            sb.AppendLine($"- **Active Agreements**: `{r.ActiveAgreements}`");
            if (AgreementLevels(r) is {Length:>0} levels)sb.AppendLine(levels);
            if (PendingAgreementLevel.ActiveReferences(view,r) is {Length:>0} references)sb.AppendLine(references);
            if(AllianceGrievanceNote(view,r) is {} resolved)sb.AppendLine("- "+resolved);
            // Show embassy leverage, bribes and grievances only for extracted viewer options.
            string embassyOptions = V065FollowupRenderFacts.FormatDiplomacyEmbassyOptions(r, verbose: true, view);
            if (embassyOptions.Length > 0)
                sb.AppendLine(dip.ExpansionActive == false
                    ? $"- **Embassy Bribe / Grievance Options** (check current proposals for payment terms): {embassyOptions}"
                    : $"- **Embassy Leverage / Bribe / Grievance Options** (`consulate_action(op=\"leverage\")` | check current proposals for payment terms): {embassyOptions}");
            if (r.PendingAgreementProposition != null && !string.Equals(r.PendingAgreementProposition.Status, "None", StringComparison.OrdinalIgnoreCase))
            {
                var prop = r.PendingAgreementProposition;
                if (IsActivePendingAgreementStatus(prop.Status))
                {
                    bool isCountered = string.Equals(prop.Status, "Countered", StringComparison.OrdinalIgnoreCase);
                    bool viewerIsAgrSigner = prop.SignerEmpireIndex == view.Meta.EmpireIndex;
                    string bribePart = $", {FormatPropositionMoneyClause(prop.Status, prop.Bribe, viewerIsAgrSigner, canCounter: !isCountered,exact:prop.BribeExact)}";
                    string respActs = AgreementReplyHint(view, r, panel: true);
                    string propHint = prop.SignerEmpireIndex == view.Meta.EmpireIndex
                        ? $" => **[INCOMING — Awaiting YOUR response]** {respActs}"
                        : ReturnedAgreementCounter(view,r) ?? (prop.InitiatorEmpireIndex == view.Meta.EmpireIndex
                            ? $" => **[OUTBOUND — Awaiting Empire #{prop.SignerEmpireIndex}'s same-turn response before Turn End]** [Outgoing: no accept/refuse; awaiting peer] (does NOT block your `end_turn`; HUMANKIND has no cancel/withdraw button for pending outbound agreements)"
                            : " => **[Respondability=unknown/unlinked — Initiator/Signer does not match your seat; refresh diplomacy panel]**");
                    sb.AppendLine($"- **Pending Agreement Proposal**: `{prop.Category}` (`{prop.Status}`, Initiator={SurrenderBalance.FormatEmpireSeat(prop.InitiatorEmpireIndex)}, Signer={SurrenderBalance.FormatEmpireSeat(prop.SignerEmpireIndex)}{SurrenderBalance.FormatAgreementTurnSuffix(prop.TurnProposed)}{bribePart}){propHint}{PendingAgreementLevel.Hint(view,r)}");
                }
                else
                {
                    sb.AppendLine($"- **Recent Agreement Proposal**: `{prop.Category}` (`Status={prop.Status}`, Initiator={SurrenderBalance.FormatEmpireSeat(prop.InitiatorEmpireIndex)}, Signer={SurrenderBalance.FormatEmpireSeat(prop.SignerEmpireIndex)}{SurrenderBalance.FormatAgreementTurnSuffix(prop.TurnProposed, prop.TurnRefused)} — already resolved; no response required)");
                }
            }
            if (r.PendingTreatyPropositions != null && r.PendingTreatyPropositions.Count > 0)
            {
                foreach (var tp in r.PendingTreatyPropositions)
                {
                    bool incomingTreaty = tp.SignerEmpireIndex == view.Meta.EmpireIndex;
                    string tTerms = FormatTreatyTermsSummary(tp.TreatyType, tp.Bribe, tp.PropositionStatus, incomingTreaty,tp.BribeExact);
                    string legalTreatyActs = TreatyReplyHint(view, r, panel: true);
                    string tHint = incomingTreaty
                        ? $" => **[INCOMING — Awaiting YOUR response]** {legalTreatyActs}"
                        : CounterAwaitingPeer(view,r,treaty:true)
                            ? $" => **[OUTBOUND COUNTER]** Awaiting original proposer E{r.OtherEmpireIndex}. Signing and payment unconfirmed."
                        : (tp.InitiatorEmpireIndex == view.Meta.EmpireIndex && tp.SignerEmpireIndex >= 0
                            ? $" => **[OUTBOUND — Awaiting Empire #{tp.SignerEmpireIndex}'s same-turn response before Turn End]** [Outgoing: no accept/refuse; awaiting peer] (does NOT block your `end_turn`)"
                            : " => **[Respondability=unknown/unlinked — Initiator/Signer does not match your seat; refresh diplomacy panel]**");
                    sb.AppendLine($"- **Pending Treaty Proposition**: `{tp.TreatyType}` (`Status={tp.PropositionStatus}`, Initiator={SurrenderBalance.FormatEmpireSeat(tp.InitiatorEmpireIndex)}, Signer={SurrenderBalance.FormatEmpireSeat(tp.SignerEmpireIndex)}, Proposed={(tp.TurnProposed >= 0 ? $"T{tp.TurnProposed}" : "unknown")}{(!string.IsNullOrWhiteSpace(tp.Title) && !string.Equals(tp.Title.Trim(), tp.TreatyType?.Trim(), StringComparison.OrdinalIgnoreCase) ? $", Title={tp.Title.Trim()}" : string.Empty)} | {tTerms}){tHint}");
                }
            }
            if (!LiveSocietyReadout.Current(view) && (r.PendingTreatyPropositions == null || r.PendingTreatyPropositions.Count == 0) &&
                (CanAnswerProposal(view.Meta.EmpireIndex, r, "SignTreaty") ||
                 CanAnswerProposal(view.Meta.EmpireIndex, r, "IgnoreTreaty")))
            {
                string treatyTypeKey = string.Equals(r.DiplomaticState, "War", StringComparison.OrdinalIgnoreCase) ? "EndWar" : "Alliance";
                string treatyKind = treatyTypeKey == "EndWar" ? "End-War Peace Treaty" : "Alliance Treaty";
                string tTerms = FormatTreatyTermsSummary(treatyTypeKey, 0f, "Proposed", viewerIsSigner: true);
                string tActs = ProposalReplyHint(view.Meta.EmpireIndex, r, treaty: true);
                sb.AppendLine($"- **Pending Incoming Treaty Proposal (Same-Turn Mandatory)**: Empire #{r.OtherEmpireIndex} has a pending **{treatyKind}** (ProposalType=unconfirmed; native list empty) ({tTerms}) => {tActs}");
            }
            foreach (string demandLine in FormatPerEmpireDemandsLines(view, r, "- "))
                sb.AppendLine(demandLine);
            var availActs = r.AvailableActions
                .Where(a => ActionAvailabilityEvaluator.IsHumanActionableDiplomaticOption(view, r, a))
                .ToList();
            if (IsRelationAtWar(r))
            {
                var unavailWar = r.AvailableActions
                    .Where(a => !a.IsAvailable && (
                        a.Action.Equals("ProposeEndWarTreaty", StringComparison.OrdinalIgnoreCase) ||
                        a.Action.Equals("ProposeToSurrender", StringComparison.OrdinalIgnoreCase) ||
                        (!GiftOfferRules.CanStart(view, r) && a.Action.Equals("ProposeGift", StringComparison.OrdinalIgnoreCase))))
                    .ToList();
                if (unavailWar.Count > 0)
                {
                    string yourInf = DiplomacyNumbers.Amount(view.Economy?.InfluenceStockExact,view.Economy?.InfluenceStock,true);
                    sb.AppendLine("- **Locked Wartime Actions (Greyed Tooltip)**: " + string.Join("; ", unavailWar.Select(a =>
                        $"`{a.Action}`(InfCost=`{DiplomacyNumbers.Amount(a.InfluenceCostExact,a.InfluenceCost)}`, YourInf=`{yourInf}`, Flags=`{a.FailureFlags}`){WarNegotiations.FormatLockedActionGloss(a.Action, a.FailureFlags)}")));
                }
            }
            else if (FormatLockedProposalsLine(view, r) is { Length: > 0 } lockedLine)
                sb.AppendLine(lockedLine);
            if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17))
            {
                if (new SurrenderSelection { Other=r.OtherEmpireIndex,Op="allow_ally" }.Check(view)==null)
                    sb.AppendLine($"- surrender_terms(empireId={r.OtherEmpireIndex},op=allow_ally) (`AllowToForceOtherToSurrenderToAlly`) takes no third-party ally/vassal ID: per native execution it clears active surrender drafts and opens a private `ForcedOtherToSurrenderProposition` on E{r.OtherEmpireIndex}'s embassy with Winner=E{r.OtherEmpireIndex}, Loser=YOU, EmpireToFill=E{r.OtherEmpireIndex} (it does not grant an editor to a third-party vassal/ally or add vassal-held captures to your `WarScore`; E{r.OtherEmpireIndex}'s draft stays private).");
                bool open=GiftOfferRules.CanReview(view,r);
                if (open || GiftOfferRules.CanStart(view,r))
                {
                    var draft=r.GiftDraft;
                    if (open && draft.CancelOnly)
                        sb.AppendLine("- Gift contents are no longer verifiable. Discard your private draft with CancelGift.");
                    else
                    {
                        var visibleAssets = r.GiftCandidates.Where(x => x != null &&
                            (GiftOfferRules.VisibleAsset(view, x.EntityGuid, x.GiftType) || draft?.Entities.Contains(x.EntityGuid) == true)).ToList();
                        bool anyIncluded = visibleAssets.Any(a => a.IsIncluded) || (draft?.Entities != null && draft.Entities.Count > 0);
                        if (open)
                        {
                            sb.AppendLine($"- Private draft for E{r.OtherEmpireIndex}. Money={draft!.Money}, Influence={draft.Influence}, included IDs=[{string.Join(",",draft.Entities)}]. CancelGift discards it.");
                            if (GiftBinding.Current(view.Meta) && view.Economy is { } balance)
                                sb.AppendLine($"- Own editable balances. Money={DiplomacyNumbers.Amount(balance.MoneyStockExact,balance.MoneyStock)}, Influence={DiplomacyNumbers.Amount(balance.InfluenceStockExact,balance.InfluenceStock)} (IEEE-754 Single gift wire cap <= 16777.216 per call; exact milli-units only).");
                            sb.AppendLine("- Change one item with SetGiftAmount(currency,amount) or SetGiftEntity(giftEntityId,include). Use include=false to remove.");
                            var send=r.AvailableActions.FirstOrDefault(a=>a.Action=="ProposeGift");
                            sb.AppendLine(send is { IsAvailable:true, CanAfford:true, FailureFlags:"None" }
                                ? "- ProposeGift submits this draft with no further edits."
                                : $"- Submission unavailable ({send?.FailureFlags ?? "reason unknown"}).");
                            if (!anyIncluded && visibleAssets.Count > 0 && string.IsNullOrWhiteSpace(targetId))
                                sb.AppendLine($"  - Draft open (0 included; Money/Influence <= 16777.216 or {FormatIdleGiftAssets(visibleAssets)} eligible; pass targetId=\"{r.OtherEmpireIndex}\" for giftEntityId list).");
                            else
                                foreach (var asset in visibleAssets)
                                    sb.AppendLine($"  - {asset.GiftType} {MapIdentity.Name(asset.EntityName, "Entity")} giftEntityId={asset.EntityGuid}, included={asset.IsIncluded}, flags={asset.FailureFlags}.");
                        }
                        else
                        {
                            sb.AppendLine(visibleAssets.Count > 0
                                ? $"- OpenGift draft idle for E{r.OtherEmpireIndex} (0 included; {FormatIdleGiftAssets(visibleAssets)} eligible via diplomacy gift tool). Call diplomacy(empireId={r.OtherEmpireIndex}, action=\"OpenGift\") first (Money/Influence <= 16777.216 exact Single cap; 3-step: OpenGift -> SetGiftAmount/SetGiftEntity -> ProposeGift)."
                                : $"- Gift editor not open yet — call diplomacy(empireId={r.OtherEmpireIndex}, action=\"OpenGift\") first (Money/Influence <= 16777.216 exact Single cap).");
                        }
                    }
                }
            }
            else if (GiftOfferRules.CanStart(view, r))
            {
                var options = r.GiftCandidates.Where(e => e != null && GiftOfferRules.CanSelect(view, r, e.EntityGuid))
                    .Select(e => $"{e.GiftType} giftEntityId={e.EntityGuid}").ToList();
                sb.AppendLine($"- diplomacy(empireId={r.OtherEmpireIndex}, action=\"ProposeGift\"): positive giftMoney, giftInfluence or one verified own asset" +
                    (options.Count == 0 ? " (no verified assets)." : " — " + string.Join(", ", options)));
            }
            if (availActs.Count > 0)
            {
                sb.AppendLine("- **Available `diplomacy` Actions**: " + string.Join("; ", availActs.Select(a =>
                {
                    string fxHint = CurrentAgreementHint(view,r,a.Action);
                    if (a.Action=="AcceptDemands" && IncludesIncomingConversion(view,r.OtherEmpireIndex))
                        return $"`{a.Action}`({AcceptanceWarning(view,r.OtherEmpireIndex)} MyWS={DiplomaticSupport(a)}, TheirWS={DiplomaticSupport(a,partner:true)}{FormatDiplomaticActionDestinationTag(a)})";
                    if (a.Action=="AcceptDemands" && DemandBundle.Payment(view,r.OtherEmpireIndex) is {} payment)
                        return $"`{a.Action}`(payment={payment.MoneyDueOnAcceptance:0.###}, projected stock={payment.AfterMoneyTerms:0.###}, debt={payment.WouldEnterOrIncreaseDebt}, MyWS={DiplomaticSupport(a)}, TheirWS={DiplomaticSupport(a,partner:true)}{FormatDiplomaticActionDestinationTag(a)})";
                    bool displayAfford = a.CanAfford &&
                        !(DiplomacyNumbers.Read(a.InfluenceCostExact, a.InfluenceCost) is decimal ic && ic > 0m &&
                          DiplomacyNumbers.Read(view.Economy?.InfluenceStockExact, view.Economy?.InfluenceStock) is decimal stk && stk < ic);
                    return $"`{a.Action}`({FormatDiplomaticMoneyClause(a, r, view: view)}Inf={DiplomacyNumbers.Amount(a.InfluenceCostExact,a.InfluenceCost)},MyWS={DiplomaticSupport(a)},TheirWS={DiplomaticSupport(a, partner: true)},CanAfford={displayAfford}{FormatDiplomaticActionDestinationTag(a)}{fxHint})";
                })));
            }
            string forceSurrenderLine = FormatBridgeV063ForceSurrenderStatusLine(view, r, "- ");
            if (forceSurrenderLine.Length > 0)
                sb.AppendLine(forceSurrenderLine);
            bool blockedByOwnDemand = r.AvailableActions.Any(a =>
                a.Action.StartsWith("Propose", StringComparison.OrdinalIgnoreCase) &&
                !a.IsAvailable &&
                a.FailureFlags.Contains("OwnerHasDemand", StringComparison.OrdinalIgnoreCase));
            if (blockedByOwnDemand)
            {
                if (IsRelationAtWar(r))
                {
                    sb.AppendLine($"- **Wartime Demand Freeze (`GrievanceLockedAtWar`)**: Your pending Demand against Empire #{r.OtherEmpireIndex} is frozen while AT WAR (`WithdrawDemands` is engine-locked with `WrongDiplomaticAction` during War). Wartime actions (`ProposeEndWarTreaty`, `ProposeGift`, and voluntary `surrender_terms`) do **NOT** require withdrawing pending demands.");
                }
                else
                {
                    bool canWithdraw = r.AvailableActions.Any(a =>
                        IsDemandActionReady(r, a, view) && a.Action.Equals("WithdrawDemands", StringComparison.OrdinalIgnoreCase));
                    string withdrawHint = canWithdraw
                        ? $"; call `diplomacy(empireId={r.OtherEmpireIndex}, action=\"WithdrawDemands\")` to retract it"
                        : " (`WithdrawDemands` is currently unavailable in this diplomatic state)";
                    sb.AppendLine($"- **Treaty Lock (`OwnerHasDemand`)**: Standard `Propose*Agreement` treaties are blocked while your active Demand against Empire #{r.OtherEmpireIndex} is pending{withdrawHint}.");
                }
            }
            if (r.ExternalTrade != null)
            {
                if (isPartnerTarget)
                {
                    AppendExternalTradeSection(
                        sb, view, r,
                        ref emittedTradeInstruction,
                        ref emittedTradeLegend,
                        seenEmpireResourceAccessIds,
                        seenLuxuryBonusResourceIds);
                }
                else
                {
                    AppendCompactOverviewExternalTradeSummary(sb, view, r);
                }
            }
            else if (!LiveSocietyReadout.Current(view) && r.TradeResourcesSummary is { Count: > 0 })
            {
                sb.AppendLine("- **Buyable Trade Resources (`trade_buy`)**: " + string.Join("; ", r.TradeResourcesSummary));
            }
            string embassy=CurrentConsulate(view,r);
            if (embassy.Length>0)sb.AppendLine(embassy);
            if (r.ConsulateAgreements.Count > 0 && (!LiveSocietyReadout.Current(view) ||
                ConsulateChoice.ScopedAgreements(view.Meta,r,view.Diplomacy.ExpansionActive)))
            {
                sb.AppendLine("- **Consulate / Embassy Agreements (`consulate_action`)**: " + string.Join("; ", r.ConsulateAgreements.Select(ca => $"`{ca.AgreementType}`[{ca.State}, Init=E{ca.InitiatorEmpireIndex}]")));
            }
            string consulate=ConsulateProposalLine(view,r,includeHistory:true);
            if (consulate.Length>0)sb.AppendLine("- "+consulate);
        }

        AppendSurrenderTerms(sb,view,targetId);

        var liveGifts = dip.PendingGifts.Where(gf => ActionAvailabilityEvaluator.IsActionablePendingGift(view, gf) &&
            DiplomaticViewerRules.CanReadGift(view.Meta.EmpireIndex, gf.InitiatorEmpireIndex, gf.OtherEmpireIndex, gf.Status) &&
            (!int.TryParse(targetId, out int partnerId) || (gf.IsInitiator ? gf.OtherEmpireIndex : gf.InitiatorEmpireIndex) == partnerId)).ToList();
        if (liveGifts.Count > 0)
        {
            sb.AppendLine("### Pending Diplomatic Gifts");
            foreach (var gf in liveGifts)
            {
                string giftHint = (!gf.IsInitiator && gf.OtherEmpireIndex == view.Meta.EmpireIndex && gf.Status is "Proposed" or "Countered")
                    ? $" => **[INCOMING — Same-Turn Mandatory]** Respond via `diplomacy(empireId={gf.InitiatorEmpireIndex}, action=\"AcceptGift\" | \"RefuseGift\")`"
                    : string.Empty;
                if (LiveSocietyReadout.Current(view) && !gf.IsInitiator && gf.OtherEmpireIndex==view.Meta.EmpireIndex)
                    giftHint=" Incoming. "+GiftReplies(view,gf.InitiatorEmpireIndex);
                // v0.6.5 follow-up (P1-2 / RND-008): editable limits + entity options (name/type/included/flags).
                string giftMetadata = V065FollowupRenderFacts.FormatGiftMetadataTag(gf);
                sb.AppendLine($"- Gift at T{gf.ProposedAtTurn} (From E{gf.InitiatorEmpireIndex} -> E{gf.OtherEmpireIndex}, Status=`{gf.Status}`, Money=`{DiplomacyNumbers.Amount(gf.MoneyExact,gf.MoneyCurrent)}`, Influence=`{DiplomacyNumbers.Amount(gf.InfluenceExact,gf.InfluenceCurrent)}`, Entities=`{gf.AvailableEntities.Count}`{(giftMetadata.Length > 0 ? $" | {giftMetadata}" : string.Empty)}){giftHint}");
                foreach (var asset in gf.AvailableEntities.Where(x=>x.IsIncluded))
                    sb.AppendLine($"  - Included {asset.GiftType} {asset.EntityGuid} {MapIdentity.Name(asset.EntityName, "Entity")} ({asset.FailureFlags})");
            }
        }

        if (!isPartnerTarget)
            CongressPanel.Append(sb, view, brief: false, overviewCompact: true);

        var grievances = dip.Grievances.Where(g => DiplomaticViewerRules.CanReadGrievance(view, g) &&
            (!isPartnerTarget || g.OffenderEmpireIndex == targetPartnerId)).ToList();
        if (grievances.Count > 0)
        {
            sb.AppendLine("### Grievances (`grievance`) | LP = Leverage Points");
            foreach (var g in grievances)
            {
                string gTerms = FormatGrievanceOrDemandGainSummary(g.TargetGainType, g.TargetGainParamName, g.TargetTerritoryIndex, g.MoneyValue, view, moneyValueExact: g.MoneyValueExact);
                string holderNote = g.AggrievedEmpireIndex == view.Meta.EmpireIndex
                    ? $"HeldBy=YOU(E{g.AggrievedEmpireIndex}) against E{g.OffenderEmpireIndex}"
                    : $"HeldBy=E{g.AggrievedEmpireIndex} against E{g.OffenderEmpireIndex}";
                string lockTag = g.AggrievedEmpireIndex == view.Meta.EmpireIndex &&
                                 string.Equals(g.Status, "Active", StringComparison.OrdinalIgnoreCase) &&
                                 !ActionAvailabilityEvaluator.IsGrievanceActionableNow(view, g, out string gBlk, out string gDetail)
                    ? $" [**LOCKED: `{gBlk}`** — {gDetail}]"
                    : string.Empty;
                sb.AppendLine($"- `grievanceId={g.Index}` | {holderNote} | Type=`{g.GrievanceType}`, Status=`{g.Status}`{(g.LinkedDemandIndex>=0?$", linked demand #{g.LinkedDemandIndex}":"")}, {gTerms}, {EnginePanelInspector.GrievanceTiming(g)}{FormatGrievanceExtendedTags(g)}{DemandResponses.FormatUnlinkedGrievanceOverlapNote(dip, g)}{lockTag}");
                if (g.LinkedDemandIndex>=0 &&
                    dip.Demands.Count(term=>DiplomaticViewerRules.RelatedTerm(g,term,view.Meta.Turn))==1)
                    sb.AppendLine($"  - Already used for your outgoing Demand#{g.LinkedDemandIndex}. Check the demand terms below.");
                if (g.Status != "Active" || g.LinkedDemandIndex>=0) continue;
                var partner = dip.MajorRelations.First(r => r.OtherEmpireIndex == g.OffenderEmpireIndex);
                foreach (var op in partner.GrievanceOpportunities ?? new())
                    if (op != null && op.GrievanceIndex == g.Index && DiplomaticViewerRules.MatchesGrievance(view, partner.OtherEmpireIndex, op))
                        sb.AppendLine("  - " + V065FollowupRenderFacts.FormatGrievanceOpportunityRow(op, verbose:true,live:LiveSocietyReadout.Current(view), view:view));
            }
        }

        if (LiveSocietyReadout.Current(view))
            foreach(int offender in grievances.Select(row=>row.OffenderEmpireIndex).Distinct())
                foreach(string action in new[]{GrievanceBatch.Demand,GrievanceBatch.Renounce})
                {
                    var batch=GrievanceBatch.Read(view,offender,action);
                    if(batch==null)continue;
                    string choice=action==GrievanceBatch.Demand?"demand_all":"renounce_all";
                    sb.AppendLine($"- One order for all {batch.Rows.Count} eligible grievances. `grievance(empireId={offender}, action={choice}, grievanceIds=\"{batch.Indices}\")`");
                }

        var viewerDemands = ViewerDemandRows(view, int.TryParse(targetId, out int counterparty) ? counterparty : null).ToList();
        if (viewerDemands.Count > 0)
        {
            sb.AppendLine("### Demand terms and status");
            foreach (var d in viewerDemands)
                sb.AppendLine(FormatActiveDemandSummaryLine(view, d, panelFormat: true));
        }

        if (!isPartnerTarget)
        {
            string unmetLine = FormatVisibleUnmetMajorEmpiresLine(view);
            if (!string.IsNullOrEmpty(unmetLine))
                sb.AppendLine(unmetLine);
            if (dip.KnownMinorFactions.Count > 0)
            {
                sb.AppendLine("### Known Independent Peoples (`minor_action` — full patronage tiers, treaty costs & minor trade: `view_panel(tab=\"minors\")`)");
                if (dip.KnownMinorFactions.Any(mf => !IsCitylessRebelMinor(mf)))
                    sb.AppendLine(FormatMinorLifecycleRuleLine());
                foreach (var mf in dip.KnownMinorFactions)
                {
                    sb.AppendLine(FormatEmbeddedDiplomacyMinorHeaderLine(mf));
                    string compactMinor = FormatCompactEmbeddedMinorSummary(mf);
                    if (!string.IsNullOrEmpty(compactMinor))
                        sb.AppendLine(compactMinor);
                    foreach (var ask in mf.CampRequests)
                    {
                        if (!MinorArmyRules.Bound(view,mf.MinorEmpireIndex,ask))continue;
                        var receiver=MinorArmyRules.Visible(view,mf.MinorEmpireIndex,ask.ArmyGuid)!;
                        var options=MinorArmyRules.Choices(view,ask).Count==0 ? $"Unavailable ({ask.FailureFlags})" :
                            $"Give one unbesieged camp. Player-side choices checked against your settlements. Select outpostId from [{string.Join(", ",MinorArmyRules.Choices(view,ask))}]. This transfers ownership.";
                        sb.AppendLine($"  - Camp request `minor_action(op='give_camp', minorId={mf.MinorEmpireIndex}, armyId={ask.ArmyGuid}, outpostId=...)` at ({receiver.Column},{receiver.Row}). {options}");
                    }
                    if (mf.RentableArmies.Count > 0)
                    {
                        sb.AppendLine("  - Mercenary offers (`minor_action(op='rent_army')`; `MercenaryCharter` and a ready army required): " + string.Join("; ", mf.RentableArmies.Select(ra =>
                            $"armyId=`{ra.ArmyGuid}`@({ra.Column},{ra.Row}) [Str={DiplomacyNumbers.Amount(ra.CombatStrengthExact,ra.CombatStrength)}, Units={ra.UnitCount}, Cost={ra.RentCostExact?.ToString() ?? ra.RentCost?.ToString("R") ?? "unknown"} Money, {FormatRentableMercenaryArmyStatus(view, mf, ra)}]")));
                    }
                }
            }
        }

        var hostileMinorBattleIds = view.Military.ActiveBattles
            .SelectMany(b => new[] { b.AttackerEmpireIndex, b.DefenderEmpireIndex })
            .Where(idx => idx != view.Meta.EmpireIndex && OfficialEnglishLocalization.IsIndependentMinorEmpireIndex(view, idx))
            .Distinct()
            .ToList();
        if (hostileMinorBattleIds.Count > 0)
        {
            sb.AppendLine("### Independent Peoples Engaged in Active Combat (Not Major Empires)");
            foreach (int mId in hostileMinorBattleIds)
            {
                sb.AppendLine($"- **{OfficialEnglishLocalization.FormatEmpireActorLabel(view, mId)}**: See the current battle report and the independent people panel for available actions.");
            }
        }

        var visibleThirdPartySieges = view.Military?.ActiveSieges?
            .Where(s => s != null && !IsBridgeV063ZombieSiege(s, view) && string.Equals(s.ViewerRole, BattleActionPolicy.ViewerRoleThirdPartyVisible, StringComparison.Ordinal))
            .ToList();
        if (visibleThirdPartySieges != null && visibleThirdPartySieges.Count > 0)
        {
            sb.AppendLine("### Observable Sieges on Visible Tiles (third-party public summary)");
            foreach (var siege in visibleThirdPartySieges)
                sb.AppendLine(FormatSiegeLine(siege, view));
            sb.AppendLine("- *Foreign sieges are public pin info only while the tile is visible; participant action availability / failure flags are never shown to a third party.*");
        }
        string endGameBlock = FormatEndGameStatusLine(view);
        if (!string.IsNullOrEmpty(endGameBlock))
            sb.AppendLine(endGameBlock);
        sb.AppendLine("- "+DiplomaticTargets.Hint(view));
        return sb.ToString().TrimEnd();
    }

    public static string RenderMilitaryPanelForPolicy(EmpireCompleteHumanView view, string? targetId, PromptBudgetPolicy? policy) =>
        RenderMilitaryPanel(view, targetId, policy?.IsHighCapacity == true);

    private static string RenderMilitaryPanel(EmpireCompleteHumanView view, string? targetId = null, bool highCapacity = false, bool replyOnly = false)
    {
        if (string.Equals(targetId?.Trim(),"reports",StringComparison.OrdinalIgnoreCase))
            return PlayerMissionReports.Panel(view);
        if (IsMilitaryNativePreviewsSelector(targetId))
            return FormatMilitaryNativeBreakdownsOverview(view);
        var mil = view.Military;
        if (string.Equals(targetId?.Trim(), "air", StringComparison.OrdinalIgnoreCase)) {
            string airText = RenderAirOperations(view, null);
            if (highCapacity && RenderAirSiteSummaryAndProductionForPolicy(view, (PromptBudgetPolicy?)null) is { Length: > 0 } legacyAir &&
                RenderAirSiteSummaryAndProductionForPolicy(view, PromptBudgetPolicy.HighCapacity1M70) is { Length: > 0 } hiAir &&
                airText.IndexOf(legacyAir, StringComparison.Ordinal) is int idx && idx >= 0)
                airText = airText.Substring(0, idx) + hiAir + airText.Substring(idx + legacyAir.Length);
            return AppendAirOperationsSquadronTelemetry(airText, view, null);
        }
        if (targetId?.Trim().StartsWith("squadron:",StringComparison.OrdinalIgnoreCase) == true) { string sqToken = targetId.Trim()["squadron:".Length..]; return AppendAirOperationsSquadronTelemetry(RenderAirOperations(view, sqToken), view, sqToken); }
        if (string.Equals(targetId?.Trim(), "operations", StringComparison.OrdinalIgnoreCase))
            return RenderFieldOperations(view, replyOnly);
        if (IsRansackOrInfiltrationSummarySelector(targetId))
            return FormatRansacksAndInfiltrationsPanel(view);
        if (targetId?.Trim().StartsWith("battle:", StringComparison.OrdinalIgnoreCase) == true)
            return RenderBattleTurnPanel(view, targetId.Trim()["battle:".Length..], highCapacity ? PromptBudgetPolicy.HighCapacity1M70 : null, replyOnly);
        static string FormationName(string? name) => string.IsNullOrWhiteSpace(name) ? "" :
            " Name=" + MapIdentity.Name(name);
        if (targetId?.Trim().StartsWith("unit:", StringComparison.OrdinalIgnoreCase) == true)
            return RenderOwnUnitDetail(view, targetId.Trim()["unit:".Length..]);
        ArmyCompleteState? focus = null;
        if (!string.IsNullOrWhiteSpace(targetId))
        {
            if (ulong.TryParse(targetId.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out ulong requested) && requested > 0 && view.Meta.EmpireIndex >= 0)
            {
                focus = mil.OwnArmies.FirstOrDefault(a => a.ArmyGuid == requested && a.OwnerEmpireIndex == view.Meta.EmpireIndex);
                if (focus == null && TryRenderOwnVirtualBattleArmyInspection(view, requested) is string virtualCard)
                    return virtualCard;
                if (focus==null && VisibleContact(view,requested) is string sighting)return sighting;
            }
            if (focus == null)
                return "No matching own army. Use an armyId from `view_panel(tab=\"military\")`.";
        }
        var sb = new StringBuilder(4096);
        bool foreignCountUnknown = mil.VisibleForeignArmies.Count == 0 && (mil.VisibleForeignArmiesTotalCount < 0 || mil.VisibleForeignArmyCount < 0);
        string foreignHeaderTag = focus == null && foreignCountUnknown ? ", VisibleForeign=`unknown`" : string.Empty;
        sb.AppendLine($"## Military Forces & Active Battles (TotalStrength=`{ViewerUnitFacts.Number(mil.TotalCombatStrength)}`, MaxArmySize=`{ViewerUnitFacts.Number(mil.ArmyMaximumSize)}`{foreignHeaderTag}){OwnStrengthNote(view)}");
        if (focus==null)sb.AppendLine(MilitaryRosterReading(view,replyOnly));
        string control=BattleControlSummary(view,replyOnly);
        if (control.Length>0)sb.AppendLine(control);
        if(focus==null && (replyOnly ? FurtherRouteRead(view) : ArmyReadinessOptions.FurtherControl(view)) is {} further)sb.AppendLine("- "+further);
        string queueLocks=QueueBattleLocks(view,focus?.TileIndex);
        if (queueLocks.Length>0)sb.AppendLine(queueLocks);
        int worldW = Math.Max(1, view.Meta.WorldWidth);
        if (focus == null)
        {
            var coastal = CountCoastalOrWaterArmies(mil.OwnArmies, view.Map?.ExploredHexTiles);
            string embarkedDomainNote = coastal.EmbarkedCount > 0 ? " (native domain totals; embarked land stacks are folded into Ground)" : string.Empty;
            sb.AppendLine($"- Own combat strength by domain: Ground={ViewerUnitFacts.Number(mil.GroundCombatStrength)}, " +
                $"Naval={ViewerUnitFacts.Number(mil.NavalCombatStrength)}, Air={ViewerUnitFacts.Number(mil.AerialCombatStrength)}" + embarkedDomainNote +
                (string.IsNullOrWhiteSpace(mil.OwnBestNavalTransportDefinitionName) ? "" : $", BestNavalTransport={OfficialEnglishLocalization.FormatDefinitionLabel(null, mil.OwnBestNavalTransportDefinitionName)}"));
            if (coastal.Total > 0)
                sb.AppendLine($"- Embarkation summary: embarked={coastal.EmbarkedCount}, naval={coastal.NavalVesselCount}, coastalLand={coastal.CoastalLandCount}; BestNavalTransport={(string.IsNullOrWhiteSpace(mil.OwnBestNavalTransportDefinitionName) ? "Unknown" : OfficialEnglishLocalization.FormatDefinitionLabel(null, mil.OwnBestNavalTransportDefinitionName))}");
        }
        if (focus == null && (mil.OwnArmies.Any(a => a.Units.Any(HasSpecialOperation) || FieldOperationRules.HasAgent(a)) ||
            mil.ActiveInfiltrations.Count != 0 || mil.ActiveTradeThefts.Count != 0))
            sb.AppendLine("Open military targetId=\"operations\" for own specialist abilities and ongoing jobs.");
        if (focus == null)
            foreach (var row in ParticipantAftermath.Recent(view).OrderByDescending(a=>a.FirstSeen))
                sb.AppendLine("- "+row.Summary+RetainedBattleResults.FormatSiegeCitySeparation(view, row.Siege, row.Id));
        if (focus==null)RetainedBattleResults.Append(sb,view,false);
        bool compactOverview = focus == null && mil.OwnArmies.Count >= 6;
        bool supportsLiveCare = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 17);
        if (focus == null) {
            AppendActiveBattlesSection(sb, view, compactOverview, highCapacity, replyOnly);
            string siegesSection = FormatActiveSiegesSection(view);
            if (!string.IsNullOrEmpty(siegesSection)) sb.AppendLine(siegesSection);
            if (mil.OwnArmies.Count > 0) {
                sb.AppendLine($"### Own Armies ({mil.OwnArmies.Count})");
                if (compactOverview) {
                    sb.AppendLine("*Inspect per-unit IDs/stats/upgrades via `military/<armyId>` (`view_panel(tab=\"military\", targetId=\"<armyId>\")`, or `targetId=\"unit:<unitId>\"`).*");
                    sb.AppendLine("(Compact rows omit only confirmed inactive route and auto-explore flags and confirmed Awake. Missing readings are marked unknown.)");
                } else sb.AppendLine("Use `view_panel(tab=\"military\", targetId=\"<armyId>\")` for its roster, or `targetId=\"unit:<unitId>\"` for one unit's XP, next level, movement and upgrades.");
            }
        }
        foreach (var a in mil.OwnArmies)
        {
            if (focus != null && a != focus) continue;
            if (a.OwnCondition?.OwnRosterVerified==false)
                sb.AppendLine($"- Army {a.ArmyGuid} roster changed. Refresh before issuing unit orders. Care quotes are unavailable.");
            float? mp = EnginePanelInspector.RemainingMovement(a);
            string goToStr=ArmyReadinessOptions.Destination(a,view.Meta.WorldWidth,view.Meta.WorldHeight);
            string unitsSection = compactOverview
                ? FormatUnitCompositionCompact(a.Units, includePatrol: false)
                : $"Units: [{FormatArmyUnitRoster(a, compact: true, live: supportsLiveCare, viewerEmpireIndex: view.Meta.EmpireIndex)}]";
            string seaRisk = PanelSeaRiskTag(a, view, replyOnly);
            string embarkedTag = FormatArmyEmbarkedTag(a);
            string healTag = compactOverview && supportsLiveCare
                ? FormatCompactOverviewCareTag(a, view, upgrade: false)
                : FormatArmyHealStatusTag(a, view, highCapacity);
            // Use current upgrade eligibility, flags and cost when the bridge supplies them.
            string upgradeTag = compactOverview
                ? FormatCompactOverviewUpgradeTag(a, view, supportsLiveCare)
                : (supportsLiveCare
                    ? FormatOwnArmyCareRowsWithReason(a, view, true)
                    : FormatArmyUpgradeStatusTag(a));
            string idleCareTag = supportsLiveCare && healTag.Length == 0 && upgradeTag.Length == 0 &&
                FormatOwnArmyIdleCareStatus(a, view) is { Length: > 0 } idleCare
                ? $", {idleCare}"
                : string.Empty;
            // v0.6.5 follow-up (P1-6 / SRC-011): mercenary contract duration mirrored from the own ArmyInfo row.
            string mercenaryTag = V065FollowupRenderFacts.FormatArmyMercenaryTag(a);
            string goToTurn = ArmyPathTime(view,a)+PositiveRouteCheck(view,a,mp)+(compactOverview ? ListedRouteNote(view,a) : "");
            var ownRansack = mil.ActiveRansacks.FirstOrDefault(rk =>
                ActionAvailabilityEvaluator.IsAllocatedRansack(rk) && rk.ArmyGuid == a.ArmyGuid);
            string actionTag = string.Empty;
            if (ownRansack != null)
            {
                string rDist = !string.IsNullOrWhiteSpace(ownRansack.DistrictDefinitionName)
                    ? OfficialEnglishLocalization.FormatDefinitionLabel(null, ownRansack.DistrictDefinitionName)
                    : ownRansack.TargetType;
                actionTag = $", Action=`Ransacking {rDist} @ ({ownRansack.Column},{ownRansack.Row}) [{FormatTurnTimerLeft(ownRansack.RemainingTurns, ownRansack.InitialDuration)}]`";
            }
            else if (IsArmyBusyWithActiveOvertimeAction(a, view))
            {
                actionTag = ArmyActionTime.Display(view,a) is string remaining
                    ? $", Action=`{a.State} ({remaining})`"
                    : $", Action=`{a.State}`";
            }
            string tribeFoodTag = a.IsNomadic && a.NomadicGrowthStock >= 0f && a.NomadicGrowthLimit > 0f
                ? $", TribeFood=`{a.NomadicGrowthStock:0.#}/{a.NomadicGrowthLimit:0.#}`"
                : string.Empty;
            string reinforceRoleTag = a.ViewerBattleSlot >= 0 &&
                string.Equals(a.OwnCondition?.BattleRole?.Trim(), "Reinforcement", StringComparison.OrdinalIgnoreCase)
                ? $", BattleRole={FormatArmyBattleRoleDisplay(view, a, a.OwnCondition!.BattleRole!)}"
                : string.Empty;
            if (compactOverview)
            {
                string compactRange = a.AttackRange is float ar && float.IsFinite(ar) && ar > 0f ? $", Range={ViewerUnitFacts.Number(ar)}" : string.Empty;
                string compactLock = FormatOwnArmyLockSummary(view, a).Replace("`", string.Empty);
                string compactFlags = FormatCompactOwnArmyFlags(a, goToStr, goToTurn);
                sb.AppendLine($"- `armyId={a.ArmyGuid}` @ ({a.Column},{a.Row}) {FormatExploredTerritoryTag(view, a.TerritoryIndex)}{FormationName(a.Name)} | MP={FormatCompactArmyMpDisplay(mp, a.MovementSpeed)}, Str={ViewerUnitFacts.Measure(a.CombatStrengthExact,a.CombatStrength)}{compactRange}{embarkedTag}{tribeFoodTag}, Upkeep={ViewerUnitFacts.Measure(a.UpkeepExact,a.Upkeep)}/t, CanWater={a.CanMoveOnWater}{seaRisk}{compactFlags}, {compactLock}{reinforceRoleTag}{actionTag}{healTag}{upgradeTag}{idleCareTag}{mercenaryTag} | {unitsSection}");
            }
            else
            {
                sb.AppendLine($"- **Own Army `armyId={a.ArmyGuid}`** @ ({a.Column},{a.Row}) {FormatExploredTerritoryTag(view, a.TerritoryIndex)}{FormationName(a.Name)} | MP={FormatArmyMpDisplay(mp, a.MovementSpeed)}, Str=`{ViewerUnitFacts.Measure(a.CombatStrengthExact,a.CombatStrength)}`{FormatArmyAttackRangeTag(a)}{embarkedTag}{tribeFoodTag}, Upkeep=`{ViewerUnitFacts.Measure(a.UpkeepExact,a.Upkeep)}/t`, CanWater=`{a.CanMoveOnWater}`{seaRisk}, AutoExplore=`{a.IsAutoExplore?.ToString() ?? "Unknown"}`, MultiTurnGoTo=`{goToStr}`{goToTurn}{ArmyReadinessOptions.Visible(a)}, {FormatOwnArmyLockSummary(view, a)}{reinforceRoleTag}{actionTag}{healTag}{upgradeTag}{idleCareTag}{mercenaryTag} | {unitsSection}");
            }
            if (focus != null)
            {
                if(OwnSeaReadout.Describe(view,focus) is {Length:>0} sea)sb.AppendLine("- "+sea);
                AppendOwnArmyDetail(sb, focus, view);
                return sb.ToString().TrimEnd();
            }
        }
        var airportTiles = mil.AirportTileIndices;
        if (mil.OwnSquadrons.Count > 0 || mil.VisibleForeignSquadrons.Count > 0 || (airportTiles != null && airportTiles.Count > 0) || mil.MissileSiloTileIndices.Count > 0 ||
            view.Settlements.Any(city=>city.AvailableConstructions.Any(x=>AirBuild(x.DefinitionName))))
        {
            string patrolSummaryPart = mil.OwnSquadrons.Count > 0 ? $", OwnSquadrons=`{mil.OwnSquadrons.Count}`, {FormatAirUnitBreakdown(mil.OwnSquadrons, withBackticks: true)}, TotalPatrollingAirframes=`{mil.OwnSquadrons.Sum(CountPatrollingUnits)}`" : string.Empty;
            sb.AppendLine($"### Air Force Squadrons & Strategic Infrastructure (`air_command` | {FormatAirInfrastructureCounts(view)}, MissileSilos=`{mil.MissileSiloTileIndices.Count}`, TrainStations=`{mil.TrainStationTileIndices.Count}`{patrolSummaryPart})");
            sb.AppendLine("Open military targetId=\"air\" or \"squadron:<squadronId>\" for unit IDs, per-unit status and orders.");
            if (compactOverview && airportTiles != null && airportTiles.Count > 0 && mil.MissileSiloTileIndices.Count > 0)
            {
                sb.AppendLine("- **Airfields/Airports**: " + string.Join(", ", airportTiles.Select(ti => $"({ti % worldW},{ti / worldW})")) +
                              " | **Missile Silos**: " + string.Join(", ", mil.MissileSiloTileIndices.Select(ti => $"({ti % worldW},{ti / worldW})")));
            }
            else
            {
                if (airportTiles != null && airportTiles.Count > 0)
                    sb.AppendLine("- **Airfields/Airports**: " + string.Join(", ", airportTiles.Select(ti => $"({ti % worldW},{ti / worldW})")));
                if (mil.MissileSiloTileIndices.Count > 0)
                    sb.AppendLine("- **Missile Silos**: " + string.Join(", ", mil.MissileSiloTileIndices.Select(ti => $"({ti % worldW},{ti / worldW})")));
            }
            foreach (var sq in mil.OwnSquadrons)
            {
                if (compactOverview)
                {
                    string sqUnitsSection = FormatUnitCompositionCompact(sq.Units, includePatrol: true, fallbackCount: sq.UnitCount);
                    string sqTelemetry = FormatOwnSquadronTelemetryDetail(sq, compact: true);
                    string sqTelePart = sqTelemetry.Length > 0 ? $" | {sqTelemetry}" : string.Empty;
                    sb.AppendLine($"- `squadronId={sq.SquadronGuid}` @ ({sq.Column},{sq.Row}) {FormatExploredTerritoryTag(view, sq.TerritoryIndex)}{FormationName(sq.Name)} | State={FormatSquadronStateWithPatrol(sq)}, Str={ViewerUnitFacts.Measure(sq.CombatStrengthExact,sq.CombatStrength)}, Range={ViewerUnitFacts.Number(sq.AttackRange)}, Move={ViewerUnitFacts.Measure(sq.MovementRatioExact*100m,sq.MovementRatio*100f)}%, {sqUnitsSection}{sqTelePart}");
                }
                else
                {
                    string sqUnitsSection = $"Units: [{string.Join(", ", sq.Units.Select(u => $"`{u.UnitGuid}`:{OfficialEnglishLocalization.FormatDefinitionLabel(u.LocalizedName, u.DefinitionName)}(Str={ViewerUnitFacts.Measure(u.CombatStrengthExact,u.CombatStrength)},HP={ViewerUnitFacts.Number(u.HealthRatio * 100f)}%,Range={ViewerUnitFacts.Number(u.AttackRange)},Patrol={u.IsPatrolling})"))}]";
                    sb.AppendLine($"- **Own Squadron `squadronId={sq.SquadronGuid}`** @ ({sq.Column},{sq.Row}) {FormatExploredTerritoryTag(view, sq.TerritoryIndex)}{FormationName(sq.Name)} | State=`{FormatSquadronStateWithPatrol(sq)}`, Str=`{ViewerUnitFacts.Measure(sq.CombatStrengthExact,sq.CombatStrength)}`, Range=`{ViewerUnitFacts.Number(sq.AttackRange)}`, Move=`{ViewerUnitFacts.Measure(sq.MovementRatioExact*100m,sq.MovementRatio*100f)}%`, {sqUnitsSection}");
                    AppendOwnSquadronTelemetryLines(sb, sq);
                }
            }
            foreach (var fsq in mil.VisibleForeignSquadrons)
                sb.AppendLine($"- **Visible Foreign Squadron `squadronId={fsq.SquadronGuid}`** (Owner=E{fsq.OwnerEmpireIndex}) @ ({fsq.Column},{fsq.Row}){FormationName(fsq.Name)} | Str=`{ViewerUnitFacts.Measure(fsq.CombatStrengthExact,fsq.CombatStrength)}`, Units=`{fsq.UnitCount}`");
        }
        if (PlayerMissionReports.Visible(view).Any() || mil.ReportAcknowledgements.Any(a=>FieldOperationRules.CurrentAck(view,a)))
            sb.AppendLine(PlayerMissionReports.Panel(view));
        foreach (var s in mil.VisibleStrikeSites.Where(s => StrikePreviewRules.ObservedSite(view, s.TileIndex) == s))
            sb.AppendLine(FormatVisibleStrikeSiteLine(view, s, worldW));
        var activeNukes = mil.ActiveNuclearStrikes.Where(ActionAvailabilityEvaluator.IsAllocatedNuclearStrike).ToList();
        if (activeNukes.Count > 0)sb.AppendLine(NuclearHeading(view,activeNukes));
        foreach (var ns in activeNukes)
            sb.AppendLine(ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) ? NuclearStatusLine(view,ns,false) :
                $"- **NUCLEAR STRIKE** by E{ns.InstigatorEmpireIndex} -> Target E{ns.TargetEmpireIndex} @ ({ns.TargetColumn},{ns.TargetRow}) Radius=`{ns.Radius}` (Launched T{ns.TurnLaunched}, Detonates T{ns.TurnToTrigger}){FormatNuclearStrikeMetadataSuffix(ns, view.Meta.EmpireIndex)}");
        AppendRansackResults(sb,view);
        var activeRansacks = mil.ActiveRansacks.Where(ActionAvailabilityEvaluator.IsAllocatedRansack).ToList();
        if (activeRansacks.Count > 0) { sb.AppendLine("### Active Ransacks"); foreach (var rk in activeRansacks) sb.AppendLine(FormatActiveRansackLine(view, rk)); }
        var activeInfs = mil.ActiveInfiltrations.Where(ActionAvailabilityEvaluator.IsAllocatedInfiltration).ToList();
        if (activeInfs.Count > 0) { sb.AppendLine("### Active Own Agent Infiltrations (`agent_action`)"); foreach (var inf in activeInfs) sb.AppendLine($"- Army `{inf.ArmyGuid}` executing `{inf.InfiltrationType}` vs {EnginePanelInspector.InfiltrationTarget(inf)} @ ({inf.Column},{inf.Row}) — SetupLeft={FormatTurnTimerSuffix(inf.InfiltrationTurnsRemaining)}, EffectLeft={FormatTurnTimerSuffix(inf.EffectTurnsRemaining)}{FormatInfiltrationGainsInline(inf)}"); }
        var activeThefts = mil.ActiveTradeThefts.Where(ActionAvailabilityEvaluator.IsAllocatedTradeTheft).ToList();
        if (activeThefts.Count > 0) { sb.AppendLine("### Active Trade Route Thefts"); foreach (var st in activeThefts) { string setupOrPhase = st.IsStealing == true && st.SetupRemainingTurns == 0 ? "Phase=`Stealing (setup complete)`" : $"SetupLeft={FormatTurnTimerSuffix(st.SetupRemainingTurns)}"; sb.AppendLine($"- {(st.ArmyGuid is ulong ag && ag != 0UL ? $"Army `{ag}` " : string.Empty)}Stealer=E{st.StealerEmpireIndex} @ ({st.Column},{st.Row}) [tile {st.TileIndex}] — Stealing=`{st.IsStealing}`, {setupOrPhase}"); } }
        if (mil.VisibleForeignArmies.Count > 0)
        {
            sb.AppendLine(compactOverview
                ? $"### Visible Foreign / Minor Armies ({mil.VisibleForeignArmies.Count})"
                : "### Visible Foreign / Minor Armies");
            foreach (var fa in mil.VisibleForeignArmies)
            {
                if (compactOverview)
                {
                    string domainTag = string.IsNullOrWhiteSpace(fa.Domain) ? string.Empty : $", Domain={fa.Domain.Trim()}";
                    string rangeTag = fa.AttackRange is float fr && float.IsFinite(fr) && fr > 0f ? $", Range={ViewerUnitFacts.Number(fr)}" : string.Empty;
                    string preflightTag = FormatCompactForeignPreflightTag(fa);
                    string atkPart = preflightTag.Length > 0 ? $", {preflightTag}" : string.Empty;
                    sb.AppendLine($"- `targetId={fa.ArmyGuid}` ({OfficialEnglishLocalization.FormatEmpireActorLabel(view, fa.OwnerEmpireIndex)}) @ ({fa.Column},{fa.Row}) {FormatExploredTerritoryTag(view, fa.TerritoryIndex)}{FormationName(fa.Name)} | Str={ViewerUnitFacts.Measure(fa.CombatStrengthExact,fa.CombatStrength)}{rangeTag}, HP={ViewerUnitFacts.Number(fa.HealthRatio * 100f)}%, Units={fa.Units.Count}{domainTag}{ForeignBattleLink(view,fa)}{atkPart}");
                }
                else
                {
                    // Mirror the briefing's domain and attack preview state for foreign armies.
                    string domainTag = string.IsNullOrWhiteSpace(fa.Domain) ? string.Empty : $", Domain=`{fa.Domain.Trim()}`";
                    string preflightTag = V065RenderFacts.FormatAttackPreflightTag(fa);
                    string atkPart = preflightTag.Length > 0 ? $", {preflightTag}" : string.Empty;
                    sb.AppendLine($"- **`targetId={fa.ArmyGuid}`** (Owner={OfficialEnglishLocalization.FormatEmpireActorLabel(view, fa.OwnerEmpireIndex)}) @ ({fa.Column},{fa.Row}) {FormatExploredTerritoryTag(view, fa.TerritoryIndex)}{FormationName(fa.Name)} | Str=`{ViewerUnitFacts.Measure(fa.CombatStrengthExact,fa.CombatStrength)}`{FormatArmyAttackRangeTag(fa)}, HP=`{ViewerUnitFacts.Number(fa.HealthRatio * 100f)}%`, Units=`{fa.Units.Count}`{domainTag}{ForeignBattleLink(view,fa)}{atkPart}");
                }
            }
        }
        else if (foreignCountUnknown) { sb.AppendLine("### Visible Foreign / Minor Armies (unknown)"); sb.AppendLine("- Visible foreign army count is unknown in this snapshot (not confirmed as 0)."); }
        // Batch 2 (P0-B): battle_preview entry hint (read-only; only the tool name is referenced).
        if (mil.OwnArmies.Count > 0 && (mil.VisibleForeignArmies.Count > 0 || mil.ActiveBattles.Count > 0))
        {
            sb.AppendLine(compactOverview
                ? "- `battle_preview(armyId, targetArmyId | targetCityId | targetX+targetY)` is read-only. Adj covers all own armies. Check this pair for adjacency. maxTurns requests a path check."
                : "- **Pre-Combat Preview**: `battle_preview(armyId, targetArmyId | targetCityId | targetX+targetY)` reads visible battle groups before `attack`. AdjacentOwnArmy covers all own armies. Check this pair for adjacency before a direct preview. maxTurns requests a separate path check. No order or exact instant forecast.");
        }
        string lateWarLine = LateTelemetryInlineSummaries.FormatMilitaryLateWarSummary(view);
        foreach (var battle in mil.ActiveBattles)
            if (battle!=null && CombatPreviewChecks.InstantMode(view,battle.BattleGuid)!=null)
                sb.AppendLine($"- Current instant preview: `battle:{battle.BattleGuid}:instant`.");
        if (lateWarLine.Length > 0) sb.AppendLine(lateWarLine);
        sb.AppendLine(FormatMilitaryNativePreviewsOverviewLine());
        if (focus == null && CurrentRouteGuide(view) is {Length: > 0} notice) sb.AppendLine(notice);
        return sb.ToString().TrimEnd();
    }

    public static string FormatAgreementActionEffectHint(string? action, string? activeAgreements)
    {
        if (string.IsNullOrWhiteSpace(action)) return string.Empty;
        string agr = activeAgreements ?? string.Empty;
        if (action.Equals("ProposeEconomicalAgreement", StringComparison.OrdinalIgnoreCase))
        {
            if (agr.Contains("ForbidNewTrade", StringComparison.OrdinalIgnoreCase))
                return ", Next=`LuxuryTrade` (enables Luxury `trade_buy`; 0 upkeep, permanent until broken)";
            if (agr.Contains("LuxuryTrade", StringComparison.OrdinalIgnoreCase))
                return ", Next=`AllResourceTrade` (enables Luxury+Strategic `trade_buy` — Peace max tier; 0 upkeep, permanent)";
            if (agr.Contains("CheapTrade", StringComparison.OrdinalIgnoreCase))
                return ", Next=`FreeTrade` (Alliance max economic tier; 0 upkeep, permanent)";
            if (agr.Contains("AllResourceTrade", StringComparison.OrdinalIgnoreCase))
                return ", Next=`CheapTrade` (requires Alliance; reduced trade license costs; 0 upkeep, permanent)";
            return ", Upgrades Economical trade tier (0 upkeep, permanent)";
        }
        if (action.Equals("ProposeCulturalAgreement", StringComparison.OrdinalIgnoreCase))
        {
            if (agr.Contains("ClosedBorder", StringComparison.OrdinalIgnoreCase))
                return ", Next=`OpenBorder` (armies pass territories outside City walls & beliefs spread freely — Peace max tier; 0 upkeep, permanent)";
            if (agr.Contains("EnterCity", StringComparison.OrdinalIgnoreCase))
                return ", Next=`CulturalAgreement` (Alliance max cultural tier — positive cultural synergies; 0 upkeep, permanent)";
            if (agr.Contains("OpenBorder", StringComparison.OrdinalIgnoreCase))
                return ", Next=`EnterCity` (requires Alliance; 0 upkeep, permanent)";
            return ", Upgrades Cultural/Border tier (0 upkeep, permanent)";
        }
        if (action.Equals("ProposeMilitaryAgreement", StringComparison.OrdinalIgnoreCase))
        {
            if (agr.Contains("Skirmish", StringComparison.OrdinalIgnoreCase))
                return ", Next=`NonAggression` (forbids peacetime skirmishes & outpost raids — Peace max tier; 0 upkeep, permanent)";
            if (agr.Contains("JoinBattle", StringComparison.OrdinalIgnoreCase))
                return ", Next=`AllowHealingAndUpgrade` (Alliance tier — heal & upgrade units in ally territory; 0 upkeep, permanent)";
            if (agr.Contains("AllowHealingAndUpgrade", StringComparison.OrdinalIgnoreCase))
                return ", Next=`ShareStealthOperation` (Alliance max military tier — shared stealth intel; 0 upkeep, permanent)";
            return ", Upgrades Military treaty tier (0 upkeep, permanent)";
        }
        if (action.Equals("ProposeInformationAgreement", StringComparison.OrdinalIgnoreCase))
        {
            if (agr.Contains("ShareCapitalPosition", StringComparison.OrdinalIgnoreCase))
                return ", Next=`ShareMaps` (both empires share geographical map knowledge — Peace max tier; 0 upkeep, permanent)";
            if (agr.Contains("ShareVision", StringComparison.OrdinalIgnoreCase))
                return ", Next=`ScientificAgreement` (Alliance max information tier — scientific collaboration; 0 upkeep, permanent)";
            if (agr.Contains("ShareMaps", StringComparison.OrdinalIgnoreCase))
                return ", Next=`ShareVision` (requires Alliance; 0 upkeep, permanent)";
            return ", Upgrades Information sharing tier (0 upkeep, permanent)";
        }
        if (action.Equals("ProposeEndWarTreaty", StringComparison.OrdinalIgnoreCase))
            return ", WHITE PEACE ONLY (ends War -> Peace, liberates occupied cities, 0 territories ceded / 0 reparations; use `surrender_terms` when War Support reaches 0 for territorial/reparation demands)";
        return string.Empty;
    }

    public static bool IsArmyOnDeepWater(ArmyCompleteState a, EmpireCompleteHumanView? view)
    {
        if (!string.IsNullOrWhiteSpace(a.Flags) && a.Flags.Contains("AtHighSea", StringComparison.OrdinalIgnoreCase))
            return true;
        if (view?.Map?.ExploredHexTiles != null && a.TileIndex >= 0)
        {
            var hex = view.Map.ExploredHexTiles.FirstOrDefault(h => h.TileIndex == a.TileIndex);
            if (hex != null && (string.Equals(hex.MovementType, "DeepWater", StringComparison.OrdinalIgnoreCase) || (hex.TerrainType?.Contains("Ocean", StringComparison.OrdinalIgnoreCase) ?? false)))
                return true;
        }
        return false;
    }

    public static string CurrentSeaRisk(ArmyCompleteState a)
    {
        string type=a.Units.Any(u=>u.IsEmbarked) ? "Current transport" : "Current roster";
        string countdown=a.TurnsBeforeDyingInDeepWater is >0 and <int.MaxValue ? $", engine deep-water countdown={a.TurnsBeforeDyingInDeepWater}t remaining" : "";
        string damage=a.LostAtSeaDamageRatio>0 ? $", attrition={a.LostAtSeaDamageRatio*100f:0.##}% max-HP per turn when LostAtSea" : "";
        return $"{type} reports CanLostAtSea={a.CanLostAtSea}{countdown}{damage}";
    }

    public static string FormatArmySeaRiskTag(ArmyCompleteState a, EmpireCompleteHumanView? view) => PanelSeaRiskTag(a,view,false);
    private static string PanelSeaRiskTag(ArmyCompleteState a, EmpireCompleteHumanView? view, bool replyOnly)
    {
        if (a.IsLostAtSea == true)
        {
            string dmgPart = a.LostAtSeaDamageRatio > 0.001f ? $", Attrition=`{a.LostAtSeaDamageRatio * 100f:F0}%`/t" : string.Empty;
            return $", **LOST_AT_SEA** (TurnsBeforeDyingInDeepWater=`{a.TurnsBeforeDyingInDeepWater}`, FatalNextTurn=`{a.IsLostAtSeaFatal}`{dmgPart})";
        }
        if (IsArmyOnDeepWater(a, view) && a.CanLostAtSea)
        {
            string turnsPart = a.TurnsBeforeDyingInDeepWater is >0 and <int.MaxValue ? $" (`DeepWaterTurnsLeft={a.TurnsBeforeDyingInDeepWater}`)" : string.Empty;
            string gotoWarn = a.GoToDestinationTileIndex is not >=0 ? string.Empty : DeepWaterRoute(a,replyOnly);
            string state=a.IsLostAtSea==null && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) ? ", IsLostAtSea=`unknown`":"";
            return $", **ON_DEEP_WATER (`AtHighSea`)**, CanLostAtSea=`True`{state}{turnsPart}{gotoWarn}";
        }
        if (a.CanLostAtSea)
        {
            string afloat=OwnSeaReadout.Afloat(view,a);
            return $"{afloat}, CanLostAtSea=`True` [{CurrentSeaRisk(a)}]";
        }
        return string.Empty;
    }

    public static string FormatArmyEmbarkedTag(ArmyCompleteState a)
    {
        if (a.Units == null || a.Units.Count == 0 || !a.Units.Any(u => u.IsEmbarked)) return string.Empty;
        var landStr = ViewerUnitFacts.LandStrength(a);
        var minLandMp = a.Units.All(u=>u.LandSpeed>=0)?ViewerUnitFacts.Number(a.Units.Min(u=>u.LandSpeed)):"Unknown";
        return $" [EMBARKED Transport: AtSeaStr=`{ViewerUnitFacts.Measure(a.CombatStrengthExact,a.CombatStrength)}`, LandStr=`{landStr}`, SeaMP=`{ViewerUnitFacts.Number(a.MovementSpeed)}`, LandMP=`{minLandMp}`]";
    }

    public static float? RemainingMovement(ArmyCompleteState? army) =>
        army?.Units?.Count>0 && army.Units.All(u=>u.HasMovementReading()) ? army.Units.Min(u=>u.MovementRatio) : null;

    public static string FormatArmyMpDisplay(float? mpRatio, float? speedReading)
    {
        if(mpRatio is not (>=0 and <=1) || speedReading is not float speed || !float.IsFinite(speed) || speed<0)return "Unknown";
        float clamped = mpRatio.Value;
        float mpLeft = clamped * speed;
        return mpLeft > 0f && mpLeft < 0.05f ? FractionalMove(mpLeft,speed,false)
            : FormattableString.Invariant($"`{mpLeft:0.0}/{speed:0.0}` (`{RemainingShare(clamped)}%`)");
    }

    public static string FormatHumanizedHealFailureReason(ArmyCompleteState? army, EmpireCompleteHumanView? view, string? rawReasonOrFlags) =>
        FormatHumanizedHealFailureReason(army, view, rawReasonOrFlags, highCapacity: false);

    public static string FormatHumanizedHealFailureReason(ArmyCompleteState? army, EmpireCompleteHumanView? view, string? rawReasonOrFlags, bool highCapacity)
    {
        if (string.IsNullOrWhiteSpace(rawReasonOrFlags) || army == null) return rawReasonOrFlags ?? string.Empty;
        bool hasUnits = army.Units != null && army.Units.Count > 0;
        bool isDamaged = army.HealthRatio < 1f || (hasUnits && army.Units!.Any(u => u != null && u.HealthRatio < 1f));
        if (!hasUnits || !isDamaged) return rawReasonOrFlags;
        bool mentionsNoUnits = System.Text.RegularExpressions.Regex.IsMatch(rawReasonOrFlags, @"\bNoUnits\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        bool mentionsFullLife = System.Text.RegularExpressions.Regex.IsMatch(rawReasonOrFlags, @"\bFullLifeUnitCantBeHealed\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if ((!mentionsNoUnits && !mentionsFullLife) || rawReasonOrFlags.Contains("heal-eligible", StringComparison.OrdinalIgnoreCase)) return rawReasonOrFlags;
        int selfIdx = view?.Meta?.EmpireIndex ?? army.OwnerEmpireIndex;
        var standingTerr = view?.Map?.ExploredTerritories?.FirstOrDefault(t => t.TerritoryIndex == army.TerritoryIndex);
        bool ownSettlementTerr = view?.Settlements?.Any(s => s.MainTerritoryIndex == army.TerritoryIndex || (s.AttachedTerritoryIndices != null && s.AttachedTerritoryIndices.Contains(army.TerritoryIndex))) == true;
        string dmgSummary = FormatArmyDamagedUnitsSummary(army, highCapacity);
        string dmgTag = dmgSummary.Length > 0 ? $"; DamagedUnits=[{dmgSummary}]" : string.Empty;
        string explanation;
        int? currentEra = view?.EraAndCulture != null && view.EraAndCulture.CurrentEraIndex >= 0
            ? (int?)view.EraAndCulture.CurrentEraIndex
            : null;
        if (mentionsFullLife && currentEra == 0) return $"PrehistoricEra (instant paid Money heal unlocks in Era 1{dmgTag})";
        if (mentionsFullLife && army.IsLocked == true) return $"ArmyLocked (in battle or active overtime action{dmgTag})";
        if (standingTerr != null && MapIdentity.Unclaimed(standingTerr))
        {
            explanation = $"Army stands in unclaimed Terr#{army.TerritoryIndex} — paid instant heal (`OrderHealUnits`) requires own territory (`BeingSettled` Outpost, `Camp`, or `City`) or allied territory with `HealUnit` access; free passive end-of-turn HP regen also requires friendly territory{dmgTag}";
            return mentionsFullLife ? $"PositionNotValid ({explanation})" : $"{rawReasonOrFlags} (0 heal-eligible units here: {explanation})";
        }
        if (standingTerr != null && standingTerr.OwnerEmpireIndex != selfIdx && !IsArmyInOwnOrAlliedHealTerritory(army, view))
        {
            explanation = $"Army stands in foreign Terr#{army.TerritoryIndex} (Owner=E{standingTerr.OwnerEmpireIndex}) — paid instant heal requires own territory or allied territory with `HealUnit` access{dmgTag}";
            return mentionsFullLife ? $"PositionNotValid ({explanation})" : $"{rawReasonOrFlags} (0 heal-eligible units here: {explanation})";
        }
        if (mentionsFullLife && !currentEra.HasValue)
            return $"HealCheckRequired (current era unknown — cannot confirm whether Neolithic/PrehistoricEra restriction applies; verify Era >= 1, unlocked state, friendly territory, Strategic Resource prerequisites, and Treasury >= HealCost{dmgTag})";
        if (mentionsFullLife && IsArmyInOwnOrAlliedHealTerritory(army, view))
        {
            return $"ELIGIBLE in friendly Terr#{army.TerritoryIndex} (call `army_upkeep(op=\"heal\")` — engine checks Treasury Money >= HealCost & unit Strategic Resource prerequisites{dmgTag})";
        }
        if (standingTerr == null && !ownSettlementTerr && army.TerritoryIndex >= 0)
        {
            explanation = $"Terr#{army.TerritoryIndex} — paid instant heal requires own territory or allied territory with `HealUnit` access (plus Era >= 1, unlocked state, Strategic Resources, and Treasury >= HealCost{dmgTag})";
            return mentionsFullLife ? $"HealCheckRequired ({explanation})" : $"{rawReasonOrFlags} (0 heal-eligible units here at {explanation})";
        }
        explanation = $"Army `{army.ArmyGuid}` at Terr#{army.TerritoryIndex} — verify Era >= 1, unlocked state, Strategic Resource prerequisites, and Treasury >= HealCost{dmgTag}";
        return mentionsFullLife ? $"HealCheckRequired ({explanation})" : $"{rawReasonOrFlags} (0 heal-eligible units in {explanation})";
    }

    public static string FormatArmyHealStatusTag(ArmyCompleteState a, EmpireCompleteHumanView view) =>
        FormatArmyHealStatusTag(a, view, highCapacity: false);

    public static string FormatArmyHealStatusTag(ArmyCompleteState a, EmpireCompleteHumanView view, bool highCapacity)
    {
        if (a == null)
            return string.Empty;
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17)) return FormatOwnArmyCareRowsWithReason(a, view, false);
        bool hasDamagedUnit = a.HealthRatio < 1f || (a.Units != null && a.Units.Any(u => u != null && u.HealthRatio < 1f));
        if (!hasDamagedUnit)
            return string.Empty;
        var affordable=a.Units?.Where(u=>u.CanHealNow == true && u.HealCostKnown == true && u.HealthRatio is >0 and <1).ToList();
        if (a.CanHealNow == false && affordable?.Count>0 && a.HealFailureFlags=="InsufficientMoney")
            return $", InstantHeal=`Full selection costs {a.HealCost:0.###} Money. Individually affordable unitId:cost "+
                string.Join(", ",affordable.Select(u=>$"{u.UnitGuid}:{u.HealCost:0.###}"))+"`";
        // Patrol #112 (FB#90) + Patrol #132 (FB#34): Suppress Bridge v0.6.3 bogus NoUnits AND Bridge v0.6.4 bogus
        // FullLifeUnitCantBeHealed (EditableProperty.Value reflection bug) on visibly damaged armies!
        if (IsBridgeBrokenHealDiag(a))
        {
            string dmg = FormatArmyDamagedUnitsSummary(a, highCapacity);
            string dmgPart = dmg.Length > 0 ? $"; DamagedUnits=[{dmg}]" : string.Empty;
            if (view.EraAndCulture.CurrentEraIndex >= 1 && a.IsLocked == false && IsArmyInOwnOrAlliedHealTerritory(a, view))
            {
                return $", InstantHeal=`ELIGIBLE (friendly Terr#{a.TerritoryIndex}{dmgPart}; call army_upkeep(op=\"heal\") — requires Money & unit Strategic resources)`";
            }
            string rawBroken = !string.IsNullOrWhiteSpace(a.HealFailureReason) ? a.HealFailureReason : (a.HealFailureFlags ?? string.Empty);
            return $", InstantHeal=`LOCKED ({FormatHumanizedHealFailureReason(a, view, rawBroken, highCapacity)})`";
        }
        string rawReason = a.HealFailureReason ?? string.Empty;
        string humanizedReason = FormatHumanizedHealFailureReason(a, view, rawReason, highCapacity);
        string rawFlags = a.HealFailureFlags ?? string.Empty;
        string humanizedFlags = FormatHumanizedHealFailureReason(a, view, rawFlags, highCapacity);
        // Append only structured heal flags absent from the existing reason text.
        string healFlags = !string.IsNullOrWhiteSpace(rawFlags)
            && (string.IsNullOrWhiteSpace(rawReason) ||
                rawReason.IndexOf(rawFlags, StringComparison.OrdinalIgnoreCase) < 0)
            ? $", HealFlags=`{humanizedFlags}`"
            : string.Empty;
        if (a.CanHealNow == true)
        {
            string amount = a.HealCostKnown == true || a.HealCost > 0 ? a.HealCost?.ToString("0.###") ?? "Unknown" : "Unknown";
            return $", InstantHeal=`READY (Cost={amount} Money)`{healFlags}";
        }
        if (!string.IsNullOrWhiteSpace(humanizedReason))
            return $", InstantHeal=`LOCKED ({humanizedReason})`{healFlags}";
        if (a.HealCostKnown == true || a.HealCost > 0f)
            return $", InstantHeal=`Cost={a.HealCost:0.###} Money` (Treasury=`{view.Economy.MoneyStock:0.###}`){healFlags}";
        return a.OwnCondition != null && a.OwnerEmpireIndex == view.Meta.EmpireIndex
            ? ", InstantHeal=`Unknown (no verified quote)`" : string.Empty;
    }

    public static string FormatArmyUnitRoster(ArmyCompleteState a, bool compact, bool live = false, int? viewerEmpireIndex = null)
    {
        if (a.Units == null || a.Units.Count == 0)
            return string.Empty;

        bool hasMixedMp = a.Units.Count > 1 && a.Units.Any(u =>
            u.MovementRatio != a.Units[0].MovementRatio || UnitMovementSpeed(a, u) != UnitMovementSpeed(a, a.Units[0]));
        return string.Join(", ", a.Units.Select(u =>
        {
            string uMpNum = FormatUnitMovement(a, u);
            string mpTag = hasMixedMp
                ? (compact
                    ? $",MP={uMpNum}"
                    : $", MP=`{uMpNum}`")
                : string.Empty;
            string embarkUnitTag = u.IsEmbarked && u.LandCombatStrength > 0.1f
                ? (compact
                    ? $"[EMBARKED;LandStr={ViewerUnitFacts.Measure(u.LandCombatStrengthExact,u.LandCombatStrength)},LandMP={ViewerUnitFacts.Number(u.LandSpeed)}/SeaMP={ViewerUnitFacts.Number(u.NavalSpeed)}]"
                    : $" [EMBARKED Transport; LandStr=`{ViewerUnitFacts.Measure(u.LandCombatStrengthExact,u.LandCombatStrength)}`, LandMP=`{ViewerUnitFacts.Number(u.LandSpeed)}`, SeaMP=`{ViewerUnitFacts.Number(u.NavalSpeed)}`]")
                : string.Empty;
            bool allowPopCost = !viewerEmpireIndex.HasValue || (viewerEmpireIndex.Value >= 0 && a.OwnerEmpireIndex == viewerEmpireIndex.Value);
            string popCostCompact = allowPopCost && u.PopCost is int pc && pc >= 0 ? $",PopCost={pc.ToString(System.Globalization.CultureInfo.InvariantCulture)}" : string.Empty;
            string popCostFull = allowPopCost && u.PopCost is int pf && pf >= 0 ? $", PopCost=`{pf.ToString(System.Globalization.CultureInfo.InvariantCulture)}`" : string.Empty;
            if (compact)
            {
                string blockedTag = FormatUnitUpgradeBlockedTag(u, compact: true);
                return $"`{u.UnitGuid}`:{OfficialEnglishLocalization.FormatDefinitionLabel(u.LocalizedName, u.DefinitionName)}(Str={ViewerUnitFacts.Measure(u.CombatStrengthExact,u.CombatStrength)}{embarkUnitTag},HP={ViewerUnitFacts.Number(u.HealthRatio * 100f)}%,Vet={ViewerUnitFacts.Number(u.VeterancyLevel)}{mpTag}{popCostCompact}{(live ? "" : u.CanUpgradeNow == true ? $",CanUpgrade->{u.UpgradeDefinitionName}[${ViewerUnitFacts.Measure(u.UpgradeCostExact,u.UpgradeCost)}]" : blockedTag)})";
            }
            return $"unit=`{u.UnitGuid}` {OfficialEnglishLocalization.FormatDefinitionLabel(u.LocalizedName, u.DefinitionName)} (Str=`{ViewerUnitFacts.Measure(u.CombatStrengthExact,u.CombatStrength)}`{embarkUnitTag}, HP=`{ViewerUnitFacts.Number(u.HealthRatio * 100f)}%`, Vet=`{ViewerUnitFacts.Number(u.VeterancyLevel)}`{mpTag}{popCostFull}{(live ? "" : u.CanUpgradeNow == true ? $", **UPGRADEABLE->`{u.UpgradeDefinitionName}` [`{ViewerUnitFacts.Measure(u.UpgradeCostExact,u.UpgradeCost)}` Money]**" : FormatUnitUpgradeBlockedTag(u, compact: false))})";
        }));
    }

    private static string FormatIdleGiftAssets(List<GiftEntityOptionDto> assets)
    {
        static string Bucket(int ok, int tot, string sg, string pl) => (ok == tot ? $"{tot} " : $"{ok}/{tot} ") + (tot == 1 ? sg : pl);
        int cTot = 0, cOk = 0, aTot = 0, aOk = 0, oTot = 0, oOk = 0;
        foreach (var a in assets)
        {
            bool ok = string.Equals(a.FailureFlags, "None", StringComparison.OrdinalIgnoreCase);
            if (a.GiftType is "City" or "Camp" or "Settlement") { cTot++; if (ok) cOk++; }
            else if (string.Equals(a.GiftType, "Army", StringComparison.OrdinalIgnoreCase)) { aTot++; if (ok) aOk++; }
            else { oTot++; if (ok) oOk++; }
        }
        var parts = new List<string>(3);
        if (cTot > 0) parts.Add(Bucket(cOk, cTot, "city", "cities"));
        if (aTot > 0) parts.Add(Bucket(aOk, aTot, "army", "armies"));
        if (oTot > 0) parts.Add(Bucket(oOk, oTot, "other asset", "other assets"));
        return string.Join(", ", parts);
    }

    private static string FormatUnitCompositionCompact(List<UnitCompleteState>? units, bool includePatrol, int? fallbackCount = null)
    {
        if (units == null) return fallbackCount is int fcn && fcn > 0 ? $"Units={fcn}" : "Units=?";
        int total = units.Count;
        if (total == 0) return fallbackCount is int fc && fc > 0 ? $"Units={fc}" : "Units=0";

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var order = new List<string>();
        int damaged = 0, patrolling = 0;
        foreach (var u in units!)
        {
            if (u == null) continue;
            string name = V065RenderFacts.FormatDisplayName(u.LocalizedName, u.DefinitionName, "Unknown").Replace("`", string.Empty).Trim();
            if (name.Length == 0) name = "Unknown";
            if (!counts.TryGetValue(name, out int c)) { counts[name] = 1; order.Add(name); }
            else counts[name] = c + 1;
            if (u.HealthRatio is float hr && float.IsFinite(hr) && hr >= 0f && hr < 1f) damaged++;
            if (includePatrol && u.IsPatrolling == true) patrolling++;
        }

        var ordered = order.Select((n, i) => (Name: n, Count: counts[n], Idx: i))
            .OrderByDescending(x => x.Count).ThenBy(x => x.Idx).Select(x => $"{x.Count}x {x.Name}");
        var tail = new List<string>(2);
        if (damaged > 0) tail.Add($"{damaged} damaged");
        if (patrolling > 0) tail.Add($"{patrolling} patrolling");
        string suffix = tail.Count > 0 ? "; " + string.Join("; ", tail) : string.Empty;
        return $"Units={total} [{string.Join(", ", ordered)}{suffix}]";
    }
}
