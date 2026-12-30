using System;
using System.Collections.Generic;
using System.Threading;
using Math = System.Math;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AISettlement = Amplitude.Mercury.Interop.AI.Entities.Settlement;
using DataFailureFlags = Amplitude.Mercury.Data.Simulation.FailureFlags;
using DataNarrativeEventChoice = Amplitude.Mercury.Data.Simulation.NarrativeEventChoice;
using SimulationEntityGUID = Amplitude.Mercury.Simulation.SimulationEntityGUID;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private const int TransientDispatchRetryCount = PreviewLockRetry.DefaultMaxAttempts;
        private const int TransientDispatchRetryDelayMs = PreviewLockRetry.DefaultRetryDelayMs;

        private static bool IncludeHexesForEmpirePreview(string kind) =>
            NeedsHexesForEmpirePreview(kind) || kind == EmpirePreviewChecks.TerraformationKind ||
            kind == EmpirePreviewChecks.DistrictPropertiesKind;

        internal static NativeEmpireQueryResponse InspectEmpirePreview(int viewer, NativeEmpireQueryRequest q)
        {
            if (q == null || viewer < 0 || q.Viewer != viewer || !EmpirePreviewChecks.ValidRequestEnvelope(q))
                return FailEmpirePreview(q, "InvalidRequest");

            try
            {
                bool needHexes = IncludeHexesForEmpirePreview(q.Kind);
                var before = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: needHexes, fresh: true);
                if (before == null)
                    return FailEmpirePreview(q, "Unavailable");
                if (!EmpirePreviewChecks.CanQuery(before, q))
                    return FailEmpirePreview(q, "OutOfScope");

                switch (q.Kind)
                {
                    case EmpirePreviewChecks.SettlementOutputsKind:
                        return InspectSettlementOutputs(viewer, before, q);
                    case EmpirePreviewChecks.CityMergeLiberateKind:
                        return InspectCityMergeAndLiberate(viewer, before, q);
                    case EmpirePreviewChecks.ConstructiblePrereqsKind:
                        return InspectConstructiblePrereqs(viewer, before, q);
                    case EmpirePreviewChecks.NationalProjectCostKind:
                        return InspectNationalProjectCost(viewer, before, q);
                    case EmpirePreviewChecks.NarrativeEventKind:
                        return InspectNarrativeEvent(viewer, before, q);
                    case EmpirePreviewChecks.CulturalOsmosisKind:
                        return InspectCulturalOsmosis(viewer, before, q);
                    case EmpirePreviewChecks.TerraformationKind:
                        return InspectTerraformation(viewer, before, q);
                    case EmpirePreviewChecks.FaithReligionKind:
                        return InspectFaithAndReligion(viewer, before, q);
                    case EmpirePreviewChecks.CurrentLegacyKind:
                        return InspectCurrentLegacyTooltip(viewer,before,q);
                    case EmpirePreviewChecks.SphereMinorKind:
                        return InspectSphereAndMinor(viewer, before, q);
                    case EmpirePreviewChecks.PropertyBreakdownKind:
                        return InspectPropertyBreakdown(viewer, before, q);
                    case EmpirePreviewChecks.DistrictFailuresKind:
                        return InspectDistrictFailures(viewer, before, q);
                    case EmpirePreviewChecks.FortificationBreakdownKind:
                        return InspectFortificationBreakdown(viewer, before, q);
                    case EmpirePreviewChecks.DepositExtractionKind:
                        return InspectDepositExtraction(viewer, before, q);
                    case EmpirePreviewChecks.TradeRoadsKind:
                        return InspectTradeRoads(viewer, before, q);
                    case EmpirePreviewChecks.MinorTendencyKind:
                        return InspectMinorTendency(viewer, before, q);
                    case EmpirePreviewChecks.MinorTreatyEffectsKind:
                        return InspectMinorTreatyEffects(viewer, before, q);
                    case EmpirePreviewChecks.UnitPropertiesKind:
                        return InspectUnitProperties(viewer, before, q);
                    case EmpirePreviewChecks.UnitVeterancyKind:
                        return InspectUnitVeterancy(viewer, before, q);
                    case EmpirePreviewChecks.StatusEffectsKind:
                        return InspectStatusEffects(viewer, before, q);
                    case EmpirePreviewChecks.DistrictPropertiesKind:
                        return InspectDistrictProperties(viewer, before, q);
                    default:
                        return FailEmpirePreview(q, "InvalidRequest");
                }
            }
            catch (SnapshotSyncHook.SnapshotUnavailableException) { throw; }
            catch (Exception)
            {
                return FailEmpirePreview(q, "Unavailable");
            }
        }

        private static string DefaultEmpirePreviewError(string status)
        {
            if (string.IsNullOrWhiteSpace(status)) return "EmpirePreviewUnavailable: preview request failed.";
            switch (status)
            {
                case "InvalidRequest": return "InvalidRequest: empire preview parameters are missing or invalid.";
                case "OutOfScope": return "OutOfScope: requested entity or target is outside this viewer's permitted scope.";
                case "Stale": return "Stale: game state changed while evaluating empire preview.";
                case "Unavailable": return "Unavailable: empire preview data is unavailable.";
                case "DispatchUnavailable": return "DispatchUnavailable: sandbox or main-thread dispatch timed out or was busy.";
                case "DefinitionNotFound": return "DefinitionNotFound: requested definition was not found.";
                default: return status + ": empire preview request failed.";
            }
        }

        private static NativeEmpireQueryResponse FailEmpirePreview(NativeEmpireQueryRequest q, string status, string error = null) =>
            new NativeEmpireQueryResponse
            {
                Selection = q,
                SandboxFrame = null,
                Succeeded = false,
                RequestStatus = string.IsNullOrWhiteSpace(status) ? "Unavailable" : status,
                Error = !string.IsNullOrWhiteSpace(error) ? error : DefaultEmpirePreviewError(status)
            };

        private static bool ReadWithTransientRetry(
            Request request,
            int turn,
            string loadId,
            Func<bool> stillCurrent,
            out string status)
        {
            return PreviewLockRetry.TryReadPlayerRequestWithRetry(request, turn, loadId, stillCurrent, out status);
        }

        private static string StaticStringOrNull(StaticString value) =>
            StaticString.IsNullOrEmpty(value) ? null : value.ToString();

        private static bool TryParseWorkplace(string raw, out WorkplaceTypes workplace) =>
            Enum.TryParse(raw,false,out workplace) && workplace!=WorkplaceTypes.Count &&
            string.Equals(workplace.ToString(),raw,StringComparison.Ordinal) && Enum.IsDefined(typeof(WorkplaceTypes),workplace);

        private static bool LiveInScope(int viewer, int turn, string loadId, out AIEmpire me)
        {
            me = null;
            if (viewer < 0 || !SandboxManager.IsStarted || !SnapshotSyncHook.MatchesLoad(loadId))
                return false;
            var game = AISnapshots.Game;
            if (game == null || game.Turn != turn)
                return false;
            var found = FindMajorEmpire(viewer);
            if (found == null || found.EmpireIndex != viewer || !found.IsAlive)
                return false;
            me = found;
            return true;
        }

        private static bool LiveOwnsSettlement(int viewer, ulong settlementGuid, int turn, string loadId)
        {
            if (settlementGuid == 0UL || !LiveInScope(viewer, turn, loadId, out var me) || me.Settlements == null)
                return false;
            for (int i = 0; i < me.Settlements.Length; i++)
            {
                var s = me.Settlements[i];
                if (s != null && (ulong)s.SimulationEntityGUID == settlementGuid && s.Empire?.EmpireIndex == viewer)
                    return true;
            }
            return false;
        }

        private static bool LiveOwnsAllSettlements(int viewer, IList<ulong> settlementGuids, int turn, string loadId)
        {
            if (!LiveInScope(viewer, turn, loadId, out var me) || me.Settlements == null)
                return false;
            if (settlementGuids == null || settlementGuids.Count == 0)
                return true;
            var owned = new HashSet<ulong>();
            for (int i = 0; i < me.Settlements.Length; i++)
            {
                var s = me.Settlements[i];
                if (s != null && s.Empire?.EmpireIndex == viewer)
                {
                    ulong id = (ulong)s.SimulationEntityGUID;
                    if (id != 0UL) owned.Add(id);
                }
            }
            for (int i = 0; i < settlementGuids.Count; i++)
            {
                if (!owned.Contains(settlementGuids[i])) return false;
            }
            return true;
        }

        private static bool LiveKnowsMajor(AIEmpire me, int viewer, int otherIndex)
        {
            if (me == null || otherIndex < 0 || otherIndex == viewer) return false;
            var game = AISnapshots.Game;
            if (game?.MajorEmpires == null || otherIndex >= game.MajorEmpires.Length) return false;
            var other = game.MajorEmpires[otherIndex];
            if (other == null || other.EmpireIndex != otherIndex || !other.IsAlive) return false;
            if (me.EmbassiesByEmpireIndex == null || otherIndex >= me.EmbassiesByEmpireIndex.Length) return false;
            var emb = me.EmbassiesByEmpireIndex[otherIndex];
            return emb != null && DiplomaticViewerRules.BoundContact(viewer, otherIndex,
                emb.OwnerEmpireIndex, emb.OtherEmpireIndex, emb.IsKnown);
        }

        private static bool LiveFullyKnowsMajor(AIEmpire me, int viewer, int otherIndex)
        {
            if (!LiveKnowsMajor(me, viewer, otherIndex)) return false;
            var emb = me.EmbassiesByEmpireIndex[otherIndex];
            return emb != null && DiplomacyRelationFacts.FullyKnown(emb) == true;
        }

        private static bool LiveOwnsTerritory(int viewer, int territoryIndex)
        {
            var world = AISnapshots.World;
            if (viewer < 0 || territoryIndex < 0 || world?.TerritoryInfo == null ||
                territoryIndex >= world.TerritoryInfo.Length)
                return false;
            return world.TerritoryInfo[territoryIndex].EmpireIndex == viewer;
        }

        private static bool LiveKnowsMinor(AIEmpire me, int viewer, int minorIndex)
        {
            if (me == null || minorIndex < 0 || viewer < 0) return false;
            var game = AISnapshots.Game;
            if (game?.MinorEmpires == null) return false;
            for (int i = 0; i < game.MinorEmpires.Length; i++)
            {
                var minor = game.MinorEmpires[i];
                if (minor == null || minor.EmpireIndex != minorIndex) continue;
                return minor.IsAlive &&
                       (minor.MajorEmpireMet & me.EmpireBits) != 0 &&
                       minor.RelationPerMajorEmpire != null &&
                       viewer < minor.RelationPerMajorEmpire.Length;
            }
            return false;
        }

        private static bool LiveExploredTerritory(AIEmpire me, int territoryIndex)
        {
            var game = AISnapshots.Game;
            var world = AISnapshots.World;
            if (me == null || game == null || world?.Territories == null ||
                territoryIndex < 0 || territoryIndex >= world.Territories.Length)
                return false;
            var terr = world.Territories[territoryIndex];
            return terr != null && game.ComputeTerritoryExploredPercentage(terr, me.EmpireBits) > 0f;
        }

        private static List<NativeBreakdownLineDto> MapBreakdownLines(PropertyBreakdownOutput output)
        {
            var result = new List<NativeBreakdownLineDto>();
            if (output?.Lines == null) return result;
            for (int i = 0; i < output.Lines.Count; i++)
            {
                var line = output.Lines[i];
                result.Add(new NativeBreakdownLineDto
                {
                    Line = line.Line,
                    GainExact = NativeValue.Exact(line.Gain),
                    BaseValue = NativeFlags.Describe(line.BaseValue)
                });
            }
            return result;
        }

        private static List<string> ExtractEffectEvaluationLines(EffectEvaluation eval)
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

        private static List<string> ExtractCostModifierLines(LocalizedCostModifierLineCollection col)
        {
            var lines = new List<string>();
            if (col.CostModifierLines == null || col.CostModifierCount <= 0) return lines;
            int count = Math.Min(col.CostModifierCount, col.CostModifierLines.Length);
            for (int i = 0; i < count; i++)
            {
                if (!string.IsNullOrEmpty(col.CostModifierLines[i]))
                    lines.Add(col.CostModifierLines[i]);
            }
            return lines;
        }

        private static NativeEmpireQueryResponse FinalizeResponse(
            EmpireCompleteHumanView before,
            int viewer,
            NativeEmpireQueryRequest q,
            NativeEmpireQueryResponse resp)
        {
            var after = SnapshotSyncHook.GetEmpireHumanView(
                viewer, includeHexes: IncludeHexesForEmpirePreview(q.Kind), fresh: true);
            if (after == null || after.Meta == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return FailEmpirePreview(q, "Stale");
            resp.SandboxFrame = after.Meta.SandboxFrame;
            resp.Succeeded = true;
            resp.RequestStatus = "Completed";
            return EmpirePreviewChecks.SafeResponse(before, after, q, resp)
                ? resp
                : FailEmpirePreview(q, "Stale");
        }

        // =========================================================================
        // 1. settlement_outputs -> RequestSettlementOutputsPreview
        // =========================================================================
        private static NativeEmpireQueryResponse InspectSettlementOutputs(
            int viewer, EmpireCompleteHumanView before, NativeEmpireQueryRequest q)
        {
            ulong settlementGuid = q.SettlementGuid.Value;
            if (!TryParseWorkplace(q.OriginWorkplace,out var origin) ||
                !TryParseWorkplace(q.DestinationWorkplace,out var destination) ||
                destination==origin || !(q.MovedPopulationsCount is int moved) || moved<0)
                return FailEmpirePreview(q,"InvalidRequest");

            var req = new RequestSettlementOutputsPreview
            {
                SettlementGuid = new SimulationEntityGUID(settlementGuid),
                OriginWorkplace = origin,
                DestinationWorkplace = destination,
                MovedPopulationsCount = (uint)moved
            };

            bool Current() => CityRead.Locked(() => LiveOwnsSettlement(viewer, settlementGuid, q.Turn, q.LoadId));
            if (!ReadWithTransientRetry(req, q.Turn, q.LoadId, Current, out string status))
                return FailEmpirePreview(q, status);

            var payload = new SettlementOutputsPreviewDto
            {
                SettlementGuid = (ulong)req.SettlementGuid,
                OriginWorkplace = NativeFlags.Describe(req.OriginWorkplace),
                DestinationWorkplace = NativeFlags.Describe(req.DestinationWorkplace),
                MovedPopulationsCount = (int)req.MovedPopulationsCount,
                GrowthNetExact = NativeValue.Exact(req.GrowthNet),
                ProductionNetExact = NativeValue.Exact(req.ProductionNet),
                MoneyNetExact = NativeValue.Exact(req.MoneyNet),
                ScienceNetExact = NativeValue.Exact(req.ScienceNet),
                GrowthGainInPercentExact = NativeValue.Exact(req.GrowthGainInPercent),
                PublicOrderTargetInPercentExact = NativeValue.Exact(req.PublicOrderTargetInPercent),
                PublicOrderGainInPercentExact = NativeValue.Exact(req.PublicOrderGainInPercent),
                PopFood = (int?)req.PopulationAssignedToFood,
                PopIndustry = (int?)req.PopulationAssignedToIndustry,
                PopMoney = (int?)req.PopulationAssignedToMoney,
                PopScience = (int?)req.PopulationAssignedToScience
            };

            return FinalizeResponse(before, viewer, q, new NativeEmpireQueryResponse
            {
                Selection = q,
                SettlementOutputs = payload
            });
        }

        // =========================================================================
        // 2. city_merge_liberate -> RequestMergeCityCosts + RequestLiberateCityFailures
        // =========================================================================
        private static NativeEmpireQueryResponse InspectCityMergeAndLiberate(
            int viewer, EmpireCompleteHumanView before, NativeEmpireQueryRequest q)
        {
            var ownCityGuids = new List<ulong>();
            var liberateGuids = new List<ulong>();
            var mergePairs = new List<KeyValuePair<ulong, ulong>>();
            var scopedGuids = new List<ulong>();
            bool collected = false;

            if (!PreviewLockRetry.TryWorkerLocked(() =>
            {
                ownCityGuids.Clear();
                liberateGuids.Clear();
                mergePairs.Clear();
                scopedGuids.Clear();
                collected = false;
                if (!LiveInScope(viewer, q.Turn, q.LoadId, out var me) || me.Settlements == null)
                    return false;
                bool filterHasMatch = !q.SettlementGuid.HasValue;
                for (int i = 0; i < me.Settlements.Length; i++)
                {
                    AISettlement s = me.Settlements[i];
                    if (s == null || s.Empire?.EmpireIndex != viewer) continue;
                    ulong id = (ulong)s.SimulationEntityGUID;
                    if (id == 0UL) continue;
                    if (q.SettlementGuid.HasValue && id == q.SettlementGuid.Value)
                        filterHasMatch = true;
                    if (s.SettlementStatus == SettlementStatuses.City)
                        ownCityGuids.Add(id);
                }
                if (!filterHasMatch) return false;
                if (q.SettlementGuid.HasValue)
                {
                    ulong target = q.SettlementGuid.Value;
                    liberateGuids.Add(target);
                    scopedGuids.Add(target);
                    if (ownCityGuids.Contains(target))
                    {
                        for (int i = 0; i < ownCityGuids.Count; i++)
                        {
                            ulong other = ownCityGuids[i];
                            if (other == target) continue;
                            mergePairs.Add(new KeyValuePair<ulong, ulong>(target, other));
                            mergePairs.Add(new KeyValuePair<ulong, ulong>(other, target));
                            if (!scopedGuids.Contains(other)) scopedGuids.Add(other);
                        }
                    }
                }
                else
                {
                    for (int i = 0; i < ownCityGuids.Count; i++)
                    {
                        liberateGuids.Add(ownCityGuids[i]);
                        scopedGuids.Add(ownCityGuids[i]);
                        for (int j = 0; j < ownCityGuids.Count; j++)
                        {
                            if (i == j) continue;
                            mergePairs.Add(new KeyValuePair<ulong, ulong>(ownCityGuids[i], ownCityGuids[j]));
                        }
                    }
                }
                collected = true;
                return true;
            }, out bool scopeBusy, q.LoadId) || !collected)
            {
                return FailEmpirePreview(q, scopeBusy ? "DispatchUnavailable" : "OutOfScope");
            }

            var payload = new CityMergeAndLiberatePreviewDto();
            bool Current() => CityRead.Locked(() => LiveOwnsAllSettlements(viewer, scopedGuids, q.Turn, q.LoadId));

            if (mergePairs.Count > 0)
            {
                var mergeElements = new RequestMergeCityCosts.MergeCityCostElement[mergePairs.Count];
                for (int i = 0; i < mergePairs.Count; i++)
                {
                    mergeElements[i] = new RequestMergeCityCosts.MergeCityCostElement
                    {
                        IntoCityGuid = new SimulationEntityGUID(mergePairs[i].Key),
                        ToMergeCityGuid = new SimulationEntityGUID(mergePairs[i].Value)
                    };
                }
                var mergeReq = new RequestMergeCityCosts
                {
                    Requests = mergeElements,
                    RequestsLength = mergeElements.Length
                };
                if (!ReadWithTransientRetry(mergeReq, q.Turn, q.LoadId, Current, out string mergeStatus))
                    return FailEmpirePreview(q, mergeStatus);

                int count = mergeReq.Requests != null ? Math.Min(mergeReq.RequestsLength, mergeReq.Requests.Length) : 0;
                for (int i = 0; i < count; i++)
                {
                    var el = mergeReq.Requests[i];
                    payload.MergeOptions.Add(new CityMergeOptionPreviewDto
                    {
                        IntoCityGuid = (ulong)el.IntoCityGuid,
                        ToMergeCityGuid = (ulong)el.ToMergeCityGuid,
                        CanBeMerge = (bool?)el.Infos.CanBeMerge,
                        FailureFlags = NativeFlags.Describe(el.Infos.FailureFlags),
                        CostExact = NativeValue.Exact(el.Infos.Cost)
                    });
                }
            }

            if (liberateGuids.Count > 0)
            {
                var libElements = new RequestLiberateCityFailures.Element[liberateGuids.Count];
                for (int i = 0; i < liberateGuids.Count; i++)
                {
                    libElements[i] = new RequestLiberateCityFailures.Element
                    {
                        CityGuid = new SimulationEntityGUID(liberateGuids[i])
                    };
                }
                var libReq = new RequestLiberateCityFailures
                {
                    Requests = libElements,
                    RequestsLength = libElements.Length
                };
                if (!ReadWithTransientRetry(libReq, q.Turn, q.LoadId, Current, out string libStatus))
                    return FailEmpirePreview(q, libStatus);

                int count = libReq.Requests != null ? Math.Min(libReq.RequestsLength, libReq.Requests.Length) : 0;
                for (int i = 0; i < count; i++)
                {
                    var el = libReq.Requests[i];
                    payload.LiberateOptions.Add(new CityLiberateOptionPreviewDto
                    {
                        CityGuid = (ulong)el.CityGuid,
                        CanLiberate = (bool?)el.CanLiberate,
                        CanDetachAllTerritories = (bool?)el.CanDetachAllTerritories
                    });
                }
            }

            return FinalizeResponse(before, viewer, q, new NativeEmpireQueryResponse
            {
                Selection = q,
                CityMergeAndLiberate = payload
            });
        }

        // =========================================================================
        // 3. constructible_prereqs -> RequestConstructibleResourcePrerequisites
        //                           + RequestConstructibleDistrictPrerequisites
        // =========================================================================
        private static NativeEmpireQueryResponse InspectConstructiblePrereqs(
            int viewer, EmpireCompleteHumanView before, NativeEmpireQueryRequest q)
        {
            ulong settlementGuid = q.SettlementGuid.Value;
            string defName = q.DefinitionName.Trim();
            ConstructibleDefinition definition = null;
            bool lookedUp = false;
            bool inScope = false;
            if (!MainThreadWork.TryRun(() =>
            {
                var db = Databases.GetDatabase<ConstructibleDefinition>(false);
                if (db != null && db.TryGetValue(new StaticString(defName), out var found) && found!=null)
                {
                    definition = found;
                    inScope=found.Name.ToString()==q.DefinitionName;
                    // ProcessRequest recomputes these slots from world supply.
                    // Check the actual array here, including modded definitions.
                    if (found.ResourceSupremacyPrerequisite!=null)
                        foreach(var resource in found.ResourceSupremacyPrerequisite)
                            if (!EmpirePreviewChecks.MayPreviewSupremacy(before,q,resource.ToString()))
                            { inScope=false;break; }
                }
                lookedUp = true;
            }, MainThreadWork.DefaultTimeoutMs, out _) || !lookedUp)
            {
                return FailEmpirePreview(q, "DispatchUnavailable");
            }
            if (definition == null)
                return FailEmpirePreview(q, "DefinitionNotFound");

            bool Current() => CityRead.Locked(() => LiveOwnsSettlement(viewer, settlementGuid, q.Turn, q.LoadId));

            if (!inScope)return FailEmpirePreview(q,"OutOfScope");
            var resReq = new RequestConstructibleResourcePrerequisites
            {
                ConstructibleDefinition = definition,
                MajorEmpireIndex = viewer,
                ResourceAccessInfo = Array.Empty<ResourceAccessInfo>()
            };
            if (!ReadWithTransientRetry(resReq, q.Turn, q.LoadId, Current, out string resStatus))
                return FailEmpirePreview(q, resStatus);

            var distReq = new RequestConstructibleDistrictPrerequisites
            {
                SettlementGUID = new SimulationEntityGUID(settlementGuid),
                DefinitionName = definition.Name
            };
            if (!ReadWithTransientRetry(distReq, q.Turn, q.LoadId, Current, out string distStatus))
                return FailEmpirePreview(q, distStatus);

            var payload = new ConstructiblePrereqsPreviewDto
            {
                SettlementGuid = settlementGuid,
                DefinitionName = definition.Name.ToString(),
                MissingResourceMalusRatioExact = NativeValue.Exact(resReq.MissingResourceMalusRatio),
                AnyMissingDistricts = (bool?)distReq.AnyMissingDistricts
            };

            if (resReq.ResourceAccessInfo != null)
            {
                for (int i = 0; i < resReq.ResourceAccessInfo.Length; i++)
                {
                    var r = resReq.ResourceAccessInfo[i];
                    payload.Resources.Add(new ConstructibleResourcePrereqDto
                    {
                        Resource = NativeFlags.Describe(r.Resource),
                        ResourceDefinitionName = StaticStringOrNull(r.ResourceDefinitionName),
                        MinimalLevelAccessExact = NativeValue.Exact(r.MinimalLevelAccess),
                        OptimalLevelAccessExact = NativeValue.Exact(r.OptimalLevelAccess)
                    });
                }
            }

            if (distReq.DistrictPrerequisiteOutputs != null && distReq.DistrictPrerequisiteOutputsCount > 0)
            {
                int count = Math.Min(distReq.DistrictPrerequisiteOutputsCount, distReq.DistrictPrerequisiteOutputs.Length);
                for (int i = 0; i < count; i++)
                {
                    var d = distReq.DistrictPrerequisiteOutputs[i];
                    payload.DistrictPrereqs.Add(new ConstructibleDistrictPrereqDto
                    {
                        Text = d.Text,
                        IsValid = (bool?)d.IsValid,
                        CurrentDistrictCount = (int?)d.CurrentDistrictCount,
                        DesiredDistrictCount = (int?)d.DesiredDistrictCount,
                        DistrictDescriptorName = StaticStringOrNull(d.DistrictDescriptorName)
                    });
                }
            }

            return FinalizeResponse(before, viewer, q, new NativeEmpireQueryResponse
            {
                Selection = q,
                ConstructiblePrereqs = payload
            });
        }

        // =========================================================================
        // 4. national_project_cost -> RequestNationalProjectCostReduction
        // =========================================================================
        private static NativeEmpireQueryResponse InspectNationalProjectCost(
            int viewer, EmpireCompleteHumanView before, NativeEmpireQueryRequest q)
        {
            if (!q.SettlementGuid.HasValue || q.SettlementGuid.Value==0) return FailEmpirePreview(q,"OutOfScope");
            var city=q.SettlementGuid.Value;
            string defName = q.DefinitionName.Trim();
            NationalProjectDefinition projectDef = null;
            bool lookedUp = false;
            if (!MainThreadWork.TryRun(() =>
            {
                var db = Databases.GetDatabase<ConstructibleDefinition>(false);
                if (db != null && db.TryGetValue(new StaticString(defName), out var found))
                    projectDef = found as NationalProjectDefinition;
                if (projectDef == null)
                {
                    var npDb = Databases.GetDatabase<NationalProjectDefinition>(false);
                    if (npDb != null && npDb.TryGetValue(new StaticString(defName), out var direct))
                        projectDef = direct;
                }
                lookedUp = true;
            }, MainThreadWork.DefaultTimeoutMs, out _) || !lookedUp)
            {
                return FailEmpirePreview(q, "DispatchUnavailable");
            }
            if (projectDef == null || projectDef.Name.ToString()!=q.DefinitionName)
                return FailEmpirePreview(q, "DefinitionNotFound");

            bool Current() => CityRead.Locked(() => LiveOwnsSettlement(viewer,city,q.Turn,q.LoadId));

            var req = new RequestNationalProjectCostReduction
            {
                MajorEmpireIndex = viewer,
                NationalProjectDefition = projectDef,
                SettlementGuid = new SimulationEntityGUID(city)
            };

            if (!ReadWithTransientRetry(req, q.Turn, q.LoadId, Current, out string status))
                return FailEmpirePreview(q, status);

            var payload = new NationalProjectCostPreviewDto
            {
                DefinitionName = projectDef.Name.ToString(),
                SettlementGuid = q.SettlementGuid,
                StartingProductionExact = NativeValue.Exact(req.StartingProduction),
                LeftProductionCostExact = NativeValue.Exact(req.LeftProductionCost)
            };

            return FinalizeResponse(before, viewer, q, new NativeEmpireQueryResponse
            {
                Selection = q,
                NationalProjectCost = payload
            });
        }

        // =========================================================================
        // 5. narrative_event -> RequestNarrativeEventDetails
        //                     + RequestNarrativeEventChoiceIdeologyEffects
        // =========================================================================
    }
}
