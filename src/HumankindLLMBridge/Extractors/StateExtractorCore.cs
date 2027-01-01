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
using HumankindArena.PlayerScope;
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
    /// <summary>
    /// Extracts the complete 12-domain human-equivalent state for any MajorEmpire,
    /// strictly enforcing that empire's ExplorationMap, VisibilityMap, and DetectionMap.
    /// </summary>
    internal static partial class CompleteHumanStateExtractor
    {
        internal static SnapshotTileCoverage TileCoverage(Amplitude.Mercury.Interop.AI.GameSnapshot game,
            Amplitude.Mercury.Interop.AI.WorldSnapshot world) =>
            game == null || world == null ? default : new SnapshotTileCoverage(world.WorldWidth, world.WorldHeight,
                world.Tiles, game.ExplorationMap, game.VisibilityMap);

        public static GameOverviewDto ExtractOverview()
        {
            var gameSnap = AISnapshots.Game;
            var worldSnap = AISnapshots.World;
            if (!SandboxManager.IsStarted)
                return SnapshotSyncHook.BuildNotInGameOverview();
            if (!TileCoverage(gameSnap, worldSnap).Complete)
                throw new SnapshotSyncHook.SnapshotUnavailableException();
            var uiGameData = UISnapshots.GameSnapshot?.PresentationData;

            var dto = new GameOverviewDto
            {
                PluginVersion = Plugin.PluginVersion, Modules=Plugin.Modules,
                IsInGame = SandboxManager.IsStarted && gameSnap != null && worldSnap != null,
                GameId = SandboxAccess.GameId,
                Turn = gameSnap?.Turn,
                SandboxFrame = gameSnap?.SandboxFrame,
                CurrentSandboxState = gameSnap?.CurrentSandboxStateName,
                GameSpeedMultiplier = gameSnap==null?null:NativeValue.Reading(gameSnap.GameSpeedMultiplier),
                WorldWidth = worldSnap?.WorldWidth,
                WorldHeight = worldSnap?.WorldHeight,
                WorldWrap = worldSnap?.WorldWrap,
                WorldSeed = SandboxAccess.WorldSeed,
                NumberOfMajorEmpires = SandboxAccess.NumberOfMajorEmpires ?? gameSnap?.MajorEmpires?.Length,
                NumberOfMinorEmpires = SandboxAccess.NumberOfMinorEmpires,
                LocalEmpireIndex = SpectatorController.LocalSeat(),
                EndGameStatus = ResolveLiveGlobalEndGameStatus(gameSnap),
                CapturedAtUtc = SnapshotSyncHook.NextCapturedAtUtc(),
                Spectator = SpectatorController.GetConfig()
            };

            if (dto.EndGameStatus=="EndGame")
                dto.FinalScoreboard=ReadFinalScoreboard(dto.NumberOfMajorEmpires,
                    UISnapshots.EndGameSnapshot?.PresentationData,SandboxLegalityAccess.TryGetEndGameControllerFacts());

            if (gameSnap?.MajorEmpires != null)
            {
                int tileCount = worldSnap.Tiles.Length;
                for (int i = 0; i < gameSnap.MajorEmpires.Length; i++)
                {
                    var me = gameSnap.MajorEmpires[i];
                    if (me == null) continue;

                    int idx = me.EmpireIndex;
                    bool hasL1Flags = EndGameL1Scoreboard.TryReadEmpireTurnFlags(idx, out var l1Flags);
                    EmpireInfo? uiInfo = TryGetEmpireInfo(uiGameData, idx);

                    int explored = 0;
                    int visible = 0;
                    for (int t = 0; t < tileCount; t++)
                    {
                        if (gameSnap.IsPositionExploredFor(t, idx)) explored++;
                        if (gameSnap.IsPositionVisibleFor(t, idx)) visible++;
                    }

                    dto.MajorEmpires.Add(new EmpireSummaryDto
                    {
                        EmpireIndex = idx,
                        EmpireName = me.EmpireName ?? string.Empty,
                        PersonaName = me.PersonaName ?? string.Empty,
                        IsAlive = me.IsAlive,
                        IsControlledByHuman = me.IsControlledByHuman,
                        IsReady = (hasL1Flags ? l1Flags.IsReady : null) ?? uiInfo?.IsReady,
                        IsLockedByMandatories = (hasL1Flags ? l1Flags.IsLockedByMandatories : null) ?? uiInfo?.IsLockedByMandatories,
                        IsInBattle = (hasL1Flags ? l1Flags.IsInBattle : null) ?? uiInfo?.IsInBattle,
                        EraIndex = me.EraDefinitionIndex,
                        CurrentFactionName = me.FactionName.ToString(),
                        CurrentFactionLocalizedName = LocalizationResolver.Localize(me.FactionName),
                        AffinityOrientation = me.FactionOrientation.ToString(),
                        Fame = NativeValue.Number(me.Fame),
                        FameExact = NativeValue.Exact(me.Fame),
                        FameRank = GetFameRank(gameSnap, idx, uiInfo),
                        EraStarsCount = me.NumberOfEraStars,
                        EraStarsRequired = me.NumberOfEraStarsRequired,
                        CityCount = me.Cities != null ? me.Cities.Length : 0,
                        CityCap = me.CityCap,
                        TerritoryCount = me.Territories != null ? me.Territories.Length : 0,
                        ArmyCount = me.Armies != null ? me.Armies.Length : 0,
                        CombatStrength = NativeValue.Reading(me.CombatStrength),
                        MoneyStock = NativeValue.Number(me.MoneyStock),
                        MoneyStockExact = NativeValue.Exact(me.MoneyStock),
                        MoneyNet = NativeValue.Number(me.MoneyNet),
                        MoneyNetExact = NativeValue.Exact(me.MoneyNet),
                        InfluenceStock = NativeValue.Number(me.InfluenceStock),
                        InfluenceStockExact = NativeValue.Exact(me.InfluenceStock),
                        InfluenceNet = NativeValue.Number(me.InfluenceNet),
                        InfluenceNetExact = NativeValue.Exact(me.InfluenceNet),
                        ResearchNet = NativeValue.Number(me.ResearchNet),
                        ResearchNetExact = NativeValue.Exact(me.ResearchNet),
                        Stability = NativeValue.Reading(me.Stability),
                        ExploredTileCount = explored,
                        VisibleTileCount = visible
                    });
                }
            }

            if (gameSnap?.MinorEmpires != null)
            {
                for (int i = 0; i < gameSnap.MinorEmpires.Length; i++)
                {
                    var minor = gameSnap.MinorEmpires[i];
                    if (minor == null) continue;
                    EmpireInfo? uiInfo = TryGetEmpireInfo(uiGameData, minor.EmpireIndex);

                    dto.MinorEmpires.Add(new MinorEmpireSummaryDto
                    {
                        EmpireIndex = minor.EmpireIndex,
                        Name = minor.EmpireName ?? string.Empty,
                        IsAlive = minor.IsAlive,
                        Status = minor.Status.ToString(),
                        EraIndex = minor.EraIndex,
                        RemainingLifeTurns = uiInfo.HasValue ? NativeValue.Price(uiInfo.Value.RemainingLifeTimeInTurns) : null,
                        RemainingLifeTurnsExact = uiInfo.HasValue ? NativeValue.ExactPrice(uiInfo.Value.RemainingLifeTimeInTurns) : null,
                        IsPeaceful = uiInfo?.IsPeaceful,
                        SettlementCount = minor.Settlements != null ? minor.Settlements.Length : 0,
                        ArmyCount = minor.Armies != null ? minor.Armies.Length : 0,
                        CombatStrength = NativeValue.Reading(minor.CombatStrength)
                    });
                }
            }

            return dto;
        }

        public static SpectatorGodViewDto BuildGodView(GameOverviewDto overview, Dictionary<int, EmpireCompleteHumanView> views, bool includeHexes = true)
        {
            var god = new SpectatorGodViewDto
            {
                Overview = overview
            };

            foreach (var kv in views)
            {
                god.MajorEmpireViews.Add(kv.Value);
            }

            try
            {
                var worldSnap = AISnapshots.World;
                if (worldSnap?.Territories != null)
                {
                    for (int i = 0; i < worldSnap.Territories.Length; i++)
                    {
                        var terr = worldSnap.Territories[i];
                        if (terr == null) continue;
                        god.AllTerritories.Add(BuildTerritoryDto(terr, worldSnap, null, -1, 1f, godView: true));
                    }
                }

                bool wantGodHexes = false;
                if (includeHexes)
                {
                    foreach (var kv in views)
                    {
                        if (kv.Value?.Map != null && kv.Value.Map.HexTilesIncluded)
                        {
                            wantGodHexes = true;
                            break;
                        }
                    }
                }

                if (wantGodHexes && worldSnap?.Tiles != null)
                {
                    var tiles = worldSnap.Tiles;
                    var tileInfos = worldSnap.TileInfo;
                    var terrainDefs = worldSnap.TerrainTypeDefinitions;
                    var deposits = worldSnap.ResourceDeposits;
                    int total = tiles.Length;
                    var extensionDistrictNameByTile = BuildExtensionDistrictNameByTile(worldSnap);
                    // ZeroRender L1 primary: prefer synchronous World.CollectibleInfo before PresentationData fallback.
                    var godCollectibleIndexByTile = BuildCollectibleIndexByTile(
                        null, null, -1, foWFilter: false);

                    // Batch 1 (P0-A): god view still resolves the same authoritative definition /
                    // landmark / natural-wonder tables (god omniscient => no discovery gating).
                    var biomeDefinitions = TryGetBiomeDefinitionTable();
                    var naturalWonderDefinitions = TryGetNaturalWonderDefinitionTable();
                    var landmarkInfos = TryGetWorldLandmarkInfo();
                    var naturalWonderInfos = TryGetWorldNaturalWonderInfo();
                    var naturalWonderIndexByTile = BuildNaturalWonderIndexByTile(naturalWonderInfos);
                    // Raw POI definition table (god view omniscient => direct emission).
                    var poiDefs = worldSnap.PointOfInterestDefinitions;
                    var rawYields=RawTileTables.Read(worldSnap);

                    for (int t = 0; t < total; t++)
                    {
                        var tile = tiles[t];
                        if (tileInfos == null || t >= tileInfos.Length) continue;
                        var ti = tileInfos[t];
                        string terrainName = (terrainDefs != null && ti.TerrainType < terrainDefs.Length && terrainDefs[ti.TerrainType] != null)
                            ? terrainDefs[ti.TerrainType].Name.ToString()
                            : string.Empty;
                        int bound=BoundDeposit(worldSnap,t);
                        string depName = bound>=0
                            ? deposits[bound].Resource.ToString()
                            : string.Empty;
                        string poiName = string.Empty;
                        if (poiDefs != null && ti.HasPOI() && ti.PointOfInterest < poiDefs.Length && poiDefs[ti.PointOfInterest] != null)
                        {
                            poiName = poiDefs[ti.PointOfInterest].Name.ToString();
                        }

                        var godHex = new HexTileCompleteState
                        {
                            TileIndex = t,
                            Column = tile.WorldPosition.Column,
                            Row = tile.WorldPosition.Row,
                            TerritoryIndex = ti.TerritoryIndex,
                            VisibilityState = "GodOmniscient",
                            Biome = ResolveBiomeName(biomeDefinitions, ti),
                            TerrainType = terrainName,
                            Elevation = ti.Elevation,
                            RidgeBitmask = ti.HasRidge & 1,
                            IsWater = tile.IsWater,
                            HasRiver = ti.HasRiver(),
                            IsChokePoint = tile.IsChokePoint,
                            HigherThanNeighbours = tile.GreaterElevationThanAdjacentTiles,
                            MovementType = tile.MovementType.ToString(),
                            MovementCost = NormalizeMovementCost(tile.MovementCost),
                            NodeFlags = tile.NodeFlags.ToString(),
                            BaseFims = rawYields?.At(ti,poiName),
                            LandmarkName = ResolveLandmarkName(landmarkInfos, ti),
                            PoiName = poiName,
                            NaturalWonderName = ResolveNaturalWonderName(
                                naturalWonderInfos, naturalWonderIndexByTile, naturalWonderDefinitions, ti, t),
                            DistrictName = !string.IsNullOrEmpty(tile.DistrictName)
                        ? tile.DistrictName
                        : (extensionDistrictNameByTile.TryGetValue(t, out string extDistName) ? extDistName : string.Empty),
                            ResourceDepositIndex = bound,
                            ResourceDepositName = depName,
                            CollectibleIndex = godCollectibleIndexByTile.TryGetValue(t, out int godCollectibleIndex) ? godCollectibleIndex : -1,
                            VisibleArmyGuid = tile.Army != null ? (ulong)tile.Army.SimulationEntityGUID : 0UL,
                            VisibleSquadronGuid = tile.Squadron != null ? (ulong)tile.Squadron.SimulationEntityGUID : 0UL,
                            BattleUnitIndex = tile.BattleUnitIndex,
                            BorderDistance = NormalizeBorderDistance(tile.BorderDistance)
                        };
                        PopulateHexNeighbors(godHex, tile, t, ti.HasRidge, tiles, tileInfos, null, -1, godView: true);
                        god.AllGodHexTiles.Add(godHex);
                    }

                    if (WorldL1Pools.TryGetCollectibleInfoPool(out var l1ColPool, out int l1ColCap))
                    {
                        for (int c = 0; c < l1ColCap; c++)
                        {
                            var col = l1ColPool[c];
                            if (col.PoolAllocationIndex != c || col.SimulationEntityGUID == 0UL || col.EmpireAvailabilityBits == 0) continue;
                            if (col.TileIndex < 0 || col.TileIndex >= total) continue;
                            var wp = tiles[col.TileIndex].WorldPosition;
                            int terrIdx = (tileInfos != null && col.TileIndex < tileInfos.Length) ? tileInfos[col.TileIndex].TerritoryIndex : -1;
                            god.AllCuriosities.Add(new CuriosityDto
                            {
                                CollectibleIndex = c,
                                CollectibleType = col.CollectibleDefinitionName.ToString(),
                                DefinitionName = col.CollectibleDefinitionName.ToString(),
                                TileIndex = col.TileIndex,
                                Column = wp.Column,
                                Row = wp.Row,
                                TerritoryIndex = terrIdx,
                                IsAvailableToCollect = null,
                                IsVisible = true,
                                IsCollected = col.EmpireCollectedBits != 0
                            });
                        }
                    }
                    else if (worldSnap.CollectibleInfos.Data != null)
                    {
                        int worldColCount = Math.Min(worldSnap.CollectibleInfos.Length, worldSnap.CollectibleInfos.Data.Length);
                        for (int c = 0; c < worldColCount; c++)
                        {
                            var col = worldSnap.CollectibleInfos[c];
                            if (col.PoolAllocationIndex != c || col.SimulationEntityGUID == 0UL || col.EmpireAvailabilityBits == 0) continue;
                            if (col.TileIndex < 0 || col.TileIndex >= total) continue;
                            var wp = tiles[col.TileIndex].WorldPosition;
                            int terrIdx = (tileInfos != null && col.TileIndex < tileInfos.Length) ? tileInfos[col.TileIndex].TerritoryIndex : -1;
                            god.AllCuriosities.Add(new CuriosityDto
                            {
                                CollectibleIndex = c,
                                CollectibleType = col.CollectibleDefinitionName.ToString(),
                                DefinitionName = col.CollectibleDefinitionName.ToString(),
                                TileIndex = col.TileIndex,
                                Column = wp.Column,
                                Row = wp.Row,
                                TerritoryIndex = terrIdx,
                                IsAvailableToCollect = null,
                                IsVisible = true,
                                IsCollected = col.EmpireCollectedBits != 0
                            });
                        }
                    }
                    else
                    {
                        // v0.6.5 P1-6 / SRC-060: the AI world-snapshot collectible pool is empty in live;
                        // the allowed global GameSnapshot.Data.CollectibleInfo is the authoritative pool.
                        var uiCollectibleData = UISnapshots.GameSnapshot?.PresentationData;
                        if (uiCollectibleData != null && uiCollectibleData.CollectibleInfo.Data != null)
                        {
                            var uiCollectibles = uiCollectibleData.CollectibleInfo;
                            int uiColCount = Math.Min(uiCollectibles.Length, uiCollectibles.Data.Length);
                            for (int c = 0; c < uiColCount; c++)
                            {
                                var col = uiCollectibles[c];
                                if (col.PoolAllocationIndex != c || col.SimulationEntityGUID == 0UL || col.EmpireAvailabilityBits == 0) continue;
                                if (col.TileIndex < 0 || col.TileIndex >= total) continue;
                                var wp = tiles[col.TileIndex].WorldPosition;
                                int terrIdx = (tileInfos != null && col.TileIndex < tileInfos.Length) ? tileInfos[col.TileIndex].TerritoryIndex : -1;
                                god.AllCuriosities.Add(new CuriosityDto
                                {
                                    CollectibleIndex = c,
                                    CollectibleType = col.CollectibleDefinitionName.ToString(),
                                    DefinitionName = col.CollectibleDefinitionName.ToString(),
                                    TileIndex = col.TileIndex,
                                    Column = wp.Column,
                                    Row = wp.Row,
                                    TerritoryIndex = terrIdx,
                                    IsAvailableToCollect = null,
                                    IsVisible = true,
                                    IsCollected = col.EmpireCollectedBits != 0
                                });
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                god.DiagnosticsWarnings.Add("GodView.AllTerritories: " + ex.Message);
            }

            try
            {
                var battleSnap = AISnapshots.Battle;
                var worldSnap = AISnapshots.World;
                if (battleSnap != null && battleSnap.Battles != null)
                {
                    int count = Math.Min(battleSnap.BattleCount, battleSnap.Battles.Length);
                    for (int i = 0; i < count; i++)
                    {
                        god.AllActiveBattles.Add(BuildBattleDto(battleSnap, i, worldSnap));
                    }
                }
            }
            catch (Exception ex)
            {
                god.DiagnosticsWarnings.Add("GodView.AllActiveBattles: " + ex.Message);
            }

            try
            {
                god.TurnBarrier = LlmTurnBarrierController.GetStatus();
                god.AllTelegrams = DiplomaticTelegramBus.GetAllTelegrams(0);
            }
            catch (Exception ex)
            {
                god.DiagnosticsWarnings.Add("GodView.BarrierAndTelegrams: " + ex.Message);
            }

            return god;
        }

        public static EmpireCompleteHumanView ExtractEmpireHumanView(int empireIndex, bool includeHexes)
        {
            var sw = Stopwatch.StartNew();
            var view = new EmpireCompleteHumanView();
            ResourceAliases.Refresh();
            var gameSnap = AISnapshots.Game;
            var worldSnap = AISnapshots.World;

            if (gameSnap == null || worldSnap == null || gameSnap.MajorEmpires == null)
            {
                view.DiagnosticsWarnings.Add("Snapshots not initialized yet.");
                return view;
            }

            AIEmpire me = SeatReadProjection.Major(gameSnap.MajorEmpires, empireIndex, row => row.EmpireIndex);

            // GameSnapshot.IsPosition*For returns true for a non-major slot.
            // Prove that both tables point to this same major seat before any read.
            if (me == null || empireIndex < 0 || empireIndex >= sizeof(int) * 8 ||
                gameSnap.Empires == null || empireIndex >= gameSnap.Empires.Length ||
                !(gameSnap.Empires[empireIndex] is AIEmpire seat) || seat.EmpireIndex != empireIndex ||
                seat.EmpireBits != me.EmpireBits || unchecked((uint)seat.EmpireBits) != (1u << empireIndex))
            {
                view.UnavailableSections.Add("Map.ViewerIdentity");
                view.DiagnosticsWarnings.Add("The current major empire slot is unavailable.");
                return view;
            }

            var uiGameData = UISnapshots.GameSnapshot?.PresentationData;
            EmpireInfo? uiEmpireInfo = TryGetEmpireInfo(uiGameData, empireIndex);
            if (uiEmpireInfo?.EmpireIndex != empireIndex) uiEmpireInfo = null;
            var sight = SeatMapSight.Read(empireIndex, uiEmpireInfo, uiGameData);
            int? myExploreBits = sight.ExplorationBits;
            int? myVisBits = sight.VisibilityBits;
            int? myDetectBits = sight.DetectionBits;

            bool hasL1MetaEcon = MetaEraL1Facts.TryReadMetaAndEconomy(me.EmpireIndex, (ulong)me.SimulationEntityGUID, out var l1MetaEcon);

            // Domain 1: Meta, Turn, Victory & Mandatory Turn Blockers
            RunSection(view, "Domain1.Meta", () =>
                ExtractDomain1Meta(view, me, gameSnap, worldSnap, uiGameData, uiEmpireInfo, myExploreBits, myVisBits, myDetectBits, hasL1MetaEcon, l1MetaEcon));

            // Domain 1b (v0.6.5 P1-6 / SRC-050): viewer-owned EmpireInfo UI facts (EmpireInfoExtraDto).
            RunSection(view, "Domain1b.EmpireInfoExtra", () =>
                PopulateEmpireInfoExtraFacts(view, uiEmpireInfo));

            // Domain 2: Era, Culture Evolution & Era Stars
            RunSection(view, "Domain2.EraAndCulture", () =>
                ExtractDomain2EraAndCulture(view, me, uiEmpireInfo));

            // Domain 3: Economy, Treasury, Pollution & Resources
            RunSection(view, "Domain3.Economy", () =>
                ExtractDomain3Economy(view, me, uiEmpireInfo, hasL1MetaEcon, l1MetaEcon));

            // Domain 4: Complete Settlements (Cities, Outposts, Workplaces, Districts, Queue, Available Constructions & Valid Placement Tiles)
            RunSection(view, "Domain4.Settlements", () =>
                ExtractDomain4Settlements(view, me, worldSnap));

            // Domain 5: Complete Technology Tree & Queue
            RunSection(view, "Domain5.Technology", () =>
            {
                ExtractDomain5Technology(view, me);
                // v0.6.5 P1-1 / DTO-001: engine research cost / locks / prerequisites / reverse unlock
                // facts from the viewer's L1 technology snapshot + own DepartmentOfScience tables.
                FillTechnologyEngineFactsFromL1(view, me, uiEmpireInfo);
            });

            // Domain 6: Civics, Ideology & Cultural Influence
            RunSection(view, "Domain6.CultureAndCivics", () =>
                ExtractDomain6CultureAndCivics(view, me, gameSnap, worldSnap, uiEmpireInfo));

            // Domain 7: Religion & Tenets
            RunSection(view, "Domain7.Religion", () =>
                ExtractDomain7Religion(view, me, gameSnap, worldSnap, uiEmpireInfo));

            // Domain 8: Complete Fog-of-War-Isolated Map (Explored Territories + Full Explored Hex Tiles + Visible Collectibles)
            RunSection(view, "Domain8.Map", () =>
                ExtractDomain8Map(view, me, gameSnap, worldSnap, sight.DetectionMap, includeHexes));

            RunSection(view, "Domain8b.NeighbourOptions", () => VisibleSettlementTargets.Bind(view));

            // Domain 9: Military Forces (Own + Strictly Visible/Detected Foreign/Minor Armies, Squadrons, Strikes) & Active Battles
            RunSection(view, "Domain9.Military", () =>
                ExtractDomain9Military(view, me, gameSnap, worldSnap, uiGameData));

            // Domain 9b (Batch 2 P0-B): full viewer-filtered ActiveSieges from the allowed global
            // GameSnapshot.SiegeInfo snapshot, plus real L1 upgrade/heal legality for own armies
            // (Batch 1 CanUpgradeNow was optimistic). Both post-process the Domain 9 DTOs.
            RunSection(view, "Domain9b.SiegeAndArmyLegality", () =>
            {
                ExtractActiveSiegesForViewer(view, me, gameSnap, worldSnap);
                ApplyOwnArmyLegalityFacts(view, me);
            });

            // Domain 10: Diplomacy, War Support, Grievances, Demands, Surrender, Trade, Consulate, Gifts, Congress & Independent Peoples
            RunSection(view, "Domain10.Diplomacy", () =>
                ExtractDomain10Diplomacy(view, me, gameSnap, worldSnap, uiGameData));
            // Resolve contract counterparties against the same seat’s contact lists.
            // Domain 9c (v0.6.5 P1-6 / SRC-011): viewer mercenary contracts + engine army mercenary
            // duration (GameSnapshot.Data.MercenaryInfo / ArmyInfo; viewer-party rows only).
            RunSection(view, "Domain9c.MercenaryFacts", () =>
                ExtractViewerMercenaryFacts(view, me));

            RunSection(view, "Domain10d.ResourceReceipts", () => SandboxAccess.ReadResourceReceipts(view, me.EmpireIndex));
            RunSection(view, "Domain10c.PowerInvestor", () => AttachInvestorQuotes(view,me));
            RunSection(view, "Domain10b.ViewerArmyProjection", () =>
            {
                ViewerArmyProjection.Refresh(view, me.EmpireIndex);
                ReadVisibleArmyRelations(view);
            });
            var lateMap = new LateMapVisibility(view);
            RunSection(view, "Domain10e.LateWarTelemetry", () =>
            {
                var late=LateWarTelemetryExtractor.Extract(me.EmpireIndex,me,gameSnap,worldSnap,uiGameData,lateMap,BuildOwnActivePatrollingUnitGuids(view));
                view.LateWarTelemetry=UnitResourceScope.Limit(view,late);
                if (UnitResourceScope.MatchesAirportValue(view,late,NativeValue.ExactPrice(me.AirportUseOilPrerequisite)))
                    view.Military.AirportUseOilPrerequisite=NativeValue.Number(me.AirportUseOilPrerequisite);
            });

            // Domain 11: Cultural Wonders, Empire-Wide Constructions, National Projects & Deeds
            // Notification indices are positions in the global source. Resolve them
            // within this capture only, before any data leaves the seat boundary.
            var deedNotices=new Dictionary<int,CompetitiveDeedDto>();
            RunSection(view, "Domain11.WondersAndProjects", () =>
                ExtractDomain11WondersAndProjects(view, me, gameSnap, worldSnap, deedNotices));
            RunSection(view, "Domain11b.LateSocietyEconomy", () =>
                view.LateSocietyEconomy = LateSocietyEconomyExtractor.Extract(me.EmpireIndex, me, gameSnap, worldSnap, uiEmpireInfo, lateMap));

            // Domain 12: Active Narrative Events, Notifications & Mandatory Check Enrichment
            var pendingBattleNotices=new Dictionary<TurnNotificationDto,PendingBattleSlotNotice>();
            RunSection(view, "Domain12.EventsAndNotifications", () =>
                ExtractDomain12Events(view, me, gameSnap, deedNotices, pendingBattleNotices));

            // Domain 13 (Batch 2 P0-B): engine end-game rules/status (allowed EndGameSnapshot +
            // read-only L1 EndGameController). Runs last so it can reuse every already-extracted domain
            // (economy/pollution, diplomacy/vassals). Rankings/final fame are only emitted at EndGame.
            RunSection(view, "Domain13.EndGame", () =>
                ExtractEndGameStateForViewer(view, me, gameSnap));

            // Domain 14 (v0.6.5 C2 / LIVE-06/09): extractor-layer display-name localization
            // (continent keys / religion defaults / deposit ResourceNN) + engine cost sentinel
            // normalization + true claimable-wonder count. Runs last so it sees every populated DTO.
            RunSection(view, "Domain14.L10nAndSentinelNormalize", () =>
                NormalizeViewL10nAndSentinels(view, me));
            RunSection(view, "Domain2b.AffinityTargets", () => AttachAffinityChoices(view,me));

            // Layer 3 & 4: Strictly FoW-filtered Diplomatic Telegrams & Persistent Scratchpad
            RunSection(view, "Layer3And4.TelegramsAndMemory", () =>
            {
                var knownEmpires = DiplomaticTelegramBus.ResolveKnownMajorEmpires(gameSnap,me.EmpireIndex);
                view.IncomingTelegrams = DiplomaticTelegramBus.GetTelegramsForEmpire(me.EmpireIndex, knownEmpires, 0);
                view.MemoryScratchpad = DiplomaticTelegramBus.GetScratchpad(me.EmpireIndex);
            });

            // Always run the final visibility check, including partially failed domain reads.
            foreach (var battle in view.Military.ActiveBattles)
                battle.OwnEngagementReceipt=EngagementReceipts.ForActiveAttack(view.Meta.EmpireIndex,view.Meta.Turn,battle);
            RunSection(view, "Domain9.VisibleStrikeSites", () => VisibleStrikeSites.Capture(view));
            BattlefieldVisibility.Project(view);
            BattleNotificationSlotReconciler.Reconcile(view, pendingBattleNotices);
            SocietyVisibility.Project(view);
            NativeEntityNames.Capture(view,me);
            ReadOwnBeliefStrengths(view,worldSnap,false);
            ReadOwnBeliefStrengths(view,worldSnap,true);
            sw.Stop();
            view.ExtractionDurationMs = sw.Elapsed.TotalMilliseconds;
            return view;
        }

        // Sample cold and repeated slow extractions per domain. Never send timings, identities or
        // values from a different seat into a player response.
        private static readonly Dictionary<string,int> SlowSections = new Dictionary<string,int>();

        internal static void ResetSlowSections()
        {
            lock (SlowSections)
                SlowSections.Clear();
        }

        private static void RunSection(EmpireCompleteHumanView view, string name, Action action)
        {
            var elapsed = Stopwatch.StartNew();
            try
            {
                action();
            }
            catch (Exception ex)
            {
                view.UnavailableSections.Add(name);
                view.DiagnosticsWarnings.Add($"{name}: {ex.GetType().Name}");
            }
            finally
            {
                long ms = elapsed.ElapsedMilliseconds;
                if (ms >= 25)
                {
                    int count;
                    lock (SlowSections)
                    {
                        SlowSections.TryGetValue(name,out count);
                        if (count < 8) SlowSections[name]=count+1;
                    }
                    if (count == 0 || count == 7) Plugin.Log?.LogInfo($"[Snapshot timing] {name} {ms}ms sample={count+1}");
                }
            }
        }


        private static FimsDto MapFims(FimsInfo f)
        {
            return new FimsDto
            {
                Food = NativeValue.Number(f.Food),
                Industry = NativeValue.Number(f.Industry),
                Money = NativeValue.Number(f.Money),
                Science = NativeValue.Number(f.Science),
                Influence = NativeValue.Number(f.Influence),
                Faith = NativeValue.Number(f.Faith),
                Stability = NativeValue.Number(f.PublicOrder)
            };
        }

        internal static EmpireInfo? TryGetEmpireInfo(Amplitude.Mercury.Interop.GameSnapshot.Data uiGameData, int empireIndex)
        {
            var rows=uiGameData?.EmpireInfo;
            if (rows!=null && empireIndex>=0 && empireIndex<rows.Length && rows[empireIndex].EmpireIndex==empireIndex)
                return rows[empireIndex];
            return null;
        }

        private static int? GetFameRank(Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap, int empireIndex, EmpireInfo? uiInfo)
        {
            if (gameSnap?.MajorEmpires == null || empireIndex < 0) return null;
            int majorCount = gameSnap.MajorEmpires.Length;
            bool Valid(int rank) => rank >= 0 && rank < majorCount;
            // Prefer synchronous L1 FameRankingController -> synchronous AI.GameSnapshot.FameRanksPerEmpire
            // before 1Hz PresentationData uiInfo so ZeroRender never serves stale fame ranks.
            if (MetaEraL1Facts.TryReadFameRank(empireIndex, majorCount, out int l1Rank) && Valid(l1Rank))
                return l1Rank;
            var ranks = gameSnap.FameRanksPerEmpire;
            if (ranks != null && empireIndex < ranks.Length && Valid(ranks[empireIndex])) return ranks[empireIndex];
            if (uiInfo.HasValue && uiInfo.Value.EmpireIndex == empireIndex && Valid(uiInfo.Value.CurrentFameRank))
                return uiInfo.Value.CurrentFameRank;
            return null;
        }

        private static string ResolveLiveGlobalEndGameStatus(Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap)
        {
            // AI.GameSnapshot only copies the initial value. Never fabricate an engine
            // status from a sandbox state name. Read synchronous L1 EndGameController
            // primary, falling back to UI EndGameSnapshot only when L1 is unavailable.
            var controller = SandboxLegalityAccess.TryGetEndGameControllerFacts();
            if (controller != null && controller.Available && controller.Status.HasValue)
                return controller.Status.Value.ToString();
            var ui = UISnapshots.EndGameSnapshot?.PresentationData;
            return ui?.EndGameStatus.ToString();
        }

        private static bool IsEmpireKnownTo(AIEmpire me, int otherIndex)
        {
            if (me.EmbassiesByEmpireIndex != null && otherIndex >= 0 && otherIndex < me.EmbassiesByEmpireIndex.Length)
            {
                var emb = me.EmbassiesByEmpireIndex[otherIndex];
                return emb != null && DiplomaticViewerRules.BoundContact(me.EmpireIndex,otherIndex,
                    emb.OwnerEmpireIndex,emb.OtherEmpireIndex,emb.IsKnown);
            }
            return false;
        }



        // AI.Tile.FimsInfo includes the *local human's* terrain and POI bonuses
        // (FimsRendererEvaluator.EvaluateLocalEmpireGains). Read only the synced
        // definition-level components. No state from one player is applied to another.
        private sealed class RawTileTables
        {
            private static readonly Type Snapshot=typeof(Amplitude.Mercury.Interop.AI.WorldSnapshot);
            private static readonly System.Reflection.FieldInfo RawTerrain=HarmonyLib.AccessTools.Field(Snapshot,"rawGainPerTerrainType");
            private static readonly System.Reflection.FieldInfo RawPoi=HarmonyLib.AccessTools.Field(Snapshot,"rawGainPerPointOfInterest");
            private static readonly System.Reflection.FieldInfo RawRiver=HarmonyLib.AccessTools.Field(Snapshot,"rawGainForRiver");
            private FimsInfo[] terrain;
            private FimsInfo[] points;
            private FimsInfo river;

            internal static RawTileTables Read(Amplitude.Mercury.Interop.AI.WorldSnapshot world)
            {
                if (world?.TerrainTypeDefinitions==null || world.PointOfInterestDefinitions==null)return null;
                try
                {
                    var land=RawTerrain?.GetValue(world) as FimsInfo[];
                    var poi=RawPoi?.GetValue(world) as FimsInfo[];
                    var water=RawRiver?.GetValue(world) as FimsInfo?;
                    if (land == null || poi == null || !water.HasValue) return null;
                    if (!ViewerMapProjection.CanProjectTileYields(world.TerrainTypeDefinitions.Length, land.Length,
                        world.PointOfInterestDefinitions.Length, poi.Length, water.HasValue)) return null;
                    return new RawTileTables {terrain=land,points=poi,river=water.Value};
                }
                catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
            }

            // Mirror the native Set/Add sequence on struct copies. The caller passes
            // the POI name already permitted in that map view. Concealed and absent
            // POIs both use the same path, without looking up their gain.
            internal FimsDto At(TileInfo tile,string observedPoi)
            {
                if (tile.TerrainType>=terrain.Length)return null;
                FimsInfo result=default,baseTerrain=terrain[tile.TerrainType];
                result.Set(ref baseTerrain);
                if (!string.IsNullOrEmpty(observedPoi) && tile.HasPOI() && tile.PointOfInterest<points.Length)
                {
                    var poi=points[tile.PointOfInterest];
                    result.Add(ref poi);
                }
                if (tile.HasRiver())
                {
                    var water=river;
                    result.Add(ref water);
                }
                return MapFims(result);
            }
        }

        internal static bool IsTileUnrevealedResourceDeposit(
            AIEmpire viewerEmpire,
            Amplitude.Mercury.Interop.AI.WorldSnapshot worldSnap,
            int tileIndex,
            out TileInfo ti)
        {
            ti = default;
            if (worldSnap?.TileInfo == null || tileIndex < 0 || tileIndex >= worldSnap.TileInfo.Length)
                return false;
            ti = worldSnap.TileInfo[tileIndex];
            if (!ti.HasPOI()) return false;
            var poiDefs = worldSnap.PointOfInterestDefinitions;
            if (poiDefs == null || ti.PointOfInterest >= poiDefs.Length || poiDefs[ti.PointOfInterest] == null)
                return true; // Missing POI metadata cannot prove a deposit is public.
            var definition=poiDefs[ti.PointOfInterest];
            string rawPoi=definition.Name.ToString();
            if (string.IsNullOrEmpty(rawPoi))return true;
            // A DLC or mod may change the POI name. Prefer its native reference
            // and the exact resource row on this tile to a numeric name suffix.
            if ((object)definition is Amplitude.Mercury.Data.World.ResourceDepositDefinition resource)
            {
                string ledger=resource.ResourceDefinitionReference.ElementName.ToString();
                if (!HasResourceAppearedForEmpire(viewerEmpire,ledger) ||
                    worldSnap.Tiles==null || tileIndex>=worldSnap.Tiles.Length)return true;
                int index=BoundDeposit(worldSnap,tileIndex);
                if (worldSnap.ResourceDeposits==null || index<0 || index>=worldSnap.ResourceDeposits.Length)return true;
                var deposit=worldSnap.ResourceDeposits[index];
                string raw=deposit.Resource.ToString();
                return deposit.TileIndex!=tileIndex ||
                    !string.Equals(ResourceAliases.MapName(NormalizeResourceLedgerName(ledger)),raw,StringComparison.OrdinalIgnoreCase) ||
                    !HasResourceAppearedForEmpire(viewerEmpire,raw);
            }
            // A deposit-like name with no native identity is insufficient proof.
            return rawPoi.StartsWith("POI_ResourceDeposit",StringComparison.OrdinalIgnoreCase);
        }

        internal static FimsDto MapSafeTileFimsPublic(
            Amplitude.Mercury.Interop.AI.WorldSnapshot worldSnap,
            int tileIndex,
            AIEmpire viewerEmpire)
        {
            if (viewerEmpire==null || viewerEmpire.EmpireIndex<0 || worldSnap?.TileInfo==null ||
                tileIndex<0 || tileIndex>=worldSnap.TileInfo.Length)return null;
            var game=AISnapshots.Game;
            int viewer=viewerEmpire.EmpireIndex;
            if (game?.Empires==null || viewer>=game.Empires.Length ||
                !ReferenceEquals(game.Empires[viewer],viewerEmpire) ||
                game.ExplorationMap==null || tileIndex>=game.ExplorationMap.Length ||
                !game.IsPositionExploredFor(tileIndex,viewer) || !IsOwnConstructionSite(viewer,tileIndex))return null;
            var raw=RawTileTables.Read(worldSnap);
            if (raw==null)return null;
            var info=worldSnap.TileInfo[tileIndex];
            return raw.At(info,PlayerPoiName(viewerEmpire,worldSnap,tileIndex));
        }

        private static string PlayerPoiName(AIEmpire viewer,Amplitude.Mercury.Interop.AI.WorldSnapshot world,int tileIndex)
        {
            if (viewer==null || IsTileUnrevealedResourceDeposit(viewer,world,tileIndex,out var info) ||
                world?.TileInfo==null || tileIndex<0 || tileIndex>=world.TileInfo.Length || !info.HasPOI())return string.Empty;
            return world.PointOfInterestDefinitions[info.PointOfInterest].Name.ToString();
        }

        private static string NormalizeResourceLedgerName(string raw) => ResourceAliases.LedgerName(raw);

        /// <summary>
        /// Fail-closed resource visibility (Batch 1 P0-A + v0.6.4 Backlog #6): normalizes ResourceNN /
        /// POI_ResourceDepositNN to StrategicNN/LuxuryNN before matching the viewer's resource ledger with
        /// HasAppeared == true. Null empire / null ledger / unrevealed / unknown resource name all return false.
        /// </summary>
        private static bool HasResourceAppearedForEmpire(AIEmpire me, string rawResourceName)
        {
            if (me?.Resources == null || string.IsNullOrEmpty(rawResourceName)) return false;
            string normalized = NormalizeResourceLedgerName(rawResourceName);
            for (int i = 0; i < me.Resources.Length; i++)
            {
                var resourceInfo = me.Resources[i];
                if (StaticString.IsNullOrEmpty(resourceInfo.Name)) continue;
                string ledgerName = resourceInfo.Name.ToString();
                if (!string.Equals(ledgerName, rawResourceName, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(ledgerName, normalized, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!resourceInfo.HasAppeared || !resourceInfo.IsDiscovered) return false;
                string key=ResourceAliases.MapName(ledgerName);
                return !string.IsNullOrEmpty(key) &&
                    ((Amplitude.Mercury.Data.Simulation.ResourceType)i).ToString()==key;
            }
            return false;
        }

        private static HashSet<ulong> BuildOwnActivePatrollingUnitGuids(EmpireCompleteHumanView view)
        {
            var result = new HashSet<ulong>();
            var squadrons = view?.Military?.OwnSquadrons;
            if (squadrons == null || view.Meta == null) return result;
            int me = view.Meta.EmpireIndex;
            for (int i = 0; i < squadrons.Count; i++)
            {
                var sq = squadrons[i];
                if (sq == null || sq.OwnerEmpireIndex != me || sq.Units == null) continue;
                bool sqPatrolling = sq.SquadronState == "Patrolling";
                for (int u = 0; u < sq.Units.Count; u++)
                {
                    var unit = sq.Units[u];
                    if (unit == null || !(unit.UnitGuid is ulong uid) || uid == 0UL) continue;
                    bool isPatrolling = unit.IsPatrolling == true ||
                        (unit.IsPatrolling == null && (unit.Operations?.FlightState == "Patrolling" || sqPatrolling));
                    if (isPatrolling) result.Add(uid);
                }
            }
            return result;
        }

    }
}
