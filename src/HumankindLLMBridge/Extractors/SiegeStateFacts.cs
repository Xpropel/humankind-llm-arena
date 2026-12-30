using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury.Interop;
using HumankindArena.Contracts;
using HarmonyLib;
using AIBattleSnapshot = Amplitude.Mercury.Interop.AI.BattleSnapshot;
using AIGameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using AIWorldSnapshot = Amplitude.Mercury.Interop.AI.WorldSnapshot;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;
using UIGameSnapshot = Amplitude.Mercury.Interop.GameSnapshot;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AISettlement = Amplitude.Mercury.Interop.AI.Entities.Settlement;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Batch 2 (P0-B) siege extraction, fixed in v0.6.5 (P0-1 / LIVE-01 / SRC-001 / RND-004).
    /// <para>
    /// Viewer-safe siege surface assembled from the two allowed read-only sources:
    /// </para>
    /// <list type="bullet">
    /// <item><c>GameSnapshot.PresentationData.SiegeInfo</c> (the allowed global UI snapshot; may be zeroed
    /// in a ZeroRender / save-resume session);</item>
    /// <item>the simulation-side L1 <c>Simulation.World.SiegeInfo</c> pool (merged per field, see
    /// <c>SiegeDataMerge.cs</c>).</item>
    /// </list>
    /// <para>
    /// The v0.6.4 regression was "UI snapshot object present =&gt; never fall back", which emitted all-zero
    /// works/militia/strength rows and local-player action flags for every viewer for 45 live turns
    /// (LIVE-01). This file now always merges both sources and filters by <see cref="BridgeViewerSafetyRules"/>:
    /// </para>
    /// <list type="bullet">
    /// <item>viewer is besieger or defender =&gt; full fields, with <c>CanLaunch*</c> /
    /// <c>SiegeEngineFailureFlags</c> / <c>BattleGuid</c> recomputed per viewer;</item>
    /// <item>third party =&gt; only rows on a tile the viewer currently sees, and only the public summary
    /// fields (works / militia fatigue / strengths / state / sides / name);</item>
    /// <item>tile not visible =&gt; the whole row is dropped, including any count.</item>
    /// </list>
    /// Every row reports <c>SiegeDataSource</c> (UI/L1/Merged) and <c>SiegeDataStale</c>.
    /// </summary>
    internal static partial class CompleteHumanStateExtractor
    {
        /// <summary>
        /// Populates <c>view.Military.ActiveSieges</c> for one viewer and mirrors the matching rows into
        /// the viewer's own <c>SettlementCompleteState.ActiveSiege</c> (Batch 1 compatibility).
        /// </summary>
        private static void ExtractActiveSiegesForViewer(
            EmpireCompleteHumanView view,
            AIEmpire me,
            AIGameSnapshot gameSnap,
            AIWorldSnapshot worldSnap)
        {
            if (view == null || me == null) return;
            int viewer = me.EmpireIndex;

            // Read the simulation-side L1 pool once (read-only). It is the authoritative mirror the UI
            // frame is copied from; merged per field with the UI row below (v0.6.5 P0-1 / LIVE-01).
            // v0.6.7 (B-C1): a released pool slot keeps stale payload (PoolAllocator.Free only writes the
            // free-list index), so the L1 reader reports liveness and whether the pool was readable at all;
            // UI rows without a live L1 counterpart are stale copies of ended sieges and are never emitted.
            var l1Rows = ReadSiegeMergeL1Rows(out string l1Warning, out bool l1PoolAvailable);
            if (!string.IsNullOrEmpty(l1Warning)) Plugin.Log?.LogDebug("ActiveSieges.L1: " + l1Warning);
            if (l1PoolAvailable)
                foreach (var settlement in view.Settlements)
                    if (settlement != null) settlement.ActiveSiege = null;

            var battleSnap = AISnapshots.Battle;
            int battleCount = battleSnap?.Battles != null ? Math.Min(battleSnap.BattleCount, battleSnap.Battles.Length) : 0;

            var uiData = UISnapshots.GameSnapshot?.PresentationData;
            if (uiData == null)
            {
                // UI snapshot object unavailable: emit L1-only rows (still viewer-role/FoW filtered).
                int emitted = 0;
                for (int r = 0; r < l1Rows.Count; r++)
                {
                    if (TryEmitSiegeRow(view, viewer, null, l1Rows[r], l1Rows[r].PoolIndex, uiFrameZeroed: true,
                            gameSnap, worldSnap, battleSnap, battleCount, null))
                        emitted++;
                }
                view.DiagnosticsWarnings.Add(emitted > 0
                    ? "ActiveSieges: GameSnapshot.SiegeInfo unavailable; used read-only L1 World.SiegeInfo merge (" + emitted + " row(s))."
                    : "ActiveSieges: GameSnapshot.SiegeInfo unavailable and L1 World.SiegeInfo produced no viewer-visible siege rows.");
                return;
            }

            var siegeFrame = uiData.SiegeInfo;
            var sieges = siegeFrame.Data;
            int siegeCount = sieges != null ? Math.Min(siegeFrame.Length, sieges.Length) : 0;

            var usedL1 = new bool[l1Rows.Count];
            int staleUiRows = 0;
            for (int i = 0; i < siegeCount; i++)
            {
                var uiRow = sieges[i];
                if (IsSiegeMergeUiRowEmpty(uiRow, i)) continue; // empty / released / never-allocated pool slot
                int l1Match = FindSiegeMergeL1Match(l1Rows, usedL1, uiRow);
                SiegeMergeL1Row l1Row = l1Match >= 0 ? l1Rows[l1Match] : null;
                if (l1Match >= 0)
                {
                    usedL1[l1Match] = true;
                }
                else if (l1PoolAvailable)
                {
                    // B-C1: the L1 pool was readable and had no live row for this UI slot, so the presentation
                    // row is a stale copy of a siege that has ended/been released. Emitting it would resurrect a
                    // zombie siege (and clone it into ownSettlement.ActiveSiege); drop it instead.
                    staleUiRows++;
                    continue;
                }
                TryEmitSiegeRow(view, viewer, uiRow, l1Row, i, IsSiegeMergeUiRowLooksZeroed(uiRow),
                    gameSnap, worldSnap, battleSnap, battleCount, uiData);
            }

            // Rows present in the simulation but missing from (or stale in) the UI frame: append them so a
            // ZeroRender/restore session does not silently lose an active siege (the old code dropped them).
            int appended = 0;
            for (int r = 0; r < l1Rows.Count; r++)
            {
                if (usedL1[r]) continue;
                if (TryEmitSiegeRow(view, viewer, null, l1Rows[r], l1Rows[r].PoolIndex, true,
                        gameSnap, worldSnap, battleSnap, battleCount, uiData))
                    appended++;
            }

            if (appended > 0)
            {
                view.DiagnosticsWarnings.Add(
                    "ActiveSieges: appended " + appended + " L1 World.SiegeInfo row(s) missing from the UI frame.");
            }
            if (staleUiRows > 0)
            {
                Plugin.Log?.LogDebug(
                    "ActiveSieges: dropped " + staleUiRows + " stale UI SiegeInfo row(s) with no live L1 counterpart (ended/released siege).");
            }
        }

        /// <summary>
        /// Classifies the viewer role for one UI/L1 row (L1 identity wins — the UI frame's empire indices are
        /// local-player oriented in a ZeroRender session), builds the merged DTO and adds it to the view.
        /// Returns true when a row was emitted.
        /// </summary>
        private static bool TryEmitSiegeRow(
            EmpireCompleteHumanView view,
            int viewer,
            SiegeInfo? uiRow,
            SiegeMergeL1Row l1Row,
            int uiIndex,
            bool uiFrameZeroed,
            AIGameSnapshot gameSnap,
            AIWorldSnapshot worldSnap,
            AIBattleSnapshot battleSnap,
            int battleCount,
            UIGameSnapshot.Data uiData)
        {
            bool hasUi = uiRow.HasValue;
            int besiegerEmpireIndex = l1Row != null
                ? l1Row.Info.BesiegerEmpireIndex
                : (hasUi ? uiRow.Value.BesiegerEmpireIndex : -1);
            int defenderEmpireIndex = l1Row != null
                ? l1Row.Info.DefenderEmpireIndex
                : (hasUi ? uiRow.Value.DefenderEmpireIndex : -1);
            int tileIndex = l1Row != null
                ? l1Row.Info.TileIndex
                : (hasUi ? uiRow.Value.TileIndex : -1);

            // Fail closed on untrusted UI-only identity: in a zeroed UI frame without an L1 match the UI
            // empire indices may belong to the local player, so never promote the viewer to participant.
            bool trustUiEmpireIndexes = l1Row != null || (!uiFrameZeroed && hasUi &&
                IsSiegeMergeSiegeEntity(SandboxAccess.TryGetSimulationEntity(uiRow.Value.SiegeGuid)));
            bool viewerIsBesieger = trustUiEmpireIndexes && besiegerEmpireIndex == viewer;
            bool viewerIsDefender = trustUiEmpireIndexes && defenderEmpireIndex == viewer;
            bool tileVisible = tileIndex >= 0 && worldSnap?.Tiles != null && tileIndex < worldSnap.Tiles.Length &&
                gameSnap?.ExplorationMap!=null && tileIndex<gameSnap.ExplorationMap.Length &&
                gameSnap.VisibilityMap!=null && tileIndex<gameSnap.VisibilityMap.Length &&
                gameSnap.IsPositionExploredFor(tileIndex, viewer) && gameSnap.IsPositionVisibleFor(tileIndex, viewer);
            string role = BridgeViewerSafetyRules.ResolveSiegeViewerRole(viewerIsBesieger, viewerIsDefender, tileVisible);
            if (string.IsNullOrEmpty(role)) return false; // under fog: drop the row entirely (incl. count)
            bool participant = BridgeViewerSafetyRules.CanExposeSiegeFullFields(role);

            var dto = BuildSiegeMergeRow(uiRow, l1Row, uiIndex, uiFrameZeroed, viewer, role, participant,
                tileVisible, gameSnap, worldSnap, battleSnap, battleCount, uiData, view);
            if (dto == null) return false;

            view.Military.ActiveSieges.Add(dto);

            // Batch 1 compatibility: the own settlement row keeps exposing its siege.
            var ownSettlement = dto.SettlementGuid != 0UL ? FindOwnSettlementDto(view, dto.SettlementGuid) : null;
            if (ownSettlement != null) ownSettlement.ActiveSiege = CloneSiegeDto(dto);
            return true;
        }

        /// <summary>Legacy (Batch 1) own-settlement siege from the AI snapshot 6-field <c>AI.Entities.Siege</c>.</summary>
        private static SiegeSummaryDto TryBuildOwnSettlementLegacySiege(AISettlement settlement)
        {
            if (settlement?.Siege == null) return null;
            var siegeDto = new SiegeSummaryDto
            {
                MainBesiegerEmpireIndex = settlement.Siege.MainBesiegerEmpireIndex,
                NativeBattleIndex = settlement.Siege.BattleIndex >= 0 ? (int?)settlement.Siege.BattleIndex : null,
                MilitiaUnitsCount = settlement.Siege.NumberOfMilitiaUnits,
                SiegeEnginesCount = settlement.Siege.NumberOfSiegeEngines,
                BesiegerEmpireIndex = settlement.Siege.MainBesiegerEmpireIndex,
                DefenderEmpireIndex = settlement.Siege.MainBesiegerEmpireIndex >= 0
                    ? (settlement.Empire != null ? settlement.Empire.EmpireIndex : -1)
                    : -1,
                SettlementGuid = settlement.SimulationEntityGUID,
                SettlementName = settlement.Name ?? string.Empty,
                TileIndex = settlement.TileIndex,
                Column = settlement.Position.Column,
                Row = settlement.Position.Row,
                CurrentMilitiaCount = settlement.Siege.NumberOfMilitiaUnits,
                ViewerRole = BattlePhase.ViewerRoleDefender,
                IsVisibleToViewer = true
            };
            if (settlement.Siege.BattleIndex >= 0)
            {
                var battleSnap = AISnapshots.Battle;
                if (battleSnap?.Battles != null && settlement.Siege.BattleIndex < battleSnap.BattleCount &&
                    settlement.Siege.BattleIndex < battleSnap.Battles.Length)
                {
                    var battle = battleSnap.Battles[settlement.Siege.BattleIndex];
                    if (!battle.IsFinished && battle.DefenderEmpireIndex == siegeDto.DefenderEmpireIndex &&
                        battle.AttackerEmpireIndex == siegeDto.BesiegerEmpireIndex)
                        siegeDto.BattleGuid = battle.SimulationEntityGUID;
                    else siegeDto.NativeBattleIndex = null;
                }
            }
            if (settlement.Siege.BesiegingArmies != null)
            {
                for (int a = 0; a < settlement.Siege.BesiegingArmies.Length; a++)
                {
                    var army = settlement.Siege.BesiegingArmies[a];
                    if (army != null && SandboxAccess.IsArmyLiveInSandbox(army.SimulationEntityGUID)) siegeDto.BesiegingArmyGuids.Add(army.SimulationEntityGUID);
                }
            }
            if (settlement.Siege.DefendingArmies != null)
            {
                for (int a = 0; a < settlement.Siege.DefendingArmies.Length; a++)
                {
                    var army = settlement.Siege.DefendingArmies[a];
                    if (army != null && SandboxAccess.IsArmyLiveInSandbox(army.SimulationEntityGUID)) siegeDto.DefendingArmyGuids.Add(army.SimulationEntityGUID);
                }
            }
            return siegeDto;
        }

        private static SettlementCompleteState FindOwnSettlementDto(EmpireCompleteHumanView view, ulong settlementGuid)
        {
            if (view?.Settlements == null) return null;
            for (int i = 0; i < view.Settlements.Count; i++)
            {
                var settlement = view.Settlements[i];
                if (settlement != null && settlement.SettlementGuid == settlementGuid) return settlement;
            }
            return null;
        }

        private static SiegeSummaryDto CloneSiegeDto(SiegeSummaryDto source)
        {
            if (source == null) return null;
            return new SiegeSummaryDto
            {
                MainBesiegerEmpireIndex = source.MainBesiegerEmpireIndex,
                NativeBattleIndex = source.NativeBattleIndex,
                ViewerBattleSlot = source.ViewerBattleSlot,
                MilitiaUnitsCount = source.MilitiaUnitsCount,
                SiegeEnginesCount = source.SiegeEnginesCount,
                NextSiegeEngineName = source.NextSiegeEngineName,
                NextSiegeEngineCost = source.NextSiegeEngineCost,
                SpawnedSiegeEngineCount = source.SpawnedSiegeEngineCount,
                BesiegingArmyGuids = new List<ulong>(source.BesiegingArmyGuids),
                DefendingArmyGuids = new List<ulong>(source.DefendingArmyGuids),
                SiegeGuid = source.SiegeGuid,
                BattleGuid = source.BattleGuid,
                SettlementGuid = source.SettlementGuid,
                SettlementName = source.SettlementName,
                SiegeState = source.SiegeState,
                TileIndex = source.TileIndex,
                Column = source.Column,
                Row = source.Row,
                BesiegerEmpireIndex = source.BesiegerEmpireIndex,
                DefenderEmpireIndex = source.DefenderEmpireIndex,
                OriginalOwnerEmpireIndex = source.OriginalOwnerEmpireIndex,
                ViewerRole = source.ViewerRole,
                SettlementFortification = source.SettlementFortification,
                SettlementFortificationExact = source.SettlementFortificationExact,
                SiegeWorksStock = source.SiegeWorksStock,
                SiegeWorksNet = source.SiegeWorksNet,
                SiegeWorksMax = source.SiegeWorksMax,
                CanLaunchSortie = source.CanLaunchSortie,
                CanLaunchAssault = source.CanLaunchAssault,
                WaitingForBesiegerFirstAction = source.WaitingForBesiegerFirstAction,
                SiegeEngineFailureFlags = source.SiegeEngineFailureFlags,
                MilitiaDefinitionName = source.MilitiaDefinitionName,
                MilitiaLocalizedName = source.MilitiaLocalizedName,
                CurrentMilitiaCount = source.CurrentMilitiaCount,
                MilitiaFatigueStock = source.MilitiaFatigueStock,
                MilitiaFatigueNet = source.MilitiaFatigueNet,
                MilitiaFatigueMax = source.MilitiaFatigueMax,
                MilitiaFatigueMaxSpeedScaled = source.MilitiaFatigueMaxSpeedScaled,
                MilitiaMaximumSize = source.MilitiaMaximumSize,
                IsCityBreached = source.IsCityBreached,
                SiegeAssaultReason = source.SiegeAssaultReason,
                TurnsUntilMilitiaLoss = source.TurnsUntilMilitiaLoss,
                SiegeDataSource = source.SiegeDataSource,
                SiegeDataStale = source.SiegeDataStale,
                BesiegersCombatStrength = source.BesiegersCombatStrength,
                BesiegersCombatStrengthExact = source.BesiegersCombatStrengthExact,
                DefendersCombatStrength = source.DefendersCombatStrength,
                DefendersCombatStrengthExact = source.DefendersCombatStrengthExact,
                FortificationImprovementDefinitionName = source.FortificationImprovementDefinitionName,
                FortificationLocalizedName = source.FortificationLocalizedName,
                IsVisibleToViewer = source.IsVisibleToViewer,
                BesiegerArmyGuid = source.BesiegerArmyGuid
            };
        }

        private static int FindBattleIndexForGuid(AIBattleSnapshot battleSnap, int battleCount, ulong battleGuid)
        {
            if (battleSnap?.Battles == null || battleGuid == 0UL) return -1;
            for (int i = 0; i < battleCount; i++)
            {
                if ((ulong)battleSnap.Battles[i].SimulationEntityGUID == battleGuid) return i;
            }
            return -1;
        }

        private static bool IsArmyInvisibleToViewer(
            AIGameSnapshot gameSnap,
            ulong armyGuid,
            int viewerEmpireIndex)
        {
            if (gameSnap?.Empires == null || armyGuid == 0UL) return true;
            try
            {
                for (int e = 0; e < gameSnap.Empires.Length; e++)
                {
                    var empire = gameSnap.Empires[e];
                    if (empire?.Armies == null) continue;
                    for (int a = 0; a < empire.Armies.Length; a++)
                    {
                        var army = empire.Armies[a];
                        if (army == null || army.SimulationEntityGUID != armyGuid) continue;
                        if (army.EmpireIndex == viewerEmpireIndex) return false;
                        return IsArmyInvisibleToViewer(army, viewerEmpireIndex);
                    }
                }
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return true;
            }
            return true;
        }
    }
}
