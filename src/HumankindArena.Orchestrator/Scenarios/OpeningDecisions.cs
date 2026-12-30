using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Additional operator-only checks on the choices actually awaiting each seat.
/// Never export a combined journal via a model tool or append it to a player prompt.
/// </summary>
internal static class OpeningDecisions
{
    // v6 separates missing readings from real zero, includes native queue investments,
    // city influence sources and its own version in the signed input.
    // v7 compares original funding, movement, city and diplomatic readings without a float round trip.
    // v8 includes own science membership, queue links, known relationship status,
    // delivery sources and observed event choices. Never reuse a v7 hash as a v8 pin.
    // v9 binds the current editor and demand switches. Unsubmitted slots
    // have no issue date or submitted force flag.
    // v10 separates observation timestamps from city state and signs known
    // occupied centers, countdown and the native queue's availability.
    // v11 distinguishes each player's own submitted siege/confirmation choices
    // and current tactical state. Real-time clocks and capture frames are excluded.
    // v12 binds the semantic terms of decisions across loads. Seat-specific seals,
    // editor handles and engine allocation slots are never cross-game conditions.
    // v13 binds wonder claims, placement and each seat’s project investment and participation.
    // v14 separates pack activation from absent leverage and native zero.
    // It excludes the internal AI deficit timer and binds visible map messages
    // by semantics only. Per-load references never become experiment conditions.
    internal const int Version=14;

    internal static object BattleInputs(BattleViewerTurnDto t) => new {
        t.CurrentTurn, t.BattleState, t.OwnGroupRole, t.OwnContenderVerified,
        t.WantsToContinueSiege, t.WantsInstantResolve, t.OwnConfirmationReady,
        t.HasAcknowledgedPhase, t.UnstackReady, t.DeploymentReady, t.ForceAIControl, t.AutoDeploy,
        t.DeployedUnitThisRound, t.OwnRetreatInProgress, t.OwnReserveQueuesComplete,
        t.CanContinueSiegeNow, t.CanAbandonSiegeNow, t.CanConfirmNow, t.CanRetreatNow,
        t.CanSurrenderNow, t.CanAcknowledgeResultNow, t.CanRequestInstantResolveNow,
        t.CanSetAiControlNow, t.CanSetAutoDeployNow, t.OwnReserves,
        Deployment = t.ViewerDeploymentTiles?.Order(), Arena = t.VisibleArenaTiles?.Order(),
        Sight = t.BattleSightOnly?.Order(), Edges = t.VisibleReinforcementEdges?.Order(),
        Walls = t.VisibleFortifications?.OrderBy(x=>x.TileIndex)
    };

    internal static object? UnitInput(BattleViewerUnitTurnDto? t) => t==null ? null : new {
        t.MovementRatio, t.IsTurnFinished, t.EndUnitOrderCount, t.AttackCount, t.MoveAttackCount,
        t.IsImmobile, t.IsDeployedAndIdle, t.OwnRoundActions
    };

    internal static object Describe(EmpireCompleteHumanView v)
    {
        var d=v.Diplomacy;
        var m=v.Military;
        var vote=d.InternationalCongress;
        return new {
            MapPings=v.Map.MapPings is {} board ? new {
                Contents=board.Contents.Order(StringComparer.Ordinal),Filters=board.TargetFilters.Order(StringComparer.Ordinal),
                Items=board.Items.OrderBy(x=>x.SourceEmpireIndex).ThenBy(x=>x.Content,StringComparer.Ordinal)
                    .Select(x=>new { x.SourceEmpireIndex,x.Content,x.TileIndex }) } : null,
            Events=v.EventsAndNotifications.PendingNarrativeEvents.OrderBy(x=>x.EventGuid)
                .Select(x=>new {x.EventGuid,x.DefinitionName,x.TriggerTurn,x.TargetEntityGuid,x.TargetColumn,x.TargetRow,
                    x.LocalizationArgs,
                    Choices=x.Choices.OrderBy(c=>c.ChoiceIndex).Select(c=>new{c.ChoiceIndex,c.IsAvailable,c.FailureFlags})}),
            // A keyed selector must change on reload. Pin the player's visible
            // decision terms and multiplicity, not its session key or pool position.
            Osmosis=v.CultureAndCivics.ActiveOsmosisEvents
                .Select(x=>new {x.Receiver,x.TerritoryIndex,x.InfluencerEmpireIndex,x.OsmosisType,x.SettlementGuid,
                    x.ItemName,x.CivicChoiceName,x.EffectsDefinition,x.IsChoice,x.SpyingOsmosis,
                    x.PurchaseOrderValid,x.DiscardOrderValid,x.AcceptFailureFlags,x.DiscardFailureFlags,x.DiscardTriggeringGrievanceType,
                    AcceptMoneyCost=TreasuryReading.Amount(x.AcceptMoneyCost,x.AcceptMoneyCostExact),
                    DiscardInfluenceCost=TreasuryReading.Amount(x.DiscardInfluenceCost,x.DiscardInfluenceCostExact),
                    DiscardScienceBoost=TreasuryReading.Amount(x.DiscardScienceBoost,x.DiscardScienceBoostExact),
                    CivicsPublicOrderPenalty=TreasuryReading.Amount(x.CivicsPublicOrderPenalty,x.CivicsPublicOrderPenaltyExact)})
                .OrderBy(x=>System.Text.Json.JsonSerializer.Serialize(x),StringComparer.Ordinal),
            Ideology=v.CultureAndCivics.IdeologicalAxes.OrderBy(x=>x.AxisName,StringComparer.Ordinal)
                .Select(x=>new{x.AxisName,x.Value,x.SectionIndex,x.IsActive}),
            Proposals=d.MajorRelations.OrderBy(r=>r.OtherEmpireIndex)
                .Select(r=>new{r.OtherEmpireIndex,r.PendingAgreementProposition,r.PendingConsulateProposition,
                    Treaties=r.PendingTreatyPropositions.OrderBy(x=>x.TreatyType,StringComparer.Ordinal)
                        .Select(x=>new{x.TreatyType,x.PropositionStatus,x.InitiatorEmpireIndex,x.SignerEmpireIndex,x.TurnProposed,Bribe=TreasuryReading.Amount(x.Bribe,x.BribeExact)})}),
            Gifts=d.PendingGifts.OrderBy(x=>x.InitiatorEmpireIndex).ThenBy(x=>x.OtherEmpireIndex).Select(x=>new{
                x.InitiatorEmpireIndex,x.OtherEmpireIndex,x.Status,x.ProposedAtTurn,
                MoneyCurrent=TreasuryReading.Amount(x.MoneyCurrent,x.MoneyExact),
                InfluenceCurrent=TreasuryReading.Amount(x.InfluenceCurrent,x.InfluenceExact),
                Included=x.AvailableEntities.Where(a=>a.IsIncluded).Select(a=>a.EntityGuid).Order()}),
            Peoples=d.KnownMinorFactions.OrderBy(x=>x.MinorEmpireIndex).Select(x=>new{x.MinorEmpireIndex,x.Status,x.EraIndex,
                x.RemainingLifeTurns,x.MyPatronageStock,x.MyPatronageShare,x.MyPatronageNet,x.PatronageLevelApplied,
                x.MoneyInvestmentLevel,x.InfluenceInvestmentLevel,x.CurrentPermission,x.EnactedTreatiesKnown,
                Treaties=x.EnactedTreaties.Order(StringComparer.Ordinal),
                Requests=x.CampRequests.OrderBy(q=>q.ArmyGuid).Select(q=>new{q.ArmyGuid,q.TileIndex,
                    Targets=MinorArmyRules.Choices(v,q).Order()})}),
            Contracts=v.Economy.MercenaryInfos.OrderBy(x=>x.ArmyGuid).Select(x=>new{
                x.ArmyGuid,x.RenterEmpireIndex,x.LenderEmpireIndex,x.NumberOfTurnRemaining,x.TurnWhenRentingStarted}),
            // Ignore quotes and affordability here. They legitimately change in a resource treatment.
            Congress=new {vote.ActiveCivicVote,
                Crises=vote.ActiveCrisisVotes.OrderBy(x=>x.TurnBegin).ThenBy(x=>x.TurnEnd)
                    .ThenBy(x=>x.DeclaratorEmpireIndex).ThenBy(x=>x.TargetedEmpireIndex),
                Consensus=vote.IdeologicalConsensuses.OrderBy(x=>x.ConsensusIndex)},
            Borders=v.Map.ExploredTerritories.OrderBy(t=>t.TerritoryIndex).Select(t=>new{
                t.TerritoryIndex,t.OwnerEmpireIndex,t.SettlementGuid,t.AdminCenterTileIndex}),
            Organized=v.Settlements.OrderBy(s=>s.SettlementGuid).Select(s=>new {s.SettlementGuid,s.MainTerritoryIndex,
                Attached=s.AttachedTerritoryIndices.Order(),s.Fortification,s.MilitiaCount}),
            OtherArmies=m.VisibleForeignArmies.OrderBy(x=>x.ArmyGuid).Select(x=>new{
                x.ArmyGuid,x.OwnerEmpireIndex,x.TileIndex,x.UnitsTotalCount,CombatStrength=TreasuryReading.Amount(x.CombatStrength,x.CombatStrengthExact)}),
            ActionClocks=m.ActiveRansacks.OrderBy(x=>x.ArmyGuid).Select(x=>new{x.ArmyGuid,x.TileIndex,x.RemainingTurns})
        };
    }

    internal static bool Valid(SeatConditions r,int count)
    {
        var numbers=new[]{r.MinWars,r.MinDirectWars,r.MinLinkedConflicts,r.MinOccupiedCities,
            r.MinCapturedCities,r.MinControlledCities,r.MaxControlledCities,r.MinSurrenderDrafts,r.MinIncomingSurrenders,r.MinActiveBattles,r.MinVisibleArmies,r.MinCampRequests,
            r.MinIncomingDemands,r.MinIncomingProposals,r.MinOsmosis,r.MinNarrativeEvents,r.MinMercenaryContracts};
        long minCombinedWars = (r.MinDirectWars.HasValue ? (long)r.MinDirectWars.Value : 0L) +
                              (r.MinLinkedConflicts.HasValue ? (long)r.MinLinkedConflicts.Value : 0L);
        if (minCombinedWars>=count || r.MinControlledCities>r.MaxControlledCities ||
            r.MinIncomingSurrenders>=count || r.MinSurrenderDrafts>=count ||
            numbers.Any(x=>x<0) || r.MinWars>=count || (r.InBattle==false && r.MinActiveBattles>0) ||
            r.MinWarSupport==null || r.MinWarSupport.Any(x=>x.Key<0 || x.Key>=count || x.Key==r.Seat || x.Value<0))return false;
        if (r.ExactAccess!=null && r.MinimumAccess!=null && r.ExactAccess.Any(x=>
            r.MinimumAccess.TryGetValue(x.Key,out int min) && min>x.Value))return false;
        return !(r.ExactMoney<r.MinMoney || r.ExactInfluence<r.MinInfluence ||
            r.ExactMoney.HasValue && !ExperimentFiles.ValidStock(r.ExactMoney) ||
            r.ExactInfluence.HasValue && !ExperimentFiles.ValidStock(r.ExactInfluence));
    }

    internal static IEnumerable<string> Check(SeatConditions r,EmpireCompleteHumanView v)
    {
        var d=v.Diplomacy;
        var m=v.Military;
        if (d.MajorRelations.Count(x=>x.IsAtWar==true)<r.MinWars)yield return "war count";
        if (d.MajorRelations.Count(x=>x.IsAtWar==true && x.WarScoreStatus=="Direct")<r.MinDirectWars)
            yield return "direct wars";
        if (d.MajorRelations.Count(x=>x.IsAtWar==true && EnginePanelInspector.IsLinkedConflict(x))<r.MinLinkedConflicts)
            yield return "linked conflicts";
        int controlled=v.Settlements.Count(s=>s.Status=="City" && !OccupationReading.Captured(s));
        if (controlled<r.MinControlledCities || controlled>r.MaxControlledCities)yield return "controlled cities";
        if (r.MinOccupiedCities.HasValue && !(v.Economy.CityCounts?.OccupiedCityCount>=r.MinOccupiedCities.Value))
            yield return "own cities under occupation";
        if (r.MinCapturedCities.HasValue && !(v.Economy.CityCounts?.CapturedCityCount>=r.MinCapturedCities.Value))
            yield return "captured cities";
        if (r.MinSurrenderDrafts>d.SurrenderPropositions.Count(x=>SurrenderSelection.IsDraft(x) && x.EmpireToFill==r.Seat &&
            DiplomaticViewerRules.CanReadSurrender(r.Seat,x.WinnerEmpireIndex,x.LoserEmpireIndex,x.EmpireToFill,x.Status)))
            yield return "own surrender drafts";
        if (r.MinIncomingSurrenders>d.SurrenderPropositions.Count(x=>SurrenderSelection.ReplyEmpire(x)==r.Seat))
            yield return "incoming surrender offers";
        if (r.CanAcceptDemandIntoDebt is bool debt && debt!=d.MajorRelations.Any(x=>
            DemandBundle.Payment(v,x.OtherEmpireIndex)?.WouldEnterOrIncreaseDebt==true))
            yield return "money demand and debt";
        if (m.ActiveBattles.Count(x=>x.ViewerTurn?.EmpireIndex==r.Seat && !x.IsFinished)<r.MinActiveBattles)
            yield return "simultaneous battles";
        if (m.VisibleForeignArmies.Count<r.MinVisibleArmies)yield return "foreign armies in sight";
        foreach (var pair in r.MinWarSupport)
            if (!d.MajorRelations.Any(x=>x.OtherEmpireIndex==pair.Key && x.MyWarSupport is float value && float.IsFinite(value) &&
                decimal.TryParse(value.ToString("R",System.Globalization.CultureInfo.InvariantCulture),System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,out var support) && support>=pair.Value))
                yield return $"war support with E{pair.Key}";
        if (r.MinIncomingDemands>d.Demands.Count(x=>x.TargetEmpireIndex==r.Seat && EnginePanelInspector.IsLiveDemandTerm(x)))
            yield return "incoming demands";
        int proposals=d.MajorRelations.Sum(x=>(BilateralOrderRules.Reply(r.Seat,x,"SignAgreement").Length>0?1:0)+
            (BilateralOrderRules.Reply(r.Seat,x,"SignTreaty").Length>0?1:0));
        if (r.MinIncomingProposals>proposals)yield return "incoming agreement or treaty offers";
        if (r.MinCampRequests>d.KnownMinorFactions.SelectMany(x=>x.CampRequests).Count(
            x=>x.CanAccept && MinorArmyRules.Choices(v,x).Count>0 && MinorArmyRules.Bound(v,x.MinorEmpireIndex,x)))
            yield return "eligible camp requests";
        if (r.MinOsmosis>v.CultureAndCivics.ActiveOsmosisEvents.Count(x=>
            ActionAvailabilityEvaluator.IsActionableOsmosis(x,r.Seat)))yield return "cultural osmosis";
        if (r.MinNarrativeEvents>v.EventsAndNotifications.PendingNarrativeEvents.Count(x=>x.Choices.Any(c=>c.IsAvailable)))
            yield return "narrative decisions";
        if (r.MinMercenaryContracts>v.Economy.MercenaryInfos.Count(x=>x.RenterEmpireIndex==r.Seat && x.NumberOfTurnRemaining>0))
            yield return "active hire contracts";
    }
}
