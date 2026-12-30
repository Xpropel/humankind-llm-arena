using System;
using System.Collections.Generic;
using System.Reflection;
using Math = System.Math;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AISettlement = Amplitude.Mercury.Interop.AI.Entities.Settlement;
using BreakdownOptions = Amplitude.Mercury.Simulation.BreakdownOptions;
using PropertyBreakdownPart = Amplitude.Mercury.Simulation.PropertyBreakdownPart;
using SimulationEntityGUID = Amplitude.Mercury.Simulation.SimulationEntityGUID;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private static FieldInfo ExtField(Type t, string name) => t != null ? AccessTools.Field(t, name) : null;
        private static readonly Type ExtSandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox"),
            ExtTerritoryPathfindMgrType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.TerritoryPathfindManager"),
            ExtTerritoryNodeType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.TerritoryNode"),
            ExtWorldType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.World"),
            ExtWorldMapsType = ExtWorldType != null ? ExtWorldType.GetNestedType("Maps", BindingFlags.Public | BindingFlags.NonPublic) : null;
        private static readonly FieldInfo FiExtTerritoryPathfindMgr = ExtField(ExtSandboxType, "TerritoryPathfindManager"),
            FiExtTerritoryNodes = ExtField(ExtTerritoryPathfindMgrType, "TerritoryNodes"),
            FiExtMainNodeIndexPerTerritory = ExtField(ExtTerritoryPathfindMgrType, "MainNodeIndexPerTerritory"),
            FiExtNodeTerritoryIndex = ExtField(ExtTerritoryNodeType, "TerritoryIndex"),
            FiExtNodeCenter = ExtField(ExtTerritoryNodeType, "Center"),
            FiExtNodeOverridenTradeTile = ExtField(ExtTerritoryNodeType, "OverridenTradeTileIndex"),
            FiExtResourceDepositMap = ExtField(ExtWorldMapsType, "ResourceDepositMap");

        private static bool NeedsHexesForEmpirePreview(string kind) =>
            kind == EmpirePreviewChecks.DistrictFailuresKind ||
            kind == EmpirePreviewChecks.FortificationBreakdownKind ||
            kind == EmpirePreviewChecks.DepositExtractionKind ||
            kind == EmpirePreviewChecks.TradeRoadsKind;

        private static bool LiveOwnsSquadron(int viewer, ulong squadronGuid, int turn, string loadId)
        {
            if (squadronGuid == 0UL || !LiveInScope(viewer, turn, loadId, out _))
                return false;
            if (MilitaryL1Pools.TryGetSquadronInfoPool(out var l1SqPool, out int l1SqCap))
            {
                int frame0 = l1SqPool.Frame;
                if (frame0 < 0) return false;
                for (int i = 0; i < l1SqCap; i++)
                {
                    var sq = l1SqPool[i];
                    if (sq.PoolAllocationIndex == i &&
                        (ulong)sq.SimulationEntityGUID == squadronGuid &&
                        sq.EmpireIndex == viewer)
                        return l1SqPool.Frame == frame0;
                }
                return false;
            }
            var frame = UISnapshots.GameSnapshot?.PresentationData;
            if (frame == null || frame.SquadronInfo.Data == null || frame.SquadronInfo.Length <= 0)
                return false;
            int count = Math.Min(frame.SquadronInfo.Length, frame.SquadronInfo.Data.Length);
            for (int i = 0; i < count; i++)
            {
                var sq = frame.SquadronInfo[i];
                if (sq.PoolAllocationIndex == i &&
                    (ulong)sq.SimulationEntityGUID == squadronGuid &&
                    sq.EmpireIndex == viewer)
                    return true;
            }
            return false;
        }

        private static bool LiveOwnsUnit(int viewer, ulong unitGuid, int turn, string loadId)
        {
            if (unitGuid == 0UL || !LiveInScope(viewer, turn, loadId, out var me))
                return false;
            if (me.Armies != null)
            {
                for (int i = 0; i < me.Armies.Length; i++)
                {
                    var army = me.Armies[i];
                    if (army == null || army.EmpireIndex != viewer || army.Units == null) continue;
                    for (int u = 0; u < army.Units.Length; u++)
                    {
                        if ((ulong)army.Units[u].SimulationEntityGUID == unitGuid)
                            return true;
                    }
                }
            }
            if (MilitaryL1Pools.TryGetSquadronInfoPool(out var l1SqPool, out int l1SqCap) &&
                MilitaryL1Pools.TryGetSquadronUnitInfoPool(out var l1SuPool, out int l1SuCap))
            {
                int sqFrame0 = l1SqPool.Frame;
                int suFrame0 = l1SuPool.Frame;
                if (sqFrame0 < 0 || suFrame0 < 0) return false;
                for (int i = 0; i < l1SqCap; i++)
                {
                    var sq = l1SqPool[i];
                    if (sq.PoolAllocationIndex != i || sq.EmpireIndex != viewer ||
                        sq.SimulationEntityGUID == 0UL || sq.AirUnitIndexes == null)
                        continue;
                    for (int u = 0; u < sq.AirUnitIndexes.Length; u++)
                    {
                        int uIdx = sq.AirUnitIndexes[u];
                        if (uIdx < 0 || uIdx >= l1SuCap) continue;
                        var su = l1SuPool[uIdx];
                        if (su.PoolAllocationIndex == uIdx && !su.DuplicateInfo &&
                            su.UnitGUID == unitGuid &&
                            (ulong)su.UnitInfo.SimulationEntityGUID == unitGuid &&
                            su.UnitInfo.EmpireIndex == viewer)
                            return l1SqPool.Frame == sqFrame0 && l1SuPool.Frame == suFrame0;
                    }
                }
                return false;
            }
            var frame = UISnapshots.GameSnapshot?.PresentationData;
            if (frame != null && frame.SquadronInfo.Data != null && frame.SquadronUnitInfo.Data != null &&
                frame.SquadronInfo.Length > 0 && frame.SquadronUnitInfo.Length > 0)
            {
                int sqCount = Math.Min(frame.SquadronInfo.Length, frame.SquadronInfo.Data.Length);
                int suCount = Math.Min(frame.SquadronUnitInfo.Length, frame.SquadronUnitInfo.Data.Length);
                for (int i = 0; i < sqCount; i++)
                {
                    var sq = frame.SquadronInfo[i];
                    if (sq.PoolAllocationIndex != i || sq.EmpireIndex != viewer ||
                        sq.SimulationEntityGUID == 0UL || sq.AirUnitIndexes == null)
                        continue;
                    for (int u = 0; u < sq.AirUnitIndexes.Length; u++)
                    {
                        int uIdx = sq.AirUnitIndexes[u];
                        if (uIdx < 0 || uIdx >= suCount) continue;
                        var su = frame.SquadronUnitInfo[uIdx];
                        if (su.PoolAllocationIndex == uIdx && !su.DuplicateInfo &&
                            su.UnitGUID == unitGuid &&
                            (ulong)su.UnitInfo.SimulationEntityGUID == unitGuid &&
                            su.UnitInfo.EmpireIndex == viewer)
                            return true;
                    }
                }
            }
            return false;
        }

        private static bool LiveOwnsEntity(int viewer, ulong entityGuid, int turn, string loadId)
        {
            if (entityGuid == 0UL || !LiveInScope(viewer, turn, loadId, out var me))
                return false;
            if ((ulong)me.SimulationEntityGUID == entityGuid)
                return true;
            if (LiveOwnsSettlement(viewer, entityGuid, turn, loadId))
                return true;
            if (me.Armies != null)
            {
                for (int i = 0; i < me.Armies.Length; i++)
                {
                    var army = me.Armies[i];
                    if (army != null && army.EmpireIndex == viewer && (ulong)army.SimulationEntityGUID == entityGuid)
                        return true;
                }
            }
            return LiveOwnsSquadron(viewer, entityGuid, turn, loadId) ||
                   LiveOwnsUnit(viewer, entityGuid, turn, loadId);
        }

        private static bool LiveTryFindOwnSettlement(
            int viewer, ulong settlementGuid, int turn, string loadId, out AISettlement settlement)
        {
            settlement = null;
            if (settlementGuid == 0UL || !LiveInScope(viewer, turn, loadId, out var me) || me.Settlements == null)
                return false;
            for (int i = 0; i < me.Settlements.Length; i++)
            {
                var s = me.Settlements[i];
                if (s != null && (ulong)s.SimulationEntityGUID == settlementGuid && s.Empire?.EmpireIndex == viewer)
                {
                    settlement = s;
                    return true;
                }
            }
            return false;
        }

        private static HashSet<int> LiveSettlementTerritorySet(AISettlement settlement)
        {
            var set = new HashSet<int>();
            if (settlement?.Territories == null) return set;
            for (int i = 0; i < settlement.Territories.Length; i++)
            {
                var t = settlement.Territories[i];
                if (t != null) set.Add((int)t.TerritoryIndex);
            }
            return set;
        }

        private static bool LiveValidateDistrictFailureTiles(
            int viewer, ulong settlementGuid, IList<int> tileIndices, int turn, string loadId)
        {
            if (tileIndices == null || tileIndices.Count == 0 ||
                !LiveTryFindOwnSettlement(viewer, settlementGuid, turn, loadId, out var settlement))
                return false;
            var game = AISnapshots.Game;
            var world = AISnapshots.World;
            if (game == null || game.ExplorationMap == null || world?.Tiles == null || world.TileInfo == null)
                return false;
            var territories = LiveSettlementTerritorySet(settlement);
            if (territories.Count == 0) return false;

            var seen = new HashSet<int>();
            for (int i = 0; i < tileIndices.Count; i++)
            {
                int tile = tileIndices[i];
                if (tile < 0 || tile >= world.Tiles.Length || tile >= world.TileInfo.Length ||
                    tile >= game.ExplorationMap.Length || !seen.Add(tile))
                    return false;
                if (!game.IsPositionExploredFor(tile, viewer))
                    return false;
                int terrIdx = world.TileInfo[tile].TerritoryIndex;
                if (!territories.Contains(terrIdx))
                    return false;
            }
            return true;
        }

        private static bool LiveCanInspectFortification(
            int viewer, ulong settlementGuid, ulong districtGuid, int turn, string loadId) =>
            LiveOwnsDistrict(viewer,settlementGuid,districtGuid,turn,loadId);

        private static bool LiveCanInspectFortification(
            int viewer,ulong settlementGuid,ulong districtGuid,int turn,string loadId,
            out Amplitude.Framework.Simulation.BaseSimulationEntity city,
            out Amplitude.Framework.Simulation.BaseSimulationEntity district) =>
            LiveOwnsDistrict(viewer,settlementGuid,districtGuid,turn,loadId,out city,out district);

        private static bool LiveHasResourceAppeared(AIEmpire me, string rawResourceName)
        {
            if (me?.Resources == null || string.IsNullOrEmpty(rawResourceName))
                return false;
            string normalized = ResourceAliases.LedgerName(rawResourceName);
            for (int i = 0; i < me.Resources.Length; i++)
            {
                var resourceInfo = me.Resources[i];
                if (StaticString.IsNullOrEmpty(resourceInfo.Name)) continue;
                string ledgerName = resourceInfo.Name.ToString();
                if (!string.Equals(ledgerName, rawResourceName, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(ledgerName, normalized, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!resourceInfo.HasAppeared || !resourceInfo.IsDiscovered)
                    return false;
                string key = ResourceAliases.MapName(ledgerName);
                return !string.IsNullOrEmpty(key) &&
                       ((ResourceType)i).ToString() == key;
            }
            return false;
        }

        private static bool LiveCanInspectDeposit(
            int viewer, int tileIndex, int turn, string loadId,
            out string resourceName, out int? col, out int? row)
        {
            resourceName = null;
            col = null;
            row = null;
            if (tileIndex < 0 || !LiveInScope(viewer, turn, loadId, out var me))
                return false;
            var game = AISnapshots.Game;
            var world = AISnapshots.World;
            if (game == null || game.ExplorationMap == null || world?.Tiles == null || world.TileInfo == null ||
                world.ResourceDeposits == null || world.Territories == null ||
                tileIndex >= world.Tiles.Length || tileIndex >= world.TileInfo.Length || tileIndex >= game.ExplorationMap.Length)
                return false;
            if (!game.IsPositionExploredFor(tileIndex, viewer))
                return false;

            int depIdx = world.Tiles[tileIndex].ResourceDepositIndex;
            if (depIdx < 0 || depIdx >= world.ResourceDeposits.Length)
                return false;
            var deposit = world.ResourceDeposits[depIdx];
            if (deposit.TileIndex != tileIndex)
                return false;

            int terrIdx = world.TileInfo[tileIndex].TerritoryIndex;
            if (terrIdx < 0 || terrIdx >= world.Territories.Length)
                return false;
            var territory = world.Territories[terrIdx];
            if (territory?.ResourceDeposits == null || (int)territory.TerritoryIndex != terrIdx)
                return false;
            bool boundInTerritory = false;
            for (int i = 0; i < territory.ResourceDeposits.Length; i++)
            {
                if (territory.ResourceDeposits[i].TileIndex != tileIndex) continue;
                if (boundInTerritory || territory.ResourceDeposits[i].Resource != deposit.Resource)
                    return false;
                boundInTerritory = true;
            }
            if (!boundInTerritory)
                return false;

            string rawRes = deposit.Resource.ToString();
            if (!LiveHasResourceAppeared(me, rawRes))
                return false;
            if (CompleteHumanStateExtractor.IsTileUnrevealedResourceDeposit(me, world, tileIndex, out _))
                return false;

            bool owned = world.TerritoryInfo != null && terrIdx < world.TerritoryInfo.Length &&
                         world.TerritoryInfo[terrIdx].EmpireIndex == viewer;
            bool liveVisible = game.IsPositionVisibleFor(tileIndex, viewer);
            if (!owned && !liveVisible)
                return false;

            var wp = world.Tiles[tileIndex].WorldPosition;
            if (wp.IsWorldPositionValid() && wp.ToTileIndex() == tileIndex)
            {
                col = wp.Column;
                row = wp.Row;
            }
            resourceName = rawRes;
            return true;
        }

        private static bool LiveResolveTradeNodeOnMainThread(
            int viewer, int? requestedTerritoryIndex, int? requestedNodeIndex, int turn, string loadId,
            out int nodeIndex, out int territoryIndex, out int nodeTileIndex)
        {
            nodeIndex = -1;
            territoryIndex = -1;
            nodeTileIndex = -1;
            if (FiExtTerritoryPathfindMgr == null || FiExtTerritoryNodes == null ||
                FiExtMainNodeIndexPerTerritory == null || FiExtNodeTerritoryIndex == null ||
                FiExtNodeCenter == null || FiExtNodeOverridenTradeTile == null)
                return false;

            if (!LiveInScope(viewer, turn, loadId, out var me)) return false;
            var game = AISnapshots.Game;
            var world = AISnapshots.World;
            if (game == null || game.ExplorationMap == null || world?.Tiles == null) return false;

            object mgr = FiExtTerritoryPathfindMgr.GetValue(null);
            if (mgr == null) return false;
            var nodes = FiExtTerritoryNodes.GetValue(mgr) as Array;
            var mainNodes = FiExtMainNodeIndexPerTerritory.GetValue(mgr) as short[];
            if (nodes == null || nodes.Length == 0 || mainNodes == null) return false;

            if (!requestedTerritoryIndex.HasValue || requestedNodeIndex.HasValue) return false;
            int t = requestedTerritoryIndex.Value;
            if (t < 0 || t >= mainNodes.Length) return false;
            int candidateNode = mainNodes[t];

            if (candidateNode < 0 || candidateNode >= nodes.Length) return false;
            object boxedNode = nodes.GetValue(candidateNode);
            if (boxedNode == null) return false;

            int nodeTerr = (short)FiExtNodeTerritoryIndex.GetValue(boxedNode);
            if (nodeTerr < 0 || nodeTerr != t)
                return false;

            int overridenTile = (int)FiExtNodeOverridenTradeTile.GetValue(boxedNode);
            int centerTile = (int)FiExtNodeCenter.GetValue(boxedNode);
            int tile = overridenTile >= 0 ? overridenTile : centerTile;
            if (tile < 0 || tile >= world.Tiles.Length || tile >= game.ExplorationMap.Length) return false;
            bool owned = LiveOwnsTerritory(viewer, nodeTerr);
            bool liveVisible = game.VisibilityMap != null && tile < game.VisibilityMap.Length &&
                               game.IsPositionVisibleFor(tile, viewer);
            if (!LiveExploredTerritory(me, nodeTerr) || (!owned && !liveVisible)) return false;

            nodeIndex = candidateNode;
            territoryIndex = nodeTerr;
            nodeTileIndex = tile;
            return true;
        }

        // =========================================================================
        // 10. property_breakdown -> RequestPropertyBreakdownEvaluation
        // =========================================================================
        private static NativeEmpireQueryResponse InspectPropertyBreakdown(
            int viewer, EmpireCompleteHumanView before, NativeEmpireQueryRequest q)
        {
            ulong entityGuid = q.EntityGuid.Value;
            var catalog = PlayerPropertyCatalog.Read(before, entityGuid);
            if (!catalog.Owned || !PlayerPropertyCatalog.Identifier(q.PropertyName) ||
                (q.SubPropertyName != null && !PlayerPropertyCatalog.Identifier(q.SubPropertyName)))
                return FailEmpirePreview(q, "OutOfScope");

            // Unknown input never enters a simulation getter. A UI display title can
            // resolve to one already observed key, but cannot expand the observation.
            string resolvedPropName = null;
            string subPropName = q.SubPropertyName;
            decimal? currentValueExact = null;
            string localizedPropertyName = null;
            bool CurrentOwner()
            {
                if (!catalog.Empire) return LiveOwnsSettlement(viewer, entityGuid, q.Turn, q.LoadId);
                return LiveInScope(viewer, q.Turn, q.LoadId, out var me) && (ulong)me.SimulationEntityGUID == entityGuid;
            }
            bool entityInScope = PreviewLockRetry.TryMainThreadLocked(() =>
            {
                if (!CurrentOwner()) return false;
                currentValueExact = null;
                localizedPropertyName = null;
                resolvedPropName = catalog.Resolve(q.PropertyName, subPropName, TryResolveExactPropertyUiTitle);
                if (resolvedPropName == null) return true;
                if (!catalog.Contains(resolvedPropName, subPropName)) return false;
                var entity = SandboxAccess.TryGetSimulationEntity(entityGuid);
                if (entity == null || entity.GetPropertyIndex(resolvedPropName) < 0 ||
                    (subPropName != null && entity.GetPropertyIndex(subPropName) < 0)) return false;
                TryReadLivePropertyDetails(entity, resolvedPropName, out currentValueExact, out localizedPropertyName);
                return true;
            }, out bool propBusy, out bool propDispatchBusy, q.LoadId);
            if (!entityInScope) return FailEmpirePreview(q, (propBusy || propDispatchBusy) ? "DispatchUnavailable" : "OutOfScope");

            if (resolvedPropName == null)
            {
                var unknown = new NativeEmpireQueryResponse
                {
                    Selection = q, SandboxFrame = before.Meta.SandboxFrame, Succeeded = false,
                    RequestStatus = EmpirePreviewChecks.UnknownPropertyNameStatus,
                    PropertyBreakdown = new PropertyBreakdownPreviewDto
                    {
                        EntityGuid = entityGuid, PropertyName = q.PropertyName, SubPropertyName = subPropName,
                        AvailablePropertyNames = catalog.Options()
                    }
                };
                return EmpirePreviewChecks.SafeResponse(before, before, q, unknown) ? unknown : FailEmpirePreview(q, "Stale");
            }
            bool Current() => CityRead.Locked(CurrentOwner);
            // IL proof (property_breakdown.il.txt): BreakdownOptions = { None=0, IgnoreGainSignBeforeMerging=1,
            // IgnoreCategoryForSorting=2, TranslateValueAsPercent=4, TranslateValueWithDecimals=8, HideCategories=16 }.
            // Empire keeps TranslateValueWithDecimals (8); Settlement keeps None (0) pending native UI caller IL proof;
            // District entities are not admitted by PlayerPropertyCatalog (use district_props instead).
            var req = new RequestPropertyBreakdownEvaluation
            {
                SimulationEntityGuid = new SimulationEntityGUID(entityGuid), PropertyName = resolvedPropName,
                SubPropertyName = subPropName, Options = catalog.Empire ? BreakdownOptions.TranslateValueWithDecimals : BreakdownOptions.None
            };
            if (!ReadWithTransientRetry(req, q.Turn, q.LoadId, Current, out string status))
                return FailEmpirePreview(q, status);
            if (req.PropertyBreakdownOutput?.Lines == null)
                return FailEmpirePreview(q, "Incomplete");
            var payload = new PropertyBreakdownPreviewDto
            {
                EntityGuid = entityGuid, PropertyName = resolvedPropName, SubPropertyName = subPropName,
                CurrentValueExact = currentValueExact, LocalizedPropertyName = localizedPropertyName,
                Lines = MapBreakdownLines(req.PropertyBreakdownOutput),
                LineHierarchy = BuildPropertyBreakdownLineHierarchy(req.PropertyBreakdownOutput)
            };
            return FinalizeResponse(before, viewer, q, new NativeEmpireQueryResponse { Selection = q, PropertyBreakdown = payload });
        }

        // 11. district_failures -> RequestDistrictPlacementFailures
        private static NativeEmpireQueryResponse InspectDistrictFailures(
            int viewer, EmpireCompleteHumanView before, NativeEmpireQueryRequest q)
        {
            ulong settlementGuid = q.SettlementGuid.Value;
            string defName = q.DefinitionName.Trim();
            ExtensionDistrictDefinition distDef = null;
            bool lookedUp = false;
            if (!MainThreadWork.TryRun(() =>
            {
                var db = Databases.GetDatabase<ConstructibleDefinition>(false);
                if (db != null && db.TryGetValue(new StaticString(defName), out var found))
                    distDef = found as ExtensionDistrictDefinition;
                lookedUp = true;
            }, MainThreadWork.DefaultTimeoutMs, out _) || !lookedUp)
                return FailEmpirePreview(q, "DispatchUnavailable");
            if (distDef == null) return FailEmpirePreview(q, "DefinitionNotFound");

            var tileArray = new int[q.TileIndices.Count];
            for (int i = 0; i < q.TileIndices.Count; i++) tileArray[i] = q.TileIndices[i];
            bool Current() => CityRead.Locked(() => LiveValidateDistrictFailureTiles(viewer, settlementGuid, tileArray, q.Turn, q.LoadId));
            if (!PreviewLockRetry.TryWorkerLocked(() => LiveValidateDistrictFailureTiles(viewer, settlementGuid, tileArray, q.Turn, q.LoadId), out bool scopeBusy, q.LoadId))
                return FailEmpirePreview(q, scopeBusy ? "DispatchUnavailable" : "OutOfScope");

            var req = new RequestDistrictPlacementFailures
            {
                SettlementGUID = new SimulationEntityGUID(settlementGuid), DistrictName = distDef.Name,
                TileIndices = tileArray, TileIndicesCount = tileArray.Length,
                Failures = new DistrictPlacementFailureFlags[tileArray.Length]
            };
            if (!ReadWithTransientRetry(req, q.Turn, q.LoadId, Current, out string status))
                return FailEmpirePreview(q, status);

            var natDef = distDef as NationalProjectDefinition;
            int? natRadius = ComputeNationalProjectExclusionRadius(natDef, viewer);
            var missingDepositMask = ResolveMissingDepositFlag(distDef);
            var payload = new DistrictPlacementFailuresPreviewDto { SettlementGuid = settlementGuid, DistrictName = distDef.Name.ToString() };
            bool projected = PreviewLockRetry.TryMainThreadLocked(() =>
            {
                payload.Tiles.Clear();
                if (!LiveValidateDistrictFailureTiles(viewer, settlementGuid, tileArray, q.Turn, q.LoadId)) return false;
                if (!LiveInScope(viewer, q.Turn, q.LoadId, out var me)) return false;
                var game = AISnapshots.Game;
                var world = AISnapshots.World;
                if (game == null || world?.Tiles == null || req.Failures == null || req.Failures.Length < tileArray.Length) return false;
                const DistrictPlacementFailureFlags natRadiusOracleMask =
                    DistrictPlacementFailureFlags.NationalProjectRadiusOnOtherEmpire |
                    DistrictPlacementFailureFlags.NationalProjectRadiusDistrictInside |
                    DistrictPlacementFailureFlags.NationalProjectRadiusConstructionInside;

                for (int i = 0; i < tileArray.Length; i++)
                {
                    int tile = tileArray[i];
                    var flags = req.Failures[i];
                    var wp = world.Tiles[tile].WorldPosition;
                    bool validPos = wp.IsWorldPositionValid() && wp.ToTileIndex() == tile;
                    bool tileVisible = game.VisibilityMap != null && tile < game.VisibilityMap.Length && game.IsPositionVisibleFor(tile, viewer);
                    var publicFlags = tileVisible ? flags : (flags & ~DistrictPlacementFailureFlags.EnemyOnPosition);
                    bool unrevealedDeposit = CompleteHumanStateExtractor.IsTileUnrevealedResourceDeposit(me, world, tile, out _);
                    if ((publicFlags & DistrictPlacementFailureFlags.InvalidExtractor) != 0 &&
                        (unrevealedDeposit || (before?.Map?.HexTilesIncluded == true && !EmpirePreviewChecks.HasVisibleDepositAtTile(before, tile))))
                        publicFlags = (publicFlags & ~DistrictPlacementFailureFlags.InvalidExtractor) | missingDepositMask;
                    if (unrevealedDeposit)
                        publicFlags = StripUnrevealedDepositPoiFlags(distDef, publicFlags);
                    if ((publicFlags & DistrictPlacementFailureFlags.ConstructionInProgressOnPosition) != 0 &&
                        (!EmpirePreviewChecks.HasVisibleConstructionCoveringTile(before, viewer, tile) ||
                         !LiveHasVisibleConstructionOrProjectCoveringTile(viewer, tile, tileVisible, game, world)))
                        publicFlags &= ~DistrictPlacementFailureFlags.ConstructionInProgressOnPosition;
                    bool natRadiusUnseen = false;
                    if (natDef != null)
                    {
                        natRadiusUnseen = !natRadius.HasValue ||
                            HasUnseenTileInNationalProjectRadius(viewer, tile, natRadius.Value, tileVisible, game, world);
                        if (natRadiusUnseen)
                        {
                            // Close ConstructibleHelper.CheckRadius early-return FoW oracle and
                            // CheckRadiusNationalProjectNoOverlap silent false-CanPlace=true path:
                            // strip radius oracle flags + TileNotExplored, then re-apply TileNotExplored
                            // deterministically from viewer's own exploration across natRadius only.
                            publicFlags &= ~(natRadiusOracleMask | DistrictPlacementFailureFlags.TileNotExplored);
                            if (natRadius.HasValue &&
                                HasUnexploredTileInNationalProjectRadius(viewer, tile, natRadius.Value, game, world))
                                publicFlags |= DistrictPlacementFailureFlags.TileNotExplored;
                        }
                    }
                    else if ((publicFlags & natRadiusOracleMask) != 0)
                    {
                        publicFlags &= ~natRadiusOracleMask;
                    }
                    string desc = NativeFlags.Describe(publicFlags);
                    var tileDto = new DistrictTileFailureDto
                    {
                        TileIndex = tile, Column = validPos ? (int?)wp.Column : null, Row = validPos ? (int?)wp.Row : null,
                        CanPlace = desc != null ? (bool?)(publicFlags == DistrictPlacementFailureFlags.None) : null,
                        FailureFlags = desc
                    };
                    if (natDef != null && natRadiusUnseen && publicFlags == DistrictPlacementFailureFlags.None)
                        tileDto.CanPlace = null;
                    payload.Tiles.Add(tileDto);
                }
                return true;
            }, out bool projBusy, out bool projDispatchBusy, q.LoadId);
            return projected
                ? FinalizeResponse(before, viewer, q, new NativeEmpireQueryResponse { Selection = q, DistrictFailures = payload })
                : FailEmpirePreview(q, (projBusy || projDispatchBusy) ? "DispatchUnavailable" : "Stale");
        }

        // 12. fortification_breakdown -> RequestDistrictFortificationBreakdownEvaluation
        private static NativeEmpireQueryResponse InspectFortificationBreakdown(
            int viewer, EmpireCompleteHumanView before, NativeEmpireQueryRequest q)
        {
            ulong settlementGuid = q.SettlementGuid.Value, districtGuid = q.DistrictGuid.Value;
            bool Current() => CityRead.Locked(() => LiveCanInspectFortification(viewer, settlementGuid, districtGuid, q.Turn, q.LoadId));
            if (!PreviewLockRetry.TryWorkerLocked(() => LiveCanInspectFortification(viewer, settlementGuid, districtGuid, q.Turn, q.LoadId), out bool fortBusy, q.LoadId))
                return FailEmpirePreview(q, fortBusy ? "DispatchUnavailable" : "OutOfScope");

            var req = new RequestDistrictFortificationBreakdownEvaluation
            {
                SettlementGuid = new SimulationEntityGUID(settlementGuid),
                DistrictGuid = new SimulationEntityGUID(districtGuid)
            };
            if (!ReadWithTransientRetry(req, q.Turn, q.LoadId, Current, out string status))
                return FailEmpirePreview(q, status);

            if (!TryReadFortificationHeaderInScope(
                    viewer, settlementGuid, districtGuid, q.Turn, q.LoadId,
                    out decimal? settFortExact, out int? settFortLevel,
                    out decimal? distFortBonusExact, out decimal? distFortHealthRatioExact,
                    out string headerFailStatus))
                return FailEmpirePreview(q, headerFailStatus ?? "OutOfScope");

            var payload = new FortificationBreakdownPreviewDto
            {
                SettlementGuid = settlementGuid, DistrictGuid = districtGuid,
                SettlementFortificationExact = settFortExact, SettlementFortificationLevel = settFortLevel,
                DistrictFortificationBonusExact = distFortBonusExact, DistrictFortificationHealthRatioExact = distFortHealthRatioExact
            };
            if (req.PropertyBreakdownParts?.Data != null && req.PropertyBreakdownParts.Length > 0)
            {
                int count = Math.Min(req.PropertyBreakdownParts.Length, req.PropertyBreakdownParts.Data.Length);
                for (int i = 0; i < count; i++)
                {
                    PropertyBreakdownPart part = req.PropertyBreakdownParts.Data[i];
                    payload.Parts.Add(new FortificationBreakdownPartDto
                    {
                        BaseValue = NativeFlags.Describe(part.BaseValue), SourceCategory = NativeFlags.Describe(part.SourceCategory),
                        SourceType = NativeFlags.Describe(part.SourceType), SourceName = StaticStringOrNull(part.SourceName),
                        PropertyName = StaticStringOrNull(part.PropertyName), DescriptorName = StaticStringOrNull(part.DescriptorName),
                        LocalizedSourceName = part.LocalizedSourceName, NumberOfSources = (int?)part.NumberOfSources,
                        GainExact = NativeValue.Exact(part.Gain)
                    });
                }
            }
            return FinalizeResponse(before, viewer, q, new NativeEmpireQueryResponse { Selection = q, FortificationBreakdown = payload });
        }

        // 13. deposit_extraction -> RequestResourceDepositExtractionBreakdown
        private static NativeEmpireQueryResponse InspectDepositExtraction(
            int viewer, EmpireCompleteHumanView before, NativeEmpireQueryRequest q)
        {
            int tileIndex = q.TileIndex.Value;
            string resourceName = null;
            int? col = null, row = null;
            if (!PreviewLockRetry.TryWorkerLocked(() => LiveCanInspectDeposit(viewer, tileIndex, q.Turn, q.LoadId, out resourceName, out col, out row), out bool depBusy, q.LoadId))
                return FailEmpirePreview(q, depBusy ? "DispatchUnavailable" : "OutOfScope");

            // Guard against Sandbox ResourceDepositMap[tileIndex] < 0 crash before dispatching.
            bool mapHasDeposit = false, checkedMap = false;
            if (!MainThreadWork.TryRun(() =>
            {
                var depMap = FiExtResourceDepositMap?.GetValue(null) as int[];
                if (depMap != null && tileIndex >= 0 && tileIndex < depMap.Length && depMap[tileIndex] >= 0) mapHasDeposit = true;
                checkedMap = true;
            }, MainThreadWork.DefaultTimeoutMs, out _) || !checkedMap)
                return FailEmpirePreview(q, "DispatchUnavailable");
            if (!mapHasDeposit) return FailEmpirePreview(q, "OutOfScope");

            bool Current()
            {
                var depMap = FiExtResourceDepositMap?.GetValue(null) as int[];
                if (depMap == null || tileIndex < 0 || tileIndex >= depMap.Length || depMap[tileIndex] < 0) return false;
                return CityRead.Locked(() => LiveCanInspectDeposit(viewer, tileIndex, q.Turn, q.LoadId, out _, out _, out _));
            }

            var req = new RequestResourceDepositExtractionBreakdown { DepositTileIndex = tileIndex };
            if (!ReadWithTransientRetry(req, q.Turn, q.LoadId, Current, out string status))
                return FailEmpirePreview(q, status);

            var payload = new DepositExtractionPreviewDto
            {
                TileIndex = tileIndex, Column = col, Row = row, ResourceName = resourceName,
                Lines = MapBreakdownLines(req.ResourceAccessBreakdownOutput)
            };
            return FinalizeResponse(before, viewer, q, new NativeEmpireQueryResponse { Selection = q, DepositExtraction = payload });
        }

        // =========================================================================
        // 14. trade_roads -> RequestTradeRoadCount
        // =========================================================================
        private static List<TradeNodeRoadCountEntryDto> FilterTradeRoadEntries(
            TradeNodeRoadCountCollection collection,
            EmpireCompleteHumanView before,
            EmpireCompleteHumanView after,
            int viewer,
            bool[] appearedResources)
        {
            var list = new List<TradeNodeRoadCountEntryDto>();
            if (collection == null || collection.Data == null || collection.Length <= 0 || appearedResources == null)
                return list;
            int count = Math.Min(collection.Length, collection.Data.Length);
            var seen = new HashSet<int>();
            for (int i = 0; i < count; i++)
            {
                var row = collection.Data[i];
                int emp = row.EmpireIndex;
                if (emp < 0 || !seen.Add(emp)) continue;
                if (emp != viewer &&
                    (!EmpirePreviewChecks.KnowsAnyEmpire(before, emp) || !EmpirePreviewChecks.KnowsAnyEmpire(after, emp)))
                    continue;
                if (row.ResourceMaxTransit == null) continue;
                int overall = 0;
                int different = 0;
                int resLen = Math.Min(row.ResourceMaxTransit.Length, appearedResources.Length);
                for (int rIdx = 0; rIdx < resLen; rIdx++)
                {
                    int transit = row.ResourceMaxTransit[rIdx];
                    if (transit > 0 && appearedResources[rIdx])
                    {
                        overall += transit;
                        different++;
                    }
                }
                // Drop rows whose only transiting resources are unappeared for the viewer
                // so unappeared strategic resources (e.g. Oil/Uranium) cannot leak via row existence or counts.
                if (overall <= 0) continue;
                list.Add(new TradeNodeRoadCountEntryDto
                {
                    EmpireIndex = emp,
                    OverallResources = overall,
                    NumberOfDifferentResources = different,
                    IsFrozen = (bool?)row.IsFrozen,
                    IsStolen = null
                });
            }
            return list;
        }

        private static bool HasTradeResources(List<TradeNodeRoadCountEntryDto> rows)
        {
            if (rows == null) return false;
            for (int i = 0; i < rows.Count; i++)
                if (rows[i] != null && rows[i].OverallResources.HasValue && rows[i].OverallResources.Value > 0)
                    return true;
            return false;
        }

        private static NativeEmpireQueryResponse InspectTradeRoads(
            int viewer, EmpireCompleteHumanView before, NativeEmpireQueryRequest q)
        {
            int nodeIndex = -1, territoryIndex = -1, nodeTileIndex = -1;
            bool resolved = PreviewLockRetry.TryMainThreadLocked(() => LiveResolveTradeNodeOnMainThread(
                viewer, q.TerritoryIndex, q.TradeNodeIndex, q.Turn, q.LoadId,
                out nodeIndex, out territoryIndex, out nodeTileIndex),
                out bool nodeBusy, out bool nodeDispatchBusy, q.LoadId);
            if (!resolved)
                return FailEmpirePreview(q, (nodeBusy || nodeDispatchBusy) ? "DispatchUnavailable" : "OutOfScope");

            bool Current() => CityRead.Locked(() => LiveResolveTradeNodeOnMainThread(
                viewer, q.TerritoryIndex, q.TradeNodeIndex, q.Turn, q.LoadId,
                out int curNode, out int curTerr, out int curTile) &&
                curNode == nodeIndex && curTerr == territoryIndex && curTile == nodeTileIndex);

            var req = new RequestTradeRoadCount
            {
                TradeNodeIndex = nodeIndex
            };

            if (!ReadWithTransientRetry(req, q.Turn, q.LoadId, Current, out string status))
                return FailEmpirePreview(q, status);

            bool[] appearedResources = null;
            bool readResources = PreviewLockRetry.TryWorkerLocked(() =>
            {
                appearedResources = null;
                if (!LiveInScope(viewer, q.Turn, q.LoadId, out var me) || me?.Resources == null)
                    return false;
                var mask = new bool[me.Resources.Length];
                for (int r = 0; r < me.Resources.Length; r++)
                    mask[r] = me.Resources[r].HasAppeared;
                appearedResources = mask;
                return true;
            }, out bool resBusy, q.LoadId);
            if (!readResources || appearedResources == null)
                return FailEmpirePreview(q, resBusy ? "DispatchUnavailable" : "Stale");

            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: true, fresh: true);
            if (after == null || after.Meta == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return FailEmpirePreview(q, "Stale");

            var selling = FilterTradeRoadEntries(req.SellingRoadCountCollection, before, after, viewer, appearedResources);
            var buying = FilterTradeRoadEntries(req.BuyingRoadCountCollection, before, after, viewer, appearedResources);
            var internalRoads = FilterTradeRoadEntries(req.InternalRoadCountCollection, before, after, viewer, appearedResources);
            var filteredFlags = TradeNodeRoadCountFlags.None;
            if (selling.Count > 0 || buying.Count > 0) filteredFlags |= TradeNodeRoadCountFlags.HasExternalTradeRoad;
            if (internalRoads.Count > 0) filteredFlags |= TradeNodeRoadCountFlags.HasInternalTradeRoad;
            if (HasTradeResources(selling) || HasTradeResources(buying)) filteredFlags |= TradeNodeRoadCountFlags.HasExternalResources;
            if (HasTradeResources(internalRoads)) filteredFlags |= TradeNodeRoadCountFlags.HasInternalResources;
            var safeFlags = req.TradeRoadCountFlags & filteredFlags;

            var payload = new TradeRoadsPreviewDto
            {
                TerritoryIndex = territoryIndex,
                TradeNodeIndex = nodeIndex,
                NodeTileIndex = nodeTileIndex,
                TradeRoadCountFlags = NativeFlags.Describe(safeFlags),
                SellingRoads = selling,
                BuyingRoads = buying,
                InternalRoads = internalRoads
            };

            var resp = new NativeEmpireQueryResponse
            {
                Selection = q,
                SandboxFrame = after.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = "Completed",
                TradeRoads = payload
            };
            return EmpirePreviewChecks.SafeResponse(before, after, q, resp)
                ? resp
                : FailEmpirePreview(q, "Stale");
        }
    }
}
