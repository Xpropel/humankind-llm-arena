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
    internal static partial class CompleteHumanStateExtractor
    {
        private static void ExtractDomain4Settlements(
            EmpireCompleteHumanView view,
            AIEmpire me,
            Amplitude.Mercury.Interop.AI.WorldSnapshot worldSnap)
        {
            if (me.Settlements == null) return;
            var placementSnap = AISnapshots.DistrictPlacement;
            var validTilesBuf = new List<int>(64);
            var uiData = UISnapshots.GameSnapshot?.PresentationData;
            var knownBuyTargets = CollectKnownTerritoryOwners(view, me, AISnapshots.Game);

            for (int i = 0; i < me.Settlements.Length; i++)
            {
                var candidate = me.Settlements[i];
                var s = SeatReadProjection.OwnSettlement(view.Meta, me.EmpireIndex, candidate?.Empire?.EmpireIndex, candidate);
                if (s == null) continue;

                // An AI roster can outlive a transfer or destruction. Only the current
                // controlling empire may see the settlement's operating data.
                var owner = SandboxAccess.TryGetSimMajorEmpire(me.EmpireIndex);
                var liveCity = SandboxAccess.TryGetSimulationEntity(s.SimulationEntityGUID);
                bool StillOwned()=>OwnsLiveSettlement(liveCity,owner) && TryGetUnitGuid(liveCity)==s.SimulationEntityGUID &&
                    ReferenceEquals(owner,SandboxAccess.TryGetSimMajorEmpire(me.EmpireIndex)) &&
                    ReferenceEquals(liveCity,SandboxAccess.TryGetSimulationEntity(s.SimulationEntityGUID));
                void MissingSettlement()
                {
                    if (!view.UnavailableSections.Contains("Domain4.Settlements"))
                        view.UnavailableSections.Add("Domain4.Settlements");
                }
                if (!StillOwned()) { MissingSettlement(); continue; }
                var typedCityFlags = s.CityFlags;
                string rawCityFlags = typedCityFlags.ToString();
                int original = s.OriginalEmpire != null ? s.OriginalEmpire.EmpireIndex : -1;
                if (s.SettlementStatus == SettlementStatuses.City)
                {
                    if (!ReadControlledCityIdentity(liveCity, s.TileIndex, out rawCityFlags, out original) ||
                        !Enum.TryParse(rawCityFlags, false, out typedCityFlags))
                    { MissingSettlement(); continue; }
                }
                var dto = new SettlementCompleteState
                {
                    SettlementGuid = s.SimulationEntityGUID,
                    Name = s.Name ?? string.Empty,
                    Status = s.SettlementStatus.ToString(),
                    CityFlags = rawCityFlags,
                    ScienceModeActive = (typedCityFlags & Amplitude.Mercury.Simulation.CityFlags.ScienceMode) != 0,
                    IndustryModeActive = (typedCityFlags & Amplitude.Mercury.Simulation.CityFlags.IndustryMode) != 0,
                    MoneyModeActive = (typedCityFlags & Amplitude.Mercury.Simulation.CityFlags.NotUsed_MoneyMode) != 0,
                    IsCapital = s.IsCapital,
                    IsAbleToProduce = s.IsAbleToProduce,
                    OriginalEmpireIndex = DiplomaticViewerRules.KnownMajorOrUnknown(view.Meta,original),
                    Column = s.Position.Column,
                    Row = s.Position.Row,
                    TileIndex = s.TileIndex,
                    MainTerritoryIndex = s.Territories != null && s.Territories.Length > 0 ? (int)s.Territories[0].TerritoryIndex : -1,
                    FoundationTurn = s.FoundationTurn,
                    TurnsToBeStolen = s.TurnsToBeStolen,
                    HasHarbour = s.HasHarbour,
                    HasAirport = s.HasAirport,
                    Fortification = NativeValue.Number(s.Fortification),
                    MilitiaCount = s.MilitiaCount,
                    Yields = new FimsDto
                    {
                        Food = NativeValue.Number(s.FoodProduced),
                        Industry = NativeValue.Number(s.ProductionNet),
                        Money = NativeValue.Number(s.MoneyNet),
                        Science = NativeValue.Number(s.ScienceNet),
                        Faith = NativeValue.Number(s.FaithNetFromDistricts),
                        Stability = NativeValue.Number(s.PublicOrderCurrent)
                    },
                    FoodProduced = NativeValue.Number(s.FoodProduced),
                    PopulationConsumption = NativeValue.Number(s.PopulationConsumption),
                    GrowthNet = NativeValue.Number(s.GrowthNet),
                    GrowthStock = NativeValue.Price(s.GrowthStock),
                    GrowthLimit = NativeValue.Price(s.GrowthLimit),
                    MaxPopulationGainedPerTurn = NativeValue.Price(s.MaxPopulationGainedPerTurn),
                    ProductionNetBeforeAffinityBonus = NativeValue.Number(s.ProductionNetBeforeAffinityBonus),
                    ScienceNetBeforeAffinityBonus = NativeValue.Number(s.ScienceNetBeforeAffinityBonus),
                    Population = NativeValue.Number(s.Population),
                    PopulationLimit = NativeValue.Number(s.PopulationLimit),
                    StabilityCurrent = NativeValue.Number(s.PublicOrderCurrent),
                    StabilityTarget = NativeValue.Number(s.PublicOrderTarget),
                    CurrentPublicOrderState = s.CurrentPublicOrderState.ToString(),
                    TargetPublicOrderState = s.TargetPublicOrderState.ToString(),

                    EvolveCityAction = MapSettlementAction("EvolveToCity", s.EvolveCityActionInfos),
                    RaiseReservistAction = MapRaiseReservistAction(s.RaiseReservistActionInfos, me),
                    ProcessionAction = MapSettlementAction("Procession", s.ProcessionActionInfos),
                    InquisitionAction = MapSettlementAction("Inquisition", s.InquisitionActionInfos),
                    BanishAction = MapSettlementAction("Banish", s.BanishActionInfos),
                    SacrificeAction = MapSettlementAction("Sacrifice", s.SacrificeActionInfos),
                    ActiveStatuses = SandboxAccess.ExtractActiveStatuses(s.SimulationEntityGUID),
                    StabilityBreakdown = SandboxAccess.ExtractPropertyBreakdown(s.SimulationEntityGUID, "PublicOrderTarget"),
                    FoodBreakdown = SandboxAccess.ExtractPropertyBreakdown(s.SimulationEntityGUID, "GrowthNet"),
                    IndustryBreakdown = SandboxAccess.ExtractPropertyBreakdown(s.SimulationEntityGUID, "ProductionNet"),
                    MoneyBreakdown = SandboxAccess.ExtractPropertyBreakdown(s.SimulationEntityGUID, "MoneyNet"),
                    ScienceBreakdown = SandboxAccess.ExtractPropertyBreakdown(s.SimulationEntityGUID, "ScienceNet")
                };

                if (s.Territories != null)
                {
                    for (int t = 0; t < s.Territories.Length; t++)
                    {
                        if (s.Territories[t] != null)
                            dto.AttachedTerritoryIndices.Add((int)s.Territories[t].TerritoryIndex);
                    }
                }

                SandboxTooltipEvaluators.ReadCityBreakdowns(me.EmpireIndex, dto);

                // Adjacent attachable camps, absorbable own cities, and purchasable foreign territories
                if (s.SettlementStatus == SettlementStatuses.City)
                {
                    var seenMergeCities = new HashSet<ulong>();
                    var seenBuyTerrs = new HashSet<int>();
                    if (s.AdjacenciesInfo != null)
                    {
                        for (int a = 0; a < s.AdjacenciesInfo.Length; a++)
                        {
                            var adj = s.AdjacenciesInfo[a];
                            if (adj.Settlement != null && adj.Settlement.Empire != null &&
                                adj.Settlement.Empire.EmpireIndex == me.EmpireIndex &&
                                adj.Settlement.SettlementStatus == SettlementStatuses.City &&
                                adj.Settlement.SimulationEntityGUID != s.SimulationEntityGUID &&
                                seenMergeCities.Add(adj.Settlement.SimulationEntityGUID) &&
                                SandboxAccess.TryCheckMergeCity(me.EmpireIndex, s.SimulationEntityGUID, adj.Settlement.SimulationEntityGUID, out decimal? mergeCost, out string mergeFail))
                            {
                                dto.AbsorbableCities.Add(new MergeCityOptionDto
                                {
                                    TargetCityGuid = adj.Settlement.SimulationEntityGUID,
                                    TargetCityName = adj.Settlement.Name ?? string.Empty,
                                    CanMergeNow = string.Equals(mergeFail, "None", StringComparison.OrdinalIgnoreCase),
                                    FailureFlags = mergeFail, Cost = (float?)mergeCost, CostExact = mergeCost, UsesMoneySpeedMultiplierOnInfluence = SettlementExpansion.ReadUsesMoneySpeedMultiplierOnInfluence(owner)
                                });
                            }
                            int? buyTargetOpt = adj.Settlement != null && adj.Settlement.Empire != null
                                ? (int?)adj.Settlement.Empire.EmpireIndex : null;
                            if (adj.TerritoryIndex >= 0 && buyTargetOpt is int buyTarget && buyTarget >= 0 && buyTarget != me.EmpireIndex &&
                                WorldL1Pools.TryGetTerritoryInfo(adj.TerritoryIndex, out var buyTerr, out _) &&
                                buyTerr.Claimed && buyTerr.SettlementGUID != 0UL && buyTerr.EmpireIndex == buyTarget &&
                                (buyTerr.ExploredByEmpires & me.EmpireBits) != 0 &&
                                (DiplomaticViewerRules.KnowsMajor(view.Meta, buyTarget) || knownBuyTargets.Contains(buyTarget)) &&
                                seenBuyTerrs.Add(adj.TerritoryIndex) &&
                                SandboxAccess.TryCheckBuyNeighbourTerritory(me.EmpireIndex, adj.TerritoryIndex, s.SimulationEntityGUID, out decimal? buyCost, out string buyFail))
                                dto.PurchasableTerritories.Add(new BuyTerritoryOptionDto { TerritoryIndex = adj.TerritoryIndex, TargetEmpireIndex = buyTarget,
                                    CanBuyNow = string.Equals(buyFail, "None", StringComparison.OrdinalIgnoreCase), FailureFlags = buyFail, Cost = (float?)buyCost, CostExact = buyCost });
                        }
                    }
                    // R6-B3: Supplement synchronous L1 AdjacentSettlements & Region.SurroundingTerritories when AI AdjacenciesInfo lags.
                    SettlementExpansion.SupplementCityAdjacencies(view, me, s, liveCity, owner, dto, seenMergeCities, seenBuyTerrs);
                }

                // Unit Spawn Point status (explains Land/Naval/Air spawn locks directly from engine)
                if (s.AvailableSpawns.Data != null && s.AvailableSpawns.Length > 0 && worldSnap?.Tiles != null)
                {
                    for (int sp = 0; sp < s.AvailableSpawns.Length; sp++)
                    {
                        var avSp = s.AvailableSpawns.Data[sp];
                        if (worldSnap?.Tiles==null || avSp.TileIndex<0 || avSp.TileIndex>=worldSnap.Tiles.Length)
                        {
                            CaptureDiagnostics.Unavailable("AvailableSpawns");
                            continue;
                        }
                        if(!IsVisibleCityPlacement(AISnapshots.Game,worldSnap,me.EmpireIndex,dto.SettlementGuid,avSp.TileIndex,out _))continue;
                        var wp = worldSnap.Tiles[avSp.TileIndex].WorldPosition;
                        int col=wp.Column, row=wp.Row;
                        dto.AvailableSpawns.Add(new AvailableSpawnDto
                        {
                            TileIndex = avSp.TileIndex,
                            Column = col,
                            Row = row,
                            UnitSpawnType = avSp.UnitSpawnType.ToString(),
                            FailureFlags = NativeFlags.Describe(avSp.Failures)
                        });
                    }
                }
                PopulateSettlementSpawnFacts(dto, s, me); // Batch 3 (P1): own-City spawn slots/selectable pin facts
                SettlementExpansion.Read(me,s,dto);

                // Active Siege (Batch 2: legacy AI-snapshot 6-field fallback for own settlements; the
                // viewer-filtered full set is populated by SiegeStateFacts after Domain 9).
                dto.ActiveSiege = TryBuildOwnSettlementLegacySiege(s);

                // Workplaces
                if (s.Workplaces != null)
                {
                    for (int w = 0; w < s.Workplaces.Length; w++)
                    {
                        var wp = s.Workplaces[w];
                        float? Reading(float value)=>float.IsNaN(value) || float.IsInfinity(value) ||
                            value==float.MaxValue || value==float.MinValue ? (float?)null : value;
                        dto.Workplaces.Add(new WorkplaceSlotDto
                        {
                            WorkplaceType = wp.Type.ToString(),
                            AssignedPopulation = wp.PopulationCount>=0 && wp.PopulationCount<int.MaxValue ? Reading(wp.PopulationCount) : null,
                            MaxSlots = wp.NumberOfSlots>=0 && wp.NumberOfSlots<int.MaxValue ? Reading(wp.NumberOfSlots) : null,
                            GainPerPopulation = Reading(wp.GainPerPopulation)
                        });
                    }
                }

                // Built Districts
                int extCount = 0;
                if (s.Districts != null)
                {
                    for (int d = 0; d < s.Districts.Length; d++)
                    {
                        var dist = s.Districts[d];
                        if (dist.DistrictType == DistrictTypes.Extension) extCount++;
                        var defName = dist.ConstructibleDefinition != null ? dist.ConstructibleDefinition.Name : StaticString.Empty;
                        // Batch 1 (P0-A): previously-silent district fields straight from L1 Simulation.District
                        // (own settlement => no FoW concern). Yields.Stability = District.PublicOrderNet.
                        var liveDistrict = TryReadDistrictLiveState(dist.SimulationEntityGUID, liveCity, owner);
                        var card = WorldL1Pools.TryGetOwnDistrictInfo(me.EmpireIndex, dto.SettlementGuid, dist.SimulationEntityGUID, dist.TileIndex, out bool l1DistReady)
                            ?? (l1DistReady ? null : OwnDistrictInfo(me.EmpireIndex, dto.SettlementGuid, dist.SimulationEntityGUID, dist.TileIndex));
                        bool districtFortified = liveDistrict.IsFortified ?? card?.IsFortified ?? dist.IsFortified;
                        dto.Districts.Add(PopulateDistrictDefinitionMetadata(new DistrictCompleteState
                        {
                            DistrictGuid = dist.SimulationEntityGUID,
                            Unicity=dist.ConstructibleDefinition?.Unicity.ToString(),
                            AllowsBoroughExtension=(dist.ConstructibleDefinition as DistrictDefinition)?.AllowBoroughExtension,
                            DefinitionName = defName.ToString(),
                            LocalizedName = LocalizationResolver.LocalizeConstructible(defName),
                            DistrictType = dist.DistrictType.ToString(),
                            Status = dist.DistrictStatus.ToString(),
                            Column = dist.Position.Column,
                            Row = dist.Position.Row,
                            TileIndex = dist.TileIndex,
                            IsMainBorough = dist.IsMainBorough,
                            IsFortified = districtFortified,
                            IsAdministrative = dist.IsAdministrativeDistrict,
                            RansackHealthRatio = dist.RansackHealthRatio is >=0f and <=1f ? (float?)dist.RansackHealthRatio : null,
                            StealthDetection = NativeValue.Number(dist.StealthDetection),
                            InactiveFlags = liveDistrict.InactiveFlags ?? (card.HasValue ? NativeFlags.Describe(card.Value.InactiveFlags) : null),
                            FortificationLevel = card?.FortificationLevel,
                            HealthRatio = liveDistrict.HealthRatio ?? (card?.HealthRatio is >=0f and <=1f ? card.Value.HealthRatio : (float?)null),
                            PublicOrderNet=liveDistrict.Stability,
                            PollutionNet=liveDistrict.Pollution,
                            PollutionHealingNet=liveDistrict.Healing,
                            Yields = new FimsDto
                            {
                                Food = NativeValue.Number(dist.FoodNet),
                                Industry = NativeValue.Number(dist.IndustryNet),
                                Money = NativeValue.Number(dist.MoneyNet),
                                Science = NativeValue.Number(dist.ScienceNet),
                                Influence = NativeValue.Number(dist.InfluenceNet),
                                Faith = NativeValue.Number(dist.FaithNet),
                                Stability = liveDistrict.Stability,
                                Pollution = liveDistrict.Pollution,
                                // SimulationEvaluator.SetFimsOnTile reads the same own-district property.
                                StealthDetection = NativeValue.Number(dist.StealthDetection)
                            }
                        }, dist.ConstructibleDefinition));
                    }
                }
                dto.ExtensionDistrictsCount = extCount;
                // The native count and Districts.Length can differ. Keep both observations.
                dto.OwnDistrictsTotalCount = s.BuiltDistrictCount;
                PopulateActiveTerritoryStealFacts(dto, me, view, worldSnap, typedCityFlags);

                // Built Infrastructures
                if (s.Improvements != null)
                {
                    for (int imp = 0; imp < s.Improvements.Count; imp++)
                    {
                        var def = s.Improvements[imp];
                        if (def == null) continue;
                        dto.BuiltInfrastructures.Add(new BuiltInfrastructureDto
                        {
                            DefinitionName = def.Name.ToString(),
                            LocalizedName = LocalizationResolver.LocalizeConstructible(def.Name)
                        });
                    }
                }

                if (s.SettlementStatus == SettlementStatuses.City && s.Improvements != null &&
                    s.Improvements.Count == dto.BuiltInfrastructures.Count)
                    SandboxAccess.MatchBuiltImprovements(me.EmpireIndex,dto);

                // R6-B1: Read synchronous L1 Sandbox.World.SettlementInfo[PoolAllocationIndex] first;
                // fall back to PresentationData only when the L1 pool is unavailable.
                Amplitude.Mercury.Interop.SettlementInfo? uiSettlementInfo = null;
                if (WorldL1Pools.TryGetSettlementInfo(liveCity, dto.SettlementGuid, me.EmpireIndex, dto.TileIndex, s.SettlementStatus, out var l1Sett, out bool l1SettReady))
                    uiSettlementInfo = l1Sett;
                else if (!l1SettReady && uiData != null && uiData.SettlementInfo.Data != null)
                {
                    try
                    {
                        int uiSettlementIndex = uiData.GetIndexForSettlement(s.SimulationEntityGUID);
                        if (uiSettlementIndex >= 0 && uiSettlementIndex < uiData.SettlementInfo.Length)
                        {
                            var ui = uiData.SettlementInfo[uiSettlementIndex];
                            if (ui.PoolAllocationIndex == uiSettlementIndex && ui.SimulationEntityGUID == dto.SettlementGuid &&
                                ui.EmpireIndex == me.EmpireIndex && ui.TileIndex == dto.TileIndex && ui.SettlementStatus == s.SettlementStatus)
                                uiSettlementInfo = ui;
                        }
                    }
                    catch { CaptureDiagnostics.Unavailable(); /* Non-fatal: keep the L1 queue value / fail-closed default. */ }
                }
                if (uiSettlementInfo.HasValue)
                {
                    var ui = uiSettlementInfo.Value;
                    dto.IsInCrisis = ui.IsInCrisis;
                    if (!StaticString.IsNullOrEmpty(ui.PublicOrderEffectDefinitionName))
                        dto.PublicOrderEffectDefinitionName = ui.PublicOrderEffectDefinitionName.ToString();
                    dto.UiInputs = new SettlementUiInputsDto
                    {
                        AssignedPopulation = ui.AssignedPopulation,
                        ExtensionDistrictsInConstructionCount = ui.ExtensionDistrictsInConstructionCount,
                        AffinityModeRemainingActiveDuration = NativeValue.FiniteTurns(ui.AffinityModeRemainingActiveDuration),
                        TradeRoadCount = ui.TradeRoadCount,
                        DistanceWithCapital = ui.DistanceWithCapital,
                        FortificationImprovementDefinitionName = ui.FortificationImprovementDefinitionName.ToString(),
                        CanBeAttachedToAnyCityFailures = ui.CanBeAttachedToAnyCityFailures.ToString(),
                        CanAttachAnyTerritoryFailures = ui.CanAttachAnyTerritoryFailures.ToString(),
                        CanAbsorbAnyCitiesFailures = ui.CanAbsorbAnyCitiesFailures.ToString()
                    };
                }

                dto.LiveMeasures = ReadSettlementLiveMeasures(s, me.EmpireIndex, uiSettlementInfo);
                if (s.SettlementStatus == SettlementStatuses.City)
                    ReadNativePublicOrderGain(dto, me.EmpireIndex);
                if (!dto.IsInCrisis.HasValue) dto.IsInCrisis = dto.LiveMeasures?.IsInCrisis;
                if (dto.LiveMeasures?.PollutionNet is float pollutionNet) dto.Yields.Pollution = pollutionNet;

                // ETA is populated only by a matching viewer-side queue presentation.
                if (s.ConstructionQueue != null)
                {
                    // B-H6: CurrentProductionStock keeps the REAL engine production Reserve:
                    // ConstructionQueue.CurrentResourceStock is live (forest-cut production, cancellation /
                    // buyout refunds and production overflow all land here); it must never be overwritten with
                    // the queue-head progress. CurrentProductionInvested is the queue-head progress only
                    // (Construction.InvestedResource; for a wonder/EWC participation head the authoritative
                    // progress is the parent EmpireWideConstruction.InvestedResource resolved per row below).
                    // This synchronized field is Single, never a FixedPoint. Preserve actual zero and
                    // the full finite range of engine prices without a guessed magnitude cutoff.
                    var reserve = s.ConstructionQueue.CurrentResourceStock;
                    if (reserve >= 0 && reserve < (float)FixedPoint.MaxValue)
                        dto.CurrentProductionStock = reserve;
                    decimal? headInvested = null;
                    if (s.ConstructionQueue.Constructions != null)
                    {
                        for (int q = 0; q < s.ConstructionQueue.Constructions.Length; q++)
                        {
                            var c = s.ConstructionQueue.Constructions[q];
                            var defName = c.ConstructibleDefinition != null ? c.ConstructibleDefinition.Name : StaticString.Empty;
                            decimal? qCost = NativeValue.ExactPrice(c.Cost);
                            decimal? qInv = NativeValue.ExactPrice(c.InvestedResource);
                            if (c.ConstructibleDefinition is EmpireWideConstructionParticipationDefinition &&
                                !TryFindOwnEmpireWideConstructionForParticipation(worldSnap, me.EmpireIndex,
                                    c.ConstructibleDefinition, defName.ToString(), out qCost, out qInv))
                            {
                                // A local participation row is not the pooled project progress.
                                qCost = qInv = null;
                            }
                            if (q == 0) headInvested = qInv;
                            dto.ConstructionQueue.Add(new QueuedConstructionDto
                            {
                                QueueIndex = q,
                                ConstructionId = c.Id,
                                Unicity=c.ConstructibleDefinition?.Unicity.ToString(),
                                DefinitionName = defName.ToString(),
                                LocalizedName = LocalizationResolver.LocalizeConstructible(defName),
                                Category = c.ConstructibleDefinition != null ? c.ConstructibleDefinition.ConstructibleType.ToString() : string.Empty,
                                ProductionCostExact = qCost,
                                InvestedProductionExact = qInv,
                                ProductionCost = (float?)qCost,
                                InvestedProduction = (float?)qInv,
                                BuyoutMoneyCost=NativeValue.Price(c.BuyoutCost),
                                // Population buyout is valid only with an eligible, matched presentation row.
                                BuyoutMoneyExact=NativeValue.ExactPrice(c.BuyoutCost),
                                TargetColumn = c.Position.Column,
                                TargetRow = c.Position.Row,
                                TargetTileIndex = c.TileIndex,
                                FailureFlags = NativeFlags.Describe(MaskHiddenSpawnArmyFailureFlags(c.FailureFlags, c.ConstructibleDefinition, s, me.EmpireIndex))
                            });
                        }
                    }
                    dto.CurrentProductionInvested = headInvested;
                    SandboxOrderDiagnostics.ReadQueuePresentation(me.EmpireIndex,dto);
                    // Preserve the independent snapshot head only with matching construction
                    // identity and progress. It cannot certify or replace a city's private queue.
                    // A camp may have the snapshot head alone. Never extend it to other rows.
                    if (uiSettlementInfo.HasValue && dto.ConstructionQueue.Count > 0)
                    {
                        var head = dto.ConstructionQueue[0];
                        var ui = uiSettlementInfo.Value.CurrentConstructionInfo;
                        if (ui.IsInQueue && ui.QueueIndex == 0 && head.QueueIndex == 0 && head.ConstructionId != 0 &&
                            (head.Presentation == null ? s.SettlementStatus != SettlementStatuses.City :
                                SandboxOrderDiagnostics.SameQueueHeadProgress(head.Presentation, ui)) &&
                            ui.SettlementSimulationEntityGUID == dto.SettlementGuid && ui.EmpireIndex == me.EmpireIndex &&
                            ui.ConstructibleDefinitionName.ToString() == head.DefinitionName && ui.TileIndex == head.TargetTileIndex &&
                            ui.NumberOfRemainingProductionTurn >= 0 && ui.NumberOfRemainingProductionTurn != int.MaxValue)
                        {
                            head.CurrentUiRemainingTurns = ui.NumberOfRemainingProductionTurn;
                            if (head.Presentation == null)
                                head.TurnsRemainingEstimate = ui.NumberOfRemainingProductionTurn;
                        }
                    }
                }
                else if (uiSettlementInfo.HasValue &&
                         uiSettlementInfo.Value.CurrentConstructionInfo.IsInQueue &&
                         uiSettlementInfo.Value.CurrentConstructionInfo.QueueIndex == 0 &&
                         uiSettlementInfo.Value.CurrentConstructionInfo.SettlementSimulationEntityGUID == dto.SettlementGuid &&
                         uiSettlementInfo.Value.CurrentConstructionInfo.EmpireIndex == me.EmpireIndex)
                {
                    // B-H6: the UI fallback only knows the current construction's invested progress; never
                    // mirror it into CurrentProductionStock (Reserve) - that caused the prompt double count.
                    dto.CurrentProductionInvested =
                        NativeValue.ExactPrice(uiSettlementInfo.Value.CurrentConstructionInfo.ProductionInvested);
                }

                // Batch 2 (P0-B): L1 settlement legality facts (real population-assignment policy,
                // priority-ordered workplaces, 13 city_admin op summaries and per-deposit develop_deposit
                // diagnostics). The returned L1 snapshot also feeds the available-construction legality
                // fields in the loop below; null means "L1 unavailable, keep fail-closed defaults".
                var l1SettlementFacts = PopulateSettlementLegalityFacts(dto, s, me, worldSnap);

                // Complete Available Constructions + Valid Placement Tiles for Positionable Districts
                if (s.AvailableConstructions != null)
                {
                    for (int a = 0; a < s.AvailableConstructions.Length; a++)
                    {
                        var ac = s.AvailableConstructions[a];
                        if (ac.ConstructibleDefinition == null || ac.ProviderEmpireIndex < -1 ||
                            ac.ProviderEmpireIndex >= 0 && !DiplomaticViewerRules.KnowsMajor(view.Meta,ac.ProviderEmpireIndex)) continue;

                        var defName = ac.ConstructibleDefinition.Name;
                        if (ac.ConstructibleDefinition is ArtificialWonderDefinition &&
                            !SandboxWondersL1Access.ReadVisibleClaim(me.EmpireIndex,defName,out _,out _))continue;
                        // Shared participation and its authoritative parent are distinct rows.
                        // The client uses the parent's live invested stock for a progress display.
                        var district=ac.ConstructibleDefinition as DistrictDefinition;
                        var acDto = new AvailableConstructionDto
                        {
                            IsEmpireWideConstruction=ac.ConstructibleDefinition is EmpireWideConstructionDefinition,
                            IsSharedParticipation=ac.ConstructibleDefinition is EmpireWideConstructionParticipationDefinition,
                            IsProvidingFameOnBuild=ac.ConstructibleDefinition.IsProvidingFameOnBuild,
                            IsPositionable=ac.ConstructibleDefinition.IsPositionable,
                            Unicity=ac.ConstructibleDefinition.Unicity.ToString(),
                            AllowsBoroughExtension=district?.AllowBoroughExtension,
                            VisibilityConstraint=district?.TileVisibilityPrerequisite.Constraint.ToString(),
                            VisibilityStatus=district?.TileVisibilityPrerequisite.Visibility.ToString(),
                            DefinitionName = defName.ToString(),
                            LocalizedName = LocalizationResolver.LocalizeConstructible(defName),
                            Category = ac.ConstructibleDefinition.ConstructibleType.ToString(),
                            IsAvailable = ac.IsAvailable,
                            FailureFlags = NativeFlags.Describe(ac.FailureFlags),
                            ProductionCost = NativeValue.Price(ac.ProductionCost),
                            ProductionCostExact = NativeValue.ExactPrice(ac.ProductionCost),
                            MoneyInstantCost = NativeValue.Price(ac.MoneyInstantCost),
                            MoneyInstantExact = NativeValue.ExactPrice(ac.MoneyInstantCost),
                            InfluenceInstantCost = NativeValue.Price(ac.InfluenceInstantCost),
                            InfluenceInstantExact = NativeValue.ExactPrice(ac.InfluenceInstantCost),
                            PopulationInstantCost = NativeValue.Price(ac.PopulationInstantCost),
                            PopulationInstantExact = NativeValue.ExactPrice(ac.PopulationInstantCost),
                            MoneyCompletionExact=NativeValue.ExactPrice(ac.MoneyCompletionCost),
                            BuyoutWithMoneyCost=NativeValue.Price(ac.BuyoutWithMoneyCost),
                            BuyoutWithInfluenceCost=NativeValue.Price(ac.BuyoutWithInfluenceCost),
                            BuyoutMoneyExact=NativeValue.ExactPrice(ac.BuyoutWithMoneyCost),
                            BuyoutInfluenceExact=NativeValue.ExactPrice(ac.BuyoutWithInfluenceCost),
                            PlacementRequirements=SandboxWondersL1Access.ReadPlacementText(district,out _),
                            IsArtificialWonder=ac.ConstructibleDefinition is ArtificialWonderDefinition,
                            AdditionalExploitationTiles = ac.AdditionalExploitationTiles,
                            ProviderEmpireIndex = ac.ProviderEmpireIndex
                        };

                        // Batch 2 (P0-B): raw FullFailureFlags / L4 constructible legality / exact L1
                        // Influence instant+buyout total and affordability.
                        ApplyAvailableConstructionLegality(acDto, ac, s, me.EmpireIndex, l1SettlementFacts);
                        NativeDescriptorEffectFormatter.PopulateConstructibleEffects(acDto, ac.ConstructibleDefinition);
                        if (acDto.RequiredResources.Count!=0)
                            acDto.RequiredResources=ConstructionResources.Visible(view.Economy.Resources,acDto.RequiredResources);

                        bool evalInfraGain = ac.IsAvailable ||
                            (ac.FailureFlags & ConstructionFailureFlags.UniqueConstructibleInConstruction) != 0;
                        if (evalInfraGain && ac.ConstructibleDefinition is SettlementImprovementDefinition impDef)
                        {
                            var preview = SandboxTooltipEvaluators.ExtractInfrastructureGainPreview(me.EmpireIndex, s.SimulationEntityGUID, impDef);
                            acDto.ImmediateCityGainsAvailable = preview != null;
                            if (preview != null) acDto.ImmediateCityGainLines = preview;
                        }

                        // Batch 2 (P0-B): emit the tile list in engine Territory.TileIndexes order and
                        // pass all visible tiles through, leaving pagination to the client.
                        if (!(ac.ConstructibleDefinition is ArtificialWonderDefinition wonder) ||
                            ac.IsAvailable && SandboxWondersL1Access.OwnWonderPlacement(me.EmpireIndex,wonder))
                            PopulateValidPlacementTiles(acDto, ac, s, placementSnap, worldSnap, validTilesBuf);

                        dto.AvailableConstructions.Add(PopulateAvailableConstructionMetadata(acDto, ac.ConstructibleDefinition));
                    }
                }

                if (!StillOwned() || s.SettlementStatus==SettlementStatuses.City &&
                    (!ReadControlledCityIdentity(liveCity,s.TileIndex,out var currentFlags,out var currentOrigin) ||
                        currentFlags!=rawCityFlags || currentOrigin!=original))
                { MissingSettlement(); continue; }
                view.Settlements.Add(dto);
            }
        }


        private static void ExtractDomain8Map(
            EmpireCompleteHumanView view,
            AIEmpire me,
            Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap,
            Amplitude.Mercury.Interop.AI.WorldSnapshot worldSnap,
            int[] detectMap,
            bool includeHexes)
        {
            var map = view.Map;
            var tiles = worldSnap.Tiles;
            var tileInfos = worldSnap.TileInfo;
            int totalTiles = tiles != null ? tiles.Length : 0;
            map.TotalWorldTiles = totalTiles;
            map.HexTilesIncluded = includeHexes;

            var terrainDefs = worldSnap.TerrainTypeDefinitions;
            var deposits = worldSnap.ResourceDeposits;
            int empireIdx = me.EmpireIndex;

            // Batch 1 (P0-A): definition tables + landmark / natural-wonder instance tables (L1 World/Tables
            // and Simulation.World, with the presentation WorldSnapshot definition table as a fallback).
            // These are static world data (no per-empire state) - the per-tile emission below stays FoW gated.
            var biomeDefinitions = TryGetBiomeDefinitionTable();
            var naturalWonderDefinitions = TryGetNaturalWonderDefinitionTable();
            var landmarkInfos = TryGetWorldLandmarkInfo();
            var naturalWonderInfos = TryGetWorldNaturalWonderInfo();
            var naturalWonderIndexByTile = BuildNaturalWonderIndexByTile(naturalWonderInfos);

            // AITile.DistrictName is often empty. Both sources must pass the same live/own gate.
            var extensionDistrictNameByTile = BuildExtensionDistrictNameByTile(worldSnap);

            // ZeroRender L1 primary: prefer synchronous World.CollectibleInfo before PresentationData fallback.
            var collectibleIndexByTile = BuildCollectibleIndexByTile(
                null, gameSnap, empireIdx, foWFilter: true);

            // Domain 10 has not been built yet. Mirror the native seat contact
            // criteria here, before placing any owner ID on a territory or a deposit.
            var knownOwners = CollectKnownTerritoryOwners(view, me, gameSnap);
            var ownedTerritories = new HashSet<int>();
            // Explored Territories
            if (worldSnap.Territories != null)
            {
                for (int i = 0; i < worldSnap.Territories.Length; i++)
                {
                    var terr = worldSnap.Territories[i];
                    if (terr == null) continue;
                    float ratio = gameSnap.ComputeTerritoryExploredPercentage(terr, me.EmpireBits);
                    if (!(ratio>0f && ratio<=1f)) continue;

                    var observed = BuildTerritoryDto(terr, worldSnap, me, empireIdx, ratio, godView: false, knownOwners: knownOwners);
                    ViewerMapProjection.RestrictTerritoryContacts(view.Meta, observed);
                    map.ExploredTerritories.Add(observed);
                    if (observed.OwnerEmpireIndex == empireIdx) ownedTerritories.Add(observed.TerritoryIndex);
                }
            }

            // Explored Hex Tiles (strictly skipping Unexplored tiles!)
            int exploredCount = 0;
            int visibleCount = 0;
            int detectedCount = 0;
            var rawYields=includeHexes ? RawTileTables.Read(worldSnap) : null;
            view.Map.RawTileYieldsFilteredInBridge = rawYields != null;

            for (int t = 0; t < totalTiles; t++)
            {
                bool explored = gameSnap.IsPositionExploredFor(t, empireIdx);
                if (!explored) continue;

                exploredCount++;
                bool visible = gameSnap.IsPositionVisibleFor(t, empireIdx);
                if (visible) visibleCount++;
                bool detected = detectMap != null && t < detectMap.Length && (detectMap[t] & me.EmpireBits) != 0;
                if (detected) detectedCount++;

                if (!includeHexes) continue;

                var tile = tiles[t];
                if (tileInfos == null || t >= tileInfos.Length)
                {
                    if (map.HexTilesIncluded)
                        view.DiagnosticsWarnings.Add("Missing explored tile metadata. Map is incomplete.");
                    map.HexTilesIncluded = false;
                    continue;
                }
                var ti = tileInfos[t];

                string terrainName = string.Empty;
                if (terrainDefs != null && ti.TerrainType < terrainDefs.Length && terrainDefs[ti.TerrainType] != null)
                {
                    terrainName = terrainDefs[ti.TerrainType].Name.ToString();
                }

                int depIdxForPlayer=SeatDeposit(worldSnap,me,t,visible);
                string depName=depIdxForPlayer>=0 ? deposits[depIdxForPlayer].Resource.ToString() : string.Empty;

                ulong visibleArmyGuid = 0;
                if (visible && tile.Army != null && tile.Army.TileIndex == t && OnOwnTile(tile.Army.EmpireIndex, tile.Army.SimulationEntityGUID, t))
                {
                    if (tile.Army.EmpireIndex == empireIdx || !IsArmyInvisibleToViewer(tile.Army, empireIdx))
                        visibleArmyGuid = tile.Army.SimulationEntityGUID;
                }

                ulong visibleSquadGuid = 0;
                if (visible && tile.Squadron != null && tile.Squadron.TileIndex == t && OnOwnSquadronTile(tile.Squadron.EmpireIndex, tile.Squadron.SimulationEntityGUID, t))
                {
                    if (tile.Squadron.EmpireIndex == empireIdx || !IsArmyInvisibleToViewer(tile.Squadron, empireIdx))
                        visibleSquadGuid = tile.Squadron.SimulationEntityGUID;
                }

                string landmarkName = ResolveLandmarkName(landmarkInfos, ti);
                // A single per-seat decision gates both the POI label and its yield.
                string poiName = PlayerPoiName(me,worldSnap,t);
                string naturalWonderName = ResolveNaturalWonderName(
                    naturalWonderInfos, naturalWonderIndexByTile, naturalWonderDefinitions, ti, t);

                int collectibleIndex = -1;
                // A lookup miss must stay -1: TryGetValue would overwrite the value with 0 (a legal row index).
                if (visible && collectibleIndexByTile.TryGetValue(t, out int foundCollectibleIndex))
                    collectibleIndex = foundCollectibleIndex;

                bool ownTile = tileInfos != null && t < tileInfos.Length && ownedTerritories.Contains(ti.TerritoryIndex);
                bool knowStructures = ViewerMapProjection.CanSeeImprovements(empireIdx, ownTile ? empireIdx : -1, visible);
                bool knowNeighbors = AreAdjacentTilesExplored(tile, gameSnap, empireIdx, totalTiles);
                var hexDto = new HexTileCompleteState
                {
                    TileIndex = t,
                    Column = tile.WorldPosition.Column,
                    Row = tile.WorldPosition.Row,
                    TerritoryIndex = ti.TerritoryIndex,
                    VisibilityState = visible ? "LiveVisible" : (detected ? "Detected" : "ExploredFogged"),
                    Biome = ResolveBiomeName(biomeDefinitions, ti),
                    TerrainType = terrainName,
                    Elevation = ti.Elevation,
                    // v0.6.9 (#3 / FB#3): export bit 0 (whole-hex mountain) only; strip bits 1..6 (RidgeAdjacencies << 1) to prevent cloud inference.
                    RidgeBitmask = ti.HasRidge & 1,
                    IsWater = tile.IsWater,
                    HasRiver = ti.HasRiver(),
                    IsChokePoint = knowNeighbors ? (bool?)tile.IsChokePoint : null,
                    HigherThanNeighbours = knowNeighbors ? (bool?)tile.GreaterElevationThanAdjacentTiles : null,
                    MovementType = tile.MovementType.ToString(),
                    MovementCost = NormalizeMovementCost(tile.MovementCost),
                    NodeFlags = knowStructures ? tile.NodeFlags.ToString() :
                        (tile.NodeFlags & ~(Amplitude.Mercury.Simulation.NodeFlags.MovingOnRoad |
                                            Amplitude.Mercury.Simulation.NodeFlags.MovingOnRail)).ToString(),
                    BaseFims = rawYields?.At(ti,poiName),
                    LandmarkName = landmarkName,
                    PoiName = poiName,
                    NaturalWonderName = naturalWonderName,
                    DistrictName = !knowStructures ? string.Empty : !string.IsNullOrEmpty(tile.DistrictName)
                        ? tile.DistrictName
                        : (extensionDistrictNameByTile.TryGetValue(t, out string extDistName) ? extDistName : string.Empty),
                    ResourceDepositIndex = depIdxForPlayer,
                    ResourceDepositName = depName,
                    CollectibleIndex = collectibleIndex,
                    VisibleArmyGuid = visibleArmyGuid,
                    VisibleSquadronGuid = visibleSquadGuid,
                    // World slots include invisible units. Only the filtered ActiveBattles list reports combatants.
                    BattleUnitIndex = null,
                    BorderDistance = knowNeighbors ? NormalizeBorderDistance(tile.BorderDistance) : -1
                };
                if (visible && !string.IsNullOrEmpty(hexDto.DistrictName))
                    hexDto.VisibleDistrictGuid=ReadVisibleDistrictIdentity(t,hexDto.DistrictName);
                if (!knowStructures) ViewerMapProjection.HideUnobservedImprovements(hexDto,hexDto.NodeFlags);
                PopulateHexNeighbors(hexDto, tile, t, ti.HasRidge, tiles, tileInfos, gameSnap, empireIdx, godView: false);
                map.ExploredHexTiles.Add(hexDto);
            }

            map.ExploredTileCount = exploredCount;
            map.VisibleTileCount = visibleCount;
            map.DetectedTileCount = detectMap != null && detectMap.Length >= totalTiles ? (int?)detectedCount : null;

            // Visible AND Through-Fog Detected Curiosities / Collectibles (v0.6.5 P1-6 / SRC-060):
            // the allowed global GameSnapshot.Data.CollectibleInfo pool is the authoritative source (the
            // AI world-snapshot pool is empty in live). FoW + collected filtering happens in the helper.
            ExtractVisibleCollectiblesFromUiSnapshot(view, me, gameSnap, worldSnap);
            if (includeHexes)
            {
                ReadVisibleOccupations(view,me.EmpireIndex,gameSnap);
                ReadVisibleRoads(view,gameSnap,empireIdx);
            }
        }


        private static ulong? ReadVisibleDistrictIdentity(int tile,string district)
        {
            if (WorldL1Pools.TryGetDistrictInfoAtTile(tile, out var l1Row, out bool l1Ready))
                return l1Row.SimulationEntityGUID != 0 && l1Row.DistrictDefinitionName.ToString() == district ? (ulong?)l1Row.SimulationEntityGUID : null;
            if (l1Ready) return null;
            var frame=UISnapshots.GameSnapshot?.PresentationData;
            if (frame?.DistrictInfoIndexMap==null || tile<0 || tile>=frame.DistrictInfoIndexMap.Length ||
                frame.DistrictInfo.Data==null || frame.DistrictInfo.Length>frame.DistrictInfo.Data.Length)return null;
            int slot=frame.DistrictInfoIndexMap[tile];
            if (slot<0 || slot>=frame.DistrictInfo.Length || frame.GetDistrictIndexAt(tile)!=slot)return null;
            var row=frame.DistrictInfo[slot];
            if (row.PoolAllocationIndex!=slot || row.TileIndex!=tile || row.SimulationEntityGUID==0 ||
                row.DistrictDefinitionName.ToString()!=district)return null;
            return row.SimulationEntityGUID;
        }

        private static TerritoryCompleteState BuildTerritoryDto(
            AITerritory terr,
            Amplitude.Mercury.Interop.AI.WorldSnapshot worldSnap,
            AIEmpire viewerEmpire,
            int viewerIndex,
            float exploredRatio,
            bool godView,
            HashSet<int> knownOwners = null)
        {
            var gameSnap = AISnapshots.Game;
            var cultureSnap = AISnapshots.Culture;
            var relSnap = AISnapshots.Religion;
            int terrIdx = (int)terr.TerritoryIndex;

            // MercuryTerritoryDataProvider reads this same native claim and border row.
            // BindEntities can fail to resolve a claimed territory's settlement. A
            // missing settlement therefore never clears a claim or makes a tile free.
            int nativeOwner = terr.Info.EmpireIndex;
            int? ownerIdx = ViewerMapProjection.ObservedOwner(terr.Info.Claimed, nativeOwner,
                godView || knownOwners?.Contains(nativeOwner) == true);
            bool ownTerritory = viewerIndex >= 0 && ownerIdx == viewerIndex;
            ulong settlementGuid = 0;
            string settlementName = string.Empty;
            string settlementStatus = string.Empty;
            bool canSeeSettlementCenter = false;
            if (ownerIdx >= 0 && terr.Settlement != null && terr.Settlement.Empire?.EmpireIndex == ownerIdx &&
                terr.Info.SettlementGUID != 0 && terr.Info.SettlementGUID == terr.Settlement.SimulationEntityGUID)
            {
                int centerIndex = terr.Settlement.TileIndex;
                canSeeSettlementCenter = godView || (gameSnap != null && centerIndex >= 0 &&
                    centerIndex < worldSnap.Tiles.Length && gameSnap.IsPositionExploredFor(centerIndex, viewerIndex) &&
                    gameSnap.IsPositionVisibleFor(centerIndex, viewerIndex));
                // Fog retains the native IsOwnedByCity border class, not the current
                // settlement's construction stage or name from the raw entity.
                if (canSeeSettlementCenter || ownTerritory)
                {
                    settlementStatus = terr.Settlement.SettlementStatus.ToString();
                    settlementGuid = terr.Settlement.SimulationEntityGUID;
                    settlementName = terr.Settlement.Name ?? string.Empty;
                }
            }

            int domCulture = -1;
            if (cultureSnap != null && cultureSnap.CulturalBeliefInfo.Data != null && terrIdx >= 0 && terrIdx < cultureSnap.CulturalBeliefInfo.Length)
                domCulture = cultureSnap.CulturalBeliefInfo[terrIdx].InfluencerBeliefIndex;

            int domReligion = -1;
            if (relSnap != null && relSnap.ReligionBeliefInfo.Data != null && terrIdx >= 0 && terrIdx < relSnap.ReligionBeliefInfo.Length)
                domReligion = relSnap.ReligionBeliefInfo[terrIdx].InfluencerBeliefIndex;

            // Resolve the native major belief index before applying the viewer contact filter.
            int? domCultureEmpire = ResolveCultureEmpireFromBelief(worldSnap, domCulture);

            int? continentIndex = godView
                ? (int?)(terr.Info.ContinentIndex >= 0 ? terr.Info.ContinentIndex : terr.ContinentIndex) : null;
            string continentName = continentIndex.HasValue ? ResolveContinentName(worldSnap, continentIndex.Value) : null;

            // Public border tint can persist in fog. Global snapshot rows for facilities, attached city,
            // patrols and deposits are current observations, never the viewer's last-seen state.
            var coverage = InspectTerritoryCoverage(terr, worldSnap, gameSnap, viewerIndex, godView);
            bool whole = godView || coverage.AllExplored && exploredRatio==1f;
            bool knowFacilities = godView || ownTerritory || whole && coverage.AllVisible;
            int visualCenter = terr.VisualCenter.ToTileIndex();
            bool knowCenter = godView || (gameSnap != null && visualCenter >= 0 && visualCenter < worldSnap.Tiles.Length &&
                gameSnap.IsPositionExploredFor(visualCenter, viewerIndex));
            Amplitude.Mercury.Interop.TerritoryInfo? uiTerritory = WorldL1Pools.TryGetTerritoryInfo(terrIdx, out var l1Terr, out bool l1TerrReady)
                ? (Amplitude.Mercury.Interop.TerritoryInfo?)l1Terr
                : (l1TerrReady ? null : TryGetUiTerritoryInfo(UISnapshots.GameSnapshot?.PresentationData, terrIdx));
            int adminTile = uiTerritory.HasValue ? uiTerritory.Value.AdministrativeDistrictTileIndex : -1;
            bool adminTileExplored = !godView && adminTile >= 0 && adminTile < worldSnap.Tiles.Length &&
                gameSnap != null && gameSnap.IsPositionExploredFor(adminTile, viewerIndex);
            bool adminTileVisible = adminTileExplored && gameSnap.IsPositionVisibleFor(adminTile, viewerIndex);
            bool exposeTerritoryAdminState = godView || ownTerritory || adminTileVisible;
            bool exposeTerritoryPatrolState = knowFacilities;

            var dto = new TerritoryCompleteState
            {
                TerritoryIndex = terrIdx,
                Name = !string.IsNullOrEmpty(terr.Info.LocalizedName) ? terr.Info.LocalizedName : terr.Info.NameKey,
                ContinentIndex = continentIndex,
                ContinentName = continentName,
                // Territory generation, AI adjacency and spawn flags are not per-player observations.
                // A player can inspect terrain and water on each explored hex independently.
                IsOcean = godView ? (bool?)terr.IsOcean : null,
                IsCoastal = godView ? (bool?)terr.IsCoastal : null,
                IsIsland = godView ? (bool?)terr.IsIsland : null,
                IsNewWorld = godView ? (bool?)terr.IsNewWorld : null,
                VisualCenterColumn = knowCenter ? (int)terr.VisualCenter.Column : -1,
                VisualCenterRow = knowCenter ? (int)terr.VisualCenter.Row : -1,
                VisualCenterTileIndex = knowCenter ? visualCenter : -1,
                TotalTileCount = whole ? terr.TileIndexes?.Length : null,
                ExploredRatio = whole ? (float?)exploredRatio : null,
                // AI FirstSynchronize scans every terrain and POI, including minor
                // spawn reservations. Its only graphical reader is an AI debug layer.
                AnyClaimableTile = godView ? (bool?)terr.AnyClaimableTile : null,
                OwnerEmpireIndex = ownerIdx,
                SettlementGuid = settlementGuid,
                SettlementCenterTileIndex = settlementGuid > 0 && (canSeeSettlementCenter || ownTerritory)
                    ? terr.Settlement.TileIndex : -1,
                SettlementName = settlementName,
                SettlementStatus = settlementStatus,
                IsOwnedByCity = terr.Info.IsOwnedByCity,
                HasHarbour = knowFacilities ? (bool?)terr.HasHarbour : null,
                // LIVE-05: Territory.HasAirport is true-by-default for settlement-less territories (engine
                // default field value); require an owning settlement so neutral/ocean land never claims an
                // airport. Owned cities without an airport already report false from the engine.
                HasAirport = knowFacilities && terr.Settlement != null ? (bool?)terr.HasAirport : null,
                HasAirField = knowFacilities ? (bool?)terr.HasAirField : null,
                HasTrainStation = knowFacilities ? (bool?)terr.HasTrainStation : null,
                HasMissileSilo = knowFacilities ? (bool?)terr.HasMissileSilo : null,
                HasMilitaryDistrict = knowFacilities ? (bool?)terr.HasMilitaryDistrict : null,
                NumberOfDistricts = knowFacilities ? (int?)terr.NumberOfDistricts : null,
                NaturalWonderCount = whole ? (int?)terr.NaturalWonderCount : null,
                LandmarkCount = whole ? (int?)terr.LandmarkCount : null,
                IsBeingTakenAway = knowFacilities ? (bool?)terr.IsBeingTakenAway : null,
                // SettleCostByTerritory has no selected formation or player cursor.
                // Actual site prices are scoped to native formation and order checks.
                // The synchronizer only ever stores a placeholder zero in StealCostByTerritory.
                // No player quote has been observed for this separate action.
                Claimed = terr.Info.Claimed,
                // B-H5/V67-H3: withhold unexplored AdminCenterTileIndex and non-live-visible patrol mask.
                PatrolledByEmpireBits = exposeTerritoryAdminState && uiTerritory.HasValue && exposeTerritoryPatrolState
                    ? (int?)uiTerritory.Value.PatrolledByEmpires : null,
                Patrolled = exposeTerritoryAdminState && uiTerritory.HasValue && exposeTerritoryPatrolState
                    ? (bool?)(uiTerritory.Value.PatrolledByEmpires != 0) : null,
                AdminCenterTileIndex = exposeTerritoryAdminState && uiTerritory.HasValue
                    ? uiTerritory.Value.AdministrativeDistrictTileIndex : -1,
                DemilitarizedByEmpireIndex = uiTerritory.HasValue ? uiTerritory.Value.DemilitarizedByEmpireIndex : -1,
                RoundHouseIndex = knowFacilities && uiTerritory.HasValue ? uiTerritory.Value.RoundHouseIndex : -1,
                DominantCultureEmpireIndex = domCultureEmpire.HasValue ? domCultureEmpire.Value : -1,
                DominantCultureBeliefIndex = domCulture,
                DominantReligionIndex = domReligion
            };

            if (terr.Adjacencies != null)
            {
                for (int a = 0; a < terr.Adjacencies.Length; a++)
                {
                    var adj = terr.Adjacencies[a];
                    if (!godView && !coverage.ObservedBorders.Contains(adj.TerritoryIndex)) continue;
                    dto.Adjacencies.Add(new TerritoryAdjacencyDto
                    {
                        AdjacentTerritoryIndex = adj.TerritoryIndex,
                        TransitionType = godView ? adj.Transition.ToString() : null
                    });
                }
            }

            if (terr.ResourceDeposits != null && worldSnap.Tiles != null)
            {
                for (int r = 0; r < terr.ResourceDeposits.Length; r++)
                {
                    var dep = terr.ResourceDeposits[r];
                    if (dep.TileIndex < 0 || dep.TileIndex >= worldSnap.Tiles.Length) continue;
                    if (!godView && (gameSnap == null || !gameSnap.IsPositionExploredFor(dep.TileIndex, viewerIndex)))
                        continue;
                    if (!godView && !HasResourceAppearedForEmpire(viewerEmpire, dep.Resource.ToString()))
                        continue;

                    var wp = worldSnap.Tiles[dep.TileIndex].WorldPosition;
                    bool observed = godView || ViewerMapProjection.CanSeeImprovements(viewerIndex, ownerIdx,
                        gameSnap.IsPositionVisibleFor(dep.TileIndex, viewerIndex));
                    bool? extractor = observed ? ReadVisibleExtractor(dep.TileIndex, ownerIdx, settlementGuid) : null;
                    // Batch 1 (P0-A): DepositIndex must be the engine's global deposit index (order param
                    // OrderResourceDepositInvestment.DepositIndex); the old code emitted the per-territory
                    // array position and CommandTranslator/PreFlight then sent a wrong deposit index.
                    int globalDepositIndex = godView ? BoundDeposit(worldSnap,dep.TileIndex) :
                        SeatDeposit(worldSnap,viewerEmpire,dep.TileIndex,gameSnap.IsPositionVisibleFor(dep.TileIndex,viewerIndex));
                    if (globalDepositIndex<0 || worldSnap.TileInfo[dep.TileIndex].TerritoryIndex!=terrIdx ||
                        worldSnap.ResourceDeposits[globalDepositIndex].Resource!=dep.Resource)continue;
                    var resourceRow = new ResourceDepositDto
                    {
                        DepositIndex = globalDepositIndex,
                        ResourceName = dep.Resource.ToString(),
                        LocalizedResourceName = LocalizationResolver.LocalizeKey(dep.Resource.ToString(), dep.Resource.ToString()),
                        IsStrategic = TryResolveResourceIsStrategic(dep.Resource),
                        TileIndex = dep.TileIndex,
                        Column = wp.Column,
                        Row = wp.Row,
                        TerritoryIndex = terrIdx,
                        ExtractorStateKnown = extractor.HasValue,
                        HasExtractor = extractor,
                        OwnerEmpireIndex = ownerIdx
                    };
                    if (observed)
                        ReadObservedDepositState(resourceRow, dep.Resource, ownerIdx >= 0 && ownerIdx == viewerIndex);
                    dto.ExploredResourceDeposits.Add(resourceRow);
                }
            }

            if (terr.Armies != null)
            {
                for (int a = 0; a < terr.Armies.Count; a++)
                {
                    var army = terr.Armies[a];
                    if (army == null) continue;
                    if (!godView)
                    {
                        if (gameSnap == null || army.TileIndex < 0 || army.TileIndex >= worldSnap.Tiles.Length ||
                            !gameSnap.IsPositionExploredFor(army.TileIndex, viewerIndex) ||
                            !gameSnap.IsPositionVisibleFor(army.TileIndex, viewerIndex)) continue;
                        if ((army.EmpireIndex != viewerIndex && IsArmyInvisibleToViewer(army, viewerIndex)) || !OnOwnTile(army.EmpireIndex, army.SimulationEntityGUID, army.TileIndex)) continue;
                    }
                    dto.VisibleArmyGuids.Add(army.SimulationEntityGUID);
                }
            }

            return dto;
        }

        internal static HashSet<int> CollectKnownTerritoryOwners(
            EmpireCompleteHumanView view,
            AIEmpire me,
            Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap)
        {
            int empireIdx = me.EmpireIndex;
            var knownOwners = new HashSet<int> { empireIdx };
            if (view.Meta.KnownFameStandings != null)
                foreach (var row in view.Meta.KnownFameStandings)
                    if (row != null && DiplomaticViewerRules.KnowsMajor(view.Meta, row.EmpireIndex))
                        knownOwners.Add(row.EmpireIndex);
            if (gameSnap?.MinorEmpires != null)
                foreach (var minor in gameSnap.MinorEmpires)
                    if (minor != null && minor.IsAlive && minor.EmpireIndex >= view.Meta.NumberOfMajorEmpires &&
                        (minor.MajorEmpireMet & me.EmpireBits) != 0 && minor.RelationPerMajorEmpire != null &&
                        empireIdx >= 0 && empireIdx < minor.RelationPerMajorEmpire.Length)
                        knownOwners.Add(minor.EmpireIndex);
            return knownOwners;
        }
    }
}
