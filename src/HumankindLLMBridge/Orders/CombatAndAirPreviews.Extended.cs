using System;
using System.Collections.Generic;
using Math = System.Math;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;
using AIWorldSnapshot = Amplitude.Mercury.Interop.AI.WorldSnapshot;
using AIGameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using AIDataSnapshot = Amplitude.Mercury.Interop.AI.DataSnapshot;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AISettlement = Amplitude.Mercury.Interop.AI.Entities.Settlement;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private static List<CombatBreakdownLineDto> CombatPreviewMapBreakdownLines(PropertyBreakdownOutput output)
        {
            var result = new List<CombatBreakdownLineDto>();
            var rawLines = output?.Lines;
            if (rawLines == null) return result;
            for (int i = 0; i < rawLines.Count; i++)
            {
                var part = rawLines[i];
                result.Add(new CombatBreakdownLineDto
                {
                    Line = part.Line,
                    GainExact = NativeValue.Exact(part.Gain),
                    BaseValue = NativeFlags.Describe(part.BaseValue)
                });
            }
            return result;
        }

        private static List<string> CombatPreviewExtractEffectEvaluationLines(EffectEvaluation eval)
        {
            var lines = new List<string>();
            if (eval.SimpleEffectLines != null && eval.SimpleEffectsCount > 0)
            {
                int count = Math.Min(eval.SimpleEffectsCount, eval.SimpleEffectLines.Length);
                for (int i = 0; i < count; i++)
                {
                    if (!string.IsNullOrEmpty(eval.SimpleEffectLines[i]))
                        lines.Add(eval.SimpleEffectLines[i]);
                }
            }
            if (eval.EffectLines != null && eval.EffectCount > 0)
            {
                int count = Math.Min(eval.EffectCount, eval.EffectLines.Length);
                int lastCond = -1;
                for (int i = 0; i < count; i++)
                {
                    int condIdx = eval.ConditionIndexPerEffect != null && i < eval.ConditionIndexPerEffect.Length
                        ? eval.ConditionIndexPerEffect[i]
                        : -1;
                    if (condIdx != lastCond)
                    {
                        lastCond = condIdx;
                        if (eval.Conditions != null && condIdx >= 0 && condIdx < eval.ConditionCount &&
                            condIdx < eval.Conditions.Length && !string.IsNullOrEmpty(eval.Conditions[condIdx]))
                        {
                            lines.Add(eval.Conditions[condIdx]);
                        }
                    }
                    if (!string.IsNullOrEmpty(eval.EffectLines[i]))
                        lines.Add(eval.EffectLines[i]);
                }
            }
            if (eval.BreakdownLines != null && eval.BreakdownCount > 0)
            {
                int count = Math.Min(eval.BreakdownCount, eval.BreakdownLines.Length);
                for (int i = 0; i < count; i++)
                {
                    if (!string.IsNullOrEmpty(eval.BreakdownLines[i]))
                        lines.Add(eval.BreakdownLines[i]);
                }
            }
            return lines;
        }

        private static List<string> CombatPreviewExtractCostModifierLines(LocalizedCostModifierLineCollection col)
        {
            var lines = new List<string>();
            if (col.CostModifierLines == null || col.CostModifierCount <= 0)
                return lines;
            int count = Math.Min(col.CostModifierCount, col.CostModifierLines.Length);
            for (int i = 0; i < count; i++)
            {
                if (!string.IsNullOrEmpty(col.CostModifierLines[i]))
                    lines.Add(col.CostModifierLines[i]);
            }
            return lines;
        }

        private static bool CombatPreviewTerritoryExplored(
            AIGameSnapshot game, AIWorldSnapshot world, int territoryIndex, int viewer)
        {
            if (game == null || world?.Territories == null || world.Tiles == null ||
                territoryIndex < 0 || territoryIndex >= world.Territories.Length)
                return false;
            var terr = world.Territories[territoryIndex];
            if (terr?.TileIndexes == null || terr.TileIndexes.Length == 0)
                return false;
            int worldSize = world.Tiles.Length;
            for (int i = 0; i < terr.TileIndexes.Length; i++)
            {
                int tile = terr.TileIndexes[i];
                if (tile >= 0 && tile < worldSize && game.IsPositionExploredFor(tile, viewer))
                    return true;
            }
            return false;
        }

        private static bool CombatPreviewTerritoryFullyLiveVisible(
            AIGameSnapshot game, AIWorldSnapshot world, int territoryIndex, int viewer)
        {
            if (game == null || world?.Territories == null || world.Tiles == null ||
                territoryIndex < 0 || territoryIndex >= world.Territories.Length)
                return false;
            var terr = world.Territories[territoryIndex];
            if (terr?.TileIndexes == null || terr.TileIndexes.Length == 0)
                return false;
            int worldSize = world.Tiles.Length;
            for (int i = 0; i < terr.TileIndexes.Length; i++)
            {
                int tile = terr.TileIndexes[i];
                if (tile < 0 || tile >= worldSize ||
                    !game.IsPositionExploredFor(tile, viewer) ||
                    !game.IsPositionVisibleFor(tile, viewer))
                    return false;
            }
            return true;
        }

        private static bool CombatPreviewLiveKnowsMajor(AIGameSnapshot game, int viewer, int otherIndex)
        {
            if (game?.MajorEmpires == null || viewer < 0 || viewer >= game.MajorEmpires.Length ||
                otherIndex < 0 || otherIndex >= game.MajorEmpires.Length)
                return false;
            var me = game.MajorEmpires[viewer];
            if (me == null || me.EmpireIndex != viewer || !me.IsAlive)
                return false;
            if (otherIndex == viewer)
                return true;
            var other = game.MajorEmpires[otherIndex];
            if (other == null || other.EmpireIndex != otherIndex || !other.IsAlive)
                return false;
            if (me.EmbassiesByEmpireIndex == null || otherIndex >= me.EmbassiesByEmpireIndex.Length)
                return false;
            var emb = me.EmbassiesByEmpireIndex[otherIndex];
            return emb != null && DiplomaticViewerRules.BoundContact(
                viewer, otherIndex, emb.OwnerEmpireIndex, emb.OtherEmpireIndex, emb.IsKnown);
        }

        private static bool CombatPreviewTryFindLiveSettlement(
            AIGameSnapshot game, AIWorldSnapshot world, ulong settlementGuid, out AISettlement found, out int ownerEmpireIndex)
        {
            found = null;
            ownerEmpireIndex = -1;
            if (settlementGuid == 0UL || game == null) return false;
            if (game.MajorEmpires != null)
            {
                for (int e = 0; e < game.MajorEmpires.Length; e++)
                {
                    var emp = game.MajorEmpires[e];
                    if (emp?.Settlements == null) continue;
                    for (int s = 0; s < emp.Settlements.Length; s++)
                    {
                        var sett = emp.Settlements[s];
                        if (sett != null && !sett.IsUnregistered && (ulong)sett.SimulationEntityGUID == settlementGuid)
                        {
                            found = sett;
                            ownerEmpireIndex = emp.EmpireIndex;
                            return true;
                        }
                    }
                }
            }
            if (game.MinorEmpires != null)
            {
                for (int e = 0; e < game.MinorEmpires.Length; e++)
                {
                    var emp = game.MinorEmpires[e];
                    if (emp?.Settlements == null) continue;
                    for (int s = 0; s < emp.Settlements.Length; s++)
                    {
                        var sett = emp.Settlements[s];
                        if (sett != null && !sett.IsUnregistered && (ulong)sett.SimulationEntityGUID == settlementGuid)
                        {
                            found = sett;
                            ownerEmpireIndex = emp.EmpireIndex;
                            return true;
                        }
                    }
                }
            }
            if (world?.Territories != null)
            {
                for (int t = 0; t < world.Territories.Length; t++)
                {
                    var sett = world.Territories[t]?.Settlement;
                    if (sett != null && !sett.IsUnregistered && (ulong)sett.SimulationEntityGUID == settlementGuid)
                    {
                        found = sett;
                        ownerEmpireIndex = -1;
                        return true;
                    }
                }
            }
            return false;
        }

        private static string CombatPreviewResolveResourceName(AIDataSnapshot dataSnap, AIEmpire me, int rIdx)
        {
            if (rIdx < 0) return null;
            if (dataSnap?.Resources != null && rIdx < dataSnap.Resources.Length &&
                dataSnap.Resources[rIdx].Definition != null &&
                !StaticString.IsNullOrEmpty(dataSnap.Resources[rIdx].Definition.Name))
            {
                return dataSnap.Resources[rIdx].Definition.Name.ToString();
            }
            if (me?.Resources != null && rIdx < me.Resources.Length &&
                !StaticString.IsNullOrEmpty(me.Resources[rIdx].Name))
            {
                return me.Resources[rIdx].Name.ToString();
            }
            return null;
        }

        // =========================================================================
        // 12. anti_air -> RequestAntiAirStrengthBreakdown
        // =========================================================================
        private static NativeCombatQueryResponse InspectAntiAirPreview(
            int viewer, NativeCombatQueryRequest q, EmpireCompleteHumanView before)
        {
            if (!q.TerritoryIndex.HasValue || q.TerritoryIndex.Value < 0)
                return CombatPreviewFail(q, "InvalidRequest", "InvalidTerritoryIndex: territory index must be non-negative.");
            if (q.EmpireIndex.HasValue && q.EmpireIndex.Value < 0)
                return CombatPreviewFail(q, "InvalidRequest", "InvalidEmpireIndex: empire index must be non-negative.");

            int territoryIndex = q.TerritoryIndex.Value;
            int targetEmpire = q.EmpireIndex ?? viewer;

            var pin=CombatPreviewChecks.AntiAirCenter(before,targetEmpire,territoryIndex,out var district);
            if(pin==null)return CombatPreviewFail(q,"OutOfScope","AntiAirOutOfScope: territory lacks eligibility as an explored/visible city-attached territory for air-defense inspection.");

            if (targetEmpire != viewer)
                return InspectForeignAntiAirPreview(viewer, targetEmpire, territoryIndex, pin, district, q, before);

            var req = new RequestAntiAirStrengthBreakdown();
            if (req.PropertyBreakdownOutput == null)
                req.PropertyBreakdownOutput = new PropertyBreakdownOutput();
            req.Clear();
            req.EmpireIndex = targetEmpire;
            req.TerritoryIndex = territoryIndex;

            bool Current() => CityRead.Locked(() =>
            {
                if (!CombatPreviewMatchCurrent(q)) return false;
                var game = AISnapshots.Game;
                var world = AISnapshots.World;
                return SameLiveAntiAirCenter(game, world, viewer, targetEmpire, pin, district);
            });

            if (!CombatPreviewReadWithRetry(req, q.Turn, q.LoadId, Current, out string status))
                return CombatPreviewFail(q, status);

            if (req.EmpireIndex != targetEmpire || req.TerritoryIndex != territoryIndex)
                return CombatPreviewFail(q, "Stale");

            if (!Current())
                return CombatPreviewFail(q, "Stale");
            var observed=AntiAirTooltip(viewer,targetEmpire,pin,district,req);
            if(observed==null)return CombatPreviewFail(q,"Unavailable","NoAirDefenseInTerritory: no air defense strength reported for this territory.");
            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes:true, fresh:true);
            if (after == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return CombatPreviewFail(q, "Stale");

            var resp = new NativeCombatQueryResponse
            {
                Selection = q,
                SandboxFrame = after.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = status,
                AntiAir = observed
            };
            return CombatPreviewFinalize(before, after, q, resp);
        }

        // =========================================================================
        // 13. ransack_trade_node -> RequestRansackTradeNodePreview
        // =========================================================================
        private static NativeCombatQueryResponse InspectRansackTradeNodePreview(
            int viewer, NativeCombatQueryRequest q, EmpireCompleteHumanView before)
        {
            if (!q.TileIndex.HasValue || q.TileIndex.Value < 0)
                return CombatPreviewFail(q, "InvalidRequest");

            int targetTile = q.TileIndex.Value;
            if (!CombatPreviewChecks.VisibleTile(before, targetTile))
                return CombatPreviewFail(q, "OutOfScope");

            var req = new RequestRansackTradeNodePreview();
            req.Clear();
            req.TargetPosition = targetTile;
            req.PreviewerEmpireIndex = viewer;

            bool Current() => CityRead.Locked(() =>
            {
                if (!CombatPreviewMatchCurrent(q)) return false;
                var game = AISnapshots.Game;
                var world = AISnapshots.World;
                if (game?.Empires == null || viewer >= game.Empires.Length ||
                    world?.Tiles == null || targetTile >= world.Tiles.Length)
                    return false;
                return game.IsPositionExploredFor(targetTile, viewer) &&
                    game.IsPositionVisibleFor(targetTile, viewer);
            });

            if (!CombatPreviewReadWithRetry(req, q.Turn, q.LoadId, Current, out string status))
                return CombatPreviewFail(q, status);

            if (req.TargetPosition != targetTile || req.PreviewerEmpireIndex != viewer)
                return CombatPreviewFail(q, "Stale");
            if (req.InitiatorEmpireIndex >= 0 && req.InitiatorEmpireIndex != viewer)
                return CombatPreviewFail(q, "Stale");

            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: true, fresh: true);
            if (after == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return CombatPreviewFail(q, "Stale");

            int? col = null, row = null;
            if (!PreviewLockRetry.TryMainThreadLocked(() =>
            {
                col = null; row = null;
                if (!Current()) return false;
                CombatPreviewTryTileCoords(AISnapshots.World, targetTile, out col, out row);
                return true;
            }, out bool rtnBusy, out bool rtnDispatchBusy, q.LoadId))
                return CombatPreviewFail(q, (rtnBusy || rtnDispatchBusy) ? "DispatchUnavailable" : "Stale");

            bool evaluated = req.InitiatorEmpireIndex == viewer;
            var dto = new RansackTradeNodePreviewDto
            {
                TargetTileIndex = targetTile,
                Column = col,
                Row = row,
                HasTarget = evaluated
            };

            if (evaluated)
            {
                int? safeTargetEmpire = req.TargetEmpireIndex >= 0 &&
                    CombatPreviewChecks.KnowsAnyEmpire(before, req.TargetEmpireIndex) &&
                    CombatPreviewChecks.KnowsAnyEmpire(after, req.TargetEmpireIndex)
                    ? (int?)req.TargetEmpireIndex
                    : null;
                bool redactUnmetTargetDiplomacy = req.TargetEmpireIndex >= 0 && !safeTargetEmpire.HasValue;

                dto.InitiatorEmpireIndex = viewer;
                dto.TargetEmpireIndex = safeTargetEmpire;
                dto.ScienceRewardEstimatedExact = NativeValue.Exact(req.ScienceRewardEstimated);
                dto.FoodRewardEstimatedExact = NativeValue.Exact(req.FoodRewardEstimated);
                dto.MoneyRewardEstimatedExact = NativeValue.Exact(req.MoneyRewardEstimated);
                dto.FameRewardEstimatedExact = NativeValue.Exact(req.FameRewardEstimated);
                dto.InfluenceRewardEstimatedExact = NativeValue.Exact(req.InfluenceRewardEstimated);
                dto.PopulationRewardEstimatedExact = NativeValue.Exact(req.PopulationRewardEstimated);
                dto.DiplomaticMoralGainForInitiatorExact = redactUnmetTargetDiplomacy
                    ? (decimal?)null
                    : NativeValue.Exact(req.DiplomaticMoralGainForInitiator);
                dto.DiplomaticMoralGainForTargetExact = redactUnmetTargetDiplomacy
                    ? (decimal?)null
                    : NativeValue.Exact(req.DiplomaticMoralGainForTarget);
            }

            var resp = new NativeCombatQueryResponse
            {
                Selection = q,
                SandboxFrame = after.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = status,
                RansackTradeNode = dto
            };
            return CombatPreviewFinalize(before, after, q, resp);
        }

        // =========================================================================
        // 14. steal_target -> RequestStealTargetOnTerritory
        // =========================================================================
        private static NativeCombatQueryResponse InspectStealTargetPreview(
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

            // Strict FoW: ToIgnoreFlags MUST remain AffinityActionFailureFlags.None (never TileNotVisible).
            var req = new RequestStealTargetOnTerritory();
            req.Request.TerritoryIndex = (uint)territoryIndex;
            req.Request.EmpireIndex = viewer;
            req.Request.ArmyGuid = armyGuid;
            req.Request.ToIgnoreFlags = AffinityActionFailureFlags.None;
            req.Request.StealableTileIndex = -1;

            bool Current() => CityRead.Locked(() =>
            {
                if (!CombatPreviewMatchCurrent(q)) return false;
                var game = AISnapshots.Game;
                var world = AISnapshots.World;
                if (game?.MajorEmpires == null || viewer >= game.MajorEmpires.Length ||
                    world?.Territories == null || territoryIndex >= world.Territories.Length)
                    return false;
                return CombatPreviewTerritoryExplored(game, world, territoryIndex, viewer) &&
                    CompleteHumanStateExtractor.TryOwnCollection(viewer, armyGuid, armyBefore.TileIndex, false, out _);
            });

            if (!CombatPreviewReadWithRetry(req, q.Turn, q.LoadId, Current, out string status))
                return CombatPreviewFail(q, status);

            if (req.Request.TerritoryIndex != (uint)territoryIndex ||
                req.Request.EmpireIndex != viewer ||
                req.Request.ArmyGuid != armyGuid ||
                req.Request.ToIgnoreFlags != AffinityActionFailureFlags.None)
                return CombatPreviewFail(q, "Stale");

            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: true, fresh: true);
            if (after == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return CombatPreviewFail(q, "Stale");

            int? safeTile = null, col = null, row = null;
            if (!PreviewLockRetry.TryMainThreadLocked(() =>
            {
                safeTile = null; col = null; row = null;
                if (!Current()) return false;
                var game = AISnapshots.Game;
                var world = AISnapshots.World;
                if (game == null || world?.Tiles == null) return false;
                int rawTile = req.Request.StealableTileIndex;
                if (rawTile >= 0 && rawTile < world.Tiles.Length &&
                    world.TileInfo != null && rawTile < world.TileInfo.Length &&
                    world.TileInfo[rawTile].TerritoryIndex == territoryIndex &&
                    game.IsPositionExploredFor(rawTile, viewer) &&
                    game.IsPositionVisibleFor(rawTile, viewer) &&
                    CombatPreviewChecks.VisibleTile(before, rawTile) &&
                    CombatPreviewChecks.VisibleTile(after, rawTile) &&
                    CombatPreviewTryTileCoords(world, rawTile, out col, out row))
                {
                    safeTile = rawTile;
                }
                return true;
            }, out bool stBusy, out bool stDispatchBusy, q.LoadId))
                return CombatPreviewFail(q, (stBusy || stDispatchBusy) ? "DispatchUnavailable" : "Stale");

            var resp = new NativeCombatQueryResponse
            {
                Selection = q,
                SandboxFrame = after.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = status,
                StealTarget = new StealTargetPreviewDto
                {
                    ArmyGuid = armyGuid,
                    TerritoryIndex = territoryIndex,
                    HasStealableTarget = safeTile.HasValue,
                    StealableTileIndex = safeTile,
                    Column = col,
                    Row = row
                }
            };
            return CombatPreviewFinalize(before, after, q, resp);
        }

        // =========================================================================
        // 15. leech_targets -> RequestLeechTargetsOnTerritory
        // =========================================================================
        private static NativeCombatQueryResponse InspectLeechTargetsPreview(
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

            var req = new RequestLeechTargetsOnTerritory
            {
                TerritoryIndex = (uint)territoryIndex,
                ArmyGuid = armyGuid,
                NumberOfTargets = 0
            };
            if (req.TargetTileIndices == null)
                req.TargetTileIndices = new int[8];
            if (req.TargetFailures == null)
                req.TargetFailures = new ArmyActionFailureFlags[8];

            bool Current() => CityRead.Locked(() =>
            {
                if (!CombatPreviewMatchCurrent(q)) return false;
                var game = AISnapshots.Game;
                var world = AISnapshots.World;
                if (world?.Territories == null || territoryIndex >= world.Territories.Length)
                    return false;
                return CombatPreviewTerritoryExplored(game, world, territoryIndex, viewer) &&
                    CompleteHumanStateExtractor.TryOwnCollection(viewer, armyGuid, armyBefore.TileIndex, false, out _);
            });

            if (!CombatPreviewReadWithRetry(req, q.Turn, q.LoadId, Current, out string status))
                return CombatPreviewFail(q, status);

            if (req.TerritoryIndex != (uint)territoryIndex || req.ArmyGuid != armyGuid)
                return CombatPreviewFail(q, "Stale");

            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: true, fresh: true);
            if (after == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return CombatPreviewFail(q, "Stale");

            List<LeechTargetPreviewDto> targets = null;
            bool extracted = PreviewLockRetry.TryMainThreadLocked(() =>
            {
                targets = null;
                if (!Current()) return false;
                var game = AISnapshots.Game;
                var world = AISnapshots.World;
                if (game == null || world?.Tiles == null) return false;
                int worldSize = world.Tiles.Length;

                int count = 0;
                if (req.TargetTileIndices != null && req.TargetFailures != null && req.NumberOfTargets > 0)
                    count = Math.Min(req.NumberOfTargets, Math.Min(req.TargetTileIndices.Length, req.TargetFailures.Length));

                var list = new List<LeechTargetPreviewDto>(count);
                var seen = new HashSet<int>();
                for (int i = 0; i < count; i++)
                {
                    int tile = req.TargetTileIndices[i];
                    if (tile < 0 || tile >= worldSize || !seen.Add(tile)) continue;
                    // Strict FoW gate: ProcessLeechTargetsOnTerritory hardcodes ignoreVision=true!
                    // Keep ONLY tiles in the requested territory that are live-visible with verified coords in both before and after.
                    if (world.TileInfo == null || tile >= world.TileInfo.Length ||
                        world.TileInfo[tile].TerritoryIndex != territoryIndex ||
                        !game.IsPositionExploredFor(tile, viewer) ||
                        !game.IsPositionVisibleFor(tile, viewer) ||
                        !CombatPreviewChecks.VisibleTile(before, tile) ||
                        !CombatPreviewChecks.VisibleTile(after, tile) ||
                        !CombatPreviewTryTileCoords(world, tile, out int? col, out int? row))
                        continue;
                    var rawFlags = req.TargetFailures[i];
                    string flagsDesc = CombatPreviewDescribeArmyFlags(rawFlags);
                    bool? canLeech = flagsDesc == null
                        ? (bool?)null
                        : (bool?)rawFlags.Equals(ArmyActionFailureFlags.None);

                    list.Add(new LeechTargetPreviewDto
                    {
                        TileIndex = tile,
                        Column = col,
                        Row = row,
                        FailureFlags = flagsDesc,
                        CanLeech = canLeech
                    });
                }

                targets = list;
                return true;
            }, out bool leechBusy, out bool leechDispatchBusy, q.LoadId);
            if (!extracted || targets == null)
                return CombatPreviewFail(q, (leechBusy || leechDispatchBusy) ? "DispatchUnavailable" : "Stale");

            var resp = new NativeCombatQueryResponse
            {
                Selection = q,
                SandboxFrame = after.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = status,
                LeechTargets = new LeechTargetsPreviewDto
                {
                    ArmyGuid = armyGuid,
                    TerritoryIndex = territoryIndex,
                    Targets = targets
                }
            };
            return CombatPreviewFinalize(before, after, q, resp);
        }

        // =========================================================================
        // 16. stealing_trade -> RequestStealingTradeBreakdown
        // =========================================================================
        private static NativeCombatQueryResponse InspectStealingTradePreview(
            int viewer, NativeCombatQueryRequest q, EmpireCompleteHumanView before)
        {
            bool byIndex = q.StealingTradeInfoIndex.HasValue;
            bool byArmy = q.ArmyGuid.HasValue;
            if (byIndex == byArmy ||
                (byIndex && q.StealingTradeInfoIndex.Value < 0) ||
                (byArmy && q.ArmyGuid.Value == 0UL))
                return CombatPreviewFail(q, "InvalidRequest");
            if (byArmy && !CombatPreviewChecks.HasActiveTradeTheftForArmy(before, q.ArmyGuid.Value))
                return CombatPreviewFail(q, "OutOfScope");

            int resolvedInfoIndex = -1;
            ulong resolvedArmyGuid = 0UL;
            int resolvedTileIndex = -1;
            bool resolvedIsStealing = false;
            int resolvedSetupTurns = 0;
            bool matchedActive = PreviewLockRetry.TryMainThreadLocked(() =>
            {
                resolvedInfoIndex = -1; resolvedArmyGuid = 0UL; resolvedTileIndex = -1; resolvedIsStealing = false; resolvedSetupTurns = 0;
                if (!CombatPreviewMatchCurrent(q)) return false;
                var world = AISnapshots.World;
                if (world?.Tiles == null) return false;
                bool hasL1 = MilitaryL1Pools.TryGetStealingTradeInfoPool(out var l1Pool, out int l1Cap);
                int frame0 = hasL1 ? l1Pool.Frame : -1;
                var uiData = hasL1 ? null : UISnapshots.GameSnapshot?.PresentationData;
                if (!hasL1 && (uiData == null || uiData.StealingTradeInfo.Data == null))
                    return false;
                int len = hasL1 ? l1Cap : Math.Min(uiData.StealingTradeInfo.Length, uiData.StealingTradeInfo.Data.Length);
                if (byIndex)
                {
                    int infoIndex = q.StealingTradeInfoIndex.Value;
                    if (infoIndex >= len) return false;
                    var st = hasL1 ? l1Pool[infoIndex] : uiData.StealingTradeInfo[infoIndex];
                    if (st.PoolAllocationIndex != infoIndex || st.StealerEmpireIndex != viewer ||
                        st.TileIndex < 0 || st.TileIndex >= world.Tiles.Length ||
                        (!st.IsStealing && st.SetupDurationRemaining <= 0) ||
                        !CombatPreviewChecks.HasActiveTradeTheft(before, st.TileIndex))
                        return false;
                    if (hasL1 && l1Pool.Frame != frame0) return false;
                    var tileArmy = world.Tiles[st.TileIndex].Army;
                    if (tileArmy == null || tileArmy.EmpireIndex != viewer) return false;
                    ulong armyGuid = (ulong)tileArmy.SimulationEntityGUID;
                    if (armyGuid == 0UL || !CombatPreviewChecks.OwnsArmy(before, armyGuid) ||
                        !CompleteHumanStateExtractor.TryOwnCollection(viewer, armyGuid, st.TileIndex, false, out _))
                        return false;
                    resolvedInfoIndex = infoIndex;
                    resolvedArmyGuid = armyGuid;
                    resolvedTileIndex = st.TileIndex;
                    resolvedIsStealing = st.IsStealing;
                    resolvedSetupTurns = st.SetupDurationRemaining;
                    return true;
                }

                ulong targetArmy = q.ArmyGuid.Value;
                int matches = 0;
                for (int i = 0; i < len; i++)
                {
                    var st = hasL1 ? l1Pool[i] : uiData.StealingTradeInfo[i];
                    if (st.PoolAllocationIndex != i || st.StealerEmpireIndex != viewer ||
                        st.TileIndex < 0 || st.TileIndex >= world.Tiles.Length ||
                        (!st.IsStealing && st.SetupDurationRemaining <= 0))
                        continue;
                    var tileArmy = world.Tiles[st.TileIndex].Army;
                    if (tileArmy == null || tileArmy.EmpireIndex != viewer ||
                        (ulong)tileArmy.SimulationEntityGUID != targetArmy)
                        continue;
                    matches++;
                    resolvedInfoIndex = i;
                    resolvedArmyGuid = targetArmy;
                    resolvedTileIndex = st.TileIndex;
                    resolvedIsStealing = st.IsStealing;
                    resolvedSetupTurns = st.SetupDurationRemaining;
                }
                if (matches != 1 || (hasL1 && l1Pool.Frame != frame0)) return false;
                return CombatPreviewChecks.HasActiveTradeTheft(before, resolvedTileIndex) &&
                    CompleteHumanStateExtractor.TryOwnCollection(viewer, targetArmy, resolvedTileIndex, false, out _);
            }, out bool tradeBusy, out bool tradeDispatchBusy, q.LoadId);
            if (!matchedActive || resolvedInfoIndex < 0)
                return CombatPreviewFail(q, (tradeBusy || tradeDispatchBusy) ? "DispatchUnavailable" : "OutOfScope");

            var req = new RequestStealingTradeBreakdown();
            if (req.LeechedResourcesByLeechedEmpire == null)
                req.LeechedResourcesByLeechedEmpire = new TradeNodeRoadCountCollection();
            req.Clear();
            req.StealingTradeInfoIndex = resolvedInfoIndex;

            bool Current() => CityRead.Locked(() =>
            {
                if (!CombatPreviewMatchCurrent(q)) return false;
                var world = AISnapshots.World;
                if (world?.Tiles == null) return false;
                bool hasL1 = MilitaryL1Pools.TryGetStealingTradeInfoPool(out var l1Pool, out int l1Cap);
                int frame0 = hasL1 ? l1Pool.Frame : -1;
                var uiData = hasL1 ? null : UISnapshots.GameSnapshot?.PresentationData;
                if (!hasL1 && (uiData == null || uiData.StealingTradeInfo.Data == null))
                    return false;
                int len = hasL1 ? l1Cap : Math.Min(uiData.StealingTradeInfo.Length, uiData.StealingTradeInfo.Data.Length);
                if (resolvedInfoIndex >= len) return false;
                var st = hasL1 ? l1Pool[resolvedInfoIndex] : uiData.StealingTradeInfo[resolvedInfoIndex];
                if (st.PoolAllocationIndex != resolvedInfoIndex || st.StealerEmpireIndex != viewer ||
                    st.TileIndex != resolvedTileIndex || resolvedTileIndex >= world.Tiles.Length)
                    return false;
                if (hasL1 && l1Pool.Frame != frame0) return false;
                return CompleteHumanStateExtractor.TryOwnCollection(viewer, resolvedArmyGuid, resolvedTileIndex, false, out _);
            });

            if (!CombatPreviewReadWithRetry(req, q.Turn, q.LoadId, Current, out string status))
                return CombatPreviewFail(q, status);

            if (req.StealingTradeInfoIndex != resolvedInfoIndex)
                return CombatPreviewFail(q, "Stale");

            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: false, fresh: true);
            if (after == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return CombatPreviewFail(q, "Stale");

            int? col = null, row = null;
            List<StealingTradeEmpireBreakdownDto> knownEmpires = null;
            bool extracted = PreviewLockRetry.TryMainThreadLocked(() =>
            {
                col = null; row = null; knownEmpires = null;
                if (!Current()) return false;
                var game = AISnapshots.Game;
                var world = AISnapshots.World;
                var dataSnap = AISnapshots.Data;
                if (game?.MajorEmpires == null || viewer >= game.MajorEmpires.Length || world?.Tiles == null)
                    return false;
                var me = game.MajorEmpires[viewer];
                CombatPreviewTryTileCoords(world, resolvedTileIndex, out col, out row);

                var colData = req.LeechedResourcesByLeechedEmpire;
                int count = colData?.Data == null ? 0 : Math.Min(Math.Max(0, colData.Length), colData.Data.Length);
                var empires = new List<StealingTradeEmpireBreakdownDto>(count);
                var seenEmpires = new HashSet<int>();

                for (int i = 0; i < count; i++)
                {
                    var raw = colData.Data[i];
                    if (raw.EmpireIndex < 0 || !seenEmpires.Add(raw.EmpireIndex))
                        continue;
                    if (!CombatPreviewChecks.KnowsEmpire(before, raw.EmpireIndex) ||
                        !CombatPreviewChecks.KnowsEmpire(after, raw.EmpireIndex))
                        continue;

                    var resources = new List<StealingTradeResourceDto>();
                    int visibleOverall = 0;
                    int visibleCount = 0;
                    if (raw.ResourceMaxTransit != null && me?.Resources != null)
                    {
                        int resLen = Math.Min(raw.ResourceMaxTransit.Length, me.Resources.Length);
                        for (int rIdx = 0; rIdx < resLen; rIdx++)
                        {
                            int maxTransit = raw.ResourceMaxTransit[rIdx];
                            if (maxTransit <= 0) continue;
                            if (!me.Resources[rIdx].HasAppeared)
                                continue;
                            visibleOverall += maxTransit;
                            visibleCount++;
                            resources.Add(new StealingTradeResourceDto
                            {
                                ResourceIndex = rIdx,
                                ResourceName = CombatPreviewResolveResourceName(dataSnap, me, rIdx),
                                MaxTransit = maxTransit
                            });
                        }
                    }

                    // Drop rows whose only transiting resources are unappeared for the viewer
                    // so unappeared strategic resources cannot leak via null counts or empty rows.
                    if (visibleCount == 0 || visibleOverall <= 0)
                        continue;

                    empires.Add(new StealingTradeEmpireBreakdownDto
                    {
                        EmpireIndex = raw.EmpireIndex,
                        OverallResources = visibleOverall,
                        NumberOfDifferentResources = visibleCount,
                        IsFrozen = raw.IsFrozen,
                        IsStolen = raw.IsStolen,
                        Resources = resources
                    });
                }

                knownEmpires = empires;
                return true;
            }, out bool stExtBusy, out bool stExtDispatchBusy, q.LoadId);
            if (!extracted || knownEmpires == null)
                return CombatPreviewFail(q, (stExtBusy || stExtDispatchBusy) ? "DispatchUnavailable" : "Stale");

            var resp = new NativeCombatQueryResponse
            {
                Selection = q,
                SandboxFrame = after.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = status,
                StealingTrade = new StealingTradeBreakdownPreviewDto
                {
                    StealingTradeInfoIndex = byIndex ? resolvedInfoIndex : -1,
                    ArmyGuid = resolvedArmyGuid,
                    TileIndex = resolvedTileIndex,
                    Column = col,
                    Row = row,
                    IsStealing = resolvedIsStealing,
                    SetupDurationRemaining = NativeValue.FiniteTurns(resolvedSetupTurns),
                    KnownEmpires = knownEmpires
                }
            };
            return CombatPreviewFinalize(before, after, q, resp);
        }

        // =========================================================================
        // 17. manipulated_status -> RequestManipulatedStatusEffects
        // =========================================================================
        private static bool CombatPreviewHasActiveOwnManipulateCityL1(int viewer, ulong settlementGuid)
        {
            if (viewer < 0 || settlementGuid == 0UL)
                return false;
            if (!MilitaryL1Pools.TryGetInfiltrationInfoPool(out var l1Pool, out int l1Cap))
                return false;
            int frame0 = l1Pool.Frame;
            if (frame0 < 0)
                return false;
            bool matched = false;
            for (int i = 0; i < l1Cap; i++)
            {
                var info = l1Pool[i];
                if (info.PoolAllocationIndex == i &&
                    info.ArmyEmpireIndex == viewer &&
                    (ulong)info.ArmyGUID != 0UL &&
                    info.InfiltrationType == InfiltrationType.ManipulateCity &&
                    (ulong)info.SettlementGUID == settlementGuid &&
                    info.InfiltrationFinished &&
                    info.InfiltratedEffectTurnsRemaining > 0)
                {
                    matched = true;
                    break;
                }
            }
            return matched && l1Pool.Frame == frame0;
        }

        private static NativeCombatQueryResponse InspectManipulatedStatusPreview(
            int viewer, NativeCombatQueryRequest q, EmpireCompleteHumanView before)
        {
            if (!q.SettlementGuid.HasValue || q.SettlementGuid.Value == 0UL)
                return CombatPreviewFail(q, "InvalidRequest");

            ulong settlementGuid = q.SettlementGuid.Value;
            // SimulationEvaluator.Evaluate(RequestManipulatedStatusEffects) returns ALL sabotage
            // statuses on a city regardless of spy affiliation. Foreign cities require an active
            // own ManipulateCity infiltration so a viewer cannot detect third-party stealthed spies.
            bool ownBefore = CombatPreviewChecks.OwnsSettlement(before, settlementGuid);
            if (!ownBefore && !CombatPreviewChecks.HasActiveOwnManipulateCityOnSettlement(before, settlementGuid))
                return CombatPreviewFail(q, "OutOfScope");

            var req = new RequestManipulatedStatusEffects();
            req.Clear();
            req.SettlementGuid = new SimulationEntityGUID(settlementGuid);
            req.StatusCategories = new ListOfStruct<StaticString>();

            // Critical crash prevention: SimulationEvaluator.Evaluate(RequestManipulatedStatusEffects)
            // ignores TryGetSimulationEntity's return value and dereferences StatusCollectionIndex directly.
            // Current() MUST confirm the settlement exists live and is either owned or actively
            // targeted by this viewer's own finished ManipulateCity infiltration in L1.
            bool Current() => CityRead.Locked(() =>
            {
                if (!CombatPreviewMatchCurrent(q)) return false;
                var game = AISnapshots.Game;
                var world = AISnapshots.World;
                if (game == null || world?.Tiles == null) return false;
                if (!CombatPreviewTryFindLiveSettlement(game, world, settlementGuid, out _, out int ownerEmpireIndex))
                    return false;
                if (ownerEmpireIndex == viewer)
                    return true;
                return CombatPreviewHasActiveOwnManipulateCityL1(viewer, settlementGuid);
            });

            if (!CombatPreviewReadWithRetry(req, q.Turn, q.LoadId, Current, out string status))
                return CombatPreviewFail(q, status);

            if ((ulong)req.SettlementGuid != settlementGuid)
                return CombatPreviewFail(q, "Stale");

            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: true, fresh: true);
            if (after == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return CombatPreviewFail(q, "Stale");
            bool ownAfter = CombatPreviewChecks.OwnsSettlement(after, settlementGuid);
            if (!ownAfter && !CombatPreviewChecks.HasActiveOwnManipulateCityOnSettlement(after, settlementGuid))
                return CombatPreviewFail(q, "Stale");

            var categories = new List<ManipulatedStatusCategoryDto>();
            var rawCats = req.StatusCategories;
            int catCount = rawCats?.Data == null ? 0 : Math.Min(Math.Max(0, rawCats.Length), rawCats.Data.Length);
            for (int i = 0; i < catCount; i++)
            {
                var catNameRaw = rawCats.Data[i];
                string catName = StaticString.IsNullOrEmpty(catNameRaw) ? null : catNameRaw.ToString();
                var effectLines = req.EffectEvaluations != null && i < req.EffectEvaluations.Length
                    ? CombatPreviewExtractEffectEvaluationLines(req.EffectEvaluations[i])
                    : new List<string>();
                var costModLines = req.LocalizedCostModifierLineCollections != null &&
                    i < req.LocalizedCostModifierLineCollections.Length
                    ? CombatPreviewExtractCostModifierLines(req.LocalizedCostModifierLineCollections[i])
                    : new List<string>();

                categories.Add(new ManipulatedStatusCategoryDto
                {
                    Category = catName,
                    EffectLines = effectLines,
                    CostModifierLines = costModLines
                });
            }

            var resp = new NativeCombatQueryResponse
            {
                Selection = q,
                SandboxFrame = after.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = status,
                ManipulatedStatus = new ManipulatedStatusPreviewDto
                {
                    SettlementGuid = settlementGuid,
                    Categories = categories
                }
            };
            return CombatPreviewFinalize(before, after, q, resp);
        }
    }
}
