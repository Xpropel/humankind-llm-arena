using System.Diagnostics;
using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static string? ValidateMilitaryAndSociety(GameActionCommandDto cmd, EmpireCompleteHumanView view, Dictionary<string, string> p, string act, int worldW)
    {
        if (ConsulateChoice.Covers(act) && PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
        {
            var stamp=ConsulateChoice.Review(view,act,p);
            return stamp.Length==0 || p.GetValueOrDefault("review")!=stamp ? "ERROR [ConsulateUnavailable]: The reviewed terms changed. Refresh diplomacy." : null;
        }
        if (FieldOperationRules.Covered(act) && ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 16))
        {
            string? invalid = FieldOperationRules.Check(view,act,p);
            return invalid == null ? null : $"ERROR [OperationUnavailable]: {invalid}";
        }
        switch (act)
        {
            case "activate_civic":
            {
                string civName = p.GetValueOrDefault("civicName") ?? string.Empty;
                var civ = view.CultureAndCivics.Civics.FirstOrDefault(c => c.DefinitionName.Equals(civName, StringComparison.OrdinalIgnoreCase));
                if (civ == null) return $"ERROR [UnknownCivic]: `{civName}` not found. Call `view_panel(tab='civics')`.";
                if (!int.TryParse(p.GetValueOrDefault("choiceIndex"), out int choice) || !civ.Choices.Any(ch => ch.ChoiceIndex == choice))
                    return "ERROR [UnknownCivicChoice]: Select a listed choice index for this civic.";
                if (!civ.CanEnactNow || view.CultureAndCivics.CanAffordEnactCivic==false)
                    return $"ERROR [CivicLocked]: `{civName}` cannot be enacted now (`{civ.ActivateFailureFlags}`, EnactCost=`{LiveSocietyReadout.Price(view.CultureAndCivics)}` Inf vs Stock=`{LiveSocietyReadout.Influence(view)}` Inf).";
                break;
            }
            case "claim_wonder":
            {
                string wName = p.GetValueOrDefault("wonderName") ?? string.Empty;
                var w = ExactWonder(view,wName);
                if (w == null) return $"ERROR [UnknownWonder]: `{wName}` not found. Call `view_panel(tab='wonders')`.";
                string globalClaimFlags = view.WondersAndProjects.ClaimAnyWonderFailures ?? string.Empty;
                string globalFlagPart = !string.IsNullOrWhiteSpace(globalClaimFlags) && !globalClaimFlags.Equals("None", StringComparison.OrdinalIgnoreCase)
                    ? $" Empire-wide claim flags: `{globalClaimFlags}`." : string.Empty;
                if (w.ClaimCheckKnown==false || !w.CanClaimNow || w.IsClaimedByViewer || w.ClaimedByEmpireIndex>=0 || w.ClaimerEmpireIndex>=0 ||
                    w.IsBuilt || w.IsInConstruction || w.Status is "Claimed" or "InConstruction" or "Built" or "Destroyed")
                {
                    string claimerNote = w.ClaimedByEmpireIndex >= 0 ? $" Status=`{w.Status}`, ClaimedBy=`E{w.ClaimedByEmpireIndex}`." : $" Status=`{w.Status}`.";
                    string price=view.WondersAndProjects.ClaimInfluenceExact?.ToString("G29",CultureInfo.InvariantCulture) ?? "unknown";
                    return $"ERROR [WonderLocked] Cannot confirm claim on `{wName}`. Flags `{w.ClaimFailureFlags}`. Claim price {price} Influence.{claimerNote}{globalFlagPart}";
                }
                break;
            }

            case "move_army":
            {
                if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
                    return CheckMovementSelection(view,p,act);
                // Earlier recordings retain their original diagnostic text.
                if (ulong.TryParse(p.GetValueOrDefault("armyGuid"), out ulong aGuid))
                {
                    var army = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == aGuid);
                    if (army != null && army.IsLocked == true)
                        return $"ERROR [ArmyLockedInBattle]: Army `{aGuid}` is currently locked in an active battle and cannot move or queue `MultiTurnGoTo`.";
                    if (army != null && int.TryParse(p.GetValueOrDefault("tileIndex"), out int destTile))
                    {
                        bool zeroMp = army.Units.Count > 0 && army.Units.Min(u => u.MovementRatio) <= 0.0001f;
                        if (destTile == army.TileIndex)
                            return $"ERROR [AlreadyAtDestination]: Army `{aGuid}` is already standing at `({army.Column},{army.Row})`.";
                        if (zeroMp && army.GoToDestinationTileIndex == destTile)
                            return $"ERROR [ZeroMovementPoints]: Army `{aGuid}` has `0%` Movement Points remaining this turn and already has `MultiTurnGoTo=({destTile % worldW},{destTile / worldW})` queued for next turn (at `({army.Column},{army.Row})` Terr#{army.TerritoryIndex}).";
                        var occOwn = view.Military.OwnArmies.FirstOrDefault(oa => oa.ArmyGuid != aGuid && oa.TileIndex == destTile);
                        if (occOwn != null)
                        {
                            string adjHint = string.Empty;
                            var occHex = view.Map.ExploredHexTiles?.FirstOrDefault(h => h.TileIndex == destTile);
                            if (occHex?.Neighbors != null && occHex.Neighbors.Count > 0 && view.Map.ExploredHexTiles != null)
                            {
                                var occupiedTiles = new HashSet<int>(view.Military.OwnArmies.Select(x => x.TileIndex));
                                foreach (var fa in view.Military.VisibleForeignArmies) occupiedTiles.Add(fa.TileIndex);
                                var adjCands = occHex.Neighbors
                                    .Where(n => !occupiedTiles.Contains(n.TileIndex))
                                    .Select(n => view.Map.ExploredHexTiles.FirstOrDefault(h => h.TileIndex == n.TileIndex))
                                    .Where(h => h != null && h.IsWater == occOwn.IsOnWater &&
                                                !LiveMapDatabase.IsExploredEdgeBlockedByCliffOrRidge(occHex, h!) &&
                                                (h.NodeFlags?.Contains("Stoppable", StringComparison.OrdinalIgnoreCase) ?? false))
                                    .OrderBy(h => LiveMapDatabase.EstimateWrappedHexDistance(army.Column, army.Row, h!.Column, h.Row, worldW, view.Meta.WorldWrap))
                                    .Select(h => $"`({h!.Column},{h.Row})`")
                                    .ToList();
                                if (adjCands.Count > 0)
                                    adjHint = $" Nearest open same-domain adjacent merge hex(es): {string.Join(", ", adjCands)}.";
                            }
                            return $"ERROR [DestinationOccupiedByOwnArmy]: Destination `({occOwn.Column},{occOwn.Row})` is already occupied by your own Army `{occOwn.ArmyGuid}` (`{occOwn.Units.Count}/{view.Military.ArmyMaximumSize:F0}` units) — two separate armies cannot stop on the same hex via `move_army`. Move to an adjacent hex and call `army_transfer(op=\"merge\", armyId=\"{aGuid}\", targetArmyId=\"{occOwn.ArmyGuid}\", ...)` (if combined units <= `{view.Military.ArmyMaximumSize:F0}`), or move Army `{occOwn.ArmyGuid}` off `({occOwn.Column},{occOwn.Row})` first.{adjHint}";
                        }
                        // 100% FoW-Safe: Check ONLY armies already visible in view.Military.VisibleForeignArmies!
                        var occForeign = view.Military.VisibleForeignArmies.FirstOrDefault(fa => fa.TileIndex == destTile);
                        if (occForeign != null)
                        {
                            string fActor = OfficialEnglishLocalization.FormatEmpireActorLabel(view, occForeign.OwnerEmpireIndex);
                            return $"ERROR [DestinationOccupiedByForeignArmy]: Destination `({occForeign.Column},{occForeign.Row})` is currently occupied by visible {fActor} Army `{occForeign.ArmyGuid}` (Str=`{ViewerUnitFacts.Measure(occForeign.CombatStrengthExact,occForeign.CombatStrength)}`, Units=`{occForeign.Units.Count}`). In HUMANKIND, `OrderGoTo` (`move_army`) cannot end on a hex occupied by a foreign army — move to an adjacent empty hex, wait for them to depart, or use `attack` if hostile/at war.";
                        }
                        var destHex = view.Map.ExploredHexTiles?.FirstOrDefault(h => h.TileIndex == destTile);
                        if (destHex != null)
                        {
                            if (destHex.IsWater && !army.CanMoveOnWater)
                                return $"ERROR [CannotEmbarkWater]: Destination `({destHex.Column},{destHex.Row})` is water (`{destHex.MovementType}`) and Army `{aGuid}` has `CanMoveOnWater=False` (check embarkation unlocks in `view_panel(tab=\"research\")`).";
                            bool isPureNaval = (string.Equals(army.SpawnType, "Naval", StringComparison.OrdinalIgnoreCase) ||
                                                string.Equals(army.SpawnType, "Maritime", StringComparison.OrdinalIgnoreCase)) &&
                                               army.Units.Count > 0 &&
                                               army.Units.All(u => u.LandSpeed <= 0.01f && !u.IsEmbarked);
                            if (!destHex.IsWater && isPureNaval)
                                return $"ERROR [NotWalkableForHullType]: Destination `({destHex.Column},{destHex.Row})` is a land hex, which pure Naval Army `{aGuid}` cannot enter.";
                        }
                    }
                }
                break;
            }

            case "split_army":
                return ValidateSplitArmyPreflight(view, p);

            case "transfer_units":
                return ValidateTransferUnitsPreflight(view, p);

            case "heal_units":
                return ValidateHealUnitsPreflight(view, p);

            case "upgrade_units":
                return ValidateUpgradeUnitsPreflight(view, p);

            case "disband_army":
            case "disband_squadron":
                return "ERROR [ExplicitUnitsRequired] Whole-formation removal is unavailable.";
            case "disband_units":
                return ValidateDisbandPreflight(view, p, act);

            case "ransack_tile":
                return ValidateRansackTilePreflight(view, p);

            case "send_diplomatic_telegram":
            {
                if (!int.TryParse(p.GetValueOrDefault("recipientEmpireIndex"), out int recIdx) || recIdx < -1)
                    return "ERROR [InvalidRecipient]: Pass an explicit met empireId or -1 to broadcast.";
                if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19) &&
                    (p.Count!=3 || p["recipientEmpireIndex"]!=recIdx.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
                    string.IsNullOrWhiteSpace(p.GetValueOrDefault("subject")) || string.IsNullOrWhiteSpace(p.GetValueOrDefault("message")) ||
                    !DiplomaticMailbox.CanSend(view,recIdx)))
                    return "ERROR [InvalidRecipient] A living mutual contact, subject and body are required. No message sent.";
                if (recIdx >= 0)
                {
                    if (recIdx == view.Meta.EmpireIndex)
                        return "ERROR [SelfRecipient]: Cannot send a diplomatic message to your own empire.";
                    bool metInRelations = view.Diplomacy.MajorRelations.Any(r => r.OtherEmpireIndex == recIdx && DiplomaticViewerRules.Meeting(r)==true);
                    if (!metInRelations)
                        return $"ERROR [UnmetEmpire]: No confirmed mutual contact with Empire #{recIdx}. Only mutually contacted empires receive messages.";
                }
                break;
            }

            case "diplomatic_action":
            {
                if (!int.TryParse(p.GetValueOrDefault("otherEmpireIndex"), out int otherIdx))
                    return "ERROR [MissingEmpireId]: `empireId` is required.";
                string dAct = p.GetValueOrDefault("action") ?? string.Empty;
                if (dAct.Equals("ProposeConsulatAgreement",StringComparison.OrdinalIgnoreCase))
                    return "ERROR [ConsulateChoiceRequired]: Choose one specific agreement in consulate_action.";
                var rel = view.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == otherIdx);
                if (rel == null)
                    return $"ERROR [EmpireNotFormallyMet]: Empire #{otherIdx} is not formally met yet (no active diplomatic relation in `MajorRelations` — sighting a unit or transitioning to `PartialyKnown` does NOT unlock `diplomacy` actions or `IntroduceYourself` until formal first contact completes).";

                var matchAct = rel.AvailableActions.FirstOrDefault(a => a.Action.Equals(dAct, StringComparison.OrdinalIgnoreCase));
                if (EnginePanelInspector.IsDemandAction(dAct))
                {
                    if (matchAct == null)
                        return $"ERROR [DiplomacyUnavailable]: `{dAct}` is absent from your current action rows. Refresh `view_panel(tab=\"diplomacy\", targetId=\"{otherIdx}\")`.";
                    if (matchAct.IsAvailable && matchAct.CanAfford && !EnginePanelInspector.IsDemandActionReady(rel, matchAct,view))
                        return $"ERROR [DiplomacyUnavailable]: `{dAct}` with Empire #{otherIdx} is blocked (State={rel.DiplomaticState}, Flags={matchAct.FailureFlags}).";
                    if (!matchAct.IsAvailable && string.IsNullOrWhiteSpace(matchAct.FailureFlags))
                        return $"ERROR [DiplomacyUnavailable]: `{dAct}` is unavailable with Empire #{otherIdx}. No reason reported.";
                }
                if (EnginePanelInspector.IsProposalReply(dAct))
                {
                    if (!EnginePanelInspector.CanAnswerProposal(view.Meta.EmpireIndex, rel, dAct))
                        return $"ERROR [DiplomacyUnavailable]: `{dAct}` is not a confirmed reply for E{view.Meta.EmpireIndex} " +
                            $"(Available={matchAct?.IsAvailable}, CanAfford={matchAct?.CanAfford}, Flags={matchAct?.FailureFlags}). " +
                            (dAct.EndsWith("Treaty", StringComparison.OrdinalIgnoreCase) ? EnginePanelInspector.TreatyReplyHint(view, rel)
                                : EnginePanelInspector.AgreementReplyHint(view, rel));
                    break;
                }
                if (matchAct == null && rel.AvailableActions.Count > 0)
                {
                    var actionableNow = rel.AvailableActions
                        .Where(a => ActionAvailabilityEvaluator.IsHumanActionableDiplomaticOption(view, rel, a))
                        .Select(a => a.Action)
                        .ToList();
                    return $"ERROR [InvalidDiplomaticAction]: `{dAct}` is absent from your diplomatic menu with Empire #{otherIdx}. Currently available `[ {string.Join(", ", actionableNow)} ]`.";
                }

                {
                    if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17) &&
                        (dAct.Equals("DeclareForcedWar", StringComparison.OrdinalIgnoreCase) || dAct.StartsWith("ForceSign", StringComparison.OrdinalIgnoreCase)) &&
                        (!string.Equals(view.EraAndCulture.AffinityOrientation, "Diplomat", StringComparison.OrdinalIgnoreCase) || rel.MyLeverageStock <= 0.5f))
                    {
                        return $"ERROR [DiplomatLeverageRequired]: `{dAct}` requires Diplomat Affinity and positive Leverage stock (`Leverage={rel.MyLeverageStock:F0}`).";
                    }
                    if (matchAct != null && !matchAct.IsAvailable)
                    {
                        string answerHint = string.Empty;
                        if (matchAct.FailureFlags.Contains("AnswerPropositionFirst", StringComparison.OrdinalIgnoreCase))
                        {
                            int selfIdx = view.Meta.EmpireIndex;
                            bool canRespondTreaty = EnginePanelInspector.CanAnswerProposal(selfIdx, rel, "SignTreaty") ||
                                EnginePanelInspector.CanAnswerProposal(selfIdx, rel, "IgnoreTreaty");
                            bool canRespondAgreement = EnginePanelInspector.CanAnswerProposal(selfIdx, rel, "SignAgreement") ||
                                EnginePanelInspector.CanAnswerProposal(selfIdx, rel, "IgnoreAgreement");
                            var inTreaty = rel.PendingTreatyPropositions?.FirstOrDefault(tp => tp.SignerEmpireIndex == selfIdx);
                            var outTreaty = rel.PendingTreatyPropositions?.FirstOrDefault(tp => tp.InitiatorEmpireIndex == selfIdx && tp.SignerEmpireIndex != selfIdx);
                            var pendAgr = rel.PendingAgreementProposition != null &&
                                          (string.Equals(rel.PendingAgreementProposition.Status, "Proposed", StringComparison.OrdinalIgnoreCase) ||
                                           string.Equals(rel.PendingAgreementProposition.Status, "Countered", StringComparison.OrdinalIgnoreCase))
                                ? rel.PendingAgreementProposition : null;
                            if (inTreaty != null || (canRespondTreaty && !ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20)))
                            {
                                answerHint = $" (**INCOMING TREATY PROPOSITION from Empire #{otherIdx}**: awaiting YOUR answer. {EnginePanelInspector.TreatyReplyHint(view, rel)})";
                            }
                            else if ((pendAgr != null && pendAgr.SignerEmpireIndex == selfIdx) || (canRespondAgreement && !ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20)))
                            {
                                answerHint = $" (**INCOMING AGREEMENT PROPOSAL from Empire #{otherIdx}**: awaiting YOUR answer. {EnginePanelInspector.AgreementReplyHint(view, rel)})";
                            }
                            else if (ConsulateBinding.Incoming(view.Meta,rel))
                            {
                                answerHint = " "+EnginePanelInspector.ConsulateProposalLine(view,rel);
                            }
                            else if (outTreaty != null)
                            {
                                answerHint = $" (**OUTBOUND PROPOSAL ALREADY PENDING (`OutboundProposalAlreadyPending`)**: YOU already have an unanswered outgoing `{outTreaty.TreatyType}` treaty proposition (`Status={outTreaty.PropositionStatus}`, `Initiator=E{outTreaty.InitiatorEmpireIndex}, Signer=E{outTreaty.SignerEmpireIndex}`) to Empire #{otherIdx} awaiting THEIR response — wait for their answer (or next turn) before sending another proposal; do NOT call `SignTreaty` on your own outbound offer!)";
                            }
                            else if (pendAgr != null && pendAgr.InitiatorEmpireIndex == selfIdx && pendAgr.SignerEmpireIndex != selfIdx)
                            {
                                answerHint = $" (**OUTBOUND PROPOSAL ALREADY PENDING (`OutboundProposalAlreadyPending`)**: YOU already have an unanswered outgoing `{pendAgr.Category}` agreement proposal (`Status={pendAgr.Status}`, `Initiator=E{pendAgr.InitiatorEmpireIndex}, Signer=E{pendAgr.SignerEmpireIndex}`) to Empire #{otherIdx} awaiting THEIR response — wait for their answer (or next turn) before sending another proposal; do NOT call `SignAgreement` on your own outbound offer!)";
                            }
                            else if (rel.PendingConsulateProposition is {Status:"Proposed"} pendCons &&
                                pendCons.InitiatorEmpireIndex==selfIdx && pendCons.SignerEmpireIndex==otherIdx)
                            {
                                answerHint = " "+EnginePanelInspector.ConsulateProposalLine(view,rel);
                            }
                            else
                            {
                                answerHint = $" (A pending diplomatic proposition between you and Empire #{otherIdx} must resolve before sending another proposal — inspect `view_panel(tab=\"diplomacy\", targetId=\"{otherIdx}\")` to check `Initiator` vs `Signer`; only call `SignTreaty`/`SignAgreement` when `Signer=You`.)";
                            }
                        }
                        else if (matchAct.FailureFlags.Contains("AnswerAgreementFirst", StringComparison.OrdinalIgnoreCase))
                        {
                            var prop = rel.PendingAgreementProposition;
                            var access = DiplomaticViewerRules.ReadViewerAccess(view.Meta, rel);
                            string cdNote = access != null && access.ProposalTimeoutEndTurn > view.Meta.Turn
                                ? $" Override timeout ends `T{access.ProposalTimeoutEndTurn}`." : string.Empty;
                            if (DiplomacyAgreementOptions.Blocked(view, rel, dAct, cdNote) is string current)
                                answerHint = current;
                            else if (prop != null && EnginePanelInspector.IsActivePendingAgreementStatus(prop.Status) && prop.SignerEmpireIndex == view.Meta.EmpireIndex)
                            {
                                answerHint = $" (**INCOMING AGREEMENT PROPOSAL from Empire #{otherIdx}**: `{prop.Category}` [`{prop.Status}`] is awaiting YOUR response; only 1 pending bilateral agreement proposal per empire pair is allowed at a time.{cdNote} {EnginePanelInspector.AgreementReplyHint(view, rel)})";
                            }
                            else if (prop != null && !string.Equals(prop.Status, "None", StringComparison.OrdinalIgnoreCase) && prop.InitiatorEmpireIndex == view.Meta.EmpireIndex)
                            {
                                string batchNote = prop.TurnProposed >= 0 && prop.TurnProposed == view.Meta.Turn ? " (If batched in the same turn, the earlier Inf=0 quote applied only to your 1st proposal before this lock opened.)" : string.Empty;
                                answerHint = $" (**OUTBOUND AGREEMENT PROPOSAL to Empire #{otherIdx}**: Your `{prop.Category}` proposal [`{prop.Status}`] is awaiting Empire #{otherIdx}'s answer on their turn; only 1 pending bilateral agreement proposal per empire pair is allowed at a time.{cdNote}{batchNote})";
                            }
                            else
                            {
                                answerHint = $" (Only 1 pending bilateral agreement proposal per empire pair is allowed at a time — resolve the active proposal with Empire #{otherIdx} first.{cdNote} Inspect `view_panel(tab=\"diplomacy\", targetId=\"{otherIdx}\")` to see whether it is INCOMING or OUTBOUND.)";
                            }
                        }
                        bool relAtWar = EnginePanelInspector.IsRelationAtWar(rel);
                        bool canWithdrawDemand = rel.AvailableActions.Any(a =>
                            EnginePanelInspector.IsDemandActionReady(rel, a, view) && a.Action.Equals("WithdrawDemands", StringComparison.OrdinalIgnoreCase));
                        string demandHint = string.Empty;
                        if (dAct.Equals("WithdrawDemands", StringComparison.OrdinalIgnoreCase) && relAtWar)
                        {
                            demandHint = $" (`WithdrawDemands` is engine-locked while AT WAR with Empire #{otherIdx}; wartime actions like `ProposeEndWarTreaty` and `ProposeGift` do NOT require withdrawing pending demands.)";
                        }
                        else if ((dAct.Equals("AcceptDemands", StringComparison.OrdinalIgnoreCase) ||
                                  dAct.Equals("RefuseDemands", StringComparison.OrdinalIgnoreCase) ||
                                  dAct.Equals("StallForTime", StringComparison.OrdinalIgnoreCase)) &&
                                 relAtWar)
                        {
                            demandHint = $" (Peacetime demand responses `AcceptDemands`/`RefuseDemands`/`StallForTime` are **UNAVAILABLE while AT WAR** with Empire #{otherIdx} [`WrongDiplomaticAction`]; prior demands remain frozen during War and are settled via War Score & `surrender_terms` or White Peace via `ProposeEndWarTreaty`.)";
                        }
                        else if (matchAct.FailureFlags.Contains("OwnerHasDemand", StringComparison.OrdinalIgnoreCase))
                        {
                            demandHint = relAtWar
                                ? $" (Your pending Demand against Empire #{otherIdx} is frozen while AT WAR and cannot be withdrawn via `WithdrawDemands`; wartime actions like `ProposeEndWarTreaty` and `ProposeGift` do not require withdrawing it.)"
                                : (canWithdrawDemand
                                    ? $" (Your active Demand against Empire #{otherIdx} blocks treaty proposals; call `diplomacy(empireId={otherIdx}, action=\"WithdrawDemands\")` first if you wish to retract your demand and propose treaties.)"
                                    : $" (Your active Demand against Empire #{otherIdx} blocks treaty proposals while pending.)");
                        }
                        else if (matchAct.FailureFlags.Contains("OtherHasDemand", StringComparison.OrdinalIgnoreCase) ||
                                 matchAct.FailureFlags.Contains("PendingDemand", StringComparison.OrdinalIgnoreCase))
                        {
                            var (isRefusedIncoming, canAcceptIncoming, canRefuseIncoming, _) = EnginePanelInspector.InspectIncomingDemandResponseState(rel,view);
                            var liveIncoming = EnginePanelInspector.ViewerDemandRows(view, otherIdx)
                                .Where(d => d.InitiatorEmpireIndex == otherIdx && EnginePanelInspector.IsLiveDemandTerm(d))
                                .OrderBy(d => d.Index)
                                .ToList();
                            string liveDemandList = liveIncoming.Count > 0
                                ? " Incoming demand terms: " + string.Join("; ", liveIncoming.Select(d =>
                                    $"Demand#{DemandIdentity.Label(d)} (`{d.GrievanceType}`, {EnginePanelInspector.FormatGrievanceOrDemandGainSummary(d.TargetGainType, d.TargetGainParamName, d.TargetTerritoryIndex, d.MoneyValue, view, d.GrievanceType, moneyValueExact: d.MoneyValueExact)}, Created=T{d.TurnCreated})")) + "."
                                : string.Empty;
                            if (isRefusedIncoming && !canRefuseIncoming)
                            {
                                string concedeNote = canAcceptIncoming
                                    ? $" You can concede via `diplomacy(empireId={otherIdx}, action=\"AcceptDemands\")`."
                                    : string.Empty;
                                demandHint = $" (The demand was refused, but refusal does NOT clear `OtherHasDemand`.{liveDemandList}{concedeNote} Only Empire #{otherIdx} can withdraw its claim via `WithdrawDemands`. Communication uses `send_message`.)";
                            }
                            else
                            {
                                string replies = EnginePanelInspector.FormatDemandResponseActions(rel,view:view);
                                string response = replies.Length == 0 ? "No response confirmed available." :
                                    $"Available replies `diplomacy(empireId={otherIdx}, action={replies})`.";
                                demandHint = $" (Empire #{otherIdx} holds a demand blocking proposals [`OtherHasDemand`].{liveDemandList} {response}" +
                                    (canRefuseIncoming ? " `RefuseDemands` declines without clearing `OtherHasDemand`." : "") + ")";
                            }
                        }
                        var demandState = EnginePanelInspector.InspectIncomingDemandResponseState(rel,view);
                        bool isRefusedStall = dAct.Equals("StallForTime", StringComparison.OrdinalIgnoreCase) && demandState.IsAlreadyRefused;
                        string remainingReplies = EnginePanelInspector.FormatDemandResponseActions(rel,view:view);
                        string replyNote = remainingReplies.Length > 0 ? $"Available responses [{remainingReplies}]." : "No further response confirmed available.";
                        string demandRefusedHint = matchAct.FailureFlags.Contains("AlreadyStalling", StringComparison.OrdinalIgnoreCase)
                            ? $" (`StallForTime` is one-time per crisis. {(demandState.CanAccept && demandState.CanRefuse ? "`AcceptDemands`/`RefuseDemands` still callable." : replyNote)})"
                            : ((matchAct.FailureFlags.Contains("DemandRefused", StringComparison.OrdinalIgnoreCase) || isRefusedStall)
                                ? $" (You ALREADY refused Empire #{otherIdx}'s active Demand. The engine can retain `Status=Valid` as a casus belli. {replyNote})"
                                : string.Empty);
                        string escalationHint = matchAct.FailureFlags.Contains("WrongEscalationStatus", StringComparison.OrdinalIgnoreCase)
                            ? BuildWrongEscalationStatusHint(view, rel, dAct)
                            : string.Empty;
                        string introHint = dAct.Equals("IntroduceYourself", StringComparison.OrdinalIgnoreCase) && DiplomaticViewerRules.Meeting(rel)==true
                            ? $" (Empire #{otherIdx} is ALREADY formally met in `State={rel.DiplomaticState}`; `IntroduceYourself` is only valid prior to formal contact — currently available actions: `[{string.Join(", ", rel.AvailableActions.Where(a => ActionAvailabilityEvaluator.IsHumanActionableDiplomaticOption(view, rel, a)).Select(a => a.Action))}]`.)"
                            : string.Empty;
                        var infAccess = DiplomaticViewerRules.ReadViewerAccess(view.Meta, rel);
                        string infCdNote = infAccess != null && infAccess.ProposalTimeoutEndTurn > view.Meta.Turn
                            ? $"; override timeout ends `T{infAccess.ProposalTimeoutEndTurn}`" : string.Empty;
                        string infStockText = view.Economy.InfluenceStockExact.HasValue
                            ? DiplomacyNumbers.Amount(view.Economy.InfluenceStockExact, view.Economy.InfluenceStock, true)
                            : (view.Economy.InfluenceStock is float infF ? infF.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) : "unknown");
                        string infCostHint = matchAct.FailureFlags.Contains("NotEnoughInfluence", StringComparison.OrdinalIgnoreCase)
                            ? $" (Requires InfluenceCost=`{DiplomacyNumbers.Amount(matchAct.InfluenceCostExact,matchAct.InfluenceCost)}` Inf; your InfluenceStock=`{infStockText}` Inf{infCdNote}.)"
                            : string.Empty;
                        return $"ERROR [DiplomacyUnavailable]: `{dAct}` with Empire #{otherIdx} is unavailable (`{matchAct.FailureFlags}`).{infCostHint}{answerHint}{demandHint}{demandRefusedHint}{escalationHint}{introHint}"+
                            EnginePanelInspector.NegotiationReason(view,rel,dAct);
                    }
                    if (matchAct != null && !matchAct.CanAfford)
                        return $"ERROR [InsufficientCurrency]: Cannot afford `{dAct}` (MoneyCost=`{EnginePanelInspector.DiplomaticMoney(matchAct)}`, InfCost=`{DiplomacyNumbers.Amount(matchAct.InfluenceCostExact,matchAct.InfluenceCost)}`).";
                }
                break;
            }

            case "configure_surrender_terms":
            {
                if (!int.TryParse(p.GetValueOrDefault("otherEmpireIndex"), out int surOther) ||
                    surOther == view.Meta.EmpireIndex || !view.Diplomacy.MajorRelations.Any(r => r.OtherEmpireIndex == surOther))
                    return "ERROR [UnknownEmpire]: Surrender terms require a known counterparty.";
                if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
                {
                    var choice=SurrenderSelection.Parse(p);
                    if (choice==null) return "ERROR [InvalidTerms]: Choose an explicit operation and unique listed IDs. Submit applies only to force or propose.";
                    string? error=choice.Check(view);
                    if (error==null)return null;
                    string reason="";
                    if (choice.Op=="propose" && !choice.Edits)
                    {
                        var peer=view.Diplomacy.MajorRelations.First(r=>r.OtherEmpireIndex==surOther);
                        reason=EnginePanelInspector.NegotiationReason(view,peer,
                            choice.Submit?"ProposeToSurrender":"StartToFillSurrenderProposition");
                    }
                    return "ERROR [InvalidTerms]: "+error+reason;
                }
                string? surOpRaw = p.GetValueOrDefault("op");
                if (string.IsNullOrWhiteSpace(surOpRaw)) return "ERROR [MissingOperation]: Surrender terms require an explicit native operation.";
                string surOp = surOpRaw.Trim().ToLowerInvariant();
                if ((surOp == "propose" || surOp == "force") && !ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 4))
                {
                    var surRel = view.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == surOther);
                    bool hasWinnerForcedProp = view.Diplomacy.SurrenderPropositions.Any(sp =>
                        ActionAvailabilityEvaluator.IsAllocatedSurrenderProposition(sp) &&
                        sp.WinnerEmpireIndex == view.Meta.EmpireIndex &&
                        sp.LoserEmpireIndex == surOther);
                    if (surOp == "force" || (surRel != null && EnginePanelInspector.IsRelationAtWar(surRel) &&
                        !hasWinnerForcedProp && surRel.MyWarSupport > 0 && surRel.TheirWarSupport <= 0))
                    {
                        return $"ERROR [BridgeV063ForceSurrenderUnavailable]: On Bridge `v0.6.3`, `surrender_terms(op=\"propose\")` calls `StartToFillSurrenderProposition` (LOSER-side voluntary surrender where YOU concede to Empire #{surOther}), NOT winner-side Force Surrender (`AllowToForceOtherToSurrender` + `DeclareSurrender`, which is scheduled for Bridge `v0.6.4`). Rejected to prevent accidental self-surrender while your War Support (`{DiplomacyNumbers.Support(surRel?.MyWarSupport)}`) beats Empire #{surOther}'s (`{DiplomacyNumbers.Support(surRel?.TheirWarSupport)}`).";
                    }
                }
                break;
            }

            case "trade_resource":
            case "clear_bought_trade":
                return ValidateTrade(view,p,act);

            case "grievance_action_batch":
                if(!PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) || GrievanceBatch.Checked(view,p)==null)
                    return "ERROR [GrievanceBatchChanged] Review the full eligible list at this embassy.";
                break;

            case "grievance_action":
            {
                if (!int.TryParse(p.GetValueOrDefault("otherEmpireIndex"), out int gOtherIdx) ||
                    gOtherIdx < 0 || gOtherIdx == view.Meta.EmpireIndex)
                    return "ERROR [MissingEmpireId]: `empireId` is required for `grievance`.";
                if (!int.TryParse(p.GetValueOrDefault("grievanceIndex"), out int gIdx) || gIdx < 0)
                    return "ERROR [MissingGrievanceId]: numeric `grievanceId` is required for `grievance`.";
                string? gActionRaw = p.GetValueOrDefault("action");
                if (string.IsNullOrWhiteSpace(gActionRaw)) return "ERROR [MissingAction]: Grievance action requires an explicit native action.";
                string gAction = gActionRaw.Trim();
                if (p.ContainsKey("targetEntityGuid"))
                    return "ERROR [GrievanceInvalidParameter]: `targetEntityGuid` is not accepted; identify grievances strictly by `empireId` and `grievanceId`.";
                if (!gAction.Equals("CreateDemand", StringComparison.OrdinalIgnoreCase) &&
                    !gAction.Equals("RenounceGrievance", StringComparison.OrdinalIgnoreCase))
                    return $"ERROR [InvalidGrievanceAction]: Unsupported grievance action `{gAction}` (expected `CreateDemand` or `RenounceGrievance`).";

                var visible = view.Diplomacy.Grievances.Where(g => DiplomaticViewerRules.CanReadGrievance(view, g)).ToList();
                var idMatches = visible.Where(g => g.Index == gIdx).ToList();
                if (idMatches.Count > 1)
                    return $"ERROR [GrievanceAmbiguousId]: Multiple visible grievances share `grievanceId={gIdx}`; refresh diplomacy panel before retrying.";
                var grievance = idMatches.Count == 1 ? idMatches[0] : null;
                if (grievance == null)
                {
                    var relCheck = view.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == gOtherIdx);
                    if (relCheck != null && (relCheck.IsAtWar==true || string.Equals(relCheck.DiplomaticState, "War", StringComparison.OrdinalIgnoreCase)))
                    {
                        return $"ERROR [GrievanceLockedAtWar]: Cannot execute `{gAction}` against Empire #{gOtherIdx} while AT WAR (`DiplomaticState_War` returns `WrongDiplomaticAction`; grievance actions are locked until Peace/Surrender).";
                    }
                    string availIds = visible.Count > 0
                        ? string.Join(", ", visible.Select(g => $"grievanceId={g.Index}(vs E{g.OffenderEmpireIndex}, {g.Status})"))
                        : "None";
                    return $"ERROR [GrievanceNotFound]: `grievanceId={gIdx}` against Empire #{gOtherIdx} was not found in live `Diplomacy.Grievances` (available: {availIds}).";
                }
                if (grievance.OffenderEmpireIndex != gOtherIdx)
                {
                    return $"ERROR [GrievanceWrongEmpire]: `grievanceId={gIdx}` targets offender Empire #{grievance.OffenderEmpireIndex}, not Empire #{gOtherIdx}.";
                }
                if (!ActionAvailabilityEvaluator.IsGrievanceActionableNow(view, grievance, out string blkCode, out string blkDetail, gAction))
                {
                    return $"ERROR [{blkCode}]: Cannot execute `{gAction}` on `grievanceId={gIdx}` (`{grievance.GrievanceType}`, Status=`{grievance.Status}`, {EnginePanelInspector.GrievanceTiming(grievance)}) against Empire #{gOtherIdx} — {blkDetail}";
                }
                break;
            }

            case "cancel_civic":
            {
                string civName = (p.GetValueOrDefault("civicName") ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(civName))
                    return "ERROR [MissingCivicName]: `civic` DefinitionName is required for `repeal_civic`.";
                var civ = view.CultureAndCivics.Civics.FirstOrDefault(c => c.DefinitionName.Equals(civName, StringComparison.OrdinalIgnoreCase));
                if (civ == null) return "ERROR [UnknownCivic]: Select a listed civic.";
                if (ActionAvailabilityEvaluator.IsIrreversibleCivic(civ,view))
                    return $"ERROR [CivicIrreversible]: `{civName}` has IsReversible=False and cannot be repealed once enacted.";
                if (string.IsNullOrWhiteSpace(civ.ActiveChoiceName))
                    return $"ERROR [CivicNotEnacted]: `{civName}` is not currently enacted (`Status={civ.Status}`).";
                if (!LiveSocietyReadout.Current(view))
                {
                    var enactedChildren = ActionAvailabilityEvaluator.GetEnactedDependentChildCivics(civ, view.CultureAndCivics.Civics);
                    if (enactedChildren.Count > 0)
                    {
                        string childList = string.Join(", ", enactedChildren.Select(ch =>
                            $"{OfficialEnglishLocalization.FormatDefinitionLabel(ch.LocalizedName, ch.DefinitionName)} [active: {OfficialEnglishLocalization.FormatDefinitionLabel(ch.LocalizedActiveChoiceName, ch.ActiveChoiceName)}]"));
                        string firstChildDef = enactedChildren[0].DefinitionName;
                        return $"ERROR [OtherCivicDependant]: Cannot repeal {OfficialEnglishLocalization.FormatDefinitionLabel(civ.LocalizedName, civ.DefinitionName)} (active choice: {OfficialEnglishLocalization.FormatDefinitionLabel(civ.LocalizedActiveChoiceName, civ.ActiveChoiceName)}) because dependent child civic(s) require it: {childList} (HUMANKIND engine rule `OtherCivicDependant`: \"Cannot be canceled because another Civic requires it\"). Repeal `{firstChildDef}` first via `repeal_civic(civic=\"{firstChildDef}\")`, then repeal `{civ.DefinitionName}`.";
                    }
                }
                if (LiveSocietyReadout.Current(view) && civ.CancelFailureFlags is string flags && flags!="None")
                    return $"ERROR [CivicCancellationBlocked]: {civName} ({flags}).";
                if (view.CultureAndCivics.CanAffordCancelCivic==false)
                    return $"ERROR [InsufficientInfluence]: Repealing `{civName}` costs `{LiveSocietyReadout.Price(view.CultureAndCivics,true)}` Influence. Current stock `{LiveSocietyReadout.Influence(view)}`, CanAfford=False.";
                break;
            }

            case "set_patronage_levels":
                return "ERROR [UnsupportedPlayerAction] Select one currency and level.";
            case "patronize_minor":
            {
                if (!int.TryParse(p.GetValueOrDefault("minorEmpireIndex"), out int mIdx))
                    return "ERROR [MissingMinorId]: `minorId` is required.";
                var mf = view.Diplomacy.KnownMinorFactions.FirstOrDefault(m => m.MinorEmpireIndex == mIdx);
                if (mf == null)
                    return $"ERROR [MinorNotFoundOrAssimilated]: Independent People `minorId={mIdx}` is no longer an active minor faction (already assimilated or expired — any prior Money/Influence patronage upkeep streams ended automatically).";
                if (string.Equals(mf.Status, "InDecline", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(mf.Status, "Dying", StringComparison.OrdinalIgnoreCase))
                {
                    string declName = OfficialEnglishLocalization.ToPureEnglishName(mf.Name, $"Minor_{mIdx}");
                    return $"ERROR [MinorEmpireInDecline]: Cannot modify patronage streams on `{declName}` (`minorId={mIdx}`, Status=`{mf.Status}`) — Independent Peoples in Decline automatically cancel active patronage streams and lock new investment.";
                }
                if (!string.IsNullOrWhiteSpace(mf.PatronizeFailures) && !mf.PatronizeFailures.Equals("None", StringComparison.OrdinalIgnoreCase))
                {
                    string mName = OfficialEnglishLocalization.ToPureEnglishName(mf.Name, $"Minor_{mIdx}");
                    if (mf.PatronizeFailures.Contains("NotInContactWithMinor", StringComparison.OrdinalIgnoreCase) &&
                        !mf.PatronizeFailures.Contains("NotVisible", StringComparison.OrdinalIgnoreCase))
                    {
                        return $"ERROR [OpenContactRequiredFirst]: Cannot patronize `{mName}` (`minorId={mIdx}`) yet — EngineFailureFlags=`{mf.PatronizeFailures}`. Once an Independent People's City hex is explored, you must FIRST establish Open Contact via `minor_action(op=\"treaty\", minorId={mIdx}, treaty=\"OpenContact\")` (costs Influence, requires 0 Patronage) to unlock `AllowInvestment` before starting Money/Influence patronage.";
                    }
                    if (mf.PatronizeFailures.Contains("NoCity", StringComparison.OrdinalIgnoreCase))
                    {
                        if (EnginePanelInspector.IsNoCityLegacyBlockedMinor(mf))
                            return $"ERROR [MinorPatronageBlockedNoCity]: Current Actionability: NONE — `{mName}` (`minorId={mIdx}`) holds no city settlement (`PatronizeFlags={mf.PatronizeFailures}`); new patronage orders are unavailable. Surviving native stock/treaties are preserved and not revoked here.";
                        if (mf.IsPeaceful == false)
                            return $"ERROR [HostileRebelsNoDiplomacy]: `{mName}` (`minorId={mIdx}`) is a city-less hostile Rebel/Raider band (`PatronizeFlags={mf.PatronizeFailures}`, `Terrs=[]`). HUMANKIND has no diplomacy or patronage actions for city-less hostile Rebels — defeat them in combat or wait for `RemainingLife` expiry.";
                        if (mf.IsPeaceful == true)
                            return $"ERROR [MinorPatronageBlockedNoCity]: `{mName}` (`minorId={mIdx}`) is a city-less minor (`PatronizeFlags={mf.PatronizeFailures}`); new patronage orders are unavailable while no city is held.";
                    }
                    return $"ERROR [MinorPatronageBlocked]: Cannot patronize `{mName}` (`minorId={mIdx}`) right now — EngineFailureFlags=`{mf.PatronizeFailures}` (`NotVisible` means their City hex has not been explored yet; `NoCity` means the minor band has no settled City).";
                }
                break;
            }

            case "minor_treaty":
            {
                if (!int.TryParse(p.GetValueOrDefault("minorEmpireIndex"), out int mIdx))
                    return "ERROR [MissingMinorId]: `minorId` is required.";
                var mf = view.Diplomacy.KnownMinorFactions.FirstOrDefault(m => m.MinorEmpireIndex == mIdx);
                if (mf == null)
                    return $"ERROR [UnknownMinor]: Independent People `minorId={mIdx}` not found.";
                string tr = p.GetValueOrDefault("treaty") ?? string.Empty;
                if (!EmpirePreviewChecks.ValidMinorTreatyName(view.Diplomacy.MinorTreatyNames,tr))
                    return "ERROR [InvalidMinorTreaty]: Copy one named treaty from the current diplomacy panel.";
                bool live=PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion);
                if (live && (!mf.EnactedTreatiesKnown ||
                    view.Diplomacy.KnownMinorFactions.Count(m=>m.MinorEmpireIndex==mIdx)!=1 ||
                    mf.EnactTreatyFailures?.Count(row=>row?.StartsWith(tr+"=",StringComparison.OrdinalIgnoreCase)==true)!=1))
                    return "ERROR [MinorQuoteUnavailable]: Recheck this people's current treaties and quote.";
                string mName = OfficialEnglishLocalization.ToPureEnglishName(mf.Name, $"Minor_{mIdx}");
                if (mf.EnactedTreatiesKnown && mf.EnactedTreaties.Contains(tr, StringComparer.OrdinalIgnoreCase))
                    return $"ERROR [MinorTreatyAlreadyEnacted]: `{tr}` is already active with `minorId={mIdx}`.";
                // On live frames the selected treaty has its own native legality flags.
                // A patronage restriction or lack of investment permission cannot replace them.
                if (!live && tr.Equals("OpenContact", StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.IsNullOrWhiteSpace(mf.CurrentPermission) && mf.CurrentPermission.Contains("AllowInvestment", StringComparison.OrdinalIgnoreCase))
                        return $"ERROR [OpenContactAlreadyEnacted]: `OpenContact` (`AllowInvestment`) is already active with `{mName}` (`minorId={mIdx}`). Call `minor_action(op=\"patronize\", minorId={mIdx}, ...)` to invest Patronage.";
                    if (!string.IsNullOrWhiteSpace(mf.PatronizeFailures) &&
                        (mf.PatronizeFailures.Contains("NotVisible", StringComparison.OrdinalIgnoreCase) ||
                         mf.PatronizeFailures.Contains("NoCity", StringComparison.OrdinalIgnoreCase) ||
                         mf.PatronizeFailures.Contains("MinorFactionInDecline", StringComparison.OrdinalIgnoreCase)))
                    {
                        string noCityNote = mf.PatronizeFailures.Contains("NoCity", StringComparison.OrdinalIgnoreCase)
                            ? (EnginePanelInspector.IsNoCityLegacyBlockedMinor(mf)
                                ? "NoCity: new patronage/treaty orders unavailable while no city is held; surviving native stock/treaties are preserved."
                                : mf.IsPeaceful == false
                                    ? "City-less hostile Rebels/Raiders (`NoCity`) have no diplomacy or patronage actions in HUMANKIND — defeat in combat or wait for `RemainingLife` expiry."
                                    : "City-less minor (`NoCity`): new patronage/treaty orders unavailable while no city is held.")
                            : "Explore their City hex first.";
                        return $"ERROR [MinorTreatyBlocked]: Cannot enact `OpenContact` with `{mName}` (`minorId={mIdx}`) yet — `{mf.PatronizeFailures}` ({noCityNote})";
                    }
                }
                else if (!live && (string.IsNullOrWhiteSpace(mf.CurrentPermission) || mf.CurrentPermission.Equals("None", StringComparison.OrdinalIgnoreCase)))
                {
                    return $"ERROR [MinorPermissionLocked]: Cannot enact `{tr}` with `{mName}` (`minorId={mIdx}`) — `CurrentPermission={mf.CurrentPermission}`, `MyPatronageStock={DiplomacyNumbers.Amount(mf.MyPatronageStockExact,mf.MyPatronageStock,true)}` (`AllEmpiresPool={DiplomacyNumbers.Amount(mf.TotalPatronageExact,mf.TotalPatronage,true)}`), `ContactFlags={mf.PatronizeFailures}`. First enact `minor_action(op=\"treaty\", minorId={mIdx}, treaty=\"OpenContact\")`, then raise Patronage via `minor_action(op=\"patronize\")` until `PatronageLevelApplied` reaches `{tr}`'s level.";
                }
                // Match the parallel quote by treaty name, not by a fixed enum position.
                if (mf.EnactTreatyFailures != null && mf.EnactTreatyFailures.Count > 0)
                {
                    for (int ti = 0; ti < mf.EnactTreatyFailures.Count; ti++)
                    {
                        string raw = mf.EnactTreatyFailures[ti] ?? string.Empty;
                        int eq = raw.IndexOf('=');
                        string tName = eq > 0 ? raw[..eq] : raw;
                        if (!tName.Equals(tr, StringComparison.OrdinalIgnoreCase)) continue;
                        string tFlags = eq >= 0 ? raw[(eq + 1)..] : string.Empty;
                        var tCost = mf.TreatyInfluenceCostExact(ti);
                        var balance=BalanceReading.Influence(view.Economy);
                        string inf=balance?.ToString("0.0###########################",CultureInfo.InvariantCulture) ?? "unknown";
                        if (live && (tFlags.Equals("Unknown",StringComparison.OrdinalIgnoreCase) ||
                            !tCost.HasValue || string.IsNullOrWhiteSpace(tFlags)))
                            return "ERROR [MinorQuoteUnavailable]: Recheck the current cost and availability.";
                        if (tFlags.Equals("Unknown", StringComparison.OrdinalIgnoreCase)) break;
                        if (tFlags.Length > 0 && !tFlags.Equals("None", StringComparison.OrdinalIgnoreCase))
                        {
                            bool isInfluenceOnly = tFlags.Equals("NotEnoughInfluence", StringComparison.OrdinalIgnoreCase) ||
                                                   (tFlags.Contains("NotEnoughInfluence", StringComparison.OrdinalIgnoreCase) &&
                                                    !tFlags.Contains("MinorPatronizationNotHighEnough", StringComparison.OrdinalIgnoreCase) &&
                                                    tCost > balance);
                            if (isInfluenceOnly && !tCost.HasValue)
                                return $"ERROR [InsufficientInfluence]: The engine reports `{tFlags}` for `{tr}`. The Influence cost was not supplied.";
                            if (isInfluenceOnly)
                            {
                                return $"ERROR [InsufficientInfluence]: Cannot enact Minor Treaty `{tr}` with `{mName}` (`minorId={mIdx}`) — requires `{tCost:G29}` Influence, but `InfluenceStock={inf}` Inf (`EngineFailureFlags={tFlags}`, `PatronageLevelApplied={mf.PatronageLevelApplied?.ToString() ?? "unknown"}`).";
                            }
                            string costInfo = tCost.HasValue ? $", Cost=`{tCost:G29}` Inf, YourInfluenceStock=`{inf}` Inf" : string.Empty;
                            return $"ERROR [MinorTreatyBlocked]: Cannot enact Minor Treaty `{tr}` with `{mName}` (`minorId={mIdx}`) — `EngineFailureFlags={tFlags}`{costInfo}, `PatronageLevelApplied={mf.PatronageLevelApplied?.ToString() ?? "unknown"}` (MyPatronageStock=`{DiplomacyNumbers.Amount(mf.MyPatronageStockExact,mf.MyPatronageStock,true)}`, AllEmpiresPool=`{DiplomacyNumbers.Amount(mf.TotalPatronageExact,mf.TotalPatronage,true)}`, Share=`{DiplomacyNumbers.Share(mf)}`).";
                        }
                        break;
                    }
                }
                break;
            }

            case "give_camp_to_minor":
                if (!int.TryParse(p.GetValueOrDefault("minorEmpireIndex"),out var recipient) ||
                    !ulong.TryParse(p.GetValueOrDefault("armyGuid"),out var requester) ||
                    !ulong.TryParse(p.GetValueOrDefault("settlementGuid"),out var campId) ||
                    !MinorArmyRules.CanGive(view,recipient,requester,campId))
                    return "ERROR [CampNotRequested]: Select your completed camp and a matching visible request on diplomacy.";
                break;

            case "rent_mercenary_army":
            {
                if (!int.TryParse(p.GetValueOrDefault("minorEmpireIndex"), out int mIdx))
                    return "ERROR [MissingMinorId]: `minorId` is required for `minor_action(op=\"rent_army\")`.";
                var mf = view.Diplomacy.KnownMinorFactions.FirstOrDefault(m => m.MinorEmpireIndex == mIdx);
                if (mf == null)
                    return $"ERROR [UnknownMinor]: Independent People `minorId={mIdx}` not found.";
                string mName = OfficialEnglishLocalization.ToPureEnglishName(mf.Name, $"Minor_{mIdx}");
                ulong.TryParse(p.GetValueOrDefault("armyGuid"), out ulong reqArmyGuid);
                if (mf.RentableArmies == null || mf.RentableArmies.Count == 0)
                {
                    return $"ERROR [NoRentableMercenaryArmies]: `{mName}` (`minorId={mIdx}`) currently has 0 rentable mercenary armies (`CurrentPermission={mf.CurrentPermission}`).";
                }
                var ra = reqArmyGuid > 0UL
                    ? mf.RentableArmies.FirstOrDefault(a => a.ArmyGuid == reqArmyGuid)
                    : mf.RentableArmies.FirstOrDefault();
                if (reqArmyGuid > 0UL && ra == null)
                {
                    string list = string.Join(", ", mf.RentableArmies.Select(a => $"`{a.ArmyGuid}`(CanRent={a.CanRentNow})"));
                    return $"ERROR [MercenaryArmyNotFound]: Army `{reqArmyGuid}` is not in `{mName}`'s rentable army list ({list}).";
                }
                if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) && MinorArmyRules.HireOffer(view,mIdx,reqArmyGuid)==null)
                    return $"ERROR [MercenaryRentLocked]: Recheck this visible army's offer. Flags={ra?.RentFailureFlags}, cost={ra?.RentCostExact?.ToString() ?? ra?.RentCost?.ToString("R") ?? "unknown"}, treasury={view.Economy.MoneyStock:0.###}.";
                if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion)) break;
                if (ra != null && ra.CanRentNow==false)
                {
                    // Note (FB#41): HUMANKIND's ArmySynchronizer never resets AISnapshots RentArmyFailure between
                    // frames, so historical flags (ActionLocked/NotEnoughMoney/ArmyLocked/TargetNotVisible) can
                    // stay latched forever even after prerequisites clear. Pre-flight MUST block ONLY on verified
                    // live blockers or immutable structural flags, and let live-ready orders pass to the engine!
                    string flags = ra.RentFailureFlags ?? string.Empty;
                    bool hasHirePerm = !string.IsNullOrWhiteSpace(mf.CurrentPermission) &&
                                       (mf.CurrentPermission.Contains("RentArmy", StringComparison.OrdinalIgnoreCase) ||
                                        mf.CurrentPermission.Contains("AllowHire", StringComparison.OrdinalIgnoreCase) ||
                                        mf.CurrentPermission.Contains("Mercenary", StringComparison.OrdinalIgnoreCase));
                    if (!hasHirePerm)
                    {
                        string mercTreatyStatus = mf.EnactTreatyFailures?.FirstOrDefault(f =>
                            f.StartsWith("MercenaryCharter=", StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
                        string permHint = $" Hiring mercenaries requires enacting the `MercenaryCharter` treaty first (`CurrentPermission={mf.CurrentPermission}`{(string.IsNullOrEmpty(mercTreatyStatus) ? "" : $", `{mercTreatyStatus}`")}; MyPatronageStock=`{DiplomacyNumbers.Amount(mf.MyPatronageStockExact,mf.MyPatronageStock,true)}`, AllEmpiresPool=`{DiplomacyNumbers.Amount(mf.TotalPatronageExact,mf.TotalPatronage,true)}`).";
                        return $"ERROR [MercenaryRentLocked]: Cannot rent `{mName}` Army `{ra.ArmyGuid}` right now (RentCost=`{ra.RentCost:F0}` Money, Treasury=`{view.Economy.MoneyStock:F1}`, EngineFailureFlags=`{flags}`).{permHint}";
                    }
                    if (flags.Contains("IsDefenderArmy", StringComparison.OrdinalIgnoreCase))
                        return $"ERROR [MercenaryRentLocked]: Cannot rent `{mName}` Army `{ra.ArmyGuid}` (`IsDefenderArmy` — minor faction garrison defender armies cannot be hired as mercenaries).";
                    if (flags.Contains("MinorEmpireInDecline", StringComparison.OrdinalIgnoreCase))
                        return $"ERROR [MercenaryRentLocked]: Cannot rent `{mName}` Army `{ra.ArmyGuid}` (`MinorEmpireInDecline` — Independent People in Decline cannot lend mercenary armies).";
                    if (flags.Contains("MinorCrisisFromSourceEmpire", StringComparison.OrdinalIgnoreCase))
                        return $"ERROR [MercenaryRentLocked]: Cannot rent `{mName}` Army `{ra.ArmyGuid}` (`MinorCrisisFromSourceEmpire`).";
                    if (ra.RentCost > 0f && view.Economy.MoneyStock + 0.5f < ra.RentCost)
                        return $"ERROR [InsufficientMoney]: Renting `{mName}` Army `{ra.ArmyGuid}` costs `{ra.RentCost:F0}` Money, but Treasury has `{view.Economy.MoneyStock:F1}` Money.";
                    var visArmy = view.Military?.VisibleForeignArmies?.FirstOrDefault(a => a.ArmyGuid == ra.ArmyGuid);
                    if (visArmy == null)
                        return $"ERROR [MercenaryRentLocked]: Cannot rent `{mName}` Army `{ra.ArmyGuid}` at `({ra.Column},{ra.Row})` (`TargetNotVisible` — army is not currently in live sight; move a unit into vision first).";
                    if (visArmy.IsLocked == true || visArmy.ViewerBattleSlot >= 0)
                        return $"ERROR [MercenaryRentLocked]: Cannot rent `{mName}` Army `{ra.ArmyGuid}` (`ArmyLocked` — army is currently locked or engaged in battle).";
                }
                else if (ra != null && ra.RentCost > 0f && view.Economy.MoneyStock + 0.5f < ra.RentCost)
                {
                    return $"ERROR [InsufficientMoney]: Renting `{mName}` Army `{ra.ArmyGuid}` costs `{ra.RentCost:F0}` Money, but Treasury has `{view.Economy.MoneyStock:F1}` Money.";
                }
                break;
            }

            case "use_affinity_ability":
            {
                string ability = (p.GetValueOrDefault("ability") ?? string.Empty).Trim().ToLowerInvariant();
                string orient = view.EraAndCulture.AffinityOrientation ?? string.Empty;
                string requiredOrient = ability switch
                {
                    "agrarian_steal_pop" => "Farmer",
                    "builder_industry_mode" => "Builder",
                    "scientist_science_mode" => "Scientist",
                    "militarist_raise_militia" => "Militarist",
                    "aesthete_culture_bomb" => "Aesthete",
                    "expansionist_annex" => "Expansionist",
                    _ => string.Empty
                };
                if (!string.IsNullOrEmpty(requiredOrient) &&
                    !string.IsNullOrEmpty(orient) &&
                    AffinityChoices.Current(orient)!=ability)
                {
                    return $"ERROR [AffinityOrientationMismatch]: `{ability}` requires `{requiredOrient}` Affinity, but your current Culture Affinity is `{orient}`.";
                }

                if(view.EraAndCulture.AffinityTargets!=null)
                {
                    var quote=AffinityChoices.Selected(view,ability,p);
                    if(quote==null)return "ERROR [AffinityTargetUnavailable]: Choose a target listed for this action and seat.";
                    if(quote.CityOrderValid==null && ability is "builder_industry_mode" or "scientist_science_mode")
                    {
                        string modeLabel=ability=="builder_industry_mode"?"IndustryMode":"ScienceMode";
                        var otherTarget=view.EraAndCulture.AffinityTargets.Targets.FirstOrDefault(t=>t!=null && t.TargetId!=quote.TargetId && t.ToggledOn==true);
                        if(otherTarget!=null)
                            return $"ERROR [CityModeAlreadyActiveElsewhere]: Cannot activate `{modeLabel}` on `cityId={quote.TargetId}` — HUMANKIND allows **at most ONE City per empire** to run `{modeLabel}` at a time, and `cityId={otherTarget.TargetId}` already has `{modeLabel.ToUpperInvariant()}_ACTIVE`.";
                    }
                    if(!CityModeCard.Ready(ability,quote))
                        return $"ERROR [AffinityAbilityUnavailable]: {AffinityChoicePanel.Describe(view,quote)}";
                    break;
                }
                if (LiveSocietyReadout.Current(view))
                    return "ERROR [AffinityTargetUnavailable] Refresh the current target list in view_panel(tab='cultures').";
                bool isCityScopedAffinity = ability is "builder_industry_mode" or "scientist_science_mode" or "agrarian_steal_pop" or "militarist_raise_militia";
                if (isCityScopedAffinity)
                {
                    var ownCities = view.Settlements
                        .Where(s => s.Status.Equals("City", StringComparison.OrdinalIgnoreCase))
                        .Select(s => $"{MapIdentity.Name(s.Name, $"City_{s.SettlementGuid}")}(cityId=\"{s.SettlementGuid}\")")
                        .ToList();
                    string cityList = ownCities.Count > 0 ? $" Eligible own Cities: {string.Join(", ", ownCities)}." : " (You currently have no completed Cities.)";
                    if (!ulong.TryParse(p.GetValueOrDefault("settlementGuid"), out ulong targetCityGuid))
                        return $"ERROR [MissingCityId]: `{ability}` targets an own **City** — pass `cityId=\"<cityId>\"` (NOT `territoryId`, `armyId`, or `(x,y)`).{cityList}";

                    var matchedSett = view.Settlements.FirstOrDefault(s => s.SettlementGuid == targetCityGuid);
                    if (targetCityGuid==0 || matchedSett == null &&
                        (view.EraAndCulture.AffinityTargets!=null || PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion)))
                        return "ERROR [AffinityTargetUnavailable]: Select one of your completed Cities."+cityList;
                    if (matchedSett!=null && !matchedSett.Status.Equals("City", StringComparison.OrdinalIgnoreCase))
                    {
                        string sName = MapIdentity.Name(matchedSett.Name, $"Settlement_{matchedSett.SettlementGuid}");
                        return $"ERROR [AffinityTargetNotACity]: `{ability}` can ONLY target an own completed **City** (`Status=City`) — **{sName}** (`cityId={matchedSett.SettlementGuid}`) is currently `Status={matchedSett.Status}` (Outposts/Camps cannot run City affinity abilities; upgrade it via `upgrade_outpost` first).{cityList}";
                    }
                }
                if (ability == "aesthete_culture_bomb")
                {
                    var ownTerrs = view.Map.ExploredTerritories
                        .Where(t => t.OwnerEmpireIndex == view.Meta.EmpireIndex)
                        .OrderBy(t => t.TerritoryIndex)
                        .Select(t => $"territoryId=\"{t.TerritoryIndex}\" ({MapIdentity.Name(t.Name)})")
                        .ToList();
                    string terrHint = ownTerrs.Count > 0 ? $" Eligible own territories: {string.Join(", ", ownTerrs)}." : string.Empty;
                    if (!int.TryParse(p.GetValueOrDefault("territoryIndex"), out int cbTerrIdx))
                        return $"ERROR [MissingTerritoryId]: `aesthete_culture_bomb` (Cultural Blitz) targets one of YOUR OWN claimed **Territories** — pass integer `territoryId=\"<TERR_ID>\"` (NOT `cityId`).{terrHint}";
                    var cbTerr = view.Map.ExploredTerritories.FirstOrDefault(t => t.TerritoryIndex == cbTerrIdx);
                    if (cbTerr?.OwnerEmpireIndex == null)return "ERROR [AffinityTargetUnavailable]: Choose a current territory under your control."+terrHint;
                    if (MapIdentity.Unclaimed(cbTerr))
                        return $"ERROR [CulturalBlitzRequiresOwnTerritory]: Territory #{cbTerrIdx} (`{MapIdentity.Name(cbTerr.Name)}`) is unclaimed (`EngineFailureFlag=NoCity`). Per HUMANKIND engine rules (`AffinityActionHelper.GetCulturalAffinityActionTerritoryFailureFlags`), Aesthete Cultural Blitz can ONLY target one of YOUR OWN claimed territories (converting it to your culture, radiating influence to adjacent territories, and granting instant Influence).{terrHint}";
                    if (cbTerr.OwnerEmpireIndex != view.Meta.EmpireIndex)
                        return $"ERROR [CulturalBlitzRequiresOwnTerritory]: Territory #{cbTerrIdx} (`{MapIdentity.Name(cbTerr.Name)}`) belongs to Empire #{cbTerr.OwnerEmpireIndex} (`EngineFailureFlag=SettlementIsNotYours`). Per HUMANKIND engine rules (`AffinityActionHelper.GetCulturalAffinityActionTerritoryFailureFlags`), Aesthete Cultural Blitz MUST target one of YOUR OWN claimed territories (never a foreign territory) — it converts that own territory to your Cultural Sphere, radiates Influence into adjacent territories, and grants instant Influence.{terrHint}";
                }
                if (ability == "expansionist_annex" && !ulong.TryParse(p.GetValueOrDefault("armyGuid"), out _))
                {
                    var ownArmies = view.Military.OwnArmies
                        .Where(a => a.IsLocked == false)
                        .Select(a => $"armyId=\"{a.ArmyGuid}\" @({a.Column},{a.Row})")
                        .ToList();
                    string armyHint = ownArmies.Count > 0 ? $" Unlocked own armies: {string.Join(", ", ownArmies)}." : string.Empty;
                    return $"ERROR [MissingArmyId]: `expansionist_annex` (Under One Banner) targets an **Army** standing on a foreign Outpost/Administrative Center — pass `armyId=\"<ARMY_ID>\"` (NOT `cityId`/`territoryId`).{armyHint}";
                }

                // HUMANKIND enforces at most ONE City per empire running IndustryMode / ScienceMode at a time
                // (DepartmentOfTheInterior.GetCityModeFailureFlags checks all Empire.Settlements).
                if ((ability == "builder_industry_mode" || ability == "scientist_science_mode") &&
                    ulong.TryParse(p.GetValueOrDefault("settlementGuid"), out ulong modeCityGuid))
                {
                    bool wantInd = ability == "builder_industry_mode";
                    string modeLabel = wantInd ? "IndustryMode" : "ScienceMode";
                    var otherActiveCity = view.Settlements.FirstOrDefault(s =>
                        s.SettlementGuid != modeCityGuid &&
                        (wantInd
                            ? (s.IndustryModeActive || (!string.IsNullOrWhiteSpace(s.CityFlags) && s.CityFlags.Contains("IndustryMode", StringComparison.OrdinalIgnoreCase)))
                            : (s.ScienceModeActive || (!string.IsNullOrWhiteSpace(s.CityFlags) && s.CityFlags.Contains("ScienceMode", StringComparison.OrdinalIgnoreCase)))));
                    if (otherActiveCity != null)
                    {
                        var tgtCity = view.Settlements.FirstOrDefault(s => s.SettlementGuid == modeCityGuid);
                        string tgtName = tgtCity != null ? MapIdentity.Name(tgtCity.Name, $"City_{modeCityGuid}") : $"City_{modeCityGuid}";
                        string actName = MapIdentity.Name(otherActiveCity.Name, $"City_{otherActiveCity.SettlementGuid}");
                        return $"ERROR [CityModeAlreadyActiveElsewhere]: Cannot activate `{modeLabel}` on **{tgtName}** (`cityId={modeCityGuid}`) — HUMANKIND allows **at most ONE City per empire** to run `{modeLabel}` at a time, and **{actName}** (`cityId={otherActiveCity.SettlementGuid}`) already has `{modeLabel.ToUpperInvariant()}_ACTIVE` (toggle `{modeLabel}` off on **{actName}** once its minimum active lock `MinActiveLockDuration` expires first).";
                    }
                }

                var aff = view.EraAndCulture.AffinityStatus;
                if (aff != null && aff.Count > 0)
                {
                    bool isToggledOn = aff.TryGetValue("IsToggledOn", out string? togVal) &&
                                       string.Equals(togVal, "True", StringComparison.OrdinalIgnoreCase);
                    if (isToggledOn)
                    {
                        int minLock = aff.TryGetValue("MinActiveLockTurns", out string? mlStr) && int.TryParse(mlStr, out int ml) ? ml : 0;
                        if (minLock > 0)
                        {
                            int actRem = aff.TryGetValue("ActiveTurnsRemaining", out string? arStr) && int.TryParse(arStr, out int ar) ? ar : 0;
                            string expNote = actRem > 0 ? $", auto-expires Turn {view.Meta.Turn + actRem}" : string.Empty;
                            return $"ERROR [AffinityModeActiveLocked]: `{ability}` is active and still inside its minimum active lock (`MinActiveLockTurns={minLock}`t remaining{expNote}) — cannot toggle off until `MinActiveLockTurns` reaches `0`.";
                        }
                    }
                    else if (aff.TryGetValue("CooldownTurns", out string? cdStr) && int.TryParse(cdStr, out int cdTurns) && cdTurns > 0)
                    {
                        return $"ERROR [AffinityAbilityOnCooldown]: `{ability}` is on cooldown (`{cdTurns}` turns remaining; `ActionNotReady`).";
                    }
                    if (ulong.TryParse(p.GetValueOrDefault("settlementGuid"), out ulong sGuid) &&
                        aff.TryGetValue("CityEligibility", out string? eligStr) && !string.IsNullOrWhiteSpace(eligStr))
                    {
                        string prefix = $"{sGuid}:";
                        string? cityToken = eligStr.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                            .FirstOrDefault(tok => tok.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
                        if (!string.IsNullOrWhiteSpace(cityToken))
                        {
                            string state = cityToken[prefix.Length..].Trim();
                            if (!string.Equals(state, "Ready", StringComparison.OrdinalIgnoreCase) &&
                                !string.Equals(state, "None", StringComparison.OrdinalIgnoreCase))
                            {
                                string humanizedState = EnginePanelInspector.HumanizeAffinityFailureFlags(state, view, compact: false);
                                string orderNote = ability == "agrarian_steal_pop" &&
                                                   state.Contains("NotEnoughWonderCulturalStock", StringComparison.OrdinalIgnoreCase)
                                    ? " Note: HUMANKIND checks Influence affordability BEFORE adjacent stealable population (`NoPopulationToSteal`)."
                                    : string.Empty;
                                string costPart = !state.Contains("NotEnoughWonderCulturalStock", StringComparison.OrdinalIgnoreCase) &&
                                                  aff.TryGetValue("InfluenceCost", out string? infC)
                                    ? $" (InfluenceCost=`{infC}`, Stock=`{view.Economy.InfluenceStock:F0}`)"
                                    : string.Empty;
                                return $"ERROR [AffinityAbilityUnavailable]: `{ability}` on `cityId={sGuid}` is unavailable — EngineFailureFlags=`{humanizedState}`{costPart}.{orderNote}";
                            }
                        }
                    }
                    if (aff.TryGetValue("FailureFlags", out string? empFlags) &&
                        !string.IsNullOrWhiteSpace(empFlags) &&
                        !empFlags.Equals("None", StringComparison.OrdinalIgnoreCase) &&
                        !empFlags.Contains("NoCitySelected", StringComparison.OrdinalIgnoreCase) &&
                        !empFlags.Contains("NoArmySelected", StringComparison.OrdinalIgnoreCase))
                    {
                        string humanizedEmpFlags = EnginePanelInspector.HumanizeAffinityFailureFlags(empFlags, view, compact: false);
                        string costPart = !empFlags.Contains("NotEnoughWonderCulturalStock", StringComparison.OrdinalIgnoreCase) &&
                                          aff.TryGetValue("InfluenceCost", out string? infC)
                            ? $" (InfluenceCost=`{infC}`, Stock=`{view.Economy.InfluenceStock:F0}`)"
                            : (aff.TryGetValue("MoneyCost", out string? monC) ? $" (MoneyCost=`{monC}`, Stock=`{view.Economy.MoneyStock:F0}`)" : string.Empty);
                        return $"ERROR [AffinityAbilityUnavailable]: `{ability}` is currently unavailable — EngineFailureFlags=`{humanizedEmpFlags}`{costPart}.";
                    }
                }
                break;
            }

            case "use_settler_ability":
            case "goto_and_use_settler_ability":
            {
                string opName = act == "goto_and_use_settler_ability" ? "move_settler_found" : "settler_found";
                if (!ulong.TryParse(p.GetValueOrDefault("armyGuid"), out ulong sGuid))
                    return $"ERROR [MissingArmyId]: `armyId` is required for `army_upkeep(op=\"{opName}\")`.";
                bool modern=PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) &&
                    ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20);
                var army = modern ? FieldIdentity.Army(view,sGuid) :
                    view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == sGuid);
                if (army == null)
                    return $"ERROR [InvalidArmy]: Own army `{sGuid}` not found.";
                if (army.IsLocked == true)
                    return $"ERROR [ArmyLocked]: Army `{sGuid}` is currently locked in battle/retreat and cannot use the Settler ability.";

                bool hasSettlerTag = army.AvailableUnitTags != null &&
                                     army.AvailableUnitTags.Any(t => t?.StartsWith("Settler:", StringComparison.OrdinalIgnoreCase)==true);
                bool canVerifyUnitTags = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 5) ||
                                         (army.AvailableUnitTags != null && army.AvailableUnitTags.Count > 0);
                if (canVerifyUnitTags && !hasSettlerTag)
                {
                    string unitSummary = army.Units is {Count:>0} && army.Units.All(u=>u!=null)
                        ? string.Join(", ", army.Units.Select(u => u.DefinitionName).Distinct(StringComparer.OrdinalIgnoreCase))
                        : "None";
                    string tagSummary = army.AvailableUnitTags != null && army.AvailableUnitTags.Count > 0
                        ? string.Join(", ", army.AvailableUnitTags)
                        : "None";
                    return $"ERROR [DontHaveSettlerAbility]: Army `{sGuid}` (Units=`[{unitSummary}]`, AvailableUnitTags=`[{tagSummary}]`) lacks the engine `Settler` unit tag (`ArmyActionFailureFlags.DontHaveAbility`). Only armies carrying a unit with the native `Settler` ability can use `army_upkeep(op=\"{opName}\")`; claim unclaimed land with regular armies via **`found_outpost(armyId=\"{sGuid}\", x=..., y=...)`**!";
                }
                if (modern && SettlerSelectionIssue(view,army,p,act=="use_settler_ability") is {} issue)
                    return issue;
                break;
            }

            case "cancel_army_movement":
            {
                if (!ulong.TryParse(p.GetValueOrDefault("armyGuid"), out ulong aGuid))
                    return "ERROR [MissingArmyId]: `armyId` is required for `army_upkeep(op=\"cancel_move\")`.";
                var army = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == aGuid);
                if (army == null)
                    return $"ERROR [InvalidArmy]: Own army `{aGuid}` not found.";
                if (army.GoToDestinationTileIndex < 0 || army.OwnCondition?.HasGoToAction == false)
                {
                    float? mpLeft = HumankindArena.CliHost.EnginePanelInspector.RemainingMovement(army) * army.MovementSpeed;
                    string hasGoTo = army.OwnCondition?.HasGoToAction?.ToString() ?? "unknown";
                    return $"ERROR [NoActiveMoveToCancel]: Army `{aGuid}` at `({army.Column},{army.Row})` in Terr#{army.TerritoryIndex} (MP=`{mpLeft:0.0}/{army.MovementSpeed:0.0}`, HasGoToAction={hasGoTo}, GoToDestinationTileIndex={army.GoToDestinationTileIndex}) has **no active `MultiTurnGoTo` movement** to cancel (it may have already arrived or been cleared by entering/resolving a battle). No order sent.";
                }
                break;
            }

            case "join_battle":
            case "goto_and_join_battle":
            case "reinforce_battle":
            {
                if (!ulong.TryParse(p.GetValueOrDefault("battleGuid"), out ulong battleId) || battleId == 0)
                    return "ERROR [MissingBattleId]: Use a battleId from the military panel.";
                int me = view.Meta.EmpireIndex;
                if (me < 0 || !ulong.TryParse(p.GetValueOrDefault("armyGuid"), out ulong armyId) || armyId == 0 ||
                    view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == armyId && a.OwnerEmpireIndex == me) is not { } own)
                    return "ERROR [InvalidArmy]: Reinforcement requires an army you control.";
                if (own.IsRetreating)
                    return $"ERROR [CannotIncludeRetreatingArmy]: Own army `{armyId}` is currently retreating (`IsRetreating=true`) and cannot reinforce battle `{battleId}`. Wait until retreat completes. No order sent.";
                var battle = view.Military.ActiveBattles?.FirstOrDefault(b => b.BattleGuid == battleId && !b.IsFinished);
                var turn = battle?.ViewerTurn;
                var candidate = battle?.Reinforcements?.FirstOrDefault(r =>
                    r.IsVisibleToViewer && r.OwnCandidate && r.EmpireIndex == me && r.ArmyGuid == armyId && r.TileIndex == own.TileIndex);
                if (candidate == null || turn == null || turn.EmpireIndex != me || turn.BattleState != battle!.BattleState ||
                    (turn.OwnContenderVerified != true && !TacticalGuard.AllyReinforcementCandidate(battle, me)))
                    return "ERROR [ReinforcementUnavailable]: No current reinforcement candidate matches this battle and army. In simultaneous-turn play, the battle may have just ended or retreated while the army remains IsLocked until turn advance (verify CanJoinHere=true for direct reinforce without coordinates). Refresh the military panel.";
                bool approach = act == "goto_and_join_battle";
                if (!approach && candidate.PositionJoinAllowed == false && candidate.PositionJoinFailure?.Names?.Contains("CannotIncludeRetreatingArmy", StringComparer.OrdinalIgnoreCase) == true)
                    return $"ERROR [CannotIncludeRetreatingArmy]: PositionCheck blocked direct reinforce for army `{armyId}` on battle `{battleId}` (`CannotIncludeRetreatingArmy`@F{candidate.PositionJoinCheckFrame}). Wait until retreat completes. No order sent.";
                if (!approach)
                    return p.ContainsKey("tileIndex") || p.ContainsKey("x") || p.ContainsKey("y")
                        ? "ERROR [ReinforcementDestination]: Direct join takes no destination." : DirectJoinRefusal(view,battle!,candidate);
                if (!int.TryParse(p.GetValueOrDefault("tileIndex"), out int target) || target < 0 ||
                    turn.VisibleReinforcementEdges?.Contains(target) != true || turn.VisibleArenaTiles?.Contains(target) != true ||
                    view.Map?.ExploredHexTiles?.Any(h => h.TileIndex == target && h.VisibilityState == "LiveVisible") != true)
                    return $"ERROR [ReinforcementDestination]: Select a currently visible reinforcement edge. {ReinforcementReadout.FormatVisibleEdgeSummary(view, battle!, maxShown: 12, requireHexFlag: false)}";
                break;
            }

            case "battle_tactical":
                return TacticalRules.Resolve(view, p) == null ?
                    "ERROR [BattleSelectionUnavailable]: Refresh this battle and check the active side, phase and unit." : null;
            case "set_battle_ai_control":
            case "set_battle_auto_deploy":
            case "confirm_battle":
            case "instant_resolve_battle":
            case "acknowledge_battle_result":
            case "retreat_battle":
            case "battle_surrender":
            case "manage_siege":
                // Batch 2 (P0-B): shared static BattleActionPolicy (same policy as the CliHost hard-lock gate)
                // so an impossible battle action is rejected BEFORE dispatching, with the allowed list + next step.
                return ValidateBattleActionPreflight(view, p, act);
        }
        return null;
    }

    /// <summary>
    /// Patrol #141 (FB#4): IL-verified <c>WrongEscalationStatus</c> explanation for all 4 bilateral agreement tracks
    /// (<c>BaseDiplomaticState.CanProposeAgreement</c> checks <c>CurrentAgreements.&lt;Track&gt; &lt; HighestAgreements.&lt;Track&gt;</c>
    /// against <c>DiplomaticState_Peace</c> / <c>DiplomaticState_Alliance</c> bounds).
    /// </summary>
    private static string BuildWrongEscalationStatusHint(
        EmpireCompleteHumanView view,
        MajorDiplomaticRelationDto rel,
        string dAct)
    {
        if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
            return EnginePanelInspector.AgreementLimit(view,rel,dAct);
        int otherIdx = rel.OtherEmpireIndex;
        string state = string.IsNullOrWhiteSpace(rel.DiplomaticState) ? "Unknown" : rel.DiplomaticState;
        string activeAgr = rel.ActiveAgreements ?? string.Empty;
        bool isPeace = string.Equals(state, "Peace", StringComparison.OrdinalIgnoreCase);

        string trackName;
        string ladderDesc;
        string extra = string.Empty;
        if (dAct.Equals("ProposeEconomicalAgreement", StringComparison.OrdinalIgnoreCase))
        {
            trackName = "Economical";
            ladderDesc = "Peace=`ForbidNewTrade -> LuxuryTrade -> AllResourceTrade` (Peace max; clamped to `ForbidNewTrade` if either empire has `CanOnlyTradeWithAlly`), Alliance=`CheapTrade -> FreeTrade` (Alliance max)";
            extra = $", `StrategicAllowed={rel.ExternalTrade?.IsStrategicTradeAllowed}`";
        }
        else if (dAct.Equals("ProposeInformationAgreement", StringComparison.OrdinalIgnoreCase))
        {
            trackName = "Information";
            ladderDesc = "Peace=`ShareCapitalPosition -> ShareMaps` (Peace max), Alliance=`ShareVision -> ScientificAgreement` (Alliance max)";
        }
        else if (dAct.Equals("ProposeCulturalAgreement", StringComparison.OrdinalIgnoreCase))
        {
            trackName = "Cultural";
            ladderDesc = "Peace=`ClosedBorder -> OpenBorder` (Peace max), Alliance=`EnterCity -> CulturalAgreement` (Alliance max)";
        }
        else if (dAct.Equals("ProposeMilitaryAgreement", StringComparison.OrdinalIgnoreCase))
        {
            trackName = "Military";
            ladderDesc = "Peace=`Skirmish -> NonAggression` (Peace max), Alliance=`JoinBattle -> AllowHealingAndUpgrade -> ShareStealthOperation` (Alliance max)";
        }
        else
        {
            trackName = "bilateral agreement";
            ladderDesc = "already at the highest tier allowed by your current Diplomatic State";
        }

        string upgradeGate = isPeace
            ? " Entering `Alliance` (`ProposeAllianceTreaty`) is required before higher tiers unlock."
            : string.Empty;

        var liveActionable = rel.AvailableActions
            .Where(a => ActionAvailabilityEvaluator.IsHumanActionableDiplomaticOption(view, rel, a))
            .Select(a => a.Action)
            .ToList();
        string liveActsTag = liveActionable.Count > 0
            ? $" Currently actionable `diplomacy` options with Empire #{otherIdx}: `[{string.Join(", ", liveActionable)}]`."
            : string.Empty;

        return $" (`WrongEscalationStatus` means the {trackName} track is ALREADY at the maximum tier allowed in `State={state}`: {ladderDesc}. Current `ActiveAgreements=[{activeAgr}]`{extra}.{upgradeGate}{liveActsTag})";
    }
}
