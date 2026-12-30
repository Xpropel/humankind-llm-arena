using System;
using System.Collections.Generic;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Interop.AI;
using Amplitude.Mercury.Interop.AI.Data;
using Amplitude.Mercury.Interop.AI.Entities;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using Math = System.Math;
using Stopwatch = System.Diagnostics.Stopwatch;
using SimFailureFlags = Amplitude.Mercury.Simulation.FailureFlags;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AIMinorEmpire = Amplitude.Mercury.Interop.AI.Entities.MinorEmpire;
using AISettlement = Amplitude.Mercury.Interop.AI.Entities.Settlement;
using AITerritory = Amplitude.Mercury.Interop.AI.Entities.Territory;
using AIArmy = Amplitude.Mercury.Interop.AI.Entities.Army;

namespace HumankindLLMBridge
{
    // Viewer-scoped L1/AI diplomacy & minor extraction (never reads E0-only DiplomaticSnapshot).
    internal static partial class CompleteHumanStateExtractor
    {
        private static void ExtractDomain10Diplomacy(
            EmpireCompleteHumanView view,
            AIEmpire me,
            Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap,
            Amplitude.Mercury.Interop.AI.WorldSnapshot worldSnap,
            Amplitude.Mercury.Interop.GameSnapshot.Data uiGameData)
        {
            var dip = view.Diplomacy;
            dip.AgreementCatalog = NativeAgreementCatalog.Levels;
            dip.MinorTreatyNames = NativeAgreementCatalog.Treaties;
            dip.GrievanceViewerEmpireIndex = me.EmpireIndex;
            dip.NumberOfWars = me.NumberOfWars;
            dip.NumberOfAlliances = me.NumberOfAlliances;
            dip.HasConsulate = me.HasConsulate;
            dip.ExpansionActive=ConsulateFacts.Expansion();

            // Liege / vassal graph: AI.Data.MajorEmpire.LiegeIndex / Vassals. The AI snapshot only carries the viewer's
            // own graph entry (the viewer always knows its liege and its own vassals), so this stays FoW-safe.
            // Sanitize sentinel/out-of-range indices and drop duplicates instead of emitting phantom empires.
            int majorEmpireCount = gameSnap.MajorEmpires != null ? gameSnap.MajorEmpires.Length : 0;
            dip.LiegeEmpireIndex = me.LiegeIndex >= 0 && me.LiegeIndex < majorEmpireCount ? me.LiegeIndex : -1;
            if (me.Vassals != null)
            {
                var seenVassals = new HashSet<int>();
                for (int v = 0; v < me.Vassals.Length; v++)
                {
                    int vassalEmpireIndex = me.Vassals[v];
                    if (vassalEmpireIndex < 0 || vassalEmpireIndex >= majorEmpireCount) continue;
                    if (seenVassals.Add(vassalEmpireIndex))
                        dip.VassalEmpireIndices.Add(vassalEmpireIndex);
                }
            }
            if (me.CurrentBadges != null)
                dip.OwnDiplomaticBadges.AddRange(me.CurrentBadges);
            dip.OwnReputation=SandboxAccess.Reputation(view.Meta,null,me.CurrentBadges,"Self");

            var tradeSnap = AISnapshots.Trade;
            ExternalTradeInfo[] myExternalTrades = null;
            if (tradeSnap?.TradePerMajorEmpire != null && me.EmpireIndex >= 0 && me.EmpireIndex < tradeSnap.TradePerMajorEmpire.Length)
            {
                myExternalTrades = tradeSnap.TradePerMajorEmpire[me.EmpireIndex].ExternalPerEmpire;
                dip.TradeNetwork = ReadViewerTradeNetwork(view, me, tradeSnap);
            }

            // Major Relations
            if (me.EmbassiesByEmpireIndex != null)
            {
                for (int i = 0; i < me.EmbassiesByEmpireIndex.Length; i++)
                {
                    var candidate = me.EmbassiesByEmpireIndex[i];
                    if (candidate == null) continue;
                    var emb = SeatReadProjection.Embassy(view.Meta, me.EmpireIndex, i, candidate.OwnerEmpireIndex,
                        candidate.OtherEmpireIndex, candidate.IsKnown, candidate);
                    if (emb == null) continue;

                    var other = emb.OtherEmpire;
                    if (other != null && other.EmpireIndex != i) continue;
                    var rel = emb.Relation;
                    var otherEmb = emb.OtherEmbassy;
                    if (otherEmb!=null && (otherEmb.OwnerEmpireIndex!=emb.OtherEmpireIndex ||
                        otherEmb.OtherEmpireIndex!=me.EmpireIndex))otherEmb=null;

                    var relDto = new MajorDiplomaticRelationDto
                    {
                        OtherEmpireIndex = emb.OtherEmpireIndex,
                        OtherEmpireName = other != null ? (other.EmpireName ?? string.Empty) : string.Empty,
                        OtherPersonaName = other != null ? (other.PersonaName ?? string.Empty) : string.Empty,
                        OtherFactionName = other != null ? other.FactionName.ToString() : string.Empty,
                        OtherEraIndex = other == null ? null : SocietyRead.Count(other.EraDefinitionIndex),
                        OtherIsAlive = other?.IsAlive,
                        IsFullyKnown = DiplomacyRelationFacts.FullyKnown(emb),
                        DiplomaticState = emb.CurrentState.ToString(),
                        TurnWhenStateBegun = NativeValue.FiniteTurns(rel?.TurnWhenStateBegun),
                        ActiveAgreements = string.Empty,
                        HighestAllowedAgreements = string.Empty
                    };
                    if (relDto.IsFullyKnown == true && rel != null)
                    {
                        relDto.CurrentLevels = ReadAgreementLevels(rel.Agreement.CurrentAgreements);
                        relDto.NextLevels = ReadUpgrades(rel.Agreement);
                        relDto.MaximumLevels = ReadAgreementLevels(rel.Agreement.HighestAgreementForCurrentState);
                        relDto.ActiveAgreements = rel.Agreement.CurrentAgreements.ToString();
                        relDto.HighestAllowedAgreements = rel.Agreement.HighestAgreementForCurrentState.ToString();
                    }

                    // ---- War Support full surface (Amplitude.Mercury.Interop.AI.Data.DiplomaticEmbassy) ----
                    // Every value below is read from the VIEWER-side embassy snapshot (emb == me.EmbassiesByEmpireIndex[other]);
                    // the OtherEmbassy mirror is used only for "their" current morale. No UI snapshot is involved.
                    // Native DiplomaticScreen locks War Support deltas/thresholds/their-morale until IsFullyKnown == true.
                    if (!float.IsNaN(emb.CurrentMorale) && !float.IsInfinity(emb.CurrentMorale))
                        relDto.MyWarSupport=emb.CurrentMorale;
                    if (relDto.IsFullyKnown == true)
                    {
                        if (otherEmb!=null && !float.IsNaN(otherEmb.CurrentMorale) && !float.IsInfinity(otherEmb.CurrentMorale))
                            relDto.TheirWarSupport=otherEmb.CurrentMorale;
                        relDto.TheirWarSupportKnown=relDto.TheirWarSupport.HasValue;
                        relDto.WarSupportMaximum = emb.MaximumMorale;
                        relDto.WarSupportDeltaOverTime = NativeValue.Reading(emb.MoraleDeltaOverTime);
                        relDto.WarSupportDeltaInstant = NativeValue.Reading(emb.MoraleDeltaInstant);
                        relDto.WarSupportMultiplier = NativeValue.Reading(emb.MoraleDeltaMultiplier);
                        relDto.WarSupportThresholdToDeclareFormalWar = NativeValue.Reading(emb.MoraleThresholdToDeclareFormalWar);
                        // The AI embassy's MoraleThresholdToDeclareFormalWar is literally copied from
                        // Simulation.DiplomaticAmbassy.DeclareFormalWarMoralThreshold in DiplomaticEmbassy.Synchronize, i.e. the same
                        // value that fronts DiplomaticRelationSummaryInfo.DeclareFormalWarMoralThreshold in the E0-only summary.
                        relDto.DeclareFormalWarMoralThreshold = NativeValue.Reading(emb.MoraleThresholdToDeclareFormalWar);
                    }

                    // ---- Current war state + CURRENT war score ----
                    // AI.Entities.DiplomaticRelation.War is re-zeroed by the engine whenever the simulation state is not a war,
                    // and DiplomaticEmbassy.WarScoreFromPreviousConflict only holds the saved score of the PREVIOUS conflict
                    // (this was the old, misleading mapping). The live score is taken from
                    // Simulation.DiplomaticRelation.GetWarScoreFor(empireIndex) — the exact call the human war UI makes for
                    // DiplomaticMoralInfo.WarScore. The viewer's own relation/ambassy are used for BOTH sides, so this is
                    // symmetric and per-viewer (no god view, no other empire's private state).
                    // UsedState comes entirely from this embassy, even while the AI relation
                    // entity is unbound. It substitutes VassalToExternalSubState when required.
                    var effectiveState = emb.UsedState;
                    relDto.IsAtWar = Enum.IsDefined(typeof(DiplomaticStateType),effectiveState)
                        ? (bool?)(effectiveState == DiplomaticStateType.War) : null;
                    bool isAtWar = relDto.IsAtWar == true;
                    // The AI relation only fills its War{} struct when the relation itself is in the War state. A vassal
                    // dragged into its liege's war shows UsedState == War through the VassalToExternal sub-state but has no
                    // own war entry (War is zeroed) — never invent a starting turn/initiator for that case.
                    bool hasOwnWarInfo = isAtWar && emb.CurrentState == DiplomaticStateType.War &&
                        rel != null && rel.StateType == DiplomaticStateType.War;
                    relDto.WarStartingTurn = hasOwnWarInfo ? rel.War.StartingTurn : -1;
                    relDto.WarInitiatorEmpireIndex = hasOwnWarInfo &&
                        (rel.War.InitiatorEmpire == me.EmpireIndex || rel.War.InitiatorEmpire == i) ? rel.War.InitiatorEmpire : -1;
                    relDto.WarFlags = hasOwnWarInfo ? rel.War.Flags.ToString() : string.Empty;

                    object simRelation = null;
                    object simAmbassy = null;
                    bool hasSimContext = DiplomacyL1Access.TryGetRelationContext(
                        me.EmpireIndex, emb.OtherEmpireIndex, out simRelation, out simAmbassy);

                    // v0.6.5 (P1-2 / DTO-005): the live current-war score is read with the SAME engine call the human
                    // war UI makes (DiplomaticMoralInfo.Synchronize -> DiplomaticRelation.GetWarScoreFor(empireIndex)).
                    // The engine hard-returns FixedPoint.Zero unless the relation's state OBJECT is DiplomaticState_War
                    // (see GetWarScoreFor IL), so:
                    //  * direct war: read both sides from the viewer's own relation (symmetric, no god view). A genuine
                    //    0 (no ongoing demands, no captured city, no white-peace bonus) is real data and is kept;
                    //  * unreadable L1: keep the scores null and emit a warning;
                    //  * vassal proxy war (UsedState==War via VassalToExternalSubState): the bilateral relation is not a
                    //    war relation in the engine, so GetWarScoreFor structurally returns 0 for it; the liege's war
                    //    relation must not be read (foreign L1 state). Keep the separate scores null.
                    bool isVassalProxyWar = isAtWar && !hasOwnWarInfo &&
                                            emb.CurrentState == DiplomaticStateType.VassalToExternal &&
                                            emb.CurrentStateDetails.VassalToExternalSubState == DiplomaticStateType.War;
                    decimal? myCurrentWarScore = null;
                    decimal? theirCurrentWarScore = null;
                    bool relationInWarState = false;
                    relDto.WarScoreStatus = relDto.IsAtWar.HasValue ? "None" : "Unavailable";
                    if (isAtWar)
                    {
                        if (isVassalProxyWar)
                            relDto.WarScoreStatus = "Linked";
                        else if (!hasSimContext || !DiplomacyL1Access.TryGetCurrentWarScores(
                            simRelation,me.EmpireIndex,emb.OtherEmpireIndex,
                            out myCurrentWarScore,out theirCurrentWarScore,out relationInWarState))
                        {
                            relDto.WarScoreStatus = "Unavailable";
                            view.DiagnosticsWarnings.Add($"Diplomacy.WarScoreUnavailable: E{me.EmpireIndex} vs E{emb.OtherEmpireIndex}.");
                        }
                        else if (!relationInWarState)
                        {
                            relDto.WarScoreStatus = "Transition";
                            view.DiagnosticsWarnings.Add($"Diplomacy.WarScoreStateMismatch: E{me.EmpireIndex} vs E{emb.OtherEmpireIndex}.");
                        }
                        else relDto.WarScoreStatus = "Direct";
                    }

                    // Preserve the synchronized embassy delta and the current simulation reading independently.
                    if (hasOwnWarInfo && simAmbassy != null &&
                        DiplomacyL1Access.TryGetInstantMoraleDelta(simAmbassy,out var instant))
                        relDto.CurrentInstantMoraleDelta=instant;
                    if (relDto.WarScoreStatus=="Direct")
                    {
                        relDto.MyCurrentWarScoreExact=myCurrentWarScore;
                        relDto.TheirCurrentWarScoreExact=theirCurrentWarScore;
                        relDto.MyWarScore=relDto.MyCurrentWarScore=(float?)myCurrentWarScore;
                        relDto.TheirWarScore=relDto.TheirCurrentWarScore=(float?)theirCurrentWarScore;
                    }
                    else if (!isAtWar && hasSimContext && simRelation != null && simAmbassy != null &&
                        relDto.IsFullyKnown == true && relDto.OtherIsAlive == true &&
                        DiplomaticViewerRules.KnowsMajor(view.Meta, emb.OtherEmpireIndex) &&
                        DiplomacyL1Access.TryGetSavedWarScoresFromPreviousConflict(
                            simRelation, simAmbassy, me.EmpireIndex, emb.OtherEmpireIndex,
                            out var mySavedWs, out var theirSavedWs))
                    {
                        relDto.MySavedWarScoreFromPreviousConflictExact = mySavedWs;
                        relDto.TheirSavedWarScoreFromPreviousConflictExact = theirSavedWs;
                    }

                    // A synchronized engine indicator. Its value is not necessarily a countdown.
                    if (hasOwnWarInfo && !float.IsNaN(emb.TurnsBeforeOutOfMorale) &&
                        !float.IsInfinity(emb.TurnsBeforeOutOfMorale))
                        relDto.TurnsBeforeOutOfWarSupport = emb.TurnsBeforeOutOfMorale;

                    if (relDto.IsFullyKnown == true)
                    {
                        if (simAmbassy != null && DiplomacyL1Access.TryGetDeclareSurpriseWarThreshold(simAmbassy,out var threshold))
                            relDto.DeclareSurpriseWarMoralThreshold=threshold;
                        PopulateOpponentWarSupportParity(view.Meta, relDto, otherEmb, simRelation, simAmbassy, hasOwnWarInfo);
                    }

                    // External Trade Offers & Road/Failure Diagnostics (100% FoW-safe: fully known partners only + revealed resources only)
                    if (relDto.IsFullyKnown == true &&
                        TradeBinding.TryPartner(myExternalTrades,me.EmpireIndex,emb.OtherEmpireIndex,
                        row=>row.OtherEmpireIndex,out var et) && et.ResourceInfos!=null)
                        relDto.ExternalTrade=ReadVisibleTrade(me,et,true);

                    relDto.Conflict = DiplomacyRelationFacts.Conflict(view.Meta, emb, simAmbassy);
                    if (relDto.IsFullyKnown == true && DiplomaticViewerRules.KnowsMajor(view.Meta, emb.OtherEmpireIndex))
                        relDto.CanLaunchNuclearStrike = DiplomacyL1Access.TryCanLaunchNuclearStrikeAgainst(me.EmpireIndex, emb.OtherEmpireIndex);
                    if (relDto.IsFullyKnown == true)
                        DiplomacyActionCostFacts.FillKnownPartnerTerritoryTerms(view, relDto, gameSnap, uiGameData);

                    PopulateAgreementAndTreatyPropositions(view, relDto, emb, simRelation, gameSnap.Turn);

                    if (emb.AvailableDiplomaticActions != null)
                    {
                        string displayedForBadges = emb.CurrentState == DiplomaticStateType.VassalToExternal
                            ? emb.CurrentStateDetails.VassalToExternalSubState.ToString() : relDto.DiplomaticState;
                        bool partnerBadgesVisible = other != null && relDto.OtherIsAlive == true &&
                            relDto.IsFullyKnown == true && ReputationVisibility.FullContact(displayedForBadges) &&
                            DiplomaticViewerRules.KnowsMajor(view.Meta, i);

                        for (int a = 0; a < emb.AvailableDiplomaticActions.Length; a++)
                        {
                            var da = emb.AvailableDiplomaticActions[a];
                            if ((int)da.Action != a) continue;
                            if (relDto.IsFullyKnown != true &&
                                da.Action != Amplitude.Mercury.Data.Simulation.DiplomaticAction.IntroduceYourself) continue;
                            var failures = da.DiplomaticActionFailureFlags;
                            if (!DiplomacyL1Access.RefreshGiftButton(simRelation, me.EmpireIndex, i, da.Action, ref failures)) continue;

                            string actionName = da.Action.ToString();
                            decimal? myWarSupportGain=null,otherWarSupportGain=null;
                            bool supportKnown = simAmbassy != null && DiplomacyL1Access.TryGetActionWarSupportGains(
                                simAmbassy, da.Action, out myWarSupportGain, out otherWarSupportGain);

                            // The AI action array never writes either destination field. The player's
                            // tooltip uses a paired, conditional preview for proposals and counters.
                            DiplomacyActionCostFacts.TryGetDestinationAgreements(simRelation, da.Action,
                                view.Meta, relDto, out var destinationState, out var destinationAgreements);

                            decimal? moneyCost = DiplomacyActionCostFacts.ResolveActionMoneyCost(view.Meta, relDto, da.Action);
                            // The synchronizer already evaluates the native influence price per action.
                            // Preserve its exact zero. Do not rerun mutable formula state during a read.
                            decimal? infCost = NativeValue.ExactPrice(da.MyEmpireInfluenceCost);
                            decimal? ownInf = NativeValue.Exact(me.InfluenceStock);
                            string failureNames = failures.ToString();
                            // Native DiplomaticEmbassy.CanAfford only checks Money bribe on SignTreaty/SignAgreement and
                            // returns true for Propose* actions even when InfluenceStock < MyEmpireInfluenceCost or
                            // NotEnoughInfluence is set. Enforce exact Influence affordability here (no hardcoded costs).
                            bool canAfford = da.CanAfford &&
                                failureNames.IndexOf("NotEnoughInfluence", StringComparison.OrdinalIgnoreCase) < 0 &&
                                !(infCost.HasValue && infCost.Value > 0m && ownInf.HasValue && ownInf.Value < infCost.Value);

                            var option=new DiplomaticActionOptionDto
                            {
                                Action = actionName,
                                IsAvailable = failures == DiplomaticActionFailureFlags.None,
                                CanAfford = canAfford,
                                FailureFlags = failures.ToString(),
                                DestinationState = destinationState,
                                DestinationAgreements = destinationAgreements,
                                HasWarSupportPreview = supportKnown,
                                MoneyCost = (float?)moneyCost,
                                MoneyCostExact = moneyCost,
                                InfluenceCost = (float?)infCost,
                                InfluenceCostExact = infCost,
                                MyWarSupportGainExact=myWarSupportGain,
                                OtherWarSupportGainExact=otherWarSupportGain,
                                MyWarSupportGain=(float?)myWarSupportGain,
                                OtherWarSupportGain=(float?)otherWarSupportGain
                            };
                            DiplomacyActionCostFacts.FillActionBadgeDeltas(
                                option, simRelation, me.EmpireIndex, me.CurrentBadges,
                                other?.CurrentBadges, partnerBadgesVisible, da.Action, da);
                            if (hasSimContext &&
                                relDto.IsFullyKnown == true &&
                                relDto.OtherIsAlive==true && DiplomaticViewerRules.KnowsMajor(view.Meta,emb.OtherEmpireIndex) &&
                                (int)da.Action==a &&
                                ((dip.ExpansionActive==true && da.Action==Amplitude.Mercury.Data.Simulation.DiplomaticAction.DeclareSurpriseWar) ||
                                 (da.Action==Amplitude.Mercury.Data.Simulation.DiplomaticAction.ProposeEndWarTreaty)))
                                DiplomacyL1Access.ReadActionPreview(option,da.Action,me.EmpireIndex,emb.OtherEmpireIndex,
                                    simRelation,simAmbassy,hasOwnWarInfo && relDto.WarScoreStatus=="Direct");
                            relDto.AvailableActions.Add(option);
                        }
                    }

                    // v0.6.5 (P1-2 / SRC-020/021/022): viewer-embassy leverage actions, bribe prices and grievance
                    // opportunities, all copied from the viewer's own AI embassy snapshot (the engine fills them from
                    // L1 with exactly the values of the human diplomacy screen). Unreadable sub-arrays stay empty.
                    DiplomacyRelationFacts.FillViewerEmbassyFacts(relDto, emb, gameSnap.Turn, dip.ExpansionActive);
                    if (relDto.IsFullyKnown == true && dip.ExpansionActive==true && hasSimContext && simAmbassy!=null &&
                        emb.OwnerEmpireIndex==me.EmpireIndex && relDto.OtherEmpireIndex==emb.OtherEmpireIndex)
                        relDto.LeverageUsedThisTurn=DiplomacyL1Access.LeverageUsedInTurn(simAmbassy,gameSnap.Turn);
                    ConsulateFacts.Agreements(view,relDto,emb);
                    DiplomacyRelationFacts.FillViewerEmbassyGrievanceMetadata(relDto, me, view.Meta, simRelation, simAmbassy, dip.ExpansionActive);

                    if (relDto.IsFullyKnown == true)
                    {
                        FillGiftCandidates(view, relDto);
                        FillCurrentGift(view, relDto, simRelation);
                    }
                    // The diplomacy screen checks IsFullyKnown using the displayed state.
                    // A vassal's relationship to outsiders uses its visible substate.
                    if (other!=null && relDto.OtherIsAlive==true && DiplomaticViewerRules.KnowsMajor(view.Meta,i))
                    {
                        string displayed=emb.CurrentState==DiplomaticStateType.VassalToExternal
                            ? emb.CurrentStateDetails.VassalToExternalSubState.ToString() : relDto.DiplomaticState;
                        if (relDto.IsFullyKnown==true && ReputationVisibility.FullContact(displayed))
                            relDto.PublicReputation=SandboxAccess.Reputation(view.Meta,relDto,other.CurrentBadges,displayed);
                    }
                    dip.MajorRelations.Add(relDto);
                }
            }

            // Only after the buyer's visible market rows for this frame have been read.
            TradeBinding.BindImportPrices(view);

            // Grievances
            if (me.DiplomaticGrievances.Data != null && me.DiplomaticGrievances.Length > 0)
            {
                bool[] grievanceValidity = GrievanceHelperAccess.TryReadValidity(me.DiplomaticGrievances);
                var obsoleteGainCache = new Dictionary<int, decimal?>();
                for (int i = 0; i < me.DiplomaticGrievances.Length && i < me.DiplomaticGrievances.Data.Length; i++)
                {
                    var g = me.DiplomaticGrievances[i];
                    if (!g.IsAllocated || g.PoolAllocationIndex != i || g.MyEmpireIndex != me.EmpireIndex || g.TurnWhenObserved > gameSnap.Turn ||
                        !DiplomaticViewerRules.CanReadGrievancePartner(view, g.OtherEmpireIndex)) continue;
                    // DemandGain only carries { GainGuid, GainParam, GainParamName }. GainParam is a territory index ONLY
                    // for DemandGainType.Territory, and even then the engine resolves it through GainGuid
                    // (PresentationData.GetTerritoryIndexFor, exactly what the human grievance tooltip does) — GainParam is
                    // not the territory index. For Money, GainParam is the money amount; for ForceCivic/ForceReligion/
                    // DiplomaticAction it is an enum/param id. Treating it as a territory unconditionally produced the
                    // audited "Terr=#100 (non-existent)" bug.
                    string gainTypeName = g.DemandGainType.ToString();
                    string rawGainParamName = StaticString.IsNullOrEmpty(g.DemandGain.GainParamName) ? string.Empty : g.DemandGain.GainParamName.ToString();
                    string gainParamName = GrievanceIdentity.WireGainParamName(gainTypeName, rawGainParamName);
                    int targetTerritoryIndex = -1;
                    int? moneyValue = null;
                    if (g.DemandGainType == DemandGainType.Territory)
                    {
                        if (ResolveDemandGainTerritoryIndex(view, uiGameData, g.DemandGain.GainGuid) is int gTerrIdx)
                            targetTerritoryIndex = gTerrIdx;
                    }
                    else if (g.DemandGainType == DemandGainType.Money)
                        moneyValue = g.DemandGain.GainParam;

                    bool tileExplored = g.TileIndex >= 0 && worldSnap?.Tiles != null && g.TileIndex < worldSnap.Tiles.Length &&
                        worldSnap.WorldWidth > 0 && gameSnap.IsPositionExploredFor(g.TileIndex, me.EmpireIndex);
                    dip.Grievances.Add(GrievanceIdentity.Bind(view,new GrievanceDto
                    {
                        Index = g.PoolAllocationIndex, AggrievedEmpireIndex = g.MyEmpireIndex, OffenderEmpireIndex = g.OtherEmpireIndex,
                        GrievanceType = g.GrievanceType.ToString(),
                        Status = g.Renounced ? "Renounced" : (g.OverridedByDemand ? "Superseded" : "Active"),
                        LinkedDemandIndex = g.DemandIndex, Renounced = g.Renounced, OverridedByDemand = g.OverridedByDemand,
                        TargetTerritoryIndex = targetTerritoryIndex, TargetGainType = gainTypeName,
                        TargetGainParamName = gainParamName,
                        MoneyValue = moneyValue, MoneyValueExact = moneyValue, TurnCreated = g.TurnWhenObserved, MaxDuration = g.MaxDuration,
                        IsCurrentlyValid = grievanceValidity != null && i < grievanceValidity.Length ? (bool?)grievanceValidity[i] : null,
                        ObsoleteGainExact = GrievanceHelperAccess.TryReadObsoleteGain(me.EmpireIndex, g.OtherEmpireIndex, obsoleteGainCache),
                        OriginalOffenderEmpireIndex = g.OriginalOffenderIndex >= 0 && (g.OriginalOffenderIndex == me.EmpireIndex ||
                            DiplomaticViewerRules.KnowsMajor(view.Meta, g.OriginalOffenderIndex)) ? (int?)g.OriginalOffenderIndex : null,
                        OriginalVictimEmpireIndex = g.OriginalVictimIndex >= 0 && (g.OriginalVictimIndex == me.EmpireIndex ||
                            DiplomaticViewerRules.KnowsMajor(view.Meta, g.OriginalVictimIndex)) ? (int?)g.OriginalVictimIndex : null,
                        TileIndex = tileExplored ? (int?)g.TileIndex : null,
                        Column = tileExplored ? (int?)(g.TileIndex % worldSnap.WorldWidth) : null,
                        Row = tileExplored ? (int?)(g.TileIndex / worldSnap.WorldWidth) : null
                    },(ulong)g.EntityGUID,g.DemandGain.GainGuid,g.DemandGain.GainParam,rawGainParamName));
                }
            }

            // Each side's active list belongs to one embassy. A damaged list for A-B
            // must neither publish a partial bundle nor remove unrelated A-C claims.
            if (gameSnap.MajorEmpires != null)
            {
                for (int oi = 0; oi < gameSnap.MajorEmpires.Length; oi++)
                {
                    var otherEmp = gameSnap.MajorEmpires[oi];
                    if (otherEmp == null || !otherEmp.IsAlive || otherEmp.EmpireIndex == me.EmpireIndex) continue;
                    if (!DiplomaticViewerRules.KnowsMajor(view.Meta, otherEmp.EmpireIndex)) continue;
                    int peer=otherEmp.EmpireIndex;
                    var context=dip.MajorRelations.Find(r=>r.OtherEmpireIndex==peer)?.Conflict;
                    if (context==null)continue;
                    var pair=new List<DemandDto>();
                    context.DemandSourcesRead=AppendMajorDemandsForViewer(pair,me,peer,view,uiGameData) &&
                        AppendMajorDemandsForViewer(pair,otherEmp,me.EmpireIndex,view,uiGameData);
                    if (context.DemandSourcesRead==true)dip.Demands.AddRange(pair);
                }
            }

            foreach (var partner in dip.MajorRelations)
                partner.GrievanceOpportunities?.RemoveAll(op=>!DiplomaticViewerRules.MatchesGrievance(view,partner.OtherEmpireIndex,op));

            // Surrender propositions (full selectable territories, demands, money retribution & vassalization terms)
            foreach (var relation in dip.MajorRelations)
            {
                    int otherParty=relation.OtherEmpireIndex;
                    if (relation.IsAtWar!=true || !DiplomaticViewerRules.KnowsMajor(view.Meta,otherParty))continue;
                    bool read=DiplomacyL1Access.TryTerms(me.EmpireIndex,otherParty,out var sp);
                    if (relation.Conflict!=null && relation.Conflict.RelationState==nameof(DiplomaticStateType.War))
                        relation.Conflict.SurrenderSlotsRead=read;
                    // Preserve independently read terms for the panel. Missing sibling slots
                    // still prevent treating a disappearance as a negotiation receipt.
                    foreach (var entry in sp)
                    {
                        var row=DiplomacyL1Access.ProjectTerms(view,entry.Row,entry.Slot,entry.Receives);
                        if (row==null)
                        {
                            if (relation.Conflict!=null)relation.Conflict.SurrenderSlotsRead=false;
                            continue;
                        }
                        dip.SurrenderPropositions.Add(row);
                        // DiplomaticEmpireSummary.IsForcedSurrenderPending checks
                        // this seat's forced editor and CurrentPropositionStatus.
                        if (entry.Slot=="ForcedOtherToSurrenderProposition" &&
                            entry.Row.CurrentPropositionStatus==TreatyStatus.None && row.EmpireToFill==me.EmpireIndex)
                            view.Meta.MandatoryTurnBlockers.Add(new MandatoryBlockerDto
                            {
                                Category="SurrenderTerms", ReferenceId=otherParty.ToString(),
                                Description=$"Your forced surrender terms with E{otherParty} need review."
                            });
                    }
            }
            DiplomacyActionCostFacts.ApplyPostDemandGiftAndSurrenderFacts(view);
            ExtractViewerVassalAndLiegeTribute(view, me, gameSnap);
            // A visible unit or battle participant can remain in the military view before contact.
            // It does not grant access to an unseen people's treaty book, age or patronage pool.
            if (gameSnap.MinorEmpires != null)
            {
                for (int i = 0; i < gameSnap.MinorEmpires.Length; i++)
                {
                    var minor = gameSnap.MinorEmpires[i];
                    if (minor == null || !minor.IsAlive) continue;
                    bool met = (minor.MajorEmpireMet & me.EmpireBits) != 0;
                    if (!met || minor.RelationPerMajorEmpire == null || me.EmpireIndex < 0 ||
                        me.EmpireIndex >= minor.RelationPerMajorEmpire.Length) continue;

                    bool hasL1Minor = MinorLifecycleL1.TryRead(minor.EmpireIndex, me.EmpireIndex, out bool simPeaceful, out FixedPoint simLifeTurns);
                    var uiMinor = hasL1Minor ? (EmpireInfo?)null : TryGetEmpireInfo(uiGameData, minor.EmpireIndex);
                    FixedPoint? lifeTurns = hasL1Minor ? (FixedPoint?)simLifeTurns : (uiMinor.HasValue ? (FixedPoint?)uiMinor.Value.RemainingLifeTimeInTurns : null);
                    var mDto = new MinorFactionRelationDto
                    {
                        MinorEmpireIndex = minor.EmpireIndex,
                        Name = minor.EmpireName ?? string.Empty,
                        Status = minor.Status.ToString(),
                        EraIndex = minor.EraIndex,
                        IsPeaceful = hasL1Minor ? (bool?)simPeaceful : uiMinor?.IsPeaceful,
                        RemainingLifeTurns = lifeTurns.HasValue ? NativeValue.Price(lifeTurns.Value) : null,
                        RemainingLifeTurnsExact = lifeTurns.HasValue ? NativeValue.ExactPrice(lifeTurns.Value) : null
                    };

                    if (minor.RelationPerMajorEmpire != null && me.EmpireIndex < minor.RelationPerMajorEmpire.Length)
                    {
                        // AI.Data.MinorToMajorRelation (mirrored 1:1 from Simulation.MinorToMajorRelation by the engine's
                        // MinorToMajorRelation.Synchronize pass). MinorPatronageSnapshot is E0-only and is NOT used here.
                        var r = minor.RelationPerMajorEmpire[me.EmpireIndex];
                        mDto.MyPatronageStock = NativeValue.Number(r.PatronageStock);
                        mDto.MyPatronageStockExact = NativeValue.Exact(r.PatronageStock);
                        mDto.MyPatronageNet = NativeValue.Number(r.PatronageNet);
                        mDto.MyPatronageNetExact = NativeValue.Exact(r.PatronageNet);
                        mDto.MyPatronageShare = NativeValue.Number(r.PatronageShare);
                        mDto.MyPatronageShareExact = NativeValue.Exact(r.PatronageShare);
                        // Denominator fix (audited "MyPatronage=6/5"): PatronageNetsSum is the sum of NET streams, not the
                        // patronage pool. The human panel ratio is Stock / PatronageTotal, so use the relation's
                        // PatronageTotal (engine: MinorToMajorRelation.MinorPatronageTotal) instead.
                        mDto.TotalPatronage = NativeValue.Number(r.PatronageTotal);
                        mDto.TotalPatronageExact = NativeValue.Exact(r.PatronageTotal);
                        mDto.SameReligion = r.MarkedAsSameReligion;
                        mDto.InInfluenceZone = r.MarkedAsInInfluenceZone;
                        mDto.CurrentPermission = r.CurrentPermission.ToString();
                        ReadMinorTreatyRules(mDto, minor, r);

                        // Current investment tiers + turn they began (MinorToMajorRelation.Money/InfluenceInvestmentLevel),
                        // plus the per-tier costs the player pays (MinorPatronageInvestmentInfo[]; slot 0=None is zero and
                        // slots 1/2/3 are Low/Medium/High, matching the engine's SynchronizeInvestmentInfo layout).
                        mDto.MoneyInvestmentLevel = (int)r.MoneyInvestmentLevel;
                        mDto.InfluenceInvestmentLevel = (int)r.InfluenceInvestmentLevel;
                        mDto.MoneyInvestmentTurnBegin = SocietyRead.Count(r.MoneyInvestmentTurnBegin);
                        mDto.InfluenceInvestmentTurnBegin = SocietyRead.Count(r.InfluenceInvestmentTurnBegin);

                        var moneyInfoPerLevel = r.MoneyInvestmentInfoPerLevel;
                        AddViewerInvestmentTiers(mDto, "Money", moneyInfoPerLevel);
                        AddViewerInvestmentTiers(mDto, "Influence", r.InfluenceInvestmentInfoPerLevel);
                        if (moneyInfoPerLevel != null)
                        {
                            int lowSlot = (int)PatronageDefinition.PatronageInvestment.Low;
                            int mediumSlot = (int)PatronageDefinition.PatronageInvestment.Medium;
                            int highSlot = (int)PatronageDefinition.PatronageInvestment.High;
                            if (lowSlot < moneyInfoPerLevel.Length)
                                mDto.LowMoneyPatronageCost = NativeValue.Price(moneyInfoPerLevel[lowSlot].Cost);
                            if (mediumSlot < moneyInfoPerLevel.Length)
                                mDto.MediumMoneyPatronageCost = NativeValue.Price(moneyInfoPerLevel[mediumSlot].Cost);
                            if (highSlot < moneyInfoPerLevel.Length)
                                mDto.HighMoneyPatronageCost = NativeValue.Price(moneyInfoPerLevel[highSlot].Cost);
                        }

                        var influenceInfoPerLevel = r.InfluenceInvestmentInfoPerLevel;
                        if (influenceInfoPerLevel != null)
                        {
                            int lowSlot = (int)PatronageDefinition.PatronageInvestment.Low;
                            int mediumSlot = (int)PatronageDefinition.PatronageInvestment.Medium;
                            int highSlot = (int)PatronageDefinition.PatronageInvestment.High;
                            if (lowSlot < influenceInfoPerLevel.Length)
                                mDto.LowInfluencePatronageCost = NativeValue.Price(influenceInfoPerLevel[lowSlot].Cost);
                            if (mediumSlot < influenceInfoPerLevel.Length)
                                mDto.MediumInfluencePatronageCost = NativeValue.Price(influenceInfoPerLevel[mediumSlot].Cost);
                            if (highSlot < influenceInfoPerLevel.Length)
                                mDto.HighInfluencePatronageCost = NativeValue.Price(influenceInfoPerLevel[highSlot].Cost);
                        }

                        DiplomacyL1Access.RefreshTreaties(mDto,me.EmpireIndex);

                        // Applied patronage level is only available from L1 Simulation.MinorToMajorRelation
                        // (PatronageLevelApplied). The global empire index is used because the AI snapshot's minor array
                        // order is AI-entity registration order, not Sandbox.MinorEmpires order. Null means "not readable
                        // this frame" instead of a misleading 0.
                        int patronageLevelApplied;
                        mDto.PatronageLevelApplied = DiplomacyL1Access.TryGetPatronageLevelApplied(minor.EmpireIndex, me.EmpireIndex, out patronageLevelApplied)
                            ? SocietyRead.Count(patronageLevelApplied)
                            : null;
                    }
                    PopulateMinorExtendedFacts(view, me, minor, mDto, gameSnap);

                    // Meeting a people does not reveal their land. Reuse the viewer's map projection.
                    mDto.TerritoryIndices.AddRange(DiplomaticViewerRules.KnownMinorTerritories(view, minor.EmpireIndex));

                    PopulateMinorArmyInteractions(view, me, minor, mDto, gameSnap, worldSnap);

                    dip.KnownMinorFactions.Add(mDto);
                }
            }
            PopulateMinorExternalTrades(view, me, gameSnap, myExternalTrades);

            if (dip.ExpansionActive==true && view.Map.HexTilesIncluded)
                dip.Demilitarization=ConsulateFacts.Zones(view,me);

            dip.InternationalCongress = CongressFacts.Read(view.Meta,me,view);
        }

        // TradeController.Synchronize returns without clearing the previous
        // prices/counts when the relation has disappeared. Match the live
        // TradeViewMarketTab.ShouldShowEmpire gate before touching the array.
        private static class MarketVisibility
        {
            private static readonly System.Reflection.FieldInfo Hidden =
                Type.GetType("Amplitude.Mercury.UI.TradeViewMarketTab, Assembly-CSharp", false)?
                    .GetField("HideEmpireFlags",System.Reflection.BindingFlags.Static |
                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);

            internal static ulong? Read()
            {
                try
                {
                    if (Hidden?.GetValue(null) is Amplitude.Mercury.Interop.TradeFailureFlags mask)
                        return (ulong)mask;
                }
                catch (System.Exception) { CaptureDiagnostics.Unavailable(); }
                return null;
            }
        }

        // Use the same player ledger for display and the final order check.
        // Re-read the full set, as a category order also buys newly offered resources.
        internal static TradePartnerStateDto ReadVisibleTrade(AIEmpire me,ExternalTradeInfo et,bool localize)
        {
            if (me==null || me.EmpireIndex==et.OtherEmpireIndex || et.ResourceInfos==null ||
                !TradeBinding.VisibleInMarket((ulong)et.TradeFailureFlags,MarketVisibility.Read()))return null;
            var dataSnap=AISnapshots.Data;
            var tradeDto = ReadLinkQuote(et,me);

            if (et.ResourceInfos != null)
            {
                for (int rIdx = 0; rIdx < et.ResourceInfos.Length; rIdx++)
                {
                    var ri = et.ResourceInfos[rIdx];
                    if (ri.AvailableCount <= 0 && ri.PurchasedCount <= 0 && ri.OtherPurchasedCount <= 0 && ri.SharedCount <= 0)
                        continue;

                    string rawResName = ((ResourceType)rIdx).ToString();
                    string defResName;
                    bool isStrategic;
                    if (dataSnap?.Resources != null && rIdx < dataSnap.Resources.Length && dataSnap.Resources[rIdx].Definition != null)
                    {
                        defResName = dataSnap.Resources[rIdx].Definition.Name.ToString();
                        isStrategic = dataSnap.Resources[rIdx].IsStrategic;
                    }
                    else if (me.Resources != null && rIdx < me.Resources.Length && !StaticString.IsNullOrEmpty(me.Resources[rIdx].Name))
                    {
                        defResName = me.Resources[rIdx].Name.ToString();
                        isStrategic = me.Resources[rIdx].IsStrategic;
                    }
                    else continue;

                    // Anti-cheat FoW: never leak unappeared future-era strategic resources
                    if (!HasResourceAppearedForEmpire(me, defResName))
                        continue;

                    string locRes = localize ? LocalizationResolver.LocalizeKey(defResName,defResName) : null;
                    var offer = new TradedResourceOfferDto
                    {
                        ResourceType = rawResName,
                        ResourceName = defResName,
                        LocalizedName = locRes,
                        IsStrategic = isStrategic,
                        AvailableCount = ri.AvailableCount,
                        PurchasedCount = ri.PurchasedCount,
                        AffordableCount = ri.AffordableCount,
                        SharedCount = ri.SharedCount,
                        OtherPurchasedCount = ri.OtherPurchasedCount,
                        MoneyCostExact = NativeValue.ExactPrice(ri.MoneyCost),
                        MoneyCost = NativeValue.Price(ri.MoneyCost),
                        IncreaseTradeFailures = ri.IncreaseTradeFailures.ToString(),
                        DecreaseTradeFailures = ri.DecreaseTradeFailures.ToString()
                    };
                    tradeDto.Offers.Add(offer);

                }
            }
            return tradeDto;
        }

        internal static TradePartnerStateDto ReadLinkQuote(Amplitude.Mercury.Interop.ExternalTradeInfo et,AIEmpire me)
        {
            var link=new TradePartnerStateDto
            {
                LuxuryCatalogVisible=MarketCategoryVisible(me,ResourceCategory.Luxury),
                StrategicCatalogVisible=MarketCategoryVisible(me,ResourceCategory.Strategic),
                TradeFailureFlags=et.TradeFailureFlags.ToString(), RoadStatus=et.RoadStatus.ToString(),
                IsLuxuryTradeAllowed=et.IsLuxuryTradeAllowed, IsStrategicTradeAllowed=et.IsStrategicTradeAllowed,
                CurrentUpkeepExact=NativeValue.Exact(et.CurrentUpkeep), CurrentUpkeep=NativeValue.Number(et.CurrentUpkeep),
                BaseUpkeepExact=NativeValue.Exact(et.BaseUpkeep), BaseUpkeep=NativeValue.Number(et.BaseUpkeep)
            };
            // The engine evaluates all four variations from UpkeepPreview.
            // An overflowing missing FixedPoint basis invalidates the whole group.
            // Preserve signed readings and true zero for an available group.
            link.UpkeepPreviewExact=NativeValue.Exact(et.UpkeepPreview);
            link.HasUpkeepPreview=link.UpkeepPreviewExact.HasValue;
            if (link.HasUpkeepPreview==true)
            {
                link.IncreaseResourceUpkeepExact=NativeValue.Exact(et.IncreaseResourceUpkeep);
                link.DecreaseResourceUpkeepExact=NativeValue.Exact(et.DecreaseResourceUpkeep);
                if (link.LuxuryCatalogVisible==true)
                    link.BuyAllLuxuriesUpkeepExact=NativeValue.Exact(et.BuyAllLuxuriesUpkeep);
                if (link.StrategicCatalogVisible==true)
                    link.BuyAllStrategicsUpkeepExact=NativeValue.Exact(et.BuyAllStrategicsUpkeep);
            }
            link.UpkeepPreview=(float?)link.UpkeepPreviewExact;
            link.IncreaseResourceUpkeep=(float?)link.IncreaseResourceUpkeepExact;
            link.DecreaseResourceUpkeep=(float?)link.DecreaseResourceUpkeepExact;
            link.BuyAllLuxuriesUpkeep=(float?)link.BuyAllLuxuriesUpkeepExact;
            link.BuyAllStrategicsUpkeep=(float?)link.BuyAllStrategicsUpkeepExact;
            return link;
        }

        internal static bool HasSynchronousTerritoryLookup() =>
            WorldL1Pools.TryGetTerritoryInfo(0, out _, out _) || (AISnapshots.World != null && AISnapshots.World.Territories != null && AISnapshots.World.Territories.Length > 0);

        // Resolves DemandGain.GainGuid via synchronous L1 World.TerritoryInfo (WorldL1Pools), then
        // AISnapshots.World.Territories, falling back to PresentationData only when L1/AI tables are unavailable.
        internal static int? ResolveDemandGainTerritoryIndex(EmpireCompleteHumanView view, Amplitude.Mercury.Interop.GameSnapshot.Data uiGameData, ulong gainGuid)
        {
            var explored = view?.Map?.ExploredTerritories;
            if (gainGuid == 0UL || explored == null || explored.Count == 0) return null;
            try
            {
                bool anyL1Read = false;
                for (int i = 0; i < explored.Count; i++)
                {
                    var t = explored[i];
                    if (t == null || t.TerritoryIndex < 0) continue;
                    if (!WorldL1Pools.TryGetTerritoryInfo(t.TerritoryIndex, out var l1Row, out bool l1Avail)) { if (!l1Avail) break; continue; }
                    anyL1Read = true;
                    if (l1Row.GUID == gainGuid) return SocietyVisibility.Explored(view, t.TerritoryIndex) ? (int?)t.TerritoryIndex : null;
                }
                if (anyL1Read) return null;
                var aiTerrs = AISnapshots.World?.Territories;
                if (aiTerrs != null && aiTerrs.Length > 0)
                {
                    bool anyAiRead = false;
                    for (int i = 0; i < aiTerrs.Length; i++)
                    {
                        var t = aiTerrs[i];
                        if (t == null) continue;
                        anyAiRead = true;
                        if (t.SimulationEntityGUID == gainGuid || t.Info.GUID == gainGuid)
                            return SocietyVisibility.Explored(view, (int)t.TerritoryIndex) ? (int?)t.TerritoryIndex : null;
                    }
                    if (anyAiRead) return null;
                }
                if (uiGameData == null) return null;
                int territoryIndex = uiGameData.GetTerritoryIndexFor(gainGuid);
                return SocietyVisibility.Explored(view, territoryIndex) ? (int?)territoryIndex : null;
            }
            catch { SocietyRead.Unavailable(); return null; }
        }

        internal static bool AppendMajorDemandsForViewer(
            List<DemandDto> targetList,
            AIEmpire ownerEmpire,int target,
            EmpireCompleteHumanView view,
            Amplitude.Mercury.Interop.GameSnapshot.Data uiGameData,
            Dictionary<int,DemandDto> nativeRows=null,string loadScope=null)
        {
            var viewer=view?.Meta;
            if (targetList==null || ownerEmpire==null || !DiplomaticViewerRules.CanReadDemand(viewer,
                ownerEmpire.EmpireIndex,ownerEmpire.EmpireIndex,target) || !ownerEmpire.IsAlive ||
                ownerEmpire.EmbassiesByEmpireIndex==null || target>=ownerEmpire.EmbassiesByEmpireIndex.Length)return false;
            var embassy=ownerEmpire.EmbassiesByEmpireIndex[target];
            if (embassy==null || !DiplomaticViewerRules.BoundContact(ownerEmpire.EmpireIndex,target,
                embassy.OwnerEmpireIndex,embassy.OtherEmpireIndex,embassy.IsKnown))return false;
            // UI.DiplomaticCrisisPanel_DemandsPanel.Refresh and OtherAcceptMyDemands
            // consume this exact prefix. The allocator and the spare tail may hold
            // unrelated claims. Never scan either of them to find extra terms.
            var active=embassy.OnGoingDemands;
            int count=active.DemandIndexesCount;
            if (count<0 || (count>0 && (active.DemandIndexes==null || count>active.DemandIndexes.Length)))return false;
            if (count==0)return true;
            var pool=ownerEmpire.DiplomaticDemands;
            if (count>pool.Length || (pool.Length>0 && (pool.Data==null || pool.Length>pool.Data.Length)))return false;
            var projected=new List<DemandDto>();
            var selectors=new HashSet<int>();
            var slots=new HashSet<int>();
            for (int n=0;n<count;n++)
            {
                int i=active.DemandIndexes[n];
                if (i<0 || i>=pool.Length || !slots.Add(i) || nativeRows?.ContainsKey(i)==true)return false;
                var d=pool[i];
                if (!d.IsAllocated || d.PoolAllocationIndex!=i || d.MyEmpireIndex!=ownerEmpire.EmpireIndex ||
                    d.OtherEmpireIndex!=target || d.CreationTurn<0 || d.CreationTurn>viewer.Turn)return false;
                string gainTypeName = d.DemandGainType.ToString();
                string gainParamName = GrievanceIdentity.WireGainParamName(gainTypeName,
                    StaticString.IsNullOrEmpty(d.DemandGain.GainParamName) ? string.Empty : d.DemandGain.GainParamName.ToString());
                int targetTerritoryIndex = -1;
                int? moneyValue = null;
                if (d.DemandGainType == DemandGainType.Territory)
                {
                    if (ResolveDemandGainTerritoryIndex(view, uiGameData, d.DemandGain.GainGuid) is int dTerrIdx)
                        targetTerritoryIndex = dTerrIdx;
                }
                else if (d.DemandGainType == DemandGainType.Money)
                    moneyValue = d.DemandGain.GainParam;

                var row=new DemandDto
                {
                    InitiatorEmpireIndex = d.MyEmpireIndex,
                    TargetEmpireIndex = d.OtherEmpireIndex,
                    GrievanceType = d.GrievanceType.ToString(),
                    Status = d.Validity ? "Valid" : "Invalid",
                    TargetTerritoryIndex = targetTerritoryIndex,
                    TargetGainType = gainTypeName,
                    TargetGainParamName = gainParamName,
                    MoneyValue = moneyValue, MoneyValueExact = moneyValue,
                    TurnCreated = d.CreationTurn,
                    GrievanceCount = d.GrievanceCount,
                    ConversionGain = d.Validity ? null : NativeValue.Number(d.ConversionValidityGain),
                    ConversionGainExact = d.Validity ? null : NativeValue.Exact(d.ConversionValidityGain)
                };
                if (!DemandIdentity.Bind(viewer,row,i,loadScope??SnapshotSyncHook.CacheKey) ||
                    !selectors.Add(row.Index))return false;
                projected.Add(row);
            }
            if (nativeRows!=null)
                for (int n=0;n<count;n++)nativeRows.Add(active.DemandIndexes[n],projected[n]);
            // Never preserve the foreign pool's enumeration order.
            if (ownerEmpire.EmpireIndex!=viewer.EmpireIndex)projected.Sort((a,b)=>a.Index.CompareTo(b.Index));
            targetList.AddRange(projected);
            return true;
        }

        private static bool IsTargetNotVisible(ArmyActionFailureFlags flags) =>
            (flags.FirstFailureFlags & ArmyActionFailureFlags_Part1.TargetNotVisible) != 0;

        private static AgreementLevelsDto ReadAgreementLevels(Agreements levels) => new AgreementLevelsDto
        {
            Military=levels.MilitaryAgreementLevel.ToString(),Economical=levels.EconomicalAgreementLevel.ToString(),
            Cultural=levels.CulturalAgreementLevel.ToString(),Information=levels.InformationAgreementLevel.ToString()
        };

        private static class GrievanceHelperAccess
        {
            private static readonly Type SimMajor = HarmonyLib.AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
            private static readonly Type Helper = HarmonyLib.AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticGrievanceHelper");
            private static readonly System.Reflection.MethodInfo FillValidity = Helper == null ? null :
                HarmonyLib.AccessTools.Method(Helper, "FillDiplomaticGrievancesValidityArray",
                    new[] { typeof(ArrayWithFrame<DiplomaticGrievanceInfo>), typeof(bool[]).MakeByRefType() });
            private static readonly System.Reflection.MethodInfo ComputeObsolete = Helper == null || SimMajor == null ? null :
                HarmonyLib.AccessTools.Method(Helper, "ComputeObsoleteGain", new[] { SimMajor, SimMajor });
            internal static bool[] TryReadValidity(ArrayWithFrame<DiplomaticGrievanceInfo> infos)
            {
                if (!SnapshotSyncHook.IsOnSandboxSyncThread || FillValidity==null || infos.Data==null || infos.Length<0 || infos.Length>infos.Data.Length) return null;
                try
                {
                    // The human relation detail invokes this same helper. It reads the length
                    // of the supplied array before resizing it. Preserve sparse pool indices.
                    object[] args={infos,Array.Empty<bool>()};
                    FillValidity.Invoke(null,args);
                    if (args[1] is bool[] flags && flags.Length==infos.Length) return flags;
                }
                catch (Exception) { SocietyRead.Unavailable(); }
                return null;
            }

            internal static decimal? TryReadObsoleteGain(int viewer, int other, Dictionary<int, decimal?> cache)
            {
                if (cache.TryGetValue(other, out var cached)) return cached;
                if (!SnapshotSyncHook.IsOnSandboxSyncThread) return null;
                decimal? val = null;
                try
                {
                    var simMe = ComputeObsolete == null ? null : SandboxAccess.TryGetSimMajorEmpire(viewer);
                    var simOther = simMe == null ? null : SandboxAccess.TryGetSimMajorEmpire(other);
                    if (simOther != null && ComputeObsolete.Invoke(null, new[] { simMe, simOther }) is FixedPoint fp)
                        val = NativeValue.ExactPrice(fp);
                }
                catch { SocietyRead.Unavailable(); }
                return cache[other] = val;
            }
        }

        private static class MinorLifecycleL1
        {
            private static readonly Type MinorType = DiplomacyL1Access.SimMinorEmpireType;
            private static readonly System.Reflection.FieldInfo FiIsPeaceful = MinorType != null ? HarmonyLib.AccessTools.Field(MinorType, "IsPeaceful") : null;
            private static readonly System.Reflection.FieldInfo FiRemainingLifeTime = MinorType != null ? HarmonyLib.AccessTools.Field(MinorType, "RemainingLifeTime") : null;
            private static readonly System.Reflection.FieldInfo FiMinorFactionStatus = MinorType != null ? HarmonyLib.AccessTools.Field(MinorType, "MinorFactionStatus") : null;
            internal static bool TryRead(int minorEmpireIndex, int viewerEmpireIndex, out bool isPeaceful, out FixedPoint remainingLifeTurns)
            {
                isPeaceful = false; remainingLifeTurns = (FixedPoint)(-1);
                if (FiIsPeaceful == null || FiRemainingLifeTime == null || FiMinorFactionStatus == null ||
                    !DiplomacyL1Access.TryGetSimMinorAndViewerRelation(minorEmpireIndex, viewerEmpireIndex, out var simMinor, out _) || simMinor == null) return false;
                try
                {
                    if (!(FiIsPeaceful.GetValue(simMinor) is bool peaceful) || !(FiMinorFactionStatus.GetValue(simMinor) is MinorFactionStatuses status) ||
                        !(FiRemainingLifeTime.GetValue(simMinor) is FixedPoint remaining)) return false;
                    isPeaceful = peaceful; remainingLifeTurns = status != MinorFactionStatuses.Inactive ? remaining : (FixedPoint)(-1);
                    return true;
                }
                catch { SocietyRead.Unavailable(); return false; }
            }
        }
    }
}
