using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        private static readonly Type StealSandboxType =
            AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly Type ArmyOvertimeControllerType =
            AccessTools.TypeByName("Amplitude.Mercury.Simulation.ArmyOvertimeActionController");
        private static readonly FieldInfo FiSandboxOvertimeController =
            StealSandboxType == null ? null : AccessTools.Field(StealSandboxType, "ArmyOvertimeActionController");
        private static readonly FieldInfo FiArmyStealAllocator =
            ArmyOvertimeControllerType == null ? null : AccessTools.Field(ArmyOvertimeControllerType, "ArmyStealTerritoryActionAllocator");
        private static readonly FieldInfo FiStealSandboxInstance =
            AccessTools.Field(typeof(SandboxManager), "Sandbox");
        private static readonly PropertyInfo PiStealSandboxTurn =
            StealSandboxType == null ? null : AccessTools.Property(StealSandboxType, "Turn");

        private static int? TryReadActiveStealCurrentTurn()
        {
            try
            {
                object sb = FiStealSandboxInstance?.GetValue(null);
                if (sb != null && PiStealSandboxTurn?.GetValue(sb, null) is int turn && turn >= 0)
                    return turn;
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                // Fall back to snapshot turn.
            }
            var gameSnap = AISnapshots.Game;
            return gameSnap != null && gameSnap.Turn >= 0 ? (int?)gameSnap.Turn : null;
        }

        // Prefer L1 Sandbox turn as primary for ObservedTurn; fall back to UI turn only
        // when L1 returns null (or require UI turn too when the fallback UI snapshot supplied entries).
        private static int? TryResolveStealObservedTurn(int expectedTurn, bool requireUiTurn)
        {
            var gameSnap = AISnapshots.Game;
            if (gameSnap == null || gameSnap.Turn != expectedTurn) return null;
            int? l1Turn = TryReadActiveStealCurrentTurn();
            int? uiTurn = UISnapshots.GameSnapshot?.PresentationData?.CurrentTurn;
            if (requireUiTurn && uiTurn != expectedTurn) return null;
            int? observed = l1Turn ?? uiTurn;
            return observed == expectedTurn ? observed : null;
        }

        private static bool TryCollectActiveTerritorySteals(
            List<ArmyStealTerritoryActionInfo> buffer, bool allowSnapshot, out bool fromUiSnapshot)
        {
            fromUiSnapshot = false;
            buffer.Clear();
            // Prefer L1 Sandbox.ArmyOvertimeActionController.ArmyStealTerritoryActionAllocator (always live,
            // seat-independent, zero LocalEmpire dependency, works in ZeroRender and non-E0 seats).
            try
            {
                object ctrl = FiSandboxOvertimeController?.GetValue(null);
                if (ctrl != null && FiArmyStealAllocator?.GetValue(ctrl) is PoolAllocator<ArmyStealTerritoryActionInfo> pool)
                {
                    int frameBefore = pool.Frame;
                    int cap = pool.Capacity;
                    for (int i = 0; i < cap; i++)
                    {
                        var info = pool[i];
                        if (info.PoolAllocationIndex < 0 || info.PoolAllocationIndex != i) continue;
                        if (!info.ArmyGuid.IsValid || info.TerritoryIndex < 0 || info.TileIndex < 0) continue;
                        buffer.Add(info);
                    }
                    if (frameBefore>=0 && pool.Frame == frameBefore)
                        return true;
                    buffer.Clear();
                }
            }
            catch (Exception)
            {
                buffer.Clear();
            }

            if (!allowSnapshot)return false;
            // Fallback: ExpansionistStealTerritorySnapshot is a direct seat-independent copy of the same pool.
            try
            {
                var snapData = UISnapshots.ExpansionistStealTerritorySnapshot?.PresentationData;
                if (snapData != null && snapData.ArmyStealTerritoryActionsInfos.Data != null)
                {
                    var arr = snapData.ArmyStealTerritoryActionsInfos;
                    int count = System.Math.Min(arr.Length, arr.Data.Length);
                    for (int i = 0; i < count; i++)
                    {
                        var info = arr.Data[i];
                        if (info.PoolAllocationIndex < 0 || !info.ArmyGuid.IsValid) continue;
                        if (info.TerritoryIndex < 0 || info.TileIndex < 0) continue;
                        buffer.Add(info);
                    }
                    fromUiSnapshot = true;
                    return true;
                }
            }
            catch (Exception)
            {
                buffer.Clear();
            }

            return false;
        }

        // The AI fields named TurnsEstimatedAtStart and RemainingTurns contain
        // TurnAtStart and NumberOfTurnsToStealTerritory for this operation only.
        // Use them solely to identify the corresponding live operation. Never emit
        // a foreign target ID, pool index or the duration as a remaining countdown.
        private static void ReadOwnStealProgress(ArmyCompleteState army,int viewer,int turn,int aiStart,int aiTotal)
        {
            if (viewer<0 || army==null || army.OwnerEmpireIndex!=viewer || army.ArmyGuid==0 ||
                army.OwnCondition?.OwnRosterVerified!=true || army.State!=nameof(ArmyState.StealingTerritory) ||
                army.TileIndex<0 || army.TerritoryIndex<0 || !PublicTimer(turn).HasValue ||
                !PublicTimer(aiStart).HasValue || aiStart>turn || !PublicTimer(aiTotal).HasValue)return;
            try
            {
                var game=AISnapshots.Game;
                if (game==null || game.Turn!=turn || !game.IsPositionExploredFor(army.TileIndex,viewer) ||
                    !game.IsPositionVisibleFor(army.TileIndex,viewer))return;
                var entries=new List<ArmyStealTerritoryActionInfo>();
                if (!TryCollectActiveTerritorySteals(entries,allowSnapshot:false,out _))return;
                OwnAnnexationProgressDto row=null;
                foreach(var entry in entries)
                {
                    if ((ulong)entry.ArmyGuid!=army.ArmyGuid)continue;
                    if (row!=null || entry.TileIndex!=army.TileIndex || entry.TerritoryIndex!=army.TerritoryIndex ||
                        !entry.DistrictGuid.IsValid || entry.TurnAtStart!=aiStart ||
                        entry.NumberOfTurnsToStealTerritory!=aiTotal)return;
                    row=new OwnAnnexationProgressDto
                    {
                        TurnAtStart=entry.TurnAtStart,TotalTurns=entry.NumberOfTurnsToStealTerritory
                    };
                }
                if (row==null || !SandboxAccess.SameAnnexArmy(viewer,army.ArmyGuid,army.TileIndex,army.State) ||
                    TryResolveStealObservedTurn(turn,requireUiTurn:false)!=turn)return;
                row.ObservedTurn=turn;
                army.OwnCondition.Annexation=row;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); /* The optional timer is unavailable. */ }
        }

        // IL-verified active Expansionist annexation state for a viewer's own settlement.
        // AISettlement.TurnsToBeStolen is the static hypothetical Settlement.TurnToSteal duration
        // (City=5, Camp=3) and NEVER indicates an active steal. Active steals live in
        // ArmyOvertimeActionController.ArmyStealTerritoryActionAllocator (and CityFlags.DistrictCenterBeingStolen
        // when the settlement's main center itself is targeted).
        private static void PopulateActiveTerritoryStealFacts(
            SettlementCompleteState dto,
            AIEmpire me,
            EmpireCompleteHumanView view,
            Amplitude.Mercury.Interop.AI.WorldSnapshot worldSnap,
            CityFlags typedCityFlags)
        {
            if (dto == null || me == null) return;

            bool centerFlag = (typedCityFlags & CityFlags.DistrictCenterBeingStolen) != 0;
            var activeEntries = new List<ArmyStealTerritoryActionInfo>(4);
            bool poolObserved = TryCollectActiveTerritorySteals(activeEntries, allowSnapshot: true, out bool fromUiSnapshot);

            var territorySet = new HashSet<int>();
            if (dto.MainTerritoryIndex >= 0) territorySet.Add(dto.MainTerritoryIndex);
            if (dto.AttachedTerritoryIndices != null)
            {
                for (int i = 0; i < dto.AttachedTerritoryIndices.Count; i++)
                {
                    if (dto.AttachedTerritoryIndices[i] >= 0)
                        territorySet.Add(dto.AttachedTerritoryIndices[i]);
                }
            }

            int? currentTurn = TryResolveStealObservedTurn(view.Meta.Turn, requireUiTurn: fromUiSnapshot);
            var gameSnap = AISnapshots.Game;
            var tiles = worldSnap?.Tiles;

            for (int i = 0; i < activeEntries.Count; i++)
            {
                var entry = activeEntries[i];
                ulong distGuid = entry.DistrictGuid;
                if(!territorySet.Contains(entry.TerritoryIndex))continue;
                // AllocateStealTerritoryInfo binds the district and territory at the
                // army's exact tile. A single matching ID cannot authorize a stale row.
                if(!VisibleSettlementTargets.OwnStealTarget(dto,entry.TerritoryIndex,entry.TileIndex,distGuid) ||
                    !IsVisibleCityPlacement(gameSnap,worldSnap,me.EmpireIndex,dto.SettlementGuid,entry.TileIndex,out int actual) ||
                    actual!=entry.TerritoryIndex)
                {
                    poolObserved=false;
                    continue;
                }
                int? totalTurns=PublicTimer(entry.NumberOfTurnsToStealTerritory);
                int? turnAtStart=entry.TurnAtStart<=view.Meta.Turn ? PublicTimer(entry.TurnAtStart) : null;

                // Gate stealer army GUID and empire index strictly by live visibility, stealth detection, and known contact.
                ulong? visibleArmyGuid = null;
                int? knownStealerEmpire = null;
                ulong rawArmyGuid = entry.ArmyGuid;
                if (tiles != null && entry.TileIndex >= 0 && entry.TileIndex < tiles.Length &&
                    gameSnap != null && gameSnap.IsPositionVisibleFor(entry.TileIndex, me.EmpireIndex))
                {
                    var tileArmy = tiles[entry.TileIndex].Army;
                    if (tileArmy != null && tileArmy.TileIndex==entry.TileIndex &&
                        tileArmy.SimulationEntityGUID == rawArmyGuid && tileArmy.EmpireIndex!=me.EmpireIndex &&
                        !IsArmyInvisibleToViewer(tileArmy, me.EmpireIndex))
                    {
                        int known=DiplomaticViewerRules.KnownMajorOrUnknown(view.Meta,tileArmy.EmpireIndex);
                        if(known>=0)
                        {
                            knownStealerEmpire=known;
                            visibleArmyGuid=tileArmy.SimulationEntityGUID;
                        }
                    }
                }

                dto.ActiveTerritorySteals.Add(new ActiveTerritoryStealDto
                {
                    TerritoryIndex = entry.TerritoryIndex,
                    TileIndex = entry.TileIndex,
                    DistrictGuid = distGuid,
                    StealingArmyGuid = visibleArmyGuid,
                    StealerEmpireIndex = knownStealerEmpire,
                    TurnAtStart = turnAtStart,
                    TotalTurns = totalTurns,
                    ObservedTurn = currentTurn
                });
            }

            if (dto.ActiveTerritorySteals.Count > 0)
            {
                dto.IsActivelyBeingStolen = true;
            }
            else if (centerFlag)
            {
                dto.IsActivelyBeingStolen = true;
            }
            else if (poolObserved)
            {
                dto.IsActivelyBeingStolen = false;
            }
            else
            {
                dto.IsActivelyBeingStolen = null;
            }
        }
    }
}
