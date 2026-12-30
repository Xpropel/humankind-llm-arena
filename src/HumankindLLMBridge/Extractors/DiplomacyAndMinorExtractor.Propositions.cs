using System;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AIMinorEmpire = Amplitude.Mercury.Interop.AI.Entities.MinorEmpire;
using AIEmbassy = Amplitude.Mercury.Interop.AI.Data.DiplomaticEmbassy;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        private struct PropositionSnapshot
        {
            internal bool HasAgreement;
            internal AgreementCategory AgreementCategory;
            internal PropositionDetail Agreement;

            internal bool HasTreaty;
            internal TreatyType TreatyType;
            internal PropositionDetail Treaty;

            internal bool HasCrisis;
            internal string CrisisStatus;
            internal int LastRefuserEmpireIndex;
            internal int InternationalCrisisWinnerEmpireIndex;
        }

        private struct PropositionDetail
        {
            internal TreatyStatus Status;
            internal int InitiatorEmpireIndex;
            internal int SignerEmpireIndex;
            internal int TurnWhenProposed;
            internal int TurnWhenRefused;
            internal FixedPoint Bribe;
        }

        // Reads viewer-bound live L1 BaseDiplomaticState proposition & crisis fields so mid-turn
        // action-triggered views reflect proposed/countered/refused/signed transitions immediately
        // instead of lagging behind the AI DiplomaticRelation snapshot.
        private static class LivePropositionsL1
        {
            private static readonly Type RelType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticRelation");
            private static readonly FieldInfo FiLeft = RelType == null ? null : AccessTools.Field(RelType, "LeftEmpireIndex");
            private static readonly FieldInfo FiRight = RelType == null ? null : AccessTools.Field(RelType, "RightEmpireIndex");
            private static readonly FieldInfo FiState = RelType == null ? null : AccessTools.Field(RelType, "DiplomaticState");

            private static readonly FieldInfo FiStateAgreement = FiState == null ? null : AccessTools.Field(FiState.FieldType, "CurrentAgreementsInfo");
            private static readonly FieldInfo FiStateTreaty = FiState == null ? null : AccessTools.Field(FiState.FieldType, "CurrentTreatyInfo");
            private static readonly FieldInfo FiStateCrisis = FiState == null ? null : AccessTools.Field(FiState.FieldType, "Crisis");

            private static readonly FieldInfo FiAgCategory = FiStateAgreement == null ? null : AccessTools.Field(FiStateAgreement.FieldType, "Category");
            private static readonly FieldInfo FiAgProp = FiStateAgreement == null ? null : AccessTools.Field(FiStateAgreement.FieldType, "PropositionInfo");

            private static readonly FieldInfo FiTreatyType = FiStateTreaty == null ? null : AccessTools.Field(FiStateTreaty.FieldType, "TreatyType");
            private static readonly FieldInfo FiTreatyProp = FiStateTreaty == null ? null : AccessTools.Field(FiStateTreaty.FieldType, "PropositionInfo");

            private static readonly Type PropType = FiAgProp != null ? FiAgProp.FieldType : (FiTreatyProp != null ? FiTreatyProp.FieldType : null);
            private static readonly FieldInfo FiPropStatus = PropType == null ? null : AccessTools.Field(PropType, "Status");
            private static readonly FieldInfo FiPropInitiator = PropType == null ? null : AccessTools.Field(PropType, "EmpireIndexWhoInitiated");
            private static readonly FieldInfo FiPropSigner = PropType == null ? null : AccessTools.Field(PropType, "EmpireIndexWhoNeedToSign");
            private static readonly FieldInfo FiPropTurnProposed = PropType == null ? null : AccessTools.Field(PropType, "TurnWhenProposed");
            private static readonly FieldInfo FiPropTurnRefused = PropType == null ? null : AccessTools.Field(PropType, "TurnWhenRefused");
            private static readonly FieldInfo FiPropBribe = PropType == null ? null : AccessTools.Field(PropType, "Bribe");

            private static readonly FieldInfo FiCrisisStatus = FiStateCrisis == null ? null : AccessTools.Field(FiStateCrisis.FieldType, "CrisisStatus");
            private static readonly FieldInfo FiCrisisLastRefuser = FiStateCrisis == null ? null : AccessTools.Field(FiStateCrisis.FieldType, "LastRefuserEmpireIndex");
            private static readonly FieldInfo FiCrisisWinner = FiStateCrisis == null ? null : AccessTools.Field(FiStateCrisis.FieldType, "InternationalCrisisWinnerEmpireIndex");

            internal static bool TryRead(object simRelation, int viewer, int peer, out PropositionSnapshot snapshot)
            {
                snapshot = default(PropositionSnapshot);
                if (simRelation == null || viewer < 0 || peer < 0 || viewer == peer ||
                    FiLeft == null || FiRight == null || FiState == null ||
                    FiPropStatus == null || FiPropInitiator == null || FiPropSigner == null ||
                    FiPropTurnProposed == null || FiPropTurnRefused == null || FiPropBribe == null)
                {
                    return false;
                }

                try
                {
                    object leftObj = FiLeft.GetValue(simRelation);
                    object rightObj = FiRight.GetValue(simRelation);
                    if (!(leftObj is int left) || !(rightObj is int right))
                        return false;
                    if (!((left == viewer && right == peer) || (left == peer && right == viewer)))
                        return false;

                    object state = FiState.GetValue(simRelation);
                    if (state == null)
                        return false;

                    if (FiStateAgreement != null && FiAgCategory != null && FiAgProp != null)
                    {
                        object agBox = FiStateAgreement.GetValue(state);
                        if (agBox != null &&
                            FiAgCategory.GetValue(agBox) is AgreementCategory agCategory &&
                            TryReadDetail(FiAgProp.GetValue(agBox), out PropositionDetail agDetail))
                        {
                            snapshot.HasAgreement = true;
                            snapshot.AgreementCategory = agCategory;
                            snapshot.Agreement = agDetail;
                        }
                    }

                    if (FiStateTreaty != null && FiTreatyType != null && FiTreatyProp != null)
                    {
                        object treatyBox = FiStateTreaty.GetValue(state);
                        if (treatyBox != null &&
                            FiTreatyType.GetValue(treatyBox) is TreatyType treatyType &&
                            TryReadDetail(FiTreatyProp.GetValue(treatyBox), out PropositionDetail treatyDetail))
                        {
                            snapshot.HasTreaty = true;
                            snapshot.TreatyType = treatyType;
                            snapshot.Treaty = treatyDetail;
                        }
                    }

                    if (FiStateCrisis != null && FiCrisisStatus != null && FiCrisisLastRefuser != null && FiCrisisWinner != null)
                    {
                        object crisisBox = FiStateCrisis.GetValue(state);
                        if (crisisBox != null)
                        {
                            object statusObj = FiCrisisStatus.GetValue(crisisBox);
                            object refuserObj = FiCrisisLastRefuser.GetValue(crisisBox);
                            object winnerObj = FiCrisisWinner.GetValue(crisisBox);
                            if (statusObj != null && refuserObj is int refuser && winnerObj is int winner)
                            {
                                snapshot.HasCrisis = true;
                                snapshot.CrisisStatus = statusObj.ToString();
                                snapshot.LastRefuserEmpireIndex = refuser;
                                snapshot.InternationalCrisisWinnerEmpireIndex = winner;
                            }
                        }
                    }

                    return snapshot.HasAgreement || snapshot.HasTreaty || snapshot.HasCrisis;
                }
                catch
                {
                    SocietyRead.Unavailable();
                    snapshot = default(PropositionSnapshot);
                    return false;
                }
            }

            private static bool TryReadDetail(object propBox, out PropositionDetail detail)
            {
                detail = default(PropositionDetail);
                if (propBox == null)
                    return false;
                object statusObj = FiPropStatus.GetValue(propBox);
                object initObj = FiPropInitiator.GetValue(propBox);
                object signObj = FiPropSigner.GetValue(propBox);
                object turnPropObj = FiPropTurnProposed.GetValue(propBox);
                object turnRefObj = FiPropTurnRefused.GetValue(propBox);
                object bribeObj = FiPropBribe.GetValue(propBox);
                if (!(statusObj is TreatyStatus status) ||
                    !(initObj is int initiator) ||
                    !(signObj is int signer) ||
                    !(turnPropObj is int turnProposed) ||
                    !(turnRefObj is int turnRefused) ||
                    !(bribeObj is FixedPoint bribe))
                {
                    return false;
                }
                detail.Status = status;
                detail.InitiatorEmpireIndex = initiator;
                detail.SignerEmpireIndex = signer;
                detail.TurnWhenProposed = turnProposed;
                detail.TurnWhenRefused = turnRefused;
                detail.Bribe = bribe;
                return true;
            }
        }

        private static bool IsValidAgreementCategory(AgreementCategory category)
        {
            return Enum.IsDefined(typeof(AgreementCategory), category) &&
                   !string.Equals(category.ToString(), "Count", StringComparison.Ordinal);
        }

        private static bool IsValidTreatyType(TreatyType treatyType)
        {
            return treatyType != TreatyType.None &&
                   Enum.IsDefined(typeof(TreatyType), treatyType) &&
                   !string.Equals(treatyType.ToString(), "Count", StringComparison.Ordinal);
        }

        private static bool IsPendingPropositionStatus(TreatyStatus status)
        {
            return status == TreatyStatus.Proposed || status == TreatyStatus.Countered;
        }

        private static bool IsValidTurn(int turn, int currentTurn)
        {
            return SeatReadProjection.ValidProposalTurn(turn, currentTurn);
        }

        private static DiplomaticPropositionDto BuildConflictProposition(
            string category,
            PropositionDetail p,
            int viewer,
            int peer,
            int currentTurn)
        {
            if (p.Status == TreatyStatus.None ||
                !DiplomaticViewerRules.IsBilateralProposal(viewer, peer, p.InitiatorEmpireIndex, p.SignerEmpireIndex) ||
                !IsValidTurn(p.TurnWhenProposed, currentTurn))
            {
                return null;
            }

            // IL-verified (Amplitude.Mercury.Firstpass.dll): TurnWhenRefused is written -1 in native paths,
            // so TurnRefused stays null unless a valid turn >= TurnWhenProposed is present.
            int? turnRefused = (p.Status == TreatyStatus.Refused || p.Status == TreatyStatus.Insulted) &&
                               p.TurnWhenRefused >= p.TurnWhenProposed &&
                               IsValidTurn(p.TurnWhenRefused, currentTurn)
                ? (int?)p.TurnWhenRefused
                : null;

            return new DiplomaticPropositionDto
            {
                Category = category,
                Status = p.Status.ToString(),
                InitiatorEmpireIndex = p.InitiatorEmpireIndex,
                SignerEmpireIndex = p.SignerEmpireIndex,
                TurnProposed = p.TurnWhenProposed,
                TurnRefused = turnRefused,
                Bribe = NativeValue.Price(p.Bribe),
                BribeExact = NativeValue.ExactPrice(p.Bribe)
            };
        }

        private static void PopulateAgreementAndTreatyPropositions(
            EmpireCompleteHumanView view,
            MajorDiplomaticRelationDto relDto,
            AIEmbassy emb,
            object simRelation,
            int currentTurn)
        {
            if (view?.Meta == null || relDto == null)
                return;
            int viewer = view.Meta.EmpireIndex;
            int peer = relDto.OtherEmpireIndex;
            bool IsParticipantPair(int initiator, int signer) =>
                DiplomaticViewerRules.IsBilateralProposal(viewer, peer, initiator, signer);

            PropositionSnapshot live;
            bool hasLive = LivePropositionsL1.TryRead(simRelation, viewer, peer, out live);
            var rel = emb != null ? emb.Relation : null;

            if (hasLive && relDto.Conflict != null && live.HasCrisis)
            {
                relDto.Conflict.CrisisStatus = live.CrisisStatus;
                relDto.Conflict.LastRefuserEmpireIndex =
                    string.Equals(live.CrisisStatus, "DemandRefused", StringComparison.Ordinal) &&
                    (live.LastRefuserEmpireIndex == viewer || live.LastRefuserEmpireIndex == peer)
                        ? (int?)live.LastRefuserEmpireIndex
                        : null;
                relDto.Conflict.InternationalCrisisWinnerEmpireIndex =
                    string.Equals(live.CrisisStatus, "InternationalCrisisVoteEnded", StringComparison.Ordinal) &&
                    (live.InternationalCrisisWinnerEmpireIndex == viewer || live.InternationalCrisisWinnerEmpireIndex == peer)
                        ? (int?)live.InternationalCrisisWinnerEmpireIndex
                        : null;
            }

            // Agreement proposition: prefer live L1 BaseDiplomaticState.CurrentAgreementsInfo over AI snapshot.
            if (hasLive && live.HasAgreement)
            {
                string agCategory = IsValidAgreementCategory(live.AgreementCategory) ? live.AgreementCategory.ToString() : null;
                if (relDto.Conflict != null)
                {
                    relDto.Conflict.Agreement = agCategory != null
                        ? BuildConflictProposition(agCategory, live.Agreement, viewer, peer, currentTurn)
                        : null;
                }
                if (agCategory != null &&
                    IsPendingPropositionStatus(live.Agreement.Status) &&
                    IsParticipantPair(live.Agreement.InitiatorEmpireIndex, live.Agreement.SignerEmpireIndex) &&
                    IsValidTurn(live.Agreement.TurnWhenProposed, currentTurn))
                {
                    relDto.PendingAgreementProposition = new DiplomaticPropositionDto
                    {
                        Category = agCategory,
                        Status = live.Agreement.Status.ToString(),
                        InitiatorEmpireIndex = live.Agreement.InitiatorEmpireIndex,
                        SignerEmpireIndex = live.Agreement.SignerEmpireIndex,
                        TurnProposed = live.Agreement.TurnWhenProposed,
                        BribeExact = NativeValue.ExactPrice(live.Agreement.Bribe),
                        Bribe = NativeValue.Price(live.Agreement.Bribe)
                    };
                }
            }
            else if (rel != null &&
                     IsValidAgreementCategory(rel.Agreement.PropositionCategory) &&
                     IsPendingPropositionStatus(rel.Agreement.PropositionInfo.Status) &&
                     IsParticipantPair(rel.Agreement.PropositionInfo.EmpireIndexWhoInitiated,
                         rel.Agreement.PropositionInfo.EmpireIndexWhoNeedToSign) &&
                     IsValidTurn(rel.Agreement.PropositionInfo.TurnWhenProposed, currentTurn))
            {
                var p = rel.Agreement.PropositionInfo;
                relDto.PendingAgreementProposition = new DiplomaticPropositionDto
                {
                    Category = rel.Agreement.PropositionCategory.ToString(),
                    Status = p.Status.ToString(),
                    InitiatorEmpireIndex = p.EmpireIndexWhoInitiated,
                    SignerEmpireIndex = p.EmpireIndexWhoNeedToSign,
                    TurnProposed = p.TurnWhenProposed,
                    BribeExact = NativeValue.ExactPrice(p.Bribe),
                    Bribe = NativeValue.Price(p.Bribe)
                };
            }

            // Treaty proposition: prefer live L1 BaseDiplomaticState.CurrentTreatyInfo over AI snapshot.
            if (hasLive && live.HasTreaty)
            {
                string treatyTypeName = IsValidTreatyType(live.TreatyType) ? live.TreatyType.ToString() : null;
                if (relDto.Conflict != null)
                {
                    relDto.Conflict.Treaty = treatyTypeName != null
                        ? BuildConflictProposition(treatyTypeName, live.Treaty, viewer, peer, currentTurn)
                        : null;
                }
                if (treatyTypeName != null &&
                    IsPendingPropositionStatus(live.Treaty.Status) &&
                    SeatReadProjection.PendingBilateral(view.Meta, peer, live.Treaty.InitiatorEmpireIndex,
                        live.Treaty.SignerEmpireIndex, currentTurn) &&
                    IsValidTurn(live.Treaty.TurnWhenProposed, currentTurn))
                {
                    relDto.PendingTreatyPropositions.Add(new PendingTreatyPropositionDto
                    {
                        TreatyType = treatyTypeName,
                        PropositionStatus = live.Treaty.Status.ToString(),
                        Title = treatyTypeName,
                        InitiatorEmpireIndex = live.Treaty.InitiatorEmpireIndex,
                        SignerEmpireIndex = live.Treaty.SignerEmpireIndex,
                        TurnProposed = live.Treaty.TurnWhenProposed,
                        BribeExact = NativeValue.ExactPrice(live.Treaty.Bribe),
                        Bribe = NativeValue.Price(live.Treaty.Bribe)
                    });
                }
            }
            else if (rel != null)
            {
                var treatyInfo = rel.Treaty;
                var treatyProposition = treatyInfo.PropositionInfo;
                if (IsValidTreatyType(treatyInfo.TreatyType) &&
                    IsPendingPropositionStatus(treatyProposition.Status) &&
                    SeatReadProjection.PendingBilateral(view.Meta, peer, treatyProposition.EmpireIndexWhoInitiated,
                        treatyProposition.EmpireIndexWhoNeedToSign, currentTurn) &&
                    IsValidTurn(treatyProposition.TurnWhenProposed, currentTurn))
                {
                    string treatyTypeName = treatyInfo.TreatyType.ToString();
                    relDto.PendingTreatyPropositions.Add(new PendingTreatyPropositionDto
                    {
                        TreatyType = treatyTypeName,
                        PropositionStatus = treatyProposition.Status.ToString(),
                        Title = treatyTypeName,
                        InitiatorEmpireIndex = treatyProposition.EmpireIndexWhoInitiated,
                        SignerEmpireIndex = treatyProposition.EmpireIndexWhoNeedToSign,
                        TurnProposed = treatyProposition.TurnWhenProposed,
                        BribeExact = NativeValue.ExactPrice(treatyProposition.Bribe),
                        Bribe = NativeValue.Price(treatyProposition.Bribe)
                    });
                }
            }
        }

        private static void PopulateMinorArmyInteractions(
            EmpireCompleteHumanView view,
            AIEmpire me,
            AIMinorEmpire minor,
            MinorFactionRelationDto mDto,
            Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap,
            Amplitude.Mercury.Interop.AI.WorldSnapshot worldSnap)
        {
            if (minor?.Armies == null || me == null || me.EmpireIndex < 0 || mDto == null || worldSnap?.Tiles == null)
                return;

            for (int a = 0; a < minor.Armies.Length; a++)
            {
                var ma = minor.Armies[a];
                if (ma == null || ma.TileIndex < 0 || ma.TileIndex >= worldSnap.Tiles.Length)
                    continue;
                var army = DiplomaticViewerRules.VisibleMercenary(view, minor.EmpireIndex,
                    ma.SimulationEntityGUID, ma.TileIndex, gameSnap.IsPositionVisibleFor(ma.TileIndex, me.EmpireIndex),
                    IsArmyInvisibleToViewer(ma, me.EmpireIndex));
                if (army == null) continue;

                // Camp request does not depend on MinorActionByEmpire; evaluate before the rent-info array guard.
                if (minor.IsAskingForCamp && DiplomacyL1Access.TryGiveCampQuote(me.EmpireIndex,
                    army.ArmyGuid, out var campFlags) &&
                    !IsTargetNotVisible(campFlags))
                {
                    var offer = new CampRequestDto
                    {
                        ViewerEmpireIndex = me.EmpireIndex,
                        MinorEmpireIndex = minor.EmpireIndex,
                        ArmyGuid = army.ArmyGuid,
                        TileIndex = army.TileIndex,
                        PlayerSelectsCamp = true,
                        CanAccept = campFlags == ArmyActionFailureFlags.None,
                        FailureFlags = campFlags.ToString()
                    };
                    mDto.CampRequests.Add(offer);
                }

                if (ma.MinorActionByEmpire == null || me.EmpireIndex < 0 || me.EmpireIndex >= ma.MinorActionByEmpire.Length)
                    continue;

                var maInfo = ma.MinorActionByEmpire[me.EmpireIndex];
                ArmyActionFailureFlags rentFlags = maInfo.RentArmyFailure;
                var snapshotCost = NativeValue.ExactPrice(maInfo.RentArmyCost);
                bool live = TryFillRentArmyFailuresSafe(me.EmpireIndex, ma.SimulationEntityGUID,
                    out var freshFlags, out var freshCost);
                if (live) rentFlags = freshFlags;
                // A default zero in the AI array is not evidence of a free offer on a blocked target.
                var rentCost = freshCost ?? (snapshotCost > 0 ? snapshotCost : null);
                // The live engine can already have lost sight since the AI snapshot.
                if (IsTargetNotVisible(rentFlags)) continue;
                string failures = rentFlags.ToString();
                bool canRent = rentFlags == ArmyActionFailureFlags.None;
                var mercDto = new RentableMercenaryArmyDto
                {
                    ArmyGuid = army.ArmyGuid,
                    Column = army.Column,
                    Row = army.Row,
                    CombatStrength = army.CombatStrength,
                    CombatStrengthExact = army.CombatStrengthExact,
                    UnitCount = army.UnitsTotalCount >= 0 ? army.UnitsTotalCount : (army.Units != null ? army.Units.Count : -1),
                    RentCost = (float?)rentCost,
                    RentCostExact = rentCost,
                    LiveRentQuote = live && freshCost.HasValue,
                    RentFailureFlags = failures,
                    CanRentNow = live ? (bool?)canRent : null
                };
                PopulateRentableMercenaryDetails(minor, army, mercDto);
                mDto.RentableArmies.Add(mercDto);
            }
        }
    }
}
