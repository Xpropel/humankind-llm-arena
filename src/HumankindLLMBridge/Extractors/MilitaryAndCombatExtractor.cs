using System;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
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
    internal static partial class CompleteHumanStateExtractor
    {
        private static void ExtractDomain9Military(
            EmpireCompleteHumanView view,
            AIEmpire me,
            Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap,
            Amplitude.Mercury.Interop.AI.WorldSnapshot worldSnap,
            Amplitude.Mercury.Interop.GameSnapshot.Data uiGameData)
        {
            var mil = view.Military;
            mil.TotalCombatStrength = NativeValue.Reading(me.CombatStrength);
            mil.GroundCombatStrength = NativeValue.Reading(me.GroundCombatStrength);
            mil.NavalCombatStrength = NativeValue.Reading(me.NavalCombatStrength);
            mil.AerialCombatStrength = NativeValue.Reading(me.AerialCombatStrength);
            mil.ArmyMaximumSize = NativeValue.Reading(me.ArmyMaximumSize);
            mil.ArmyReinforcementCap = NativeValue.Reading(me.ArmyReinforcementCap);
            // The airport reading is published only alongside the verified UI slot.

            if (me.AirFields != null) mil.AirportTileIndices.AddRange(me.AirFields);
            if (me.MissileSilo != null) mil.MissileSiloTileIndices.AddRange(me.MissileSilo);
            if (me.TrainStations != null) mil.TrainStationTileIndices.AddRange(me.TrainStations);
            PopulateOwnEmpireNavalTransport(mil, me.EmpireIndex);

            int worldSize = worldSnap != null && worldSnap.Tiles != null ? worldSnap.Tiles.Length : 0;
            using (BeginArmyInfoCaptureScope())
            {
                if (me.Armies != null)
                {
                    for (int i = 0; i < me.Armies.Length; i++)
                    {
                        var a = me.Armies[i];
                        if (a == null || a.EmpireIndex != me.EmpireIndex || !OnOwnTile(me.EmpireIndex, a.SimulationEntityGUID, a.TileIndex)) continue;
                        var dto = BuildArmyDto(a, me, worldSnap, isOwn: true);
                        if (dto == null)continue;
                        if (a.State==ArmyState.StealingTerritory && view.Meta.EmpireIndex==me.EmpireIndex &&
                            gameSnap?.Turn==view.Meta.Turn && MilitaryL1Pools.MatchesLiveTurn(view.Meta.Turn, uiGameData?.CurrentTurn))
                            ReadOwnStealProgress(dto,me.EmpireIndex,view.Meta.Turn,
                                a.ActionOverTimeInfo.TurnsEstimatedAtStart,a.ActionOverTimeInfo.RemainingTurns);
                        mil.OwnArmies.Add(dto);
                    }
                }
                mil.OwnArmyCount = mil.OwnArmies.Count;
                // v0.6.5 (P1-8 render): true list totals before the renderer caps a list ("+N more" support).
                mil.OwnArmiesTotalCount = mil.OwnArmies.Count;

                // Battle participation authorizes a combat report, never a strategic-map location.
                // Resolve the participant's deployed units in ExtractActiveBattlesForViewer below.
                if (worldSize > 0 && gameSnap.Empires != null)
                {
                    for (int e = 0; e < gameSnap.Empires.Length; e++)
                    {
                        var emp = gameSnap.Empires[e];
                        if (emp == null || emp.EmpireIndex == me.EmpireIndex || emp.Armies == null) continue;
                        for (int i = 0; i < emp.Armies.Length; i++)
                        {
                            var a = emp.Armies[i];
                            if (a == null) continue;
                            if (a.EmpireIndex != emp.EmpireIndex || a.TileIndex < 0 || a.TileIndex >= worldSize) continue;
                            bool live = gameSnap.IsPositionExploredFor(a.TileIndex, me.EmpireIndex) &&
                                gameSnap.IsPositionVisibleFor(a.TileIndex, me.EmpireIndex);
                            a = SeatReadProjection.DetectedArmy(view.Meta, me.EmpireIndex, emp.EmpireIndex, a.EmpireIndex,
                                live, live ? IsArmyInvisibleToViewer(a, me.EmpireIndex) : (bool?)null, a);
                            if (a == null || !OnOwnTile(emp.EmpireIndex, a.SimulationEntityGUID, a.TileIndex)) continue;
                            var dto = BuildArmyDto(a, me, worldSnap, isOwn: false);
                            if (dto == null) continue;
                            // Only the visible, detected contact selected above. Army::Flags
                            // is copied by ArmySynchronizer. The full mask stays redacted.
                            dto.IsAnimal=(a.Flags & ArmyFlags.IsAnimal)!=0;
                            dto.IsMinorEmpireArmy=emp is AIMinorEmpire;
                            if (emp is AIEmpire owner)
                                dto.CanBeAttackedByViewer = owner.CanBeAttackedBy(me, unchecked((uint)a.CanBeAttackedByMajorEmpireBits));
                            mil.VisibleForeignArmies.Add(dto);
                        }
                    }
                }
            }
            mil.VisibleForeignArmyCount = mil.VisibleForeignArmies.Count;
            // v0.6.5 (P1-8 render): exact list totals before any renderer/extractor cap. Visible foreign
            // armies are already FoW-filtered, so these totals never count an army the viewer cannot see.
            mil.VisibleForeignArmiesTotalCount = mil.VisibleForeignArmies.Count;
            int visibleForeignUnitTotal = 0;
            for (int i = 0; i < mil.VisibleForeignArmies.Count; i++)
            {
                var foreignArmy = mil.VisibleForeignArmies[i];
                if (foreignArmy?.Units != null) visibleForeignUnitTotal += foreignArmy.Units.Count;
            }
            mil.ForeignArmyUnitsTotalCount = visibleForeignUnitTotal;

            // Era 5-6 Air Squadrons (Own + strictly LiveVisible & non-invisible foreign squadrons)
            bool hasL1Sq = MilitaryL1Pools.TryGetSquadronPools(
                out var l1SqPool, out int l1SqCap, out var l1SqUnitPool, out int l1SqUnitCap, out var l1ArmyPool, out int l1ArmyCap);
            var uiSq = !hasL1Sq && uiGameData != null ? uiGameData.SquadronInfo : default(ArrayWithFrame<SquadronInfo>);
            int sqLen = hasL1Sq ? l1SqCap : (uiSq.Data != null ? Math.Min(uiSq.Length, uiSq.Data.Length) : 0);
            if (sqLen > 0)
            {
                int armyLen = hasL1Sq ? l1ArmyCap : (uiGameData != null && uiGameData.ArmyInfo.Data != null ? Math.Min(uiGameData.ArmyInfo.Length, uiGameData.ArmyInfo.Data.Length) : 0);
                int sqUnitLen = hasL1Sq ? l1SqUnitCap : (uiGameData != null && uiGameData.SquadronUnitInfo.Data != null ? Math.Min(uiGameData.SquadronUnitInfo.Length, uiGameData.SquadronUnitInfo.Data.Length) : 0);
                for (int i = 0; i < sqLen; i++)
                {
                    var sq = hasL1Sq ? l1SqPool[i] : uiSq[i];
                    if (sq.PoolAllocationIndex != i || sq.SimulationEntityGUID == 0UL || sq.NumberOfUnits <= 0 ||
                        sq.TileIndex < 0 || sq.TileIndex >= worldSize ||
                        mil.OwnSquadrons.Exists(existing => existing.SquadronGuid == sq.SimulationEntityGUID) ||
                        mil.VisibleForeignSquadrons.Exists(existing => existing.SquadronGuid == sq.SimulationEntityGUID)) continue;
                    bool isOwnSq = sq.EmpireIndex == me.EmpireIndex;
                    var aircraft=worldSnap.Tiles[sq.TileIndex].Squadron;
                    bool sameFormation=aircraft!=null && aircraft.EmpireIndex==sq.EmpireIndex &&
                        (ulong)aircraft.SimulationEntityGUID==(ulong)sq.SimulationEntityGUID;
                    if (!isOwnSq)
                    {
                        if (sq.TileIndex < 0 || sq.TileIndex >= worldSize ||
                            !gameSnap.IsPositionExploredFor(sq.TileIndex, me.EmpireIndex) ||
                            !gameSnap.IsPositionVisibleFor(sq.TileIndex, me.EmpireIndex)) continue;
                        // The presentation flag is not relative to this player. Match a live AI squadron
                        // at this tile and apply its viewer-specific detection rule, as the map does.
                        if (!sameFormation || IsArmyInvisibleToViewer(aircraft, me.EmpireIndex)) continue;
                    }

                    if (!TryReadArmyPosition(worldSnap, sq.TileIndex, out var sqWp)) continue;

                    var sqDto = new SquadronCompleteState
                    {
                        SquadronGuid = sq.SimulationEntityGUID,
                        OwnerEmpireIndex = sq.EmpireIndex,
                        Name = ReadFormationName(sq.EntityName),
                        Column = sqWp.Column,
                        Row = sqWp.Row,
                        TileIndex = sq.TileIndex,
                        TerritoryIndex = sq.TerritoryIndex,
                        SquadronState = sq.SquadronState.ToString(),
                        LeaderUnitDefinitionName = sq.LeaderUnitDefinitionName.ToString(),
                        UnitCount = sq.NumberOfUnits,
                        CombatStrength = NativeValue.Number(sq.CombatStrength),
                        CombatStrengthExact = NativeValue.Exact(sq.CombatStrength),
                        AttackRange = NativeValue.Number(sq.AttackRange),
                        HealthRatio = NativeValue.Number(sq.HealthRatio),
                        MovementRatio = NativeValue.Number(sq.MovementRatio),
                        MovementRatioExact = NativeValue.Exact(sq.MovementRatio),
                        Upkeep = NativeValue.Number(sq.Upkeep),
                        UpkeepExact = NativeValue.Exact(sq.Upkeep),
                        IsLockedByBattle = sq.IsLockedByBattle,
                        IsLockedByAirStrike = sq.IsLockedByAirStrike,
                        IsInvisible = isOwnSq && sameFormation ? ReadSeatConcealment(aircraft, me.EmpireIndex) : null,
                        OwnHealthRegen = isOwnSq ? NativeValue.Number(sq.HealthRegen) : null,
                        OwnStealthDetection = isOwnSq ? NativeValue.Number(sq.StealthDetection) : null,
                        OwnStealthValueExact = isOwnSq ? NativeValue.Exact(sq.StealthValue) : null,
                        OwnStealthMaxExact = isOwnSq ? NativeValue.Exact(sq.StealthMax) : null,
                        OwnStealthRegenExact = isOwnSq ? NativeValue.Exact(sq.StealthRegen) : null,
                        OwnTurnsToReplenishStealth = isOwnSq ? NativeValue.FiniteTurns(sq.NumberOfTurnBeforeStealthReplenished) : null,
                        OwnTurnsToDepleteStealth = isOwnSq ? NativeValue.FiniteTurns(sq.NumberOfTurnBeforeStealthDepleted) : null,
                        OwnStealthRegenFailures = isOwnSq ? NativeFlags.Describe(sq.StealthRegenFailureFlags) : null,
                        OwnUncoveredCauseFlags = isOwnSq ? NativeFlags.Describe(sq.StealthUnitCollectionUncoveredCauseFailureFlags) : null,
                        OwnAwakeState = isOwnSq && Enum.IsDefined(typeof(AwakeState), sq.AwakeState) ? NativeFlags.Describe(sq.AwakeState) : null,
                        MaxUnitCapacity = isOwnSq && !float.IsNaN(me.ArmyMaximumSize) && !float.IsInfinity(me.ArmyMaximumSize) && me.ArmyMaximumSize > 0f ? (int?)((int)Math.Floor(me.ArmyMaximumSize)) : null
                    };

                    if (isOwnSq && sq.AircraftCarrierArmyIndex >= 0 && sq.AircraftCarrierArmyIndex < armyLen)
                    {
                        var carrier = hasL1Sq ? l1ArmyPool[sq.AircraftCarrierArmyIndex] : uiGameData.ArmyInfo[sq.AircraftCarrierArmyIndex];
                        if (carrier.PoolAllocationIndex == sq.AircraftCarrierArmyIndex && carrier.EmpireIndex == me.EmpireIndex && carrier.TileIndex == sq.TileIndex &&
                            mil.OwnArmies.Exists(a => a.ArmyGuid == carrier.SimulationEntityGUID && a.TileIndex == sq.TileIndex))
                        {
                            sqDto.OwnCarrierArmyGuid = carrier.SimulationEntityGUID;
                            sqDto.AircraftCarrierArmyGuid = carrier.SimulationEntityGUID;
                        }
                    }
                    var usedIds = new HashSet<ulong>();
                    if (sq.AirUnitIndexes != null && sqUnitLen > 0)
                    {
                        for (int u = 0; u < sq.AirUnitIndexes.Length && sqDto.Units.Count < sq.NumberOfUnits; u++)
                        {
                            int uIdx = sq.AirUnitIndexes[u];
                            if (uIdx < 0 || uIdx >= sqUnitLen) continue;
                            var su = hasL1Sq ? l1SqUnitPool[uIdx] : uiGameData.SquadronUnitInfo[uIdx];
                            var ui = su.UnitInfo;
                            ulong actual = (ulong)ui.SimulationEntityGUID;
                            if (su.PoolAllocationIndex != uIdx || su.DuplicateInfo || su.UnitGUID == 0 || actual != su.UnitGUID ||
                                ui.EmpireIndex != sq.EmpireIndex || !usedIds.Add(actual) ||
                                StaticString.IsNullOrEmpty(ui.UnitDefinitionName)) continue;
                            var defName = ui.UnitDefinitionName;
                            sqDto.Units.Add(new UnitCompleteState
                            {
                                UnitGuid = actual,
                                DefinitionName = defName.ToString(),
                                LocalizedName = LocalizationResolver.LocalizeConstructible(defName),
                                CombatStrength = NativeValue.Number(ui.CombatStrength),
                                CombatStrengthExact = NativeValue.Exact(ui.CombatStrength),
                                AntiAirCombatStrength = null,
                                Operations = isOwnSq ? new UnitOperationsDto
                                {
                                    FlightState = su.UnitState.ToString(),
                                    StrikeRadius = NativeValue.Number(ui.StrikeRadius),
                                    BombardPerTurn = NativeValue.Number(ui.NumberOfBombardPerTurn),
                                    HealthRegen = NativeValue.Number(ui.HealthRegen)
                                } : null,
                                HealthRatio = NativeValue.Number(ui.HealthRatio),
                                MovementRatio = NativeValue.Number(ui.MovementRatio),
                                MovementRatioExact = NativeValue.Exact(ui.MovementRatio),
                                AttackRange = ui.AttackRange,
                                VisionRange = NativeValue.Number(ui.VisionRange),
                                Upkeep = NativeValue.Number(ui.Upkeep),
                                UpkeepExact = NativeValue.Exact(ui.Upkeep),
                                VeterancyLevel = NativeValue.Number(ui.VeterancyLevel),
                                IsPatrolling = su.UnitState == SquadronState.Patrolling
                            });
                        }
                    }

                    if (isOwnSq)
                    {
                        if (!TryOwnCollection(me.EmpireIndex, sqDto.SquadronGuid, sq.TileIndex, true, out var roster))
                            continue;
                        sqDto.Units.RemoveAll(u => !(u.UnitGuid is ulong guid) || !roster.ContainsKey(guid));
                        sqDto.OwnRosterVerified = sqDto.Units.Count == sq.NumberOfUnits && roster.Count == sq.NumberOfUnits;
                        ReadUnitOperations(me.EmpireIndex,sqDto.SquadronGuid,sq.TileIndex,true,sqDto.Units);
                        if (sqDto.OwnRosterVerified == true) ReadArmyCare(me.EmpireIndex, null, sqDto);
                        ReadOwnSquadronSimDetails(me.EmpireIndex, sqDto, roster, gameSnap);
                    }
                    else ForeignArmyDesensitizer.Sanitize(sqDto);
                    if (isOwnSq) mil.OwnSquadrons.Add(sqDto);
                    else mil.VisibleForeignSquadrons.Add(sqDto);
                }
            }

            ReadOwnStrikeReports(view,me.EmpireIndex,gameSnap,worldSize);
            // Active nuclear strikes: read authoritative L1 Simulation.World.NuclearStrikeInfo (ZeroRender-safe)
            // and fall back to the presentation snapshot only if unavailable. OwnLauncherUnitGuid is strictly viewer-owned.
            ExtractActiveNuclearStrikes(view.Meta, mil, me, gameSnap, worldSnap, worldSize);

            // Active and completed operations, with live pools preferred over UI copies.
            ExtractActiveRansacksAndInfiltrations(view, me, gameSnap, worldSnap, uiGameData, worldSize);

            ExtractOwnTradeThefts(mil,me,worldSnap,uiGameData,worldSize);

            // Active Battles involving or visible to this empire. Batch 1 (P0-A): real L1 round data
            // (CurrentRound/MaximumRoundCount/CanHumanInstantResolve), viewer-visible battlefield tile
            // and strictly FoW-filtered deployed BattleUnits live in MilitaryBattleViewerFacts.cs.
            // v0.6.5 (P1-6 / SRC-002..004): viewer-participant battle report / reinforcements /
            // external supports and per-unit details are attached afterwards in BattleReportFacts.cs.
            ExtractActiveBattlesForViewer(view, me, gameSnap, worldSnap);
            EnrichViewerBattleFacts(view, me, gameSnap);
            PopulateBattleReportUnitClasses(view);
            PopulateOwnBattleUnitActionDoneFlags(view, me.EmpireIndex);
            OwnBattleResultHistory.Attach(view);
        }

        // Round 8B: IL-verified UnitDefinition.UnitClassName forwarding for viewer-visible BattleReportUnitDto rows
        // (Unit.IsRangedUnit(WorldPosition) returns true whenever AttackRange > 1, which marks Era 6 Tanks/APCs/Commandos
        // as IsRangedUnit=true even though their true UnitClass is HeavyCavalry/Gunner/etc.).
        private static void PopulateBattleReportUnitClasses(EmpireCompleteHumanView view)
        {
            var battles = view?.Military?.ActiveBattles;
            if (battles == null || battles.Count == 0) return;

            Amplitude.Framework.IDatabase<UnitDefinition> unitDb = null;
            Amplitude.Framework.IDatabase<ConstructibleDefinition> constructibleDb = null;
            try
            {
                unitDb = Amplitude.Framework.Databases.GetDatabase<UnitDefinition>(false);
                if (unitDb == null)
                    constructibleDb = Amplitude.Framework.Databases.GetDatabase<ConstructibleDefinition>(false);
            }
            catch { CaptureDiagnostics.Unavailable(); return; }
            if (unitDb == null && constructibleDb == null) return;

            for (int b = 0; b < battles.Count; b++)
            {
                var report = battles[b]?.Report;
                if (report == null || !report.Available || report.Units == null) continue;
                for (int u = 0; u < report.Units.Count; u++)
                {
                    var row = report.Units[u];
                    if (row == null || !row.IsVisibleToViewer ||
                        string.IsNullOrEmpty(row.DefinitionName) ||
                        !string.IsNullOrEmpty(row.UnitClassName))
                    {
                        continue;
                    }
                    try
                    {
                        UnitDefinition def = null;
                        var key = new StaticString(row.DefinitionName);
                        if (unitDb != null && unitDb.TryGetValue(key, out UnitDefinition foundUnit))
                            def = foundUnit;
                        else if (constructibleDb != null && constructibleDb.TryGetValue(key, out ConstructibleDefinition foundCons))
                            def = foundCons as UnitDefinition;
                        if (def == null) continue;
                        StaticString className = !StaticString.IsNullOrEmpty(def.UnitClassName)
                            ? def.UnitClassName
                            : def.UnitClass.ElementName;
                        if (!StaticString.IsNullOrEmpty(className))
                            row.UnitClassName = className.ToString();
                    }
                    catch { CaptureDiagnostics.Unavailable(); /* Fail-closed: leave UnitClassName null. */ }
                }
            }
        }


        // Round 3A: IL-verified L1 nuclear strike pool & AirStrike.NuclearStrikeCanceled bindings (LocalEmpire=False).
        private static readonly Type SandboxTypeNuke = HarmonyLib.AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly FieldInfo FiSandboxWorldNuke = SandboxTypeNuke != null ? HarmonyLib.AccessTools.Field(SandboxTypeNuke, "World") : null;
        private static readonly FieldInfo FiSandboxAirStrikeRepoNuke = SandboxTypeNuke != null ? HarmonyLib.AccessTools.Field(SandboxTypeNuke, "AirStrikeRepository") : null;
        private static readonly Type SimWorldTypeNuke = HarmonyLib.AccessTools.TypeByName("Amplitude.Mercury.Simulation.World");
        private static readonly FieldInfo FiWorldNuclearStrikeInfo = SimWorldTypeNuke != null
            ? HarmonyLib.AccessTools.Field(SimWorldTypeNuke, "NuclearStrikeInfo")
            : null;
        private static readonly Type SimAirStrikeRepoTypeNuke = HarmonyLib.AccessTools.TypeByName("Amplitude.Mercury.Simulation.AirStrikeRepository");
        private static readonly Type SimAirStrikeTypeNuke = HarmonyLib.AccessTools.TypeByName("Amplitude.Mercury.Simulation.AirStrike");
        private static readonly MethodInfo MiTryGetAirStrikeNuke =
            SimAirStrikeRepoTypeNuke != null && SimAirStrikeTypeNuke != null
                ? HarmonyLib.AccessTools.Method(
                    SimAirStrikeRepoTypeNuke,
                    "TryGetAirStrike",
                    new[] { typeof(SimulationEntityGUID), SimAirStrikeTypeNuke.MakeByRefType() })
                : null;
        private static readonly FieldInfo FiAirStrikeNuclearCanceled = SimAirStrikeTypeNuke != null
            ? HarmonyLib.AccessTools.Field(SimAirStrikeTypeNuke, "NuclearStrikeCanceled")
            : null;

        private static bool? TryReadNuclearStrikeCanceled(ulong airStrikeGuid)
        {
            if (airStrikeGuid == 0UL || FiSandboxAirStrikeRepoNuke == null ||
                MiTryGetAirStrikeNuke == null || FiAirStrikeNuclearCanceled == null)
                return null;
            try
            {
                object repo = FiSandboxAirStrikeRepoNuke.GetValue(null);
                if (repo == null) return null;
                object[] args = { new SimulationEntityGUID(airStrikeGuid), null };
                if (MiTryGetAirStrikeNuke.Invoke(repo, args) is bool found && found && args[1] != null &&
                    FiAirStrikeNuclearCanceled.GetValue(args[1]) is bool canceled)
                    return canceled;
            }
            catch { CaptureDiagnostics.Unavailable(); /* Fail-closed: keep IsCanceled null. */ }
            return null;
        }

        private static void ExtractActiveNuclearStrikes(
            TurnMetaAndVictoryState meta,
            MilitaryCompleteState mil,
            AIEmpire me,
            Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap,
            Amplitude.Mercury.Interop.AI.WorldSnapshot worldSnap,
            int worldSize)
        {
            var seen = new HashSet<(ulong airStrikeGuid, ulong unitGuid, int targetTile, int instigator, int turnLaunched)>();

            void TryAdd(Amplitude.Mercury.Interop.NuclearStrikeInfo ns, int expectedSlot)
            {
                // Skip freed PoolAllocator slots (PoolAllocationIndex < 0); tile index 0 is the legal (0,0) corner.
                if (ns.PoolAllocationIndex != expectedSlot || ns.TargetTileIndex < 0 || ns.NuclearStrikeRadius <= 0 ||
                    ns.TurnToTrigger <= 0 || (ns.AirStrikeGUID == 0UL && ns.UnitGUID == 0UL))
                    return;
                if (ns.TargetTileIndex >= worldSize) return;
                var key = (ns.AirStrikeGUID, ns.UnitGUID, ns.TargetTileIndex, ns.InstigatorEmpireIndex, ns.TurnLaunched);
                if (!seen.Add(key)) return;

                bool isOwnInstigator = ns.InstigatorEmpireIndex == me.EmpireIndex;
                bool visible = isOwnInstigator ||
                               ns.TargetEmpireIndex == me.EmpireIndex ||
                               (gameSnap.IsPositionExploredFor(ns.TargetTileIndex, me.EmpireIndex) &&
                                gameSnap.IsPositionVisibleFor(ns.TargetTileIndex, me.EmpireIndex));
                if (!visible) return;
                if (!TryReadArmyPosition(worldSnap, ns.TargetTileIndex, out var nWp)) return;

                mil.ActiveNuclearStrikes.Add(new NuclearStrikeDto
                {
                    InstigatorEmpireIndex = isOwnInstigator ? me.EmpireIndex : DiplomaticViewerRules.KnownMajorOrUnknown(meta, ns.InstigatorEmpireIndex),
                    TargetEmpireIndex = ns.TargetEmpireIndex == me.EmpireIndex ? me.EmpireIndex : DiplomaticViewerRules.KnownMajorOrUnknown(meta, ns.TargetEmpireIndex),
                    TargetTileIndex = ns.TargetTileIndex,
                    TargetColumn = nWp.Column,
                    TargetRow = nWp.Row,
                    Radius = ns.NuclearStrikeRadius,
                    TurnLaunched = ns.TurnLaunched,
                    TurnToTrigger = ns.TurnToTrigger,
                    OwnLauncherUnitGuid = isOwnInstigator && ns.UnitGUID != 0UL ? (ulong?)ns.UnitGUID : null,
                    IsFirst = ns.IsFirst,
                    IsFirstCapital = ns.IsFirstCapital,
                    IsCanceled = TryReadNuclearStrikeCanceled(ns.AirStrikeGUID)
                });
            }

            // L1 authoritative fallback/primary: Simulation.World.NuclearStrikeInfo (survives ZeroRender).
            try
            {
                object simWorld = FiSandboxWorldNuke != null ? FiSandboxWorldNuke.GetValue(null) : null;
                if (simWorld != null && FiWorldNuclearStrikeInfo != null &&
                    FiWorldNuclearStrikeInfo.GetValue(simWorld) is PoolAllocator<Amplitude.Mercury.Interop.NuclearStrikeInfo> pool)
                {
                    int frame = pool.Frame;
                    var staged = new List<(Amplitude.Mercury.Interop.NuclearStrikeInfo info, int slot)>();
                    for (int i = 0; i < pool.Capacity; i++)
                    {
                        var ns = pool[i];
                        if (ns.PoolAllocationIndex != i) continue;
                        staged.Add((ns, i));
                    }
                    if (pool.Frame == frame)
                    {
                        for (int i = 0; i < staged.Count; i++)
                            TryAdd(staged[i].info, staged[i].slot);
                        return; // A stable live pool supersedes all presentation rows.
                    }
                }
            }
            catch { CaptureDiagnostics.Unavailable(); /* Fall back cleanly to UI snapshot if L1 world pool is transitioning. */ }

            // Only consult the presentation snapshot when the live pool could not be read.
            var nukeSnap = UISnapshots.NuclearStrikeSnapshot?.PresentationData;
            if (nukeSnap != null && nukeSnap.NuclearStrikes.Data != null && nukeSnap.NuclearStrikes.Length > 0)
            {
                int count = Math.Min(nukeSnap.NuclearStrikes.Length, nukeSnap.NuclearStrikes.Data.Length);
                for (int i = 0; i < count; i++)
                    TryAdd(nukeSnap.NuclearStrikes[i], i);
            }
        }

        // v0.6.9 (#2 / FB#2): Simulation.Army nomadic growth bar & L1 CutForestActionInfo fields (IL-verified on Army/UnitCollection).
        private static readonly Type SimArmyNomadicType = HarmonyLib.AccessTools.TypeByName("Amplitude.Mercury.Simulation.Army");
        private static readonly FieldInfo FiArmyGrowthStock = SimArmyNomadicType != null ? HarmonyLib.AccessTools.Field(SimArmyNomadicType, "GrowthStock") : null;
        private static readonly FieldInfo FiArmyGrowthLimit = SimArmyNomadicType != null ? HarmonyLib.AccessTools.Field(SimArmyNomadicType, "GrowthLimit") : null;
        private static readonly FieldInfo FiArmyCutForestActionInfo = SimArmyNomadicType != null ? HarmonyLib.AccessTools.Field(SimArmyNomadicType, "CutForestActionInfo") : null;
        private static readonly FieldInfo FiArmySimState = SimArmyNomadicType != null ? HarmonyLib.AccessTools.Field(SimArmyNomadicType, "State") : null;
        private static readonly FieldInfo FiArmySimCombatStrength = SimArmyNomadicType != null ? HarmonyLib.AccessTools.Field(SimArmyNomadicType, "CombatStrength") : null;

        // Round 1 (Air/Stealth): IL-verified Simulation.Squadron / District reflection handles (own squadrons only).
        private static readonly Type SimSquadronTypeSq = HarmonyLib.AccessTools.TypeByName("Amplitude.Mercury.Simulation.Squadron");
        private static readonly FieldInfo FiSqAirfieldDistrictRef = SimSquadronTypeSq != null ? HarmonyLib.AccessTools.Field(SimSquadronTypeSq, "AirfieldDistrict") : null;
        private static readonly PropertyInfo PiSqAirfieldDistrictEntity = FiSqAirfieldDistrictRef != null
            ? FiSqAirfieldDistrictRef.FieldType.GetProperty("Entity", BindingFlags.Public | BindingFlags.Instance)
            : null;
        private static readonly FieldInfo FiSqUnitToPatrolEndTurn = SimSquadronTypeSq != null ? HarmonyLib.AccessTools.Field(SimSquadronTypeSq, "UnitToPatrolEndTurn") : null;
        private static readonly Type SimDistrictTypeSq = HarmonyLib.AccessTools.TypeByName("Amplitude.Mercury.Simulation.District");
        private static readonly FieldInfo FiSqDistWorldPos = SimDistrictTypeSq != null ? HarmonyLib.AccessTools.Field(SimDistrictTypeSq, "WorldPosition") : null;
        private static readonly FieldInfo FiSqDistStatus = SimDistrictTypeSq != null ? HarmonyLib.AccessTools.Field(SimDistrictTypeSq, "DistrictStatus") : null;
        private static readonly FieldInfo FiSqDistInactiveFlags = SimDistrictTypeSq != null ? HarmonyLib.AccessTools.Field(SimDistrictTypeSq, "InactiveFlags") : null;
        private static readonly PropertyInfo PiSqDistEmpire = SimDistrictTypeSq != null ? HarmonyLib.AccessTools.Property(SimDistrictTypeSq, "Empire") : null;
        private static readonly Type SimEmpireTypeSq = HarmonyLib.AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly FieldInfo FiSqEmpIndex = SimEmpireTypeSq != null ? HarmonyLib.AccessTools.Field(SimEmpireTypeSq, "Index") : null;

        private static void ReadOwnSquadronSimDetails(
            int viewerIndex,
            SquadronCompleteState sqDto,
            Dictionary<ulong, object> roster,
            Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap)
        {
            if (viewerIndex < 0 || sqDto == null || sqDto.SquadronGuid == 0UL || sqDto.OwnerEmpireIndex != viewerIndex) return;
            try
            {
                object simSq = SandboxAccess.TryGetSimulationEntity(sqDto.SquadronGuid);
                if (simSq == null || AirCollectionType == null || !AirCollectionType.IsInstanceOfType(simSq) ||
                    TryGetUnitGuid(simSq) != sqDto.SquadronGuid ||
                    !(AirOwner?.GetValue(simSq, null) is int owner) || owner != viewerIndex ||
                    !(FiUnitCollectionWorldPos?.GetValue(simSq) is WorldPosition sqPos) ||
                    !sqPos.IsWorldPositionValid() || sqPos.ToTileIndex() != sqDto.TileIndex) return;

                if (FiSqAirfieldDistrictRef != null && PiSqAirfieldDistrictEntity != null)
                {
                    try
                    {
                        object distRef = FiSqAirfieldDistrictRef.GetValue(simSq);
                        object airfieldDist = distRef != null ? PiSqAirfieldDistrictEntity.GetValue(distRef, null) : null;
                        if (airfieldDist != null && SimDistrictTypeSq != null && SimDistrictTypeSq.IsInstanceOfType(airfieldDist) &&
                            FiSqDistWorldPos != null && FiSqDistWorldPos.GetValue(airfieldDist) is WorldPosition dPos &&
                            dPos.IsWorldPositionValid() && dPos.ToTileIndex() == sqDto.TileIndex)
                        {
                            object distOwnerEmp = PiSqDistEmpire != null ? PiSqDistEmpire.GetValue(airfieldDist, null) : null;
                            int? distOwnerIdx = distOwnerEmp != null && FiSqEmpIndex != null && FiSqEmpIndex.GetValue(distOwnerEmp) is int di ? (int?)di : null;
                            bool isOwnAirfield = distOwnerIdx == viewerIndex;
                            bool canSeeAirfield = isOwnAirfield || (gameSnap != null && gameSnap.IsPositionVisibleFor(sqDto.TileIndex, viewerIndex));
                            if (canSeeAirfield)
                            {
                                if (isOwnAirfield)
                                {
                                    ulong dGuid = TryGetUnitGuid(airfieldDist);
                                    if (dGuid != 0UL) sqDto.OwnAirfieldDistrictGuid = dGuid;
                                }
                                if (FiSqDistStatus != null && FiSqDistStatus.GetValue(airfieldDist) is DistrictStatus ds)
                                    sqDto.OwnAirfieldStatus = NativeFlags.Describe(ds);
                                if (FiSqDistInactiveFlags != null && FiSqDistInactiveFlags.GetValue(airfieldDist) is DistrictInactiveFlags dif)
                                    sqDto.OwnAirfieldInactiveFlags = NativeFlags.Describe(dif);
                            }
                        }
                    }
                    catch { CaptureDiagnostics.Unavailable(); /* Fail-closed: leave airfield fields null */ }
                }

                if (FiSqUnitToPatrolEndTurn != null)
                {
                    try
                    {
                        if (FiSqUnitToPatrolEndTurn.GetValue(simSq) is HashSet<ulong> patrolQueue)
                        {
                            var queued = new List<ulong>();
                            foreach (ulong unitGuid in patrolQueue)
                                if (unitGuid != 0UL && roster != null && roster.ContainsKey(unitGuid)) queued.Add(unitGuid);
                            queued.Sort();
                            sqDto.OwnPatrolQueuedUnitGuids = queued;
                        }
                    }
                    catch { CaptureDiagnostics.Unavailable(); /* Fail-closed: leave patrol queue null */ }
                }
                PopulateOwnSquadronMeta(viewerIndex, sqDto, simSq, gameSnap);
            }
            catch { CaptureDiagnostics.Unavailable(); /* Fail-closed: leave simulation details null */ }
        }

        private static bool TryGetOwnNomadicArmyGrowth(ulong armyGuid, out float growthStock, out float growthLimit)
        {
            growthStock = 0f; growthLimit = 0f;
            if (armyGuid == 0UL || SimArmyNomadicType == null || FiArmyGrowthStock == null || FiArmyGrowthLimit == null) return false;
            try
            {
                object simArmy = SandboxAccess.TryGetSimulationEntity(armyGuid);
                if (simArmy == null || !SimArmyNomadicType.IsInstanceOfType(simArmy)) return false;
                object rawStock = FiArmyGrowthStock.GetValue(simArmy);
                object rawLimit = FiArmyGrowthLimit.GetValue(simArmy);
                if (!(rawStock is FixedPoint fpStock) || !(rawLimit is FixedPoint fpLimit)) return false;
                if (!(NativeValue.Price(fpStock) is float stock) || !(NativeValue.Price(fpLimit) is float limit) || limit<=0f) return false;
                growthStock = stock; growthLimit = limit;
                return true;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        private static bool cutReadWarning;
        private static void NoteCutForestUnavailable(Exception failure)
        {
            if (cutReadWarning)return;
            cutReadWarning=true;
            UnityEngine.Debug.LogWarning("[HumankindLLMBridge] Cutting time unavailable: "+failure.GetType().Name);
        }

        private static void ReadFormationUiFacts(ArmyCompleteState dto)
        {
            var idx = activeArmyInfoIndex;
            if (idx != null)
            {
                if (idx.TryGetSlot(dto.ArmyGuid, out int slot))
                    ApplyFormationUiFactsSlot(dto, idx.HasL1, idx.L1Pool, idx.UiData, slot);
                return;
            }
            bool hasL1 = MilitaryL1Pools.TryGetArmyInfoPool(out var l1Pool, out int l1Cap);
            var uiData = hasL1 ? null : UISnapshots.GameSnapshot?.PresentationData;
            int count = hasL1 ? l1Cap : (uiData != null && uiData.ArmyInfo.Data != null ? Math.Min(uiData.ArmyInfo.Length, uiData.ArmyInfo.Data.Length) : 0);
            for (int i = 0; i < count; i++)
                if (ApplyFormationUiFactsSlot(dto, hasL1, l1Pool, uiData, i)) break;
        }

        private static bool ApplyFormationUiFactsSlot(ArmyCompleteState dto, bool hasL1, PoolAllocator<ArmyInfo> l1Pool,
            Amplitude.Mercury.Interop.GameSnapshot.Data uiData, int i)
        {
            var ai = hasL1 ? l1Pool[i] : uiData.ArmyInfo[i];
            if (ai.PoolAllocationIndex != i || ai.EmpireIndex != dto.OwnerEmpireIndex ||
                ai.SimulationEntityGUID != dto.ArmyGuid || ai.TileIndex != dto.TileIndex) return false;
            dto.Name = ReadFormationName(ai.EntityName);
            // AI.UnitCollection exposes a Single. Only an exact current ArmyInfo row
            // has the underlying fixed-point strength. Do not widen a rounded Single.
            if (ai.NumberOfUnits==dto.Units.Count && dto.Units.Count>0)
            {
                var observed=NativeValue.Number(ai.CombatStrength);
                // Do not graft a stale UI value onto a different synchronized reading.
                if (observed.HasValue && (!dto.CombatStrength.HasValue || observed==dto.CombatStrength))
                {
                    dto.CombatStrength = observed;
                    dto.CombatStrengthExact = NativeValue.Exact(ai.CombatStrength);
                }
            }
            var condition = dto.OwnCondition;
            if (condition == null || dto.Units.Count==0 || ai.NumberOfUnits!=dto.Units.Count) return true;
            condition.AwakeState=Enum.IsDefined(typeof(AwakeState),ai.AwakeState) ? ai.AwakeState.ToString() : null;
            condition.HasGoToAction=ai.HasGoToAction;
            // GameSnapshot.SynchronizeArmyInfo and ArmyPin_CutForestActionItem use
            // the same allocation index. Do not use the desktop's selected army.
            if (!hasL1 && ai.ArmyState==ArmyState.CuttingForest && dto.State==nameof(ArmyState.CuttingForest) &&
                uiData.ExtendedInfoPerArmyInfoIndex!=null && i<uiData.ExtendedInfoPerArmyInfoIndex.Length)
            {
                var cut=uiData.ExtendedInfoPerArmyInfoIndex[i].CutForestActionInfo;
                if (NativeValue.ExactPrice(cut.GaugeSize) > 0m)
                    condition.CutForest=BuildCutForestProgress(cut,ai.CombatStrength,
                        dto.CombatStrengthExact.HasValue && dto.CombatStrengthExact==NativeValue.ExactPrice(ai.CombatStrength));
            }
            condition.CanFurtherGoToAction=ai.CanFurtherGoToAction;
            condition.IsLockedByBattle = ai.IsLockedByBattle;
            condition.HealthRegen = NativeValue.Number(ai.HealthRegen);
            condition.AttritionDamageRatio = NativeValue.Number(ai.AttritionDamageRatio);
            condition.TrespassingDamageRatio = NativeValue.Number(ai.TrespassingDamageRatio);
            if (dto.StealthMax > 0)
            {
                condition.StealthRegen = NativeValue.Number(ai.StealthRegen);
                condition.StealthRegenFailures = ai.StealthRegenFailureFlags.ToString();
                condition.TurnsToReplenishStealth = NativeValue.FiniteTurns(ai.NumberOfTurnBeforeStealthReplenished);
                condition.TurnsToDepleteStealth = NativeValue.FiniteTurns(ai.NumberOfTurnBeforeStealthDepleted);
            }
            dto.IsLostAtSea = ai.IsLostAtSea;
            dto.IsLostAtSeaFatal = ai.IsLostAtSeaFatal;
            dto.LostAtSeaDamageRatio = NativeValue.Number(ai.LostAtSeaDamageRatio);
            if (!StaticString.IsNullOrEmpty(ai.NavalTransportDefinitionName))
                condition.NavalTransportDefinitionName = ai.NavalTransportDefinitionName.ToString();
            return true;
        }

        private static CutForestProgressDto BuildCutForestProgress(ArmyCutForestActionInfo cut, FixedPoint strength, bool strengthVerified)
        {
            var progress = new CutForestProgressDto { Stock = NativeValue.Exact(cut.Stock), GaugeSize = NativeValue.Exact(cut.GaugeSize),
                ProductionGain = NativeValue.Exact(cut.ProductionGain), SiegePointNet = NativeValue.Exact(cut.SiegePointNet), PollutionGain = NativeValue.Exact(cut.PollutionGain) };
            try { if (strengthVerified) progress.RemainingTurns = NativeValue.FiniteTurns(cut.ComputeRemainingTurns(strength)); }
            catch (Exception e) { NoteCutForestUnavailable(e); }
            return progress;
        }

        // L1 fallback when GameSnapshot lags 1 frame or under PureSandboxHeadless (strictly own live army).
        private static void TryReadOwnCutForestFromSim(int viewerIndex, ArmyCompleteState dto)
        {
            if (viewerIndex < 0 || dto == null || dto.ArmyGuid == 0UL || dto.OwnerEmpireIndex != viewerIndex ||
                dto.OwnCondition == null || dto.OwnCondition.OwnRosterVerified != true || dto.OwnCondition.CutForest != null ||
                dto.State != nameof(ArmyState.CuttingForest) || dto.Units == null || dto.Units.Count == 0 ||
                SimArmyNomadicType == null || FiArmyCutForestActionInfo == null || FiArmySimState == null ||
                PiArmyEmpireIndex == null || FiUnitCollectionWorldPos == null) return;
            try
            {
                object simArmy = SandboxAccess.TryGetSimulationEntity(dto.ArmyGuid);
                if (simArmy == null || !SimArmyNomadicType.IsInstanceOfType(simArmy) || TryGetUnitGuid(simArmy) != dto.ArmyGuid ||
                    !(PiArmyEmpireIndex.GetValue(simArmy, null) is int owner) || owner != viewerIndex ||
                    !(FiUnitCollectionWorldPos.GetValue(simArmy) is WorldPosition pos) || !pos.IsWorldPositionValid() || pos.ToTileIndex() != dto.TileIndex ||
                    !(FiArmySimState.GetValue(simArmy) is ArmyState simState) || simState != ArmyState.CuttingForest ||
                    !(FiArmyCutForestActionInfo.GetValue(simArmy) is ArmyCutForestActionInfo cut) || !(NativeValue.ExactPrice(cut.GaugeSize) > 0m)) return;
                FixedPoint strength = FixedPoint.Zero;
                bool verified = false;
                if (FiArmySimCombatStrength != null && FiArmySimCombatStrength.GetValue(simArmy) is Amplitude.Framework.Simulation.Property csProp &&
                    NativeValue.ExactPrice(csProp.Value) is decimal exactStrength)
                {
                    strength = csProp.Value;
                    if (!dto.CombatStrengthExact.HasValue && NativeValue.Number(strength) is float obs && (!dto.CombatStrength.HasValue || obs == dto.CombatStrength))
                    { dto.CombatStrength = obs; dto.CombatStrengthExact = exactStrength; }
                    verified = dto.CombatStrengthExact.HasValue && dto.CombatStrengthExact == exactStrength;
                }
                dto.OwnCondition.CutForest = BuildCutForestProgress(cut, strength, verified);
            }
            catch { CaptureDiagnostics.Unavailable(); /* Fail-closed: leave CutForest null. */ }
        }

        // The AI snapshot can lag a split or upgrade. Before an instance tooltip is issued
        // and again after it completes, verify the live owner, roster and current unit type.
        internal static bool HasLiveOwnUnit(int viewer, ulong armyId, ulong unitId, string definition)
        {
            if (viewer < 0 || armyId == 0 || unitId == 0 || string.IsNullOrEmpty(definition)) return false;
            try
            {
                var army = SandboxAccess.TryGetSimulationEntity(armyId);
                if (!IsArmyInstance(army) || !(PiArmyEmpireIndex?.GetValue(army, null) is int owner) || owner != viewer)
                    return false;
                foreach (var unit in SandboxAccess.ReadReferenceCollection(FiUnitCollectionUnits?.GetValue(army)))
                {
                    if (unit == null || TryGetUnitGuid(unit) != unitId) continue;
                    var current = FiUnitUnitDefinition?.GetValue(unit) as Amplitude.Mercury.Data.Simulation.UnitDefinition;
                    return current != null && string.Equals(current.Name.ToString(), definition, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
            return false;
        }

        private static List<string> ReadOwnUnitTags(Amplitude.Mercury.Interop.AI.Data.Unit unit)
        {
            if (unit.UnitDefinition == null) return null;
            try
            {
                var result = new List<string>();
                for (int i = 1; i < (int)UnitTagAsAbility.Count; i++)
                {
                    var tag = (UnitTagAsAbility)i;
                    if (unit.HasTag(tag)) result.Add(tag.ToString());
                }
                return result;
            }
            catch { CaptureDiagnostics.Unavailable(); return null; } // A partial tag array cannot prove an ability is absent.
        }

        private static ArmyCompleteState BuildArmyDto(
            AIArmy army,
            AIEmpire viewerEmpire,
            Amplitude.Mercury.Interop.AI.WorldSnapshot worldSnap,
            bool isOwn)
        {
            if (!TryReadArmyPosition(worldSnap, army.TileIndex, out var wp)) return null;

            // Batch 1 (P0-A) fairness gate: only the viewer's own army may expose AI-private stats
            // (upkeep / XP / stealth / upgrade / go-to / overtime / lost-at-sea). Foreign armies are
            // stripped centrally by ForeignArmyDesensitizer before the DTO leaves the extractor.
            bool exposePrivateStats = ForeignArmyDesensitizer.ShouldExposePrivateStats(isOwn &&
                viewerEmpire != null && BridgeViewerSafetyRules.IsEntityOwnedByViewer(viewerEmpire.EmpireIndex, army.EmpireIndex));

            var dto = new ArmyCompleteState
            {
                ArmyGuid = army.SimulationEntityGUID,
                OwnerEmpireIndex = army.EmpireIndex,
                Column = wp.Column,
                Row = wp.Row,
                TileIndex = army.TileIndex,
                TerritoryIndex = army.TerritoryIndex,
                State = army.State.ToString(),
                Flags = army.Flags.ToString(),
                CombatStrength = float.IsNaN(army.CombatStrength) || float.IsInfinity(army.CombatStrength)
                    ? (float?)null : army.CombatStrength,
                HealthRatio = NativeValue.Number(army.HealthRatio),
                MovementSpeed = NativeValue.Number(army.MovementSpeed),
                AttackRange = NativeValue.Number(army.AttackRange),
                Upkeep = NativeValue.Number(army.Upkeep),
                UpkeepExact = NativeValue.Exact(army.Upkeep),
                StealthValue = NativeValue.Number(army.StealthValue),
                StealthMax = NativeValue.Number(army.StealthMax),
                StealthDetection = NativeValue.Number(army.StealthDetection),
                IsLocked = army.IsLocked,
                IsAutoExplore = exposePrivateStats && army.AutoExplore,
                IsOnWater = army.IsOnWater,
                Domain = army.IsOnWater ? "Water" : "Land",
                CanMoveOnWater = army.CanMoveOnWater,
                CanLostAtSea = army.CanLostAtSea,
                SpawnType = army.SpawnType.ToString(),
                IsNomadic = army.IsNomadic,
                IsMercenary = army.IsMercenary,
                IsTrespassing = army.IsTrespassing,
                IsRetreating = army.IsRetreating,
                IsInvisible = exposePrivateStats ? ReadSeatConcealment(army, viewerEmpire.EmpireIndex) : null,
                IsDiplomat = army.IsDiplomat,
                HasDiplomat = army.HasDiplomat,
                IsIntelGatherer = army.IsIntelGatherer,
                IsSquadronOnAirfield = army.IsSquadronOnAirfield,
                AircraftCarrierArmyGuid = exposePrivateStats && army.AircraftCarrierArmyGuid != 0UL ? (ulong?)army.AircraftCarrierArmyGuid : null,
                NativeBattleIndex = army.BattleIndex >= 0 ? (int?)army.BattleIndex : null,
                TurnsBeforeDyingInDeepWater = exposePrivateStats ? ReadTurnCount(army.TurnsBeforeDyingInDeepWater) : null,
                GoToDestinationTileIndex = exposePrivateStats && army.GoToAction.DestinationTileIndex >= 0 &&
                    army.GoToAction.DestinationTileIndex < worldSnap.Tiles.Length ? (int?)army.GoToAction.DestinationTileIndex : null,
                GoToDestinationTurn = exposePrivateStats && army.GoToAction.DestinationTileIndex >= 0 &&
                    army.GoToAction.DestinationTileIndex < worldSnap.Tiles.Length ? ReadTurnCount(army.GoToAction.DestinationTurn) : null,
                // The native AI synchronizer writes these two actual durations only for
                // ransack and infiltration. For annexation they are start turn and total.
                // Other states can retain an old value. Cutting forest has a separate UI row.
                OvertimeRemainingTurns = exposePrivateStats && (army.State==ArmyState.Ransacking || army.State==ArmyState.Infiltrating)
                    ? ReadTurnCount(army.ActionOverTimeInfo.RemainingTurns) : null,
                OvertimeTurnsEstimatedAtStart = exposePrivateStats && (army.State==ArmyState.Ransacking || army.State==ArmyState.Infiltrating)
                    ? ReadTurnCount(army.ActionOverTimeInfo.TurnsEstimatedAtStart) : null
            };

            if (exposePrivateStats)
            {
                dto.OwnCondition = new OwnArmyConditionDto
                {
                    InHealingArea = army.IsInHealingArea,
                    CanTrespass = army.CanTrespass,
                    TrespassingDemilitarized = army.IsTrespassingDemilitarized,
                    IsOutlaw = army.IsOutlaw,
                    BattleRole = army.BattleIndex >= 0 ? army.BattleParticipantRole.ToString() : string.Empty
                };
                // v0.6.9 (#2 / FB#2): Neolithic nomadic army growth bar (strictly own nomadic armies only).
                if (dto.IsNomadic && TryGetOwnNomadicArmyGrowth(dto.ArmyGuid, out float growthStock, out float growthLimit))
                {
                    dto.NomadicGrowthStock = growthStock;
                    dto.NomadicGrowthLimit = growthLimit;
                }
            }

            if (army.Units != null)
            {
                for (int u = 0; u < army.Units.Length; u++)
                {
                    var unit = army.Units[u];
                    var defName = unit.UnitDefinition != null ? unit.UnitDefinition.Name : StaticString.Empty;
                    dto.Units.Add(new UnitCompleteState
                    {
                        UnitGuid = exposePrivateStats && unit.SimulationEntityGUID != 0UL ? (ulong?)unit.SimulationEntityGUID : null,
                        DefinitionName = defName.ToString(),
                        LocalizedName = LocalizationResolver.LocalizeConstructible(defName),
                        CombatStrength = NativeValue.Number(unit.CombatStrength),
                        CombatStrengthExact = NativeValue.Exact(unit.CombatStrength),
                        LandCombatStrength = NativeValue.Number(unit.LandCombatStrength),
                        LandCombatStrengthExact = NativeValue.Exact(unit.LandCombatStrength),
                        AntiAirCombatStrength = NativeValue.Number(unit.AntiAirCombatStrength),
                        AntiAirCombatStrengthExact = NativeValue.Exact(unit.AntiAirCombatStrength),
                        HealthRatio = NativeValue.Number(unit.HealthRatio),
                        MovementRatio = NativeValue.Number(unit.MovementRatio),
                        MovementRatioExact = NativeValue.Exact(unit.MovementRatio),
                        LandSpeed = NativeValue.Number(unit.LandSpeed),
                        NavalSpeed = NativeValue.Number(unit.NavalSpeed),
                        AttackRange = NativeValue.Number(unit.AttackRange),
                        VisionRange = NativeValue.Number(unit.VisionRange),
                        Upkeep = NativeValue.Number(unit.Upkeep),
                        UpkeepExact = NativeValue.Exact(unit.Upkeep),
                        PopCost = exposePrivateStats ? UnitPropertiesSnapshot.ReadUnitPopCost(unit.UnitDefinition) : null,
                        VeterancyLevel = NativeValue.Number(unit.VeterancyLevel),
                        Experience = NativeValue.Number(unit.Experience),
                        OwnAbilityTags = exposePrivateStats ? ReadOwnUnitTags(unit) : null,
                        OwnCondition = exposePrivateStats ? new OwnUnitConditionDto
                        {
                            StealthValue = NativeValue.Number(unit.StealthValue),
                            StealthMax = NativeValue.Number(unit.StealthMax),
                            StealthRegen = NativeValue.Number(unit.StealthRegen),
                            StealthDetection = NativeValue.Number(unit.StealthDetection),
                            HasPlacedDecoyThisTurn = unit.HasPlacedDecoyThisTurn,
                            LostAtSeaDamageRatio = NativeValue.Number(unit.LostAtSeaDamageRatio),
                            TurnsBeforeDyingInDeepWater = NativeValue.FiniteTurns(unit.TurnsBeforeDyingInDeepWater)
                        } : null,
                        IsEmbarked = unit.IsEmbarked,
                        IsPatrolling = unit.Patrolling,
                        HasUpgrade = exposePrivateStats && unit.HasUpgrade,
                        // CanUpgradeNow is populated only after location, costs and treasury are verified.
                        // The AI copy's Single UpgradeCost is not a verified price. The
                        // treasury supplies both price forms for the verified upgrade in ReadArmyCare.
                        UpgradeDefinitionName = exposePrivateStats ? unit.UpgradeDefinition.ToString() : string.Empty
                    });
                    if (exposePrivateStats && unit.HasUpgrade && unit.UpgradeResourceAccessInfo != null &&
                        viewerEmpire.Resources != null)
                    {
                        var row = dto.Units[dto.Units.Count - 1];
                        row.UpgradeRequirementsFor = row.UpgradeDefinitionName;
                        foreach (var access in unit.UpgradeResourceAccessInfo)
                        {
                            string id = access.ResourceDefinitionName.ToString();
                            if (string.IsNullOrEmpty(id)) continue;
                            foreach (var ownedResource in viewerEmpire.Resources)
                            {
                                // This is a requirement of the viewer's own offered upgrade.
                                // Discovery gates access and deposits, never this definition.
                                if (!string.Equals(ownedResource.Name.ToString(), id, StringComparison.Ordinal) ||
                                    ResourceAliases.MapName(id) != access.Resource.ToString()) continue;
                                row.UpgradeRequirements.Add(new ResourceRequirementDto
                                {
                                    ResourceName = access.Resource.ToString(),
                                    ResourceDefinitionName = id,
                                    IsStrategic = ownedResource.IsStrategic,
                                    MinimalLevelAccess = NativeValue.Price(access.MinimalLevelAccess),
                                    OptimalLevelAccess = NativeValue.Price(access.OptimalLevelAccess)
                                });
                                break;
                            }
                        }
                    }
                }
            }

            dto.UnitsTotalCount = army.Units==null ? -1 : dto.Units.Count;

            // v0.6.5 (P1-6 / SRC-010): the viewer's own army ability tags from the AI-side authoritative
            // UnitCollection.UnitTagAsAbilityAvailability array. Foreign armies never get tags here and
            // are additionally cleared by ForeignArmyDesensitizer below.
            if (exposePrivateStats)
            {
                PopulateOwnArmyAvailableUnitTags(dto, army);
                // AI snapshot and simulation may momentarily disagree during a merge or spawn.
                // Keep the published formation intact. Do not append new members or import
                // current formation-wide readings from a different selection.
                bool found=TryOwnCollection(dto.OwnerEmpireIndex,dto.ArmyGuid,dto.TileIndex,false,out var roster);
                dto.OwnCondition.OwnRosterVerified=FormationRoster.CompareOwnRoster(
                    viewerEmpire.EmpireIndex,dto,found ? roster.Keys : null);
                if (dto.OwnCondition.OwnRosterVerified==true)
                {
                    ReadFormationUiFacts(dto);
                    TryReadOwnCutForestFromSim(viewerEmpire.EmpireIndex, dto);
                    ReadUnitOperations(dto.OwnerEmpireIndex,dto.ArmyGuid,dto.TileIndex,false,dto.Units,roster);
                    PopulateOwnArmyAndUnitCombatProps(dto.OwnerEmpireIndex, dto);
                }
            }

            if (!exposePrivateStats)
            {
                ReadFormationUiFacts(dto);
                ForeignArmyDesensitizer.Sanitize(dto);
            }

            return dto;
        }

        /// <summary>
        /// God/spectator battle DTO (DEBUG god view only — never an LLM viewer prompt): includes every
        /// battle unit, but still fills the real L1 round data and skips the legacy fake (0,0) coordinates
        /// for undeployed units. Per-viewer FoW filtering lives in MilitaryBattleViewerFacts.cs.
        /// </summary>
        private static BattleCompleteState BuildBattleDto(
            Amplitude.Mercury.Interop.AI.BattleSnapshot battleSnap,
            int battleIndex,
            Amplitude.Mercury.Interop.AI.WorldSnapshot worldSnap)
        {
            var dto = BuildBattleCoreDto(battleSnap, battleIndex);
            ApplyBattleRoundFacts(dto, null, -1, worldSnap, -1);

            if (battleSnap.BattleUnits != null)
            {
                int uCount = Math.Min(battleSnap.BattleUnitsCount, battleSnap.BattleUnits.Length);
                for (int u = 0; u < uCount; u++)
                {
                    var bu = battleSnap.BattleUnits[u];
                    if (bu.BattleIndex != battleIndex) continue;
                    if (!IsBattleUnitOnField(bu.State)) continue;
                    int tileIndex = bu.TileIndex;
                    if (!TryReadBattleUnitCoordinates(worldSnap, tileIndex, out int column, out int row)) continue;
                    dto.BattleUnits.Add(new BattleUnitDto
                    {
                        EmpireIndex = bu.EmpireIndex,
                        State = bu.State.ToString(),
                        TileIndex = tileIndex,
                        Column = column,
                        Row = row,
                        AntiAirCombatStrength = NativeValue.Number(bu.AntiAirCombatStrength),
                        IsVisibleToViewer = true
                    });
                }
            }

            return dto;
        }

        internal static void ExtractActiveBattlesForViewer(EmpireCompleteHumanView view, AIEmpire me,
            Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap, Amplitude.Mercury.Interop.AI.WorldSnapshot worldSnap, bool battleScopeOnly)
        { if (battleScopeOnly) ExtractBattleScopeActiveBattles(view, me, gameSnap, worldSnap); else ExtractActiveBattlesForViewer(view, me, gameSnap, worldSnap); }

        internal static void EnrichViewerBattleFacts(EmpireCompleteHumanView view, AIEmpire me,
            Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap, bool battleScopeOnly)
        { if (battleScopeOnly) EnrichBattleScopeViewerFacts(view, me, gameSnap); else EnrichViewerBattleFacts(view, me, gameSnap); }

    }
}
