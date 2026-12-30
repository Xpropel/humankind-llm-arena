using System;
using System.Collections.Generic;
using Amplitude.Mercury.Interop.AI;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using Math = System.Math;
using SimBattleUnitState = Amplitude.Mercury.Simulation.BattleUnitState;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using BattleSnapshot = Amplitude.Mercury.Interop.AI.BattleSnapshot;
using GameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using WorldSnapshot = Amplitude.Mercury.Interop.AI.WorldSnapshot;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Batch-1 (P0-A) battle extraction: real L1 round data, viewer-visible battlefield coordinates and
    /// strictly FoW-filtered deployed battle units.
    /// <para>
    /// Data sources (all read-only, never an E0/cursor UI snapshot):
    /// <list type="bullet">
    /// <item><c>Amplitude.Mercury.Simulation.Battle.CurrentRound / MaximumRoundCount /
    /// CanHumanInstantResolve / IsFinished</c> via <see cref="BattleRoundReader"/> reflection on
    /// <c>Sandbox.BattleRepository.Battles</c> (L1).</item>
    /// <item><c>Simulation.BattleGroup.Contenders[].Participants[].WorldPosition</c> (L1, viewer's OWN
    /// participant only) and <c>Simulation.BattleArena.Tiles[].TileIndex</c> for the battlefield
    /// location, re-checked against <c>AI.GameSnapshot.IsPositionVisibleFor</c> / the caller's
    /// snapshot FoW before being exposed.</item>
    /// <item><c>AI.BattleSnapshot.BattleUnits</c> for deployed unit positions — every emitted unit must
    /// have a real, viewer-visible world tile and belong to an army that is not stealth-hidden from
    /// the viewer (<c>AI.Entities.Army.IsInvisibleFor</c>, the same human-UI stealth rule used for
    /// <c>VisibleForeignArmies</c>).</item>
    /// </list>
    /// </para>
    /// </summary>
    internal static partial class CompleteHumanStateExtractor
    {
        /// <summary>
        /// Populates <c>view.Military.ActiveBattles</c> for one viewer empire.
        /// Only participants reach the unit reader. A nonparticipant can see a
        /// public pin through the seat's world vision, without any battle handle.
        /// </summary>
        private static void ExtractActiveBattlesForViewer(
            EmpireCompleteHumanView view,
            AIEmpire me,
            GameSnapshot gameSnap,
            WorldSnapshot worldSnap)
        {
            var battleSnap = AISnapshots.Battle;
            if (battleSnap?.Battles == null || me == null || gameSnap == null) return;
            // Without world tiles there is no way to map battle tiles -> column/row; keep the legacy
            // "no coordinates" behaviour instead of guessing.
            if (worldSnap?.Tiles == null) return;

            int battleCount = Math.Min(battleSnap.BattleCount, battleSnap.Battles.Length);
            if (battleCount <= 0) return;

            // Diagnostics only (never rendered into an LLM prompt): if a future game build renames the L1
            // battle members the round fields remain unknown.
            if (!BattleRoundReader.ReflectionAvailable)
            {
                view.DiagnosticsWarnings.Add(
                    "Battle.L1: Simulation.Battle reflection unavailable; CurrentRound/MaximumRoundCount/CanHumanInstantResolve unavailable.");
            }

            int unitCount = battleSnap.BattleUnits == null
                ? 0
                : Math.Min(battleSnap.BattleUnitsCount, battleSnap.BattleUnits.Length);

            Dictionary<int, HashSet<int>> invisibleEmpiresByBattle = null;

            for (int i = 0; i < battleCount; i++)
            {
                var battle = battleSnap.Battles[i];
                if (battle.IsFinished && battle.State.ToString()!="ResultAcknowledge") continue;

                bool involved = battle.Participates(me.EmpireIndex) ||
                    IsBattleContender(battle.SimulationEntityGUID, me.EmpireIndex);
                if (!involved)
                {
                    var pin=BattleReportL1Reader.ReadPublicPin(view,gameSnap,me,i,battle.SimulationEntityGUID,
                        battle.State.ToString(),battle.Type.ToString());
                    if (pin!=null)
                    {
                        if (BattleRoundReader.TryRead(battle.SimulationEntityGUID, me.EmpireIndex, out var allyFacts) &&
                            allyFacts.IsFinished == false && allyFacts.BattleState == pin.BattleState &&
                            CanAllyReinforceVisibleBattle(allyFacts.LiveBattle, gameSnap, me.EmpireIndex, out string alliedRole))
                        {
                            pin.BattleGuid = battle.SimulationEntityGUID;
                            pin.ViewerTurn = new BattleViewerTurnDto
                            {
                                EmpireIndex = me.EmpireIndex,
                                BattleState = pin.BattleState,
                                ViewerRole = TacticalGuard.ViewerRoleAllyReinforcementCandidate,
                                OwnContenderVerified = false,
                                OwnGroupRole = alliedRole,
                                PlayerControlEnabled = false,
                                CurrentTurn = -1,
                                VisibleArenaTiles = VisibleArenaTilesForAlly(allyFacts.ArenaTileIndices, gameSnap, me.EmpireIndex)
                            };
                        }
                        view.Military.ActiveBattles.Add(pin);
                    }
                    continue;
                }
                bool tactical = BattlePhase.IsRoundObservation(battle.State.ToString());
                List<int> visibleUnitIndices = null;
                int firstVisibleUnitTile = -1;

                for (int u = 0; u < unitCount; u++)
                {
                    var unit = battleSnap.BattleUnits[u];
                    if (unit.BattleIndex != i) continue;
                    if (!IsBattleUnitOnField(unit.State)) continue;

                    // Zero can mean either unplaced or the actual corner. Require the map's
                    // independent reverse mapping before accepting a deployed unit at that corner.
                    int tileIndex = unit.TileIndex;
                    if (tileIndex < 0 || tileIndex >= worldSnap.Tiles.Length) continue;
                    if (tileIndex == 0 && worldSnap.Tiles[0].BattleUnitIndex != u) continue;
                    if (!gameSnap.IsPositionExploredFor(tileIndex, me.EmpireIndex) ||
                        !gameSnap.IsPositionVisibleFor(tileIndex, me.EmpireIndex)) continue;

                    if (unit.EmpireIndex != me.EmpireIndex)
                    {
                        // Participants must wait for the L1 seat-specific tactical observation.
                        // The strategic snapshot alone cannot prove that a unit is detected.
                        if (tactical || battle.State.ToString()=="Deployment" ||
                            battle.State.ToString()=="DeploymentAcknowledge") continue;
                        if (invisibleEmpiresByBattle == null)
                        {
                            invisibleEmpiresByBattle = CollectInvisibleEmpiresInBattle(gameSnap, me, battleCount);
                        }
                        if (invisibleEmpiresByBattle.TryGetValue(i, out var hiddenEmpires) &&
                            hiddenEmpires.Contains(unit.EmpireIndex))
                        {
                            continue;
                        }
                    }

                    if (visibleUnitIndices == null) visibleUnitIndices = new List<int>();
                    visibleUnitIndices.Add(u);
                    if (firstVisibleUnitTile < 0) firstVisibleUnitTile = tileIndex;
                }

                view.Military.ActiveBattles.Add(BuildViewerBattleDto(
                    battleSnap, i, worldSnap, gameSnap, me, visibleUnitIndices, firstVisibleUnitTile));
            }
        }

        /// <summary>Battle-unit states actively on the battlefield with a real world tile (excludes pre-deployment BeforeBattle).</summary>
        private static bool IsBattleUnitOnField(SimBattleUnitState state)
        {
            return state == SimBattleUnitState.Deployed
                   || state == SimBattleUnitState.Deploying;
        }

        /// <summary>V67-H3: army-granularity stealth set (invisible foreign ArmyGuids for viewer).</summary>
        private static HashSet<ulong> CollectInvisibleForeignArmyGuids(
            Dictionary<ulong, Amplitude.Mercury.Interop.AI.Entities.Army> armiesByGuid,
            int viewerEmpireIndex, List<BattleReportL1UnitRow> rows)
        {
            var result = new HashSet<ulong>();
            if (rows == null || armiesByGuid == null || viewerEmpireIndex < 0) return result;
            // Read at most once per formation in this report, never for every army
            // in the world. A militia collection may have no strategic army entity.
            var seen = new HashSet<ulong>();
            foreach (var row in rows)
            {
                if (row == null || row.EmpireIndex == viewerEmpireIndex || row.ArmyGuid == 0 ||
                    !row.FillOk || !row.OnField || row.IsDead || row.IsUndeployed) continue;
                if (!armiesByGuid.TryGetValue(row.ArmyGuid, out var army)) continue;
                if (army.EmpireIndex != row.EmpireIndex || seen.Add(row.ArmyGuid) && IsArmyInvisibleToViewer(army, viewerEmpireIndex))
                    result.Add(row.ArmyGuid);
            }
            return result;
        }

        /// <summary>
        /// Empires with at least one stealth-hidden army in each battle (battleIndex => empire indexes).
        /// Uses the engine's own <c>StealthAncillary.IsCollectionInvisible</c> human-UI stealth rule so battle units
        /// of a hidden army are never surfaced even when their world tile is "visible" terrain.
        /// </summary>
        private static Dictionary<int, HashSet<int>> CollectInvisibleEmpiresInBattle(
            GameSnapshot gameSnap,
            AIEmpire me,
            int battleCount)
        {
            var result = new Dictionary<int, HashSet<int>>();
            if (gameSnap?.Empires == null) return result;

            for (int e = 0; e < gameSnap.Empires.Length; e++)
            {
                var empire = gameSnap.Empires[e];
                if (empire?.Armies == null) continue;
                for (int a = 0; a < empire.Armies.Length; a++)
                {
                    var army = empire.Armies[a];
                    if (army == null) continue;

                    int battleIndex = army.BattleIndex;
                    if (battleIndex < 0 || battleIndex >= battleCount) continue;
                    if (army.EmpireIndex == me.EmpireIndex) continue;

                    // An unreadable stealth state must hide the army, just like on the strategic map.
                    if (!IsArmyInvisibleToViewer(army, me.EmpireIndex)) continue;

                    if (!result.TryGetValue(battleIndex, out var empireSet))
                    {
                        empireSet = new HashSet<int>();
                        result[battleIndex] = empireSet;
                    }
                    empireSet.Add(army.EmpireIndex);
                }
            }
            return result;
        }

        private static BattleCompleteState BuildViewerBattleDto(
            BattleSnapshot battleSnap,
            int battleIndex,
            WorldSnapshot worldSnap,
            GameSnapshot gameSnap,
            AIEmpire me,
            List<int> visibleUnitIndices,
            int firstVisibleUnitTile)
        {
            var dto = BuildBattleCoreDto(battleSnap, battleIndex);
            dto.AttackerIsWildlife = SandboxAccess.IsLesserEmpireIndex(dto.AttackerEmpireIndex) == true ? (bool?)true : null;
            dto.DefenderIsWildlife = SandboxAccess.IsLesserEmpireIndex(dto.DefenderEmpireIndex) == true ? (bool?)true : null;

            // L1 round data + viewer own-side battlefield position, then a visible
            // deployed battle-unit tile. FoW re-checked for every candidate.
            ApplyBattleRoundFacts(dto, gameSnap, me.EmpireIndex, worldSnap, firstVisibleUnitTile);
            ViewerMapProjection.LimitBattleActions(dto, me.EmpireIndex);

            if (visibleUnitIndices != null && battleSnap.BattleUnits != null)
            {
                for (int i = 0; i < visibleUnitIndices.Count; i++)
                {
                    int unitIndex = visibleUnitIndices[i];
                    if (unitIndex < 0 || unitIndex >= battleSnap.BattleUnits.Length) continue;
                    var unit = battleSnap.BattleUnits[unitIndex];
                    TryReadBattleUnitCoordinates(worldSnap, unit.TileIndex, out int column, out int row);
                    dto.BattleUnits.Add(new BattleUnitDto
                    {
                        EmpireIndex = unit.EmpireIndex,
                        State = unit.State.ToString(),
                        TileIndex = unit.TileIndex,
                        Column = column,
                        Row = row,
                        AntiAirCombatStrength = NativeValue.Number(unit.AntiAirCombatStrength),
                        IsVisibleToViewer = true
                    });
                }
            }

            return dto;
        }

        /// <summary>Builds the engine-agnostic core battle DTO fields from the AI battle snapshot.</summary>
        private static BattleCompleteState BuildBattleCoreDto(BattleSnapshot battleSnap, int battleIndex)
        {
            var battle = battleSnap.Battles[battleIndex];
            return new BattleCompleteState
            {
                BattleGuid = battle.SimulationEntityGUID,
                NativeBattleIndex = battleIndex,
                BattleType = battle.Type.ToString(),
                BattleState = battle.State.ToString(),
                IsFinished = battle.IsFinished,
                IsAmbush = battle.IsAmbush,
                ArenaSize = battle.ArenaSize,
                EmpirePlayingIndex = battle.EmpirePlayingIndex,
                AttackerEmpireIndex = battle.AttackerEmpireIndex,
                DefenderEmpireIndex = battle.DefenderEmpireIndex,
                AttackerMainArmyGuid = battle.AttackerMainParticipantArmy,
                DefenderMainArmyGuid = battle.DefenderMainParticipantArmy,
                AttackerConfirmationReady = battle.AttackerConfirmationReady,
                DefenderConfirmationReady = battle.DefenderConfirmationReady,
                AttackerRetreatFailures = battle.AttackerRetreatFailureFlags.ToString(),
                DefenderRetreatFailures = battle.DefenderRetreatFailureFlags.ToString()
            };
        }

        /// <summary>
        /// Fills L1 round fields and the battlefield coordinates.
        /// <paramref name="viewerEmpireIndex"/> &lt; 0 means god/spectator extraction: round data is still
        /// read but no FoW filter is applied (god view never reaches an LLM prompt).
        /// </summary>
        private static void ApplyBattleRoundFacts(
            BattleCompleteState dto,
            GameSnapshot gameSnap,
            int viewerEmpireIndex,
            WorldSnapshot worldSnap,
            int fallbackVisibleTileIndex)
        {
            if (dto == null) return;

            try
            {
                if (BattleRoundReader.TryRead(dto.BattleGuid, viewerEmpireIndex, out var facts) &&
                    facts.BattleState == dto.BattleState)
                {
                    dto.CurrentRound = facts.CurrentRound;
                    dto.MaximumRoundCount = facts.MaximumRoundCount;
                    dto.CanHumanInstantResolve = facts.CanHumanInstantResolve;
                    dto.IsNavalBattle = facts.IsNavalBattle;
                    if (facts.IsFinished.HasValue) dto.IsFinished = facts.IsFinished.Value;

                    // B-M2: tile index 0 is the legal (0,0) world corner; only < 0 means "unknown/unplaced".
                    if (facts.ViewerParticipantTileIndex >= 0 &&
                        IsBattleTileSafeToExpose(gameSnap, worldSnap, viewerEmpireIndex, facts.ViewerParticipantTileIndex))
                    {
                        TryFillBattleCoordinates(dto, facts.ViewerParticipantTileIndex, worldSnap);
                    }

                }
            }
            catch (Exception)
            {
                // Non-fatal: keep the AI-snapshot-only DTO rather than failing snapshot extraction.
                CaptureDiagnostics.Unavailable();
            }

            // B-M2: legal (0,0) tile must not be treated as "unplaced"; -1 is the unknown sentinel.
            if (dto.BattleTileIndex < 0 && fallbackVisibleTileIndex >= 0 &&
                IsBattleTileSafeToExpose(gameSnap, worldSnap, viewerEmpireIndex, fallbackVisibleTileIndex))
            {
                TryFillBattleCoordinates(dto, fallbackVisibleTileIndex, worldSnap);
            }
        }

        /// <summary>
        /// Fail-closed FoW gate for a candidate battlefield tile: the tile must be inside the known world
        /// and viewer-visible. God extraction (<paramref name="viewerEmpireIndex"/> &lt; 0) is exempt from
        /// the FoW check because it never feeds an LLM prompt; a real viewer without an AI snapshot gets
        /// "not visible".
        /// </summary>
        private static bool IsBattleTileSafeToExpose(
            GameSnapshot gameSnap,
            WorldSnapshot worldSnap,
            int viewerEmpireIndex,
            int tileIndex)
        {
            // B-M2: tile index 0 is the legal (0,0) corner; only negative indexes are unknown sentinels.
            if (tileIndex < 0) return false;
            if (worldSnap?.Tiles == null || tileIndex >= worldSnap.Tiles.Length) return false;
            if (viewerEmpireIndex < 0) return true;
            if (gameSnap == null) return false;
            return gameSnap.IsPositionExploredFor(tileIndex, viewerEmpireIndex) && gameSnap.IsPositionVisibleFor(tileIndex, viewerEmpireIndex);
        }

        private static void TryFillBattleCoordinates(BattleCompleteState dto, int tileIndex, WorldSnapshot worldSnap)
        {
            if (dto == null || tileIndex < 0) return;
            if (!TryReadBattleUnitCoordinates(worldSnap, tileIndex, out int column, out int row)) return;
            dto.BattleTileIndex = tileIndex;
            dto.BattleColumn = column;
            dto.BattleRow = row;
        }

        /// <summary>World tile -&gt; hex column/row from the AI world snapshot (never guessed).</summary>
        private static bool TryReadBattleUnitCoordinates(
            WorldSnapshot worldSnap,
            int tileIndex,
            out int column,
            out int row)
        {
            column = -1;
            row = -1;
            if (worldSnap?.Tiles == null || tileIndex < 0 || tileIndex >= worldSnap.Tiles.Length) return false;
            var worldPosition = worldSnap.Tiles[tileIndex].WorldPosition;
            if (!worldPosition.IsWorldPositionValid() || worldPosition.ToTileIndex() != tileIndex) return false;
            column = worldPosition.Column;
            row = worldPosition.Row;
            return true;
        }

    }
}
