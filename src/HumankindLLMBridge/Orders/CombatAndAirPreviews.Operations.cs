using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using Math = System.Math;
using Amplitude;
using Amplitude.Framework.Simulation;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;
using AIWorldSnapshot = Amplitude.Mercury.Interop.AI.WorldSnapshot;
using InteropBattleGroupRoleType = Amplitude.Mercury.Interop.BattleGroupRoleType;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {

        private static NativeCombatQueryResponse InspectInfiltrationCandidatesPreview(
            int viewer, NativeCombatQueryRequest q, EmpireCompleteHumanView before)
        {
            if (!q.ArmyGuid.HasValue || q.ArmyGuid.Value == 0UL ||
                !q.TerritoryIndex.HasValue || q.TerritoryIndex.Value < 0)
                return CombatPreviewFail(q, "InvalidRequest");

            ulong armyGuid = q.ArmyGuid.Value;
            int territoryIndex = q.TerritoryIndex.Value;

            var armyBefore = FieldIdentity.Army(before, armyGuid);
            if (armyBefore == null || !CombatPreviewChecks.ExploredTerritory(before, territoryIndex))
                return CombatPreviewFail(q, "OutOfScope");

            var req = new RequestInfiltrationActionsCandidates
            {
                ArmyGuid = new SimulationEntityGUID(armyGuid),
                TargetTerritoryIndex = territoryIndex
            };

            bool Current() => CityRead.Locked(() =>
            {
                if (!CombatPreviewMatchCurrent(q)) return false;
                var world = AISnapshots.World;
                if (world?.Territories == null || territoryIndex >= world.Territories.Length)
                    return false;
                return CompleteHumanStateExtractor.TryOwnCollection(viewer, armyGuid, armyBefore.TileIndex, false, out _);
            });

            if (!CombatPreviewReadWithRetry(req, q.Turn, q.LoadId, Current, out string status))
                return CombatPreviewFail(q, status);

            if ((ulong)req.ArmyGuid != armyGuid || req.TargetTerritoryIndex != territoryIndex)
                return CombatPreviewFail(q, "Stale");

            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: true, fresh: true);
            if (after == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return CombatPreviewFail(q, "Stale");

            List<InfiltrationActionCandidatesDto> actions = null;
            bool extracted = PreviewLockRetry.TryMainThreadLocked(() =>
            {
                actions = null;
                if (!Current()) return false;
                var game = AISnapshots.Game;
                var world = AISnapshots.World;
                if (game == null || world?.Tiles == null) return false;
                int worldSize = world.Tiles.Length;
                int maxActions = (int)InfiltrationType.Count;
                var result = new List<InfiltrationActionCandidatesDto>(maxActions);

                for (int actionIdx = 1; actionIdx < maxActions; actionIdx++)
                {
                    var infType = (InfiltrationType)actionIdx;
                    // Native AgentAncillary.GetArmyDecoyFailureFlags inspects the tile and all 6
                    // neighbors without FoW/stealth checks; withhold ArmyDecoy candidates completely.
                    if (infType == InfiltrationType.ArmyDecoy)
                        continue;
                    var tiles = new List<InfiltrationCandidateTileDto>();
                    if (req.CandidatesPerAction != null &&
                        req.CandidatesCountPerAction != null &&
                        actionIdx < req.CandidatesPerAction.Length &&
                        actionIdx < req.CandidatesCountPerAction.Length)
                    {
                        int[] rawTiles = req.CandidatesPerAction[actionIdx];
                        int rawCount = req.CandidatesCountPerAction[actionIdx];
                        int limit = rawTiles == null ? 0 : Math.Min(Math.Max(0, rawCount), rawTiles.Length);
                        var seen = new HashSet<int>();
                        for (int j = 0; j < limit; j++)
                        {
                            int tile = rawTiles[j];
                            if (tile < 0 || tile >= worldSize || !seen.Add(tile)) continue;
                            // Strict FoW gate: engine passes ignoreVisibility=true for InfiltrationType 1..4
                            // (WatchCity..DisruptDistrict); enforce explored + live visibility for all types.
                            if (!game.IsPositionExploredFor(tile, viewer) ||
                                !game.IsPositionVisibleFor(tile, viewer) ||
                                !CombatPreviewChecks.VisibleTile(before, tile) ||
                                !CombatPreviewChecks.VisibleTile(after, tile))
                                continue;
                            if (infType == InfiltrationType.TrackArmy || infType == InfiltrationType.DisorganizeArmy)
                            {
                                var tileArmy = world.Tiles[tile].Army;
                                var visibleBefore = FieldIdentity.VisibleForeignArmy(before, tile);
                                var visibleAfter = FieldIdentity.VisibleForeignArmy(after, tile);
                                if (tileArmy == null || tileArmy.EmpireIndex == viewer ||
                                    CompleteHumanStateExtractor.IsArmyInvisibleToViewer(tileArmy, viewer) ||
                                    visibleBefore == null || visibleAfter == null ||
                                    visibleBefore.ArmyGuid != (ulong)tileArmy.SimulationEntityGUID ||
                                    visibleAfter.ArmyGuid != (ulong)tileArmy.SimulationEntityGUID)
                                    continue;
                            }
                            CombatPreviewTryTileCoords(world, tile, out int? col, out int? row);
                            tiles.Add(new InfiltrationCandidateTileDto
                            {
                                TileIndex = tile,
                                Column = col,
                                Row = row
                            });
                        }
                    }

                    result.Add(new InfiltrationActionCandidatesDto
                    {
                        ActionType = infType.ToString(),
                        CandidateTiles = tiles
                    });
                }

                actions = result;
                return true;
            }, out bool extBusy, out bool extDispatchBusy, q.LoadId);
            if (!extracted || actions == null)
                return CombatPreviewFail(q, (extBusy || extDispatchBusy) ? "DispatchUnavailable" : "Stale");

            var resp = new NativeCombatQueryResponse
            {
                Selection = q,
                SandboxFrame = after.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = status,
                InfiltrationCandidates = new InfiltrationCandidatesPreviewDto
                {
                    ArmyGuid = armyGuid,
                    TargetTerritoryIndex = territoryIndex,
                    Actions = actions
                }
            };
            return CombatPreviewFinalize(before, after, q, resp);
        }

        private static NativeCombatQueryResponse InspectInfiltrationEffectsPreview(
            int viewer, NativeCombatQueryRequest q, EmpireCompleteHumanView before)
        {
            bool activeByIndex = q.InfiltrationInfoIndex.HasValue;
            bool activeByArmy = !activeByIndex && q.ArmyGuid.HasValue && !q.TileIndex.HasValue && string.IsNullOrEmpty(q.InfiltrationType);
            if (activeByIndex || activeByArmy)
            {
                // Mode A: Active infiltration owned by this viewer (addressed by ArmyGuid or legacy index).
                if (activeByIndex && (q.InfiltrationInfoIndex.Value < 0 || q.ArmyGuid.HasValue || q.TileIndex.HasValue || !string.IsNullOrEmpty(q.InfiltrationType)))
                    return CombatPreviewFail(q, "InvalidRequest");
                if (activeByArmy && (q.ArmyGuid.Value == 0UL || q.UnitGuid.HasValue))
                    return CombatPreviewFail(q, "InvalidRequest");
                if (activeByArmy && !CombatPreviewChecks.HasActiveInfiltrationForArmy(before, q.ArmyGuid.Value))
                    return CombatPreviewFail(q, "OutOfScope");

                int resolvedInfoIndex = -1;
                ulong resolvedArmyGuid = 0UL;
                ulong resolvedUnitGuid = 0UL;
                int resolvedTileIndex = -1;
                InfiltrationType resolvedType = InfiltrationType.None;
                bool matchedActive = PreviewLockRetry.TryMainThreadLocked(() =>
                {
                    resolvedInfoIndex = -1; resolvedArmyGuid = 0UL; resolvedUnitGuid = 0UL; resolvedTileIndex = -1; resolvedType = InfiltrationType.None;
                    if (!CombatPreviewMatchCurrent(q)) return false;
                    bool hasL1 = MilitaryL1Pools.TryGetInfiltrationInfoPool(out var l1Pool, out int l1Cap);
                    int frame0 = hasL1 ? l1Pool.Frame : -1;
                    var uiData = hasL1 ? null : UISnapshots.GameSnapshot?.PresentationData;
                    if (!hasL1 && (uiData == null || uiData.InfiltrationInfo.Data == null)) return false;
                    int len = hasL1 ? l1Cap : Math.Min(uiData.InfiltrationInfo.Length, uiData.InfiltrationInfo.Data.Length);
                    if (activeByIndex)
                    {
                        int infoIndex = q.InfiltrationInfoIndex.Value;
                        if (infoIndex >= len) return false;
                        var info = hasL1 ? l1Pool[infoIndex] : uiData.InfiltrationInfo[infoIndex];
                        if (info.PoolAllocationIndex != infoIndex ||
                            info.ArmyEmpireIndex != viewer ||
                            (ulong)info.ArmyGUID == 0UL ||
                            info.InfiltrationType == InfiltrationType.None ||
                            info.TileIndex < 0 ||
                            (info.InfiltrationFinished && info.InfiltratedEffectTurnsRemaining <= 0))
                            return false;
                        if (hasL1 && l1Pool.Frame != frame0) return false;
                        if (!CombatPreviewChecks.HasActiveInfiltration(before, (ulong)info.ArmyGUID, info.TileIndex, info.InfiltrationType.ToString()))
                            return false;
                        resolvedInfoIndex = infoIndex;
                        resolvedArmyGuid = (ulong)info.ArmyGUID;
                        resolvedUnitGuid = (ulong)info.UnitGUID;
                        resolvedTileIndex = info.TileIndex;
                        resolvedType = info.InfiltrationType;
                        return true;
                    }

                    ulong targetArmy = q.ArmyGuid.Value;
                    int matches = 0;
                    for (int i = 0; i < len; i++)
                    {
                        var info = hasL1 ? l1Pool[i] : uiData.InfiltrationInfo[i];
                        if (info.PoolAllocationIndex != i ||
                            info.ArmyEmpireIndex != viewer ||
                            (ulong)info.ArmyGUID != targetArmy ||
                            info.InfiltrationType == InfiltrationType.None ||
                            info.TileIndex < 0 ||
                            (info.InfiltrationFinished && info.InfiltratedEffectTurnsRemaining <= 0))
                            continue;
                        matches++;
                        resolvedInfoIndex = i;
                        resolvedArmyGuid = targetArmy;
                        resolvedUnitGuid = (ulong)info.UnitGUID;
                        resolvedTileIndex = info.TileIndex;
                        resolvedType = info.InfiltrationType;
                    }
                    if (matches != 1 || (hasL1 && l1Pool.Frame != frame0)) return false;
                    return CombatPreviewChecks.HasActiveInfiltration(before, resolvedArmyGuid, resolvedTileIndex, resolvedType.ToString());
                }, out bool actBusy, out bool actDispatchBusy, q.LoadId);
                if (!matchedActive || resolvedInfoIndex < 0)
                    return CombatPreviewFail(q, (actBusy || actDispatchBusy) ? "DispatchUnavailable" : "OutOfScope");

                var reqA = new RequestInfiltrationEffects();
                reqA.Clear();
                reqA.InfiltrationInfoIndex = resolvedInfoIndex;

                bool CurrentModeA() => CityRead.Locked(() =>
                {
                    if (!CombatPreviewMatchCurrent(q)) return false;
                    bool hasL1 = MilitaryL1Pools.TryGetInfiltrationInfoPool(out var l1Pool, out int l1Cap);
                    int frame0 = hasL1 ? l1Pool.Frame : -1;
                    var uiData = hasL1 ? null : UISnapshots.GameSnapshot?.PresentationData;
                    if (!hasL1 && (uiData == null || uiData.InfiltrationInfo.Data == null)) return false;
                    int len = hasL1 ? l1Cap : Math.Min(uiData.InfiltrationInfo.Length, uiData.InfiltrationInfo.Data.Length);
                    if (resolvedInfoIndex >= len) return false;
                    var info = hasL1 ? l1Pool[resolvedInfoIndex] : uiData.InfiltrationInfo[resolvedInfoIndex];
                    if (info.PoolAllocationIndex != resolvedInfoIndex ||
                        info.ArmyEmpireIndex != viewer ||
                        (ulong)info.ArmyGUID != resolvedArmyGuid ||
                        info.TileIndex != resolvedTileIndex ||
                        info.InfiltrationType != resolvedType)
                        return false;
                    if (!activeByArmy) return !hasL1 || l1Pool.Frame == frame0;
                    int matches = 0;
                    for (int i = 0; i < len; i++)
                    {
                        var row = hasL1 ? l1Pool[i] : uiData.InfiltrationInfo[i];
                        if (row.PoolAllocationIndex == i && row.ArmyEmpireIndex == viewer &&
                            (ulong)row.ArmyGUID == resolvedArmyGuid && row.InfiltrationType != InfiltrationType.None &&
                            row.TileIndex >= 0 && (!row.InfiltrationFinished || row.InfiltratedEffectTurnsRemaining > 0))
                            matches++;
                    }
                    return matches == 1 && (!hasL1 || l1Pool.Frame == frame0);
                });

                if (!CombatPreviewReadWithRetry(reqA, q.Turn, q.LoadId, CurrentModeA, out string statusA))
                    return CombatPreviewFail(q, statusA);

                if (reqA.InfiltrationInfoIndex != resolvedInfoIndex)
                    return CombatPreviewFail(q, "Stale");

                var afterA = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: false, fresh: true);
                if (afterA == null || afterA.Meta.SandboxFrame < before.Meta.SandboxFrame)
                    return CombatPreviewFail(q, "Stale");

                ulong? safeUnitGuidA = resolvedUnitGuid != 0UL && CombatPreviewChecks.OwnsUnit(afterA, resolvedUnitGuid)
                    ? (ulong?)resolvedUnitGuid
                    : null;

                var respA = new NativeCombatQueryResponse
                {
                    Selection = q,
                    SandboxFrame = afterA.Meta.SandboxFrame,
                    Succeeded = true,
                    RequestStatus = statusA,
                    InfiltrationEffects = new InfiltrationEffectsPreviewDto
                    {
                        InfiltrationInfoIndex = activeByIndex ? (int?)resolvedInfoIndex : null,
                        InfiltrationType = resolvedType.ToString(),
                        ArmyGuid = resolvedArmyGuid,
                        UnitGuid = safeUnitGuidA,
                        TileIndex = resolvedTileIndex,
                        Effects = reqA.Effects
                    }
                };
                return CombatPreviewFinalize(before, afterA, q, respA);
            }

            // Mode B: Hypothetical infiltration preview for own army (+ optional own unit) on visible tile.
            if (!q.ArmyGuid.HasValue || q.ArmyGuid.Value == 0UL ||
                !q.TileIndex.HasValue || q.TileIndex.Value < 0 ||
                string.IsNullOrEmpty(q.InfiltrationType) ||
                (q.UnitGuid.HasValue && q.UnitGuid.Value == 0UL))
                return CombatPreviewFail(q, "InvalidRequest");

            if (!Enum.TryParse(q.InfiltrationType, false, out InfiltrationType infType) ||
                !Enum.IsDefined(typeof(InfiltrationType), infType) ||
                infType == InfiltrationType.None ||
                infType == InfiltrationType.ArmyDecoy ||
                infType == InfiltrationType.Count)
                return CombatPreviewFail(q, "InvalidRequest");

            ulong armyGuid = q.ArmyGuid.Value;
            ulong? optionalUnitGuid = q.UnitGuid;
            int tileIndex = q.TileIndex.Value;

            var armyBefore = FieldIdentity.Army(before, armyGuid);
            if (armyBefore == null ||
                (optionalUnitGuid.HasValue && !CombatPreviewChecks.OwnsUnitInArmy(before, armyGuid, optionalUnitGuid.Value)) ||
                !CombatPreviewChecks.VisibleTile(before, tileIndex))
                return CombatPreviewFail(q, "OutOfScope");

            // Fail closed identically ("OutOfScope") on both empty and stealthed-army tiles BEFORE
            // touching CurrentModeB() or the native request, closing the "Stale" stealth oracle.
            bool requiresForeignArmy = infType == InfiltrationType.TrackArmy || infType == InfiltrationType.DisorganizeArmy;
            var foreignBefore = requiresForeignArmy ? FieldIdentity.VisibleForeignArmy(before, tileIndex) : null;
            if (requiresForeignArmy && foreignBefore == null)
                return CombatPreviewFail(q, "OutOfScope");

            // Critical: call Clear() so InfiltrationInfoIndex == -1 (default ctor leaves it 0,
            // which would misroute SimulationEvaluator.Evaluate to Mode A slot 0!).
            var reqB = new RequestInfiltrationEffects();
            reqB.Clear();
            reqB.InfiltrationType = infType;
            reqB.ArmyGUID = new SimulationEntityGUID(armyGuid);
            reqB.UnitGUID = optionalUnitGuid.HasValue ? new SimulationEntityGUID(optionalUnitGuid.Value) : SimulationEntityGUID.Zero;
            reqB.TileIndex = tileIndex;

            if (!reqB.IsInputValid)
                return CombatPreviewFail(q, "InvalidRequest");

            bool CurrentModeB() => CityRead.Locked(() =>
            {
                if (!CombatPreviewMatchCurrent(q)) return false;
                var game = AISnapshots.Game;
                var world = AISnapshots.World;
                if (game == null || world?.Tiles == null || tileIndex >= world.Tiles.Length)
                    return false;
                if (!game.IsPositionExploredFor(tileIndex, viewer) || !game.IsPositionVisibleFor(tileIndex, viewer))
                    return false;
                if (!CompleteHumanStateExtractor.TryOwnCollection(viewer, armyGuid, armyBefore.TileIndex, false, out var roster))
                    return false;
                if (optionalUnitGuid.HasValue && (roster == null || !roster.ContainsKey(optionalUnitGuid.Value)))
                    return false;
                if (requiresForeignArmy)
                {
                    var tileArmy = world.Tiles[tileIndex].Army;
                    if (tileArmy == null || tileArmy.EmpireIndex == viewer ||
                        (ulong)tileArmy.SimulationEntityGUID != foreignBefore.ArmyGuid ||
                        CompleteHumanStateExtractor.IsArmyInvisibleToViewer(tileArmy, viewer))
                        return false;
                }
                return true;
            });

            if (!CombatPreviewReadWithRetry(reqB, q.Turn, q.LoadId, CurrentModeB, out string statusB))
                return CombatPreviewFail(q, statusB);

            if (reqB.InfiltrationInfoIndex >= 0 ||
                reqB.InfiltrationType != infType ||
                (ulong)reqB.ArmyGUID != armyGuid ||
                (ulong)reqB.UnitGUID != (optionalUnitGuid.HasValue ? optionalUnitGuid.Value : 0UL) ||
                reqB.TileIndex != tileIndex)
                return CombatPreviewFail(q, "Stale");

            var afterB = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: true, fresh: true);
            if (afterB == null || afterB.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return CombatPreviewFail(q, "Stale");
            if (requiresForeignArmy)
            {
                var foreignAfter = FieldIdentity.VisibleForeignArmy(afterB, tileIndex);
                if (foreignAfter == null || foreignAfter.ArmyGuid != foreignBefore.ArmyGuid)
                    return CombatPreviewFail(q, "Stale");
            }

            var respB = new NativeCombatQueryResponse
            {
                Selection = q,
                SandboxFrame = afterB.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = statusB,
                InfiltrationEffects = new InfiltrationEffectsPreviewDto
                {
                    InfiltrationInfoIndex = null,
                    InfiltrationType = infType.ToString(),
                    ArmyGuid = armyGuid,
                    UnitGuid = optionalUnitGuid,
                    TileIndex = tileIndex,
                    Effects = reqB.Effects
                }
            };
            return CombatPreviewFinalize(before, afterB, q, respB);
        }

        private static NativeCombatQueryResponse InspectStealthRegenPreview(
            int viewer, NativeCombatQueryRequest q, EmpireCompleteHumanView before)
        {
            bool hasArmy = q.ArmyGuid.HasValue && q.ArmyGuid.Value != 0UL;
            bool hasSquadron = q.SquadronGuid.HasValue && q.SquadronGuid.Value != 0UL;
            if (hasArmy == hasSquadron)
                return CombatPreviewFail(q, "InvalidRequest");

            ulong collectionGuid;
            int expectedTile;
            bool isSquadron;
            if (hasArmy)
            {
                collectionGuid = q.ArmyGuid.Value;
                var armyBefore = FieldIdentity.Army(before, collectionGuid);
                if (armyBefore == null)
                    return CombatPreviewFail(q, "OutOfScope");
                expectedTile = armyBefore.TileIndex;
                isSquadron = false;
            }
            else
            {
                collectionGuid = q.SquadronGuid.Value;
                var sqBefore = FieldIdentity.Squadron(before, collectionGuid);
                if (sqBefore == null)
                    return CombatPreviewFail(q, "OutOfScope");
                expectedTile = sqBefore.TileIndex;
                isSquadron = true;
            }

            var req = new RequestStealthRegenNet
            {
                UnitCollectionGuid = new SimulationEntityGUID(collectionGuid)
            };
            if (req.UnitCollectionStealthRegenBreakdown == null)
                req.UnitCollectionStealthRegenBreakdown = new PropertyBreakdownOutput();

            bool Current() => CityRead.Locked(() =>
                CombatPreviewMatchCurrent(q) &&
                CompleteHumanStateExtractor.TryOwnCollection(viewer, collectionGuid, expectedTile, isSquadron, out _));

            if (!CombatPreviewReadWithRetry(req, q.Turn, q.LoadId, Current, out string status))
                return CombatPreviewFail(q, status);

            if ((ulong)req.UnitCollectionGuid != collectionGuid)
                return CombatPreviewFail(q, "Stale");

            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: false, fresh: true);
            if (after == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return CombatPreviewFail(q, "Stale");

            var lines = new List<StealthRegenLineDto>();
            var rawLines = req.UnitCollectionStealthRegenBreakdown?.Lines;
            if (rawLines != null)
            {
                for (int i = 0; i < rawLines.Count; i++)
                {
                    var part = rawLines[i];
                    lines.Add(new StealthRegenLineDto
                    {
                        Line = part.Line,
                        GainExact = NativeValue.Exact(part.Gain),
                        BaseValue = part.BaseValue.ToString()
                    });
                }
            }

            var resp = new NativeCombatQueryResponse
            {
                Selection = q,
                SandboxFrame = after.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = status,
                StealthRegen = new StealthRegenPreviewDto
                {
                    ArmyGuid = isSquadron ? 0UL : collectionGuid,
                    SquadronGuid = isSquadron ? (ulong?)collectionGuid : null,
                    Lines = lines
                }
            };
            return CombatPreviewFinalize(before, after, q, resp);
        }

        private static NativeCombatQueryResponse InspectTerritoryStealthPreview(
            int viewer, NativeCombatQueryRequest q, EmpireCompleteHumanView before)
        {
            if (!q.TerritoryIndex.HasValue || q.TerritoryIndex.Value < 0)
                return CombatPreviewFail(q, "InvalidRequest");
            int index=q.TerritoryIndex.Value;
            var area=CombatPreviewChecks.StealthPin(before,index);
            if(area==null || viewer!=before.Meta.EmpireIndex || !CombatPreviewChecks.CurrentStealthLayer(before))
                return CombatPreviewFail(q,"OutOfScope");

            // The native worker writes the entire major-empire buffer by index.
            StealthTerritoryDetectionDetailsRequest req=null;
            if(!PreviewLockRetry.TryMainThreadLocked(() =>
            {
                req=null;
                if(!CombatPreviewMatchCurrent(q) || !LiveStealthPin(before,area) ||
                    !TerritoryDetectionUi.Enabled(viewer))return false;
                req=new StealthTerritoryDetectionDetailsRequest{
                    DetectionPerMajorEmpireIndex=new FixedPoint[before.Meta.NumberOfMajorEmpires]};
                req.Clear();
                req.TerritoryIndex=index;
                req.MajorEmpireIndex=viewer;
                return true;
            },out bool mutexBusy,out bool dispatchBusy,q.LoadId) || req==null)
                return CombatPreviewFail(q,mutexBusy || dispatchBusy?"DispatchUnavailable":"OutOfScope");

            bool Current()=>CityRead.Locked(()=>CombatPreviewMatchCurrent(q) && LiveStealthPin(before,area) &&
                req.MajorEmpireIndex==viewer && req.TerritoryIndex==index &&
                req.DetectionPerMajorEmpireIndex?.Length==before.Meta.NumberOfMajorEmpires);
            if(!CombatPreviewReadWithRetry(req,q.Turn,q.LoadId,Current,out string status))
                return CombatPreviewFail(q,status);

            var after=SnapshotSyncHook.GetEmpireHumanView(viewer,includeHexes:true,fresh:true);
            var current=CombatPreviewChecks.StealthPin(after,index);
            if(current==null || !CombatPreviewChecks.MatchesView(after,q) ||
                after.Meta.SandboxFrame<before.Meta.SandboxFrame)return CombatPreviewFail(q,"Stale");
            TerritoryStealthPreviewDto data=null;
            if(!PreviewLockRetry.TryMainThreadLocked(()=>
            {
                data=null;
                if(!Current() || !LiveStealthPin(after,current) || !TerritoryDetectionUi.Enabled(viewer))return false;
                data=TerritoryDetectionUi.Read(before,after,req);
                return data!=null;
            },out _,out _,q.LoadId) || data==null)return CombatPreviewFail(q,"Stale");
            return CombatPreviewFinalize(before,after,q,new NativeCombatQueryResponse{
                Selection=q,SandboxFrame=after.Meta.SandboxFrame,Succeeded=true,RequestStatus=status,TerritoryStealth=data});
        }

        private static NativeCombatQueryResponse InspectCutForestPreview(
            int viewer, NativeCombatQueryRequest q, EmpireCompleteHumanView before)
        {
            if (!q.ArmyGuid.HasValue || q.ArmyGuid.Value == 0UL)
                return CombatPreviewFail(q, "InvalidRequest");
            ulong armyGuid = q.ArmyGuid.Value;

            var armyBefore = FieldIdentity.Army(before, armyGuid);
            if (armyBefore == null)
                return CombatPreviewFail(q, "OutOfScope");

            var req = new RequestAvailableCutForest
            {
                ArmyGuid = new SimulationEntityGUID(armyGuid)
            };

            bool Current() => CityRead.Locked(() =>
                CombatPreviewMatchCurrent(q) &&
                CompleteHumanStateExtractor.TryOwnCollection(viewer, armyGuid, armyBefore.TileIndex, false, out _));

            if (!CombatPreviewReadWithRetry(req, q.Turn, q.LoadId, Current, out string status))
                return CombatPreviewFail(q, status);

            if ((ulong)req.ArmyGuid != armyGuid)
                return CombatPreviewFail(q, "Stale");

            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: true, fresh: true);
            if (after == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return CombatPreviewFail(q, "Stale");

            string armyFailureFlags = CombatPreviewDescribeArmyFlags(req.FailureFlags);
            List<CutForestTargetPreviewDto> targets = null;
            bool extracted = PreviewLockRetry.TryMainThreadLocked(() =>
            {
                targets = null;
                if (!Current()) return false;
                var game = AISnapshots.Game;
                var world = AISnapshots.World;
                if (game == null || world?.Tiles == null) return false;
                int worldSize = world.Tiles.Length;

                var frame = req.AvailableCutForestInfo;
                int count = frame.Data == null ? 0 : Math.Min(Math.Max(0, frame.Length), frame.Data.Length);
                var list = new List<CutForestTargetPreviewDto>(count);
                for (int i = 0; i < count; i++)
                {
                    var item = frame.Data[i];
                    int tile = item.TileIndex;
                    if (tile < 0 || tile >= worldSize) continue;
                    // Strict FoW gate: only tiles explored and currently visible to this viewer.
                    if (!game.IsPositionExploredFor(tile, viewer) ||
                        !game.IsPositionVisibleFor(tile, viewer) ||
                        !CombatPreviewChecks.VisibleTile(before, tile) ||
                        !CombatPreviewChecks.VisibleTile(after, tile))
                        continue;

                    CombatPreviewTryTileCoords(world, tile, out int? col, out int? row);
                    string tileFlags = CombatPreviewDescribeArmyFlags(item.FailureFlags);
                    bool? canCut = tileFlags == null
                        ? (bool?)null
                        : (bool?)item.FailureFlags.Equals(ArmyActionFailureFlags.None);

                    // FillAvailableCutForest skips computing Duration/ProductionGain/SiegePointNet/
                    // PollutionGain/Recipients/DestinationTerrainType when FailureFlags != None.
                    // Keep those fields null rather than forwarding uncomputed default zeros.
                    var targetDto = new CutForestTargetPreviewDto
                    {
                        TileIndex = tile,
                        Column = col,
                        Row = row,
                        FailureFlags = tileFlags,
                        CanCut = canCut
                    };

                    if (canCut == true)
                    {
                        ulong rawSett = (ulong)item.RecipientSettlement;
                        ulong? safeSett = rawSett != 0UL && CombatPreviewChecks.OwnsSettlement(after, rawSett)
                            ? (ulong?)rawSett
                            : null;
                        ulong rawSiege = (ulong)item.RecipientSiege;
                        ulong? safeSiege = rawSiege != 0UL && CombatPreviewChecks.VisibleSiege(after, rawSiege)
                            ? (ulong?)rawSiege
                            : null;

                        targetDto.Duration = NativeValue.FiniteTurns(item.Duration);
                        targetDto.ProductionGainExact = NativeValue.Exact(item.ProductionGain);
                        targetDto.RecipientSettlementGuid = safeSett;
                        targetDto.SiegePointNetExact = NativeValue.Exact(item.SiegePointNet);
                        targetDto.RecipientSiegeGuid = safeSiege;
                        targetDto.PollutionGainExact = NativeValue.Exact(item.PollutionGain);
                        targetDto.DestinationTerrainType = CombatPreviewResolveTerrainName(world, item.DestinationTerrainType);
                    }

                    list.Add(targetDto);
                }

                targets = list;
                return true;
            }, out bool cutBusy, out bool cutDispatchBusy, q.LoadId);
            if (!extracted || targets == null)
                return CombatPreviewFail(q, (cutBusy || cutDispatchBusy) ? "DispatchUnavailable" : "Stale");

            var resp = new NativeCombatQueryResponse
            {
                Selection = q,
                SandboxFrame = after.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = status,
                CutForest = new CutForestPreviewDto
                {
                    ArmyGuid = armyGuid,
                    ArmyFailureFlags = armyFailureFlags,
                    Targets = targets
                }
            };
            return CombatPreviewFinalize(before, after, q, resp);
        }

        private static class InstantBattleL1
        {
            internal static readonly Type BattleType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Battle");
            internal static readonly Type BattleGroupType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BattleGroup");
            internal static readonly Type BattleContenderType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BattleContender");
            internal static readonly Type ParticipantType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Participant");
            internal static readonly Type BattleUnitType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BattleUnit");
            internal static readonly Type UnitType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Unit");
            internal static readonly Type UnitCollectionType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.UnitCollection");
            internal static readonly Type EmpireType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
            internal static readonly Type MajorEmpireType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
            internal static readonly Type StealthType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.StealthAncillary");
            internal static readonly FieldInfo FiAttackerGroup = BattleType != null ? AccessTools.Field(BattleType, "AttackerGroup") : null;
            internal static readonly FieldInfo FiDefenderGroup = BattleType != null ? AccessTools.Field(BattleType, "DefenderGroup") : null;
            internal static readonly FieldInfo FiBattleExploration = BattleType != null ? AccessTools.Field(BattleType, "ExplorationMap") : null;
            internal static readonly FieldInfo FiBattleVisibility = BattleType != null ? AccessTools.Field(BattleType, "VisibilityMap") : null;
            internal static readonly FieldInfo FiBattleDetection = BattleType != null ? AccessTools.Field(BattleType, "DetectionMap") : null;
            internal static readonly FieldInfo FiVisionCount = FiBattleVisibility?.FieldType != null ? AccessTools.Field(FiBattleVisibility.FieldType, "Count") : null;
            internal static readonly FieldInfo FiVisionTiles = FiBattleVisibility?.FieldType != null ? AccessTools.Field(FiBattleVisibility.FieldType, "TileIndexes") : null;
            internal static readonly FieldInfo FiVisionBits = FiBattleVisibility?.FieldType != null ? AccessTools.Field(FiBattleVisibility.FieldType, "EmpireBits") : null;
            internal static readonly FieldInfo FiGroupContenders = BattleGroupType != null ? AccessTools.Field(BattleGroupType, "Contenders") : null;
            internal static readonly FieldInfo FiContenderEmpire = BattleContenderType != null ? AccessTools.Field(BattleContenderType, "EmpireIndex") : null;
            internal static readonly FieldInfo FiContenderParticipants = BattleContenderType != null ? AccessTools.Field(BattleContenderType, "Participants") : null;
            internal static readonly PropertyInfo PiParticipantEntity = ParticipantType != null ? AccessTools.Property(ParticipantType, "SimulationEntity") : null;
            internal static readonly FieldInfo FiParticipantBattleUnits = ParticipantType != null ? AccessTools.Field(ParticipantType, "BattleUnits") : null;
            internal static readonly FieldInfo FiBattleUnitUnit = BattleUnitType != null ? AccessTools.Field(BattleUnitType, "Unit") : null;
            internal static readonly FieldInfo FiBattleUnitColl = BattleUnitType != null ? AccessTools.Field(BattleUnitType, "UnitCollection") : null;
            internal static readonly FieldInfo FiBattleUnitState = BattleUnitType != null ? AccessTools.Field(BattleUnitType, "State") : null;
            internal static readonly PropertyInfo PiBattleUnitEmpire = BattleUnitType != null ? AccessTools.Property(BattleUnitType, "EmpireIndex") : null;
            internal static readonly PropertyInfo PiBattleUnitPos = BattleUnitType != null ? AccessTools.Property(BattleUnitType, "WorldPosition") : null;
            internal static readonly FieldInfo FiUnitCollRef = UnitType != null ? AccessTools.Field(UnitType, "UnitCollection") : null;
            internal static readonly FieldInfo FiUnitStealthValue = UnitType != null ? AccessTools.Field(UnitType, "StealthValue") : null;
            internal static readonly FieldInfo FiUnitTagAsAbilities = UnitType != null ? AccessTools.Field(UnitType, "TagAsAbilities") : null;
            internal static readonly Type UnitTagAsAbilityType = AccessTools.TypeByName("Amplitude.Mercury.Data.Simulation.UnitTagAsAbility");
            internal static readonly MethodInfo MiBattleUnitHasUnitTag = BattleUnitType != null && UnitTagAsAbilityType != null
                ? AccessTools.Method(BattleUnitType, "HasUnitTag", new[] { UnitTagAsAbilityType }) : null;
            internal static readonly object UnitTagStealthValue = UnitTagAsAbilityType != null
                ? Enum.ToObject(UnitTagAsAbilityType, CombatPreviewChecks.UnitTagAsAbilityStealthIndex) : null;
            internal static readonly PropertyInfo PiRefUnitCollEntity = FiUnitCollRef?.FieldType?.GetProperty("Entity", BindingFlags.Public | BindingFlags.Instance);
            internal static readonly FieldInfo FiCollWorldPos = UnitCollectionType != null ? AccessTools.Field(UnitCollectionType, "WorldPosition") : null;
            internal static readonly FieldInfo FiCollEmpireRef = UnitCollectionType != null ? AccessTools.Field(UnitCollectionType, "Empire") : null;
            internal static readonly PropertyInfo PiRefEmpireEntity = FiCollEmpireRef?.FieldType?.GetProperty("Entity", BindingFlags.Public | BindingFlags.Instance);
            internal static readonly FieldInfo FiEmpireIndex = EmpireType != null ? AccessTools.Field(EmpireType, "Index") : null;
            internal static readonly FieldInfo FiSimplifiedUnit = AccessTools.Field(typeof(UnitSimplifiedData), "Unit");
            internal static readonly MethodInfo MiIsCollectionInvisible = StealthType != null && UnitCollectionType != null && MajorEmpireType != null
                ? AccessTools.Method(StealthType, "IsCollectionInvisible", new[] { UnitCollectionType, MajorEmpireType }) : null;
            internal static bool Ready =>
                FiAttackerGroup != null && FiDefenderGroup != null && FiGroupContenders != null &&
                FiContenderEmpire != null && FiContenderParticipants != null && UnitCollectionType != null &&
                FiUnitCollRef != null && PiRefUnitCollEntity != null && FiCollWorldPos != null &&
                FiCollEmpireRef != null && PiRefEmpireEntity != null && FiEmpireIndex != null &&
                FiSimplifiedUnit != null && MiIsCollectionInvisible != null &&
                FiUnitStealthValue != null && FiUnitTagAsAbilities != null &&
                MiBattleUnitHasUnitTag != null && UnitTagStealthValue != null &&
                PiParticipantEntity != null && FiParticipantBattleUnits != null &&
                FiBattleUnitUnit != null && FiBattleUnitColl != null && FiBattleUnitState != null &&
                PiBattleUnitEmpire != null && PiBattleUnitPos != null;
        }

        private static void CombatPreviewReadBattleVision(
            object liveBattle, Amplitude.Mercury.Interop.AI.GameSnapshot game, int viewer,
            out HashSet<int> battleVis, out HashSet<int> battleDet)
        {
            battleVis = null;
            battleDet = null;
            if (liveBattle == null || game?.Empires == null || viewer < 0 || viewer >= game.Empires.Length ||
                !(game.Empires[viewer] is Amplitude.Mercury.Interop.AI.Entities.MajorEmpire seat) || seat.EmpireIndex != viewer ||
                game.ExplorationMap == null || game.VisibilityMap == null ||
                InstantBattleL1.FiVisionCount == null || InstantBattleL1.FiVisionTiles == null || InstantBattleL1.FiVisionBits == null)
                return;
            int limit = Math.Min(game.ExplorationMap.Length, game.VisibilityMap.Length);
            HashSet<int> ReadMap(FieldInfo fi, Func<int, bool> fallbackExplored)
            {
                try
                {
                    object map = fi?.GetValue(liveBattle);
                    if (map == null || !(InstantBattleL1.FiVisionCount.GetValue(map) is int count)) return null;
                    return BattleCellVisibility.ReadPrefix(viewer, seat.EmpireBits, limit, count,
                        InstantBattleL1.FiVisionTiles.GetValue(map) as int[],
                        InstantBattleL1.FiVisionBits.GetValue(map) as int[], fallbackExplored);
                }
                catch { CaptureDiagnostics.Unavailable(); return null; }
            }
            var exp = ReadMap(InstantBattleL1.FiBattleExploration, t => game.IsPositionExploredFor(t, viewer));
            var vis = ReadMap(InstantBattleL1.FiBattleVisibility, null);
            if (exp == null || vis == null) return;
            vis.IntersectWith(exp);
            battleVis = vis;
            var det = ReadMap(InstantBattleL1.FiBattleDetection, null);
            if (det != null) { det.IntersectWith(vis); battleDet = det; }
        }

        private static bool CombatPreviewIsCollectionVisible(
            object unitCollection, object viewerMajor, Amplitude.Mercury.Interop.AI.GameSnapshot game,
            int viewer, HashSet<int> battleVis)
        {
            if (unitCollection == null || viewerMajor == null || game?.ExplorationMap == null || game.VisibilityMap == null ||
                !InstantBattleL1.UnitCollectionType.IsInstanceOfType(unitCollection))
                return false;
            try
            {
                object empRef = InstantBattleL1.FiCollEmpireRef.GetValue(unitCollection);
                object emp = empRef != null ? InstantBattleL1.PiRefEmpireEntity.GetValue(empRef, null) : null;
                if (emp == null || !(InstantBattleL1.FiEmpireIndex.GetValue(emp) is int owner) || owner < 0) return false;
                if (owner == viewer) return true;
                if (!(InstantBattleL1.MiIsCollectionInvisible.Invoke(null, new[] { unitCollection, viewerMajor }) is bool invisible) || invisible)
                    return false;
                if (!(InstantBattleL1.FiCollWorldPos.GetValue(unitCollection) is WorldPosition pos) || !pos.IsWorldPositionValid()) return false;
                int tile = pos.ToTileIndex();
                if (tile < 0 || tile >= game.ExplorationMap.Length || tile >= game.VisibilityMap.Length || !game.IsPositionExploredFor(tile, viewer))
                    return false;
                return game.IsPositionVisibleFor(tile, viewer) || (battleVis != null && battleVis.Contains(tile));
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        private static bool CombatPreviewUnitHasStealth(object simUnit, object battleUnit)
        {
            if (simUnit == null || InstantBattleL1.FiUnitStealthValue == null || InstantBattleL1.FiUnitTagAsAbilities == null)
                return true;
            try
            {
                if (battleUnit != null)
                {
                    if (InstantBattleL1.MiBattleUnitHasUnitTag == null || InstantBattleL1.UnitTagStealthValue == null)
                        return true;
                    if (!(InstantBattleL1.MiBattleUnitHasUnitTag.Invoke(battleUnit, new[] { InstantBattleL1.UnitTagStealthValue }) is bool tagged) || tagged)
                        return true;
                }
                bool[] tags = InstantBattleL1.FiUnitTagAsAbilities.GetValue(simUnit) as bool[];
                decimal? stealthVal = InstantBattleL1.FiUnitStealthValue.GetValue(simUnit) is EditableProperty ep
                    ? NativeValue.Exact(ep.Value)
                    : (decimal?)null;
                return CombatPreviewChecks.UnitHasTacticalStealth(tags, stealthVal);
            }
            catch { CaptureDiagnostics.Unavailable(); return true; }
        }

        private static bool CombatPreviewTryGetCollectionOwner(object unitCollection, out int owner)
        {
            owner = -1;
            if (unitCollection == null || !InstantBattleL1.UnitCollectionType.IsInstanceOfType(unitCollection))
                return false;
            try
            {
                object empRef = InstantBattleL1.FiCollEmpireRef.GetValue(unitCollection);
                object emp = empRef != null ? InstantBattleL1.PiRefEmpireEntity.GetValue(empRef, null) : null;
                if (emp == null || !(InstantBattleL1.FiEmpireIndex.GetValue(emp) is int idx) || idx < 0)
                    return false;
                owner = idx;
                return true;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        private static Dictionary<object, object> CombatPreviewIndexBattleUnits(object liveBattle)
        {
            if (liveBattle == null || !InstantBattleL1.Ready) return null;
            var map = new Dictionary<object, object>();
            try
            {
                object[] groups = { InstantBattleL1.FiAttackerGroup.GetValue(liveBattle), InstantBattleL1.FiDefenderGroup.GetValue(liveBattle) };
                for (int g = 0; g < groups.Length; g++)
                {
                    if (groups[g] == null || !(InstantBattleL1.FiGroupContenders.GetValue(groups[g]) is IList contenders)) return null;
                    for (int c = 0; c < contenders.Count; c++)
                    {
                        object contender = contenders[c];
                        if (contender == null || !(InstantBattleL1.FiContenderParticipants.GetValue(contender) is IList participants)) return null;
                        for (int p = 0; p < participants.Count; p++)
                        {
                            object part = participants[p];
                            if (part == null) return null;
                            if (!(InstantBattleL1.FiParticipantBattleUnits.GetValue(part) is Array bus)) continue;
                            for (int b = 0; b < bus.Length; b++)
                            {
                                object bu = bus.GetValue(b);
                                if (bu == null) continue;
                                object unit = InstantBattleL1.FiBattleUnitUnit.GetValue(bu);
                                if (unit != null && !map.ContainsKey(unit)) map[unit] = bu;
                            }
                        }
                    }
                }
                return map;
            }
            catch { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static bool CombatPreviewBattleUnitDetected(
            object bu, Amplitude.Mercury.Interop.AI.GameSnapshot game, int viewer, HashSet<int> battleDet)
        {
            if (bu == null || battleDet == null || game?.ExplorationMap == null || game.VisibilityMap == null)
                return false;
            if (!(InstantBattleL1.FiBattleUnitState.GetValue(bu) is BattleUnitState buState))
                return false;
            if (buState != BattleUnitState.Deployed && buState != BattleUnitState.Deploying)
                return false;
            if (!(InstantBattleL1.PiBattleUnitPos.GetValue(bu, null) is WorldPosition wp) || !wp.IsWorldPositionValid())
                return false;
            int tile = wp.ToTileIndex();
            return tile >= 0 && tile < game.ExplorationMap.Length && tile < game.VisibilityMap.Length &&
                game.IsPositionExploredFor(tile, viewer) && battleDet.Contains(tile);
        }

        private static bool CombatPreviewAllEnemyContendersVisible(object liveBattle, int viewer)
        {
            if (liveBattle == null || viewer < 0 || !InstantBattleL1.Ready) return false;
            var game = AISnapshots.Game;
            object viewerMajor = SandboxAccess.TryGetSimMajorEmpire(viewer);
            if (game?.ExplorationMap == null || game.VisibilityMap == null || viewerMajor == null) return false;
            try
            {
                CombatPreviewReadBattleVision(liveBattle, game, viewer, out var battleVis, out var battleDet);
                object[] groups = { InstantBattleL1.FiAttackerGroup.GetValue(liveBattle), InstantBattleL1.FiDefenderGroup.GetValue(liveBattle) };
                for (int g = 0; g < groups.Length; g++)
                {
                    if (groups[g] == null || !(InstantBattleL1.FiGroupContenders.GetValue(groups[g]) is IList contenders)) return false;
                    for (int c = 0; c < contenders.Count; c++)
                    {
                        object contender = contenders[c];
                        if (contender == null || !(InstantBattleL1.FiContenderEmpire.GetValue(contender) is int empIdx)) return false;
                        if (empIdx == viewer) continue;
                        if (!(InstantBattleL1.FiContenderParticipants.GetValue(contender) is IList participants)) return false;
                        for (int p = 0; p < participants.Count; p++)
                        {
                            object part = participants[p];
                            if (part == null) return false;
                            object simEnt = InstantBattleL1.PiParticipantEntity?.GetValue(part, null);
                            if (simEnt != null && InstantBattleL1.UnitCollectionType.IsInstanceOfType(simEnt) &&
                                !CombatPreviewIsCollectionVisible(simEnt, viewerMajor, game, viewer, battleVis))
                                return false;
                            if (!(InstantBattleL1.FiParticipantBattleUnits?.GetValue(part) is Array bus)) continue;
                            for (int b = 0; b < bus.Length; b++)
                            {
                                object bu = bus.GetValue(b);
                                if (bu == null) continue;
                                if (!(InstantBattleL1.FiBattleUnitState?.GetValue(bu) is BattleUnitState buState)) return false;
                                if (buState == BattleUnitState.Dead) continue;
                                if (!(InstantBattleL1.PiBattleUnitEmpire?.GetValue(bu, null) is int buOwner)) return false;
                                if (buOwner == viewer) continue;
                                object buColl = InstantBattleL1.FiBattleUnitColl?.GetValue(bu);
                                if (buColl != null && !CombatPreviewIsCollectionVisible(buColl, viewerMajor, game, viewer, battleVis))
                                    return false;
                                object buUnit = InstantBattleL1.FiBattleUnitUnit?.GetValue(bu);
                                if (buState != BattleUnitState.Deployed && buState != BattleUnitState.Deploying)
                                {
                                    if (CombatPreviewUnitHasStealth(buUnit, bu)) return false;
                                    continue;
                                }
                                if (!(InstantBattleL1.PiBattleUnitPos?.GetValue(bu, null) is WorldPosition wp) || !wp.IsWorldPositionValid()) return false;
                                int tile = wp.ToTileIndex();
                                if (tile < 0 || tile >= game.ExplorationMap.Length || tile >= game.VisibilityMap.Length ||
                                    !game.IsPositionExploredFor(tile, viewer))
                                    return false;
                                bool vis = game.IsPositionVisibleFor(tile, viewer) || (battleVis != null && battleVis.Contains(tile));
                                if (!vis) return false;
                                if (CombatPreviewUnitHasStealth(buUnit, bu) && (battleDet == null || !battleDet.Contains(tile)))
                                    return false;
                            }
                        }
                    }
                }
                return true;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        private static bool CombatPreviewAllSimplifiedEnemiesVisible(
            ListOfStruct<UnitSimplifiedData> list, int viewer, object liveBattle)
        {
            if (list == null || list.Length < 0 || list.Length > (list.Data?.Length ?? 0)) return false;
            if (list.Length == 0) return true;
            if (viewer < 0 || !InstantBattleL1.Ready) return false;
            var game = AISnapshots.Game;
            object viewerMajor = SandboxAccess.TryGetSimMajorEmpire(viewer);
            if (game?.ExplorationMap == null || game.VisibilityMap == null || viewerMajor == null) return false;
            try
            {
                CombatPreviewReadBattleVision(liveBattle, game, viewer, out var battleVis, out var battleDet);
                var unitMap = CombatPreviewIndexBattleUnits(liveBattle);
                int count = Math.Min(list.Length, list.Data.Length);
                for (int i = 0; i < count; i++)
                {
                    var u = list.Data[i];
                    if (u.IsFortification) continue;
                    object simUnit = InstantBattleL1.FiSimplifiedUnit.GetValue(u);
                    if (simUnit == null) return false;
                    object collRef = InstantBattleL1.FiUnitCollRef.GetValue(simUnit);
                    object coll = collRef != null ? InstantBattleL1.PiRefUnitCollEntity.GetValue(collRef, null) : null;
                    if (!CombatPreviewTryGetCollectionOwner(coll, out int owner)) return false;
                    if (owner == viewer) continue;
                    bool collVis = CombatPreviewIsCollectionVisible(coll, viewerMajor, game, viewer, battleVis);
                    object matchedBu = unitMap != null && unitMap.TryGetValue(simUnit, out var foundBu) ? foundBu : null;
                    bool hasStealth = CombatPreviewUnitHasStealth(simUnit, matchedBu);
                    bool detected = hasStealth && CombatPreviewBattleUnitDetected(matchedBu, game, viewer, battleDet);
                    if (!CombatPreviewChecks.IsSimplifiedEnemyVisibleForInstantPreview(false, collVis, hasStealth, detected))
                        return false;
                }
                return true;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }
    }
}
