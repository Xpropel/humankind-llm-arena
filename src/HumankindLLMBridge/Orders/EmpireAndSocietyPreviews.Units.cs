using System;
using System.Collections.Generic;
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
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;
using AIMinorEmpire = Amplitude.Mercury.Interop.AI.Entities.MinorEmpire;
using SimulationEntityGUID = Amplitude.Mercury.Simulation.SimulationEntityGUID;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private static bool LiveFindKnownMinor(
            int viewer, int minorIndex, int turn, string loadId, out AIMinorEmpire minor)
        {
            minor = null;
            if (minorIndex < 0 || !LiveInScope(viewer, turn, loadId, out var me))
                return false;
            var game = AISnapshots.Game;
            if (game?.MinorEmpires == null) return false;
            for (int i = 0; i < game.MinorEmpires.Length; i++)
            {
                var row = game.MinorEmpires[i];
                if (row == null || row.EmpireIndex != minorIndex) continue;
                if (!row.IsAlive ||
                    (row.MajorEmpireMet & me.EmpireBits) == 0 ||
                    row.RelationPerMajorEmpire == null ||
                    viewer >= row.RelationPerMajorEmpire.Length)
                    return false;
                minor = row;
                return true;
            }
            return false;
        }

        private static bool TryParseMinorTreaty(string raw, out MinorTreaty treaty)
        {
            treaty = default;
            if (!EmpirePreviewChecks.ValidMinorTreatyName(NativeAgreementCatalog.Treaties,raw))
                return false;
            if (!Enum.TryParse<MinorTreaty>(raw.Trim(), ignoreCase: true, out var parsed))
                return false;
            if (parsed == MinorTreaty.Count)
                return false;
            treaty = parsed;
            return true;
        }

        private const string IdeologicalAxisPrefix = "IdeologicalAxis_";

        private static string StripIdeologicalAxisPrefix(string value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;
            if (string.Equals(value, IdeologicalAxisPrefix, StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            if (value.Length > IdeologicalAxisPrefix.Length &&
                value.StartsWith(IdeologicalAxisPrefix, StringComparison.OrdinalIgnoreCase))
                return value.Substring(IdeologicalAxisPrefix.Length);
            return value;
        }

        private static IdeologicalAxisDefinition ResolveIdeologicalAxisDefinition(
            IDatabase<IdeologicalAxisDefinition> db, string axisNameRaw)
        {
            if (db == null || string.IsNullOrWhiteSpace(axisNameRaw))
                return null;

            string trimmed = axisNameRaw.Trim();
            if (db.TryGetValue(new StaticString(trimmed), out var exact) && exact != null)
                return exact;

            if (!trimmed.StartsWith(IdeologicalAxisPrefix, StringComparison.OrdinalIgnoreCase) &&
                db.TryGetValue(new StaticString(IdeologicalAxisPrefix + trimmed), out var prefixed) &&
                prefixed != null)
                return prefixed;

            IdeologicalAxisDefinition[] entries = db.GetValues();
            if (entries == null || entries.Length == 0)
                return null;

            string queryTail = StripIdeologicalAxisPrefix(trimmed);
            IdeologicalAxisDefinition exactMatch = null;
            int exactCount = 0;
            IdeologicalAxisDefinition localizedMatch = null;
            int localizedCount = 0;
            for (int i = 0; i < entries.Length; i++)
            {
                IdeologicalAxisDefinition entry = entries[i];
                if (entry == null || StaticString.IsNullOrEmpty(entry.Name))
                    continue;

                string entryName = entry.Name.ToString();
                string entryTail = StripIdeologicalAxisPrefix(entryName);

                if (string.Equals(entryName, trimmed, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrEmpty(queryTail) &&
                     string.Equals(entryTail, queryTail, StringComparison.OrdinalIgnoreCase)))
                {
                    exactMatch = entry;
                    exactCount++;
                    continue;
                }

                string localized = LocalizationResolver.Localize(entry.Name);
                if (!string.IsNullOrEmpty(localized))
                {
                    localized = localized.Trim();
                    if (localized.StartsWith("%", StringComparison.Ordinal) ||
                        string.Equals(localized, entryName, StringComparison.OrdinalIgnoreCase))
                        localized = string.Empty;
                }

                if (!string.IsNullOrEmpty(localized) &&
                    (string.Equals(localized, trimmed, StringComparison.OrdinalIgnoreCase) ||
                     (!string.IsNullOrEmpty(queryTail) &&
                      string.Equals(localized, queryTail, StringComparison.OrdinalIgnoreCase))))
                {
                    localizedMatch = entry;
                    localizedCount++;
                    continue;
                }

            }

            if (exactCount == 1) return exactMatch;
            if (exactCount > 1) return null;
            if (localizedCount == 1) return localizedMatch;
            if (localizedCount > 1) return null;
            return null;
        }

        // =========================================================================
        // 15. minor_tendency -> RequestMinorFactionOrientationTendency
        // =========================================================================
        private static NativeEmpireQueryResponse InspectMinorTendency(
            int viewer, EmpireCompleteHumanView before, NativeEmpireQueryRequest q)
        {
            int minorIndex = q.MinorEmpireIndex.Value;
            string axisNameRaw = q.AxisName.Trim();

            IdeologicalAxisDefinition axisDef = null;
            bool lookedUp = false;
            if (!MainThreadWork.TryRun(() =>
            {
                var db = Databases.GetDatabase<IdeologicalAxisDefinition>(false);
                axisDef = ResolveIdeologicalAxisDefinition(db, axisNameRaw);
                lookedUp = true;
            }, MainThreadWork.DefaultTimeoutMs, out _) || !lookedUp)
            {
                return FailEmpirePreview(q, "DispatchUnavailable");
            }
            if (axisDef == null)
                return FailEmpirePreview(q, "DefinitionNotFound");

            bool? ReadAxis(AIMinorEmpire minor)
            {
                bool? result=null;
                var axes=minor?.IdeologicalAxisInfo;
                if (axes == null) return null;
                foreach (var axis in axes)
                {
                    if (axis.AxisName != axisDef.Name) continue;
                    if (result.HasValue) return null;
                    result=axis.IsActive;
                }
                return result;
            }
            bool? isAxisActive = null;
            bool foundMinor = PreviewLockRetry.TryWorkerLocked(() =>
            {
                if (!LiveFindKnownMinor(viewer, minorIndex, q.Turn, q.LoadId, out var minor)) return false;
                isAxisActive=ReadAxis(minor);
                return true;
            }, out bool minorBusy, q.LoadId);
            if (!foundMinor)
                return FailEmpirePreview(q, minorBusy ? "DispatchUnavailable" : "OutOfScope");

            if (isAxisActive != true)
            {
                return FinalizeResponse(before, viewer, q, new NativeEmpireQueryResponse
                {
                    Selection = q,
                    MinorTendency = new MinorTendencyPreviewDto
                    {
                        MinorEmpireIndex = minorIndex,
                        AxisName = axisDef.Name.ToString(),
                        IsAxisActive = isAxisActive
                    }
                });
            }

            bool Current() => CityRead.Locked(() =>
                LiveFindKnownMinor(viewer, minorIndex, q.Turn, q.LoadId, out var live) && ReadAxis(live)==true);

            var req = new RequestMinorFactionOrientationTendency
            {
                AxisName = axisDef.Name,
                LocalEmpireIndex = viewer,
                MinorEmpireIndex = minorIndex
            };

            if (!ReadWithTransientRetry(req, q.Turn, q.LoadId, Current, out string status))
                return FailEmpirePreview(q, status);

            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: false, fresh: true);
            if (after == null || after.Meta == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return FailEmpirePreview(q, "Stale");

            var payload = new MinorTendencyPreviewDto
            {
                MinorEmpireIndex = minorIndex,
                AxisName = axisDef.Name.ToString(),
                IsAxisActive = isAxisActive,
                CurrentAxisValue = (int?)req.CurrentAxisValue,
                TargetAxisValue = (int?)req.TargetAxisValue,
                LocalEmpireAxisValue = (int?)req.LocalEmpireAxisValue
            };

            if (req.InfluencingEmpires != null && req.InfluencingEmpiresCount >= 0 &&
                req.InfluencingEmpiresCount <= req.InfluencingEmpires.Length)
            {
                int count = req.InfluencingEmpiresCount;
                payload.KnownInfluencingEmpires = new List<int>();
                var seen = new HashSet<int>();
                for (int i = 0; i < count; i++)
                {
                    int emp = req.InfluencingEmpires[i];
                    if (emp < 0 || !seen.Add(emp)) continue;
                    if (emp != viewer &&
                        (!EmpirePreviewChecks.KnowsMajor(before, emp) || !EmpirePreviewChecks.KnowsMajor(after, emp)))
                        continue;
                    payload.KnownInfluencingEmpires.Add(emp);
                }
            }

            var resp = new NativeEmpireQueryResponse
            {
                Selection = q,
                SandboxFrame = after.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = "Completed",
                MinorTendency = payload
            };
            return EmpirePreviewChecks.SafeResponse(before, after, q, resp)
                ? resp
                : FailEmpirePreview(q, "Stale");
        }

        // =========================================================================
        // 16. minor_treaty_effects -> RequestMinorTreatyEffectEvaluation
        // =========================================================================
        private static NativeEmpireQueryResponse InspectMinorTreatyEffects(
            int viewer, EmpireCompleteHumanView before, NativeEmpireQueryRequest q)
        {
            int minorIndex = q.MinorEmpireIndex.Value;
            if (!TryParseMinorTreaty(q.MinorTreatyName, out var treaty))
                return FailEmpirePreview(q, "InvalidRequest", "UnknownTreatyDefinition: unrecognized minor treaty name.");

            bool treatyFound = false;
            WorkingEffectEvaluation workOut = null;
            bool minorKnown = PreviewLockRetry.TryMainThreadLocked(() =>
            {
                treatyFound = false;
                workOut = null;
                if (!LiveFindKnownMinor(viewer, minorIndex, q.Turn, q.LoadId, out var minor))
                    return false;
                PatronageDefinition patronageDef = minor.PatronageDefinition;
                if (patronageDef != null && patronageDef.GetTreatyDefinition(treaty) != null)
                {
                    treatyFound = true;
                    workOut = new WorkingEffectEvaluation();
                }
                return true;
            }, out bool minorBusy, out bool minorDispatchBusy, q.LoadId);
            if (!minorKnown)
                return FailEmpirePreview(q, (minorBusy || minorDispatchBusy) ? "DispatchUnavailable" : "OutOfScope",
                    (minorBusy || minorDispatchBusy)
                        ? "DispatchUnavailable: minor faction lookup timed out or sandbox busy."
                        : "MinorFactionOutOfScope: minor faction is not known to this viewer.");
            if (!treatyFound || workOut == null)
                return FailEmpirePreview(q, "DefinitionNotFound", "UnknownTreatyDefinition: treaty is not defined on this minor faction's patronage definition.");

            bool Current()
            {
                PatronageDefinition curPat = null;
                bool ok = CityRead.Locked(() =>
                {
                    if (!LiveFindKnownMinor(viewer, minorIndex, q.Turn, q.LoadId, out var m))
                        return false;
                    curPat = m.PatronageDefinition;
                    return true;
                });
                return ok && curPat != null && curPat.GetTreatyDefinition(treaty) != null;
            }

            var req = new RequestMinorTreatyEffectEvaluation
            {
                MinorFactionIndex = minorIndex,
                MajorEmpireIndex = viewer,
                Treaty = treaty,
                Output = workOut
            };

            if (!ReadWithTransientRetry(req, q.Turn, q.LoadId, Current, out string status))
                return FailEmpirePreview(q, status, "MinorTreatyPreviewFailed: " + status);

            List<string> lines = null;
            bool filled = false;
            if (!MainThreadWork.TryRun(() =>
            {
                if (!SandboxManager.IsStarted || !SnapshotSyncHook.MatchesLoad(q.LoadId)) return;
                var eval = new EffectEvaluation();
                workOut.FillOutputEvaluation(ref eval);
                lines = ExtractEffectEvaluationLines(eval);
                filled = true;
            }, MainThreadWork.DefaultTimeoutMs, out _) || !filled)
            {
                return FailEmpirePreview(q, "Stale", "MinorTreatyPreviewStale: snapshot changed while evaluating treaty effects.");
            }

            return FinalizeResponse(before, viewer, q, new NativeEmpireQueryResponse
            {
                Selection = q,
                MinorTreatyEffects = new MinorTreatyEffectsPreviewDto
                {
                    MinorEmpireIndex = minorIndex,
                    TreatyName = treaty.ToString(),
                    EffectLines = lines ?? new List<string>()
                }
            });
        }

        // =========================================================================
        // 17. unit_properties -> RequestUnitPropertiesEvaluation
        // =========================================================================
        private static NativeEmpireQueryResponse InspectUnitProperties(
            int viewer, EmpireCompleteHumanView before, NativeEmpireQueryRequest q)
        {
            var unitProps = new UnitPropertiesEvaluation();
            RequestUnitPropertiesEvaluation req;
            Func<bool> current;
            bool isInstanceMode = q.UnitGuid.HasValue;
            ulong? effectiveContextGuid = null;
            string resolvedDefName = null;

            if (isInstanceMode)
            {
                ulong unitGuid = q.UnitGuid.Value;
                current = () => CityRead.Locked(() => LiveOwnsUnit(viewer, unitGuid, q.Turn, q.LoadId));
                if (!PreviewLockRetry.TryWorkerLocked(() => LiveOwnsUnit(viewer, unitGuid, q.Turn, q.LoadId), out bool unitBusy, q.LoadId))
                    return FailEmpirePreview(q, unitBusy ? "DispatchUnavailable" : "OutOfScope");

                req = new RequestUnitPropertiesEvaluation
                {
                    UnitGuid = new SimulationEntityGUID(unitGuid),
                    UnitProperties = unitProps
                };
            }
            else
            {
                string defName = q.DefinitionName.Trim();
                UnitDefinition unitDef = null;
                bool lookedUp = false;
                if (!MainThreadWork.TryRun(() =>
                {
                    var db = Databases.GetDatabase<ConstructibleDefinition>(false);
                    if (db != null && db.TryGetValue(new StaticString(defName), out var found))
                        unitDef = found as UnitDefinition;
                    if (unitDef == null)
                    {
                        var uDb = Databases.GetDatabase<UnitDefinition>(false);
                        if (uDb != null && uDb.TryGetValue(new StaticString(defName), out var direct))
                            unitDef = direct;
                    }
                    lookedUp = true;
                }, MainThreadWork.DefaultTimeoutMs, out _) || !lookedUp)
                {
                    return FailEmpirePreview(q, "DispatchUnavailable");
                }
                if (unitDef == null)
                    return FailEmpirePreview(q, "DefinitionNotFound");

                resolvedDefName = unitDef.Name.ToString();
                ulong ctxGuid = 0UL;
                bool ctxValid = PreviewLockRetry.TryWorkerLocked(() =>
                {
                    ctxGuid = 0UL;
                    if (!LiveInScope(viewer, q.Turn, q.LoadId, out var me))
                        return false;
                    if (q.SettlementGuid.HasValue)
                    {
                        if (!LiveOwnsSettlement(viewer, q.SettlementGuid.Value, q.Turn, q.LoadId))
                            return false;
                        ctxGuid = q.SettlementGuid.Value;
                        return true;
                    }
                    if (q.ContextGuid.HasValue)
                    {
                        ulong c = q.ContextGuid.Value;
                        if (c != (ulong)me.SimulationEntityGUID && !LiveOwnsSettlement(viewer, c, q.Turn, q.LoadId))
                            return false;
                        ctxGuid = c;
                        return true;
                    }
                    ctxGuid = (ulong)me.SimulationEntityGUID;
                    return ctxGuid != 0UL;
                }, out bool ctxBusy, q.LoadId);
                if (!ctxValid)
                    return FailEmpirePreview(q, ctxBusy ? "DispatchUnavailable" : "OutOfScope");

                effectiveContextGuid = ctxGuid;
                current = () => CityRead.Locked(() =>
                {
                    if (!LiveInScope(viewer, q.Turn, q.LoadId, out var me))
                        return false;
                    return ctxGuid == (ulong)me.SimulationEntityGUID ||
                           LiveOwnsSettlement(viewer, ctxGuid, q.Turn, q.LoadId);
                });

                req = new RequestUnitPropertiesEvaluation
                {
                    UnitDefinition = unitDef,
                    ContextGuid = new SimulationEntityGUID(ctxGuid),
                    UnitProperties = unitProps
                };
            }

            if (!ReadWithTransientRetry(req, q.Turn, q.LoadId, current, out string status))
                return FailEmpirePreview(q, status);

            var payload = new UnitPropertiesPreviewDto
            {
                UnitGuid = isInstanceMode ? q.UnitGuid : null,
                DefinitionName = isInstanceMode
                    ? (req.UnitDefinition != null ? StaticStringOrNull(req.UnitDefinition.Name) : null)
                    : resolvedDefName,
                ContextGuid = isInstanceMode ? null : effectiveContextGuid,
                IsAir = isInstanceMode ? (bool?)unitProps.IsAir : null,
                IsNaval = isInstanceMode ? (bool?)unitProps.IsNaval : null,
                IsVehicle = isInstanceMode ? (bool?)unitProps.IsVehicle : null,
                HealthRatioExact = NativeValue.Exact(unitProps.HealthRatio),
                HitPointsExact = NativeValue.Exact(unitProps.HitPoints),
                HealthRegenExact = NativeValue.Exact(unitProps.HealthRegen),
                BaseStrengthExact = NativeValue.Exact(unitProps.BaseStrength),
                CombatStrengthExact = NativeValue.Exact(unitProps.CombatStrength),
                MovementRatioExact = NativeValue.Exact(unitProps.MovementRatio),
                LandSpeedExact = NativeValue.Exact(unitProps.LandSpeed),
                NavalSpeedExact = NativeValue.Exact(unitProps.NavalSpeed),
                AttackRangeExact = NativeValue.Exact(unitProps.AttackRange),
                VeterancyExact = NativeValue.Exact(unitProps.Veterancy),
                AntiAirCombatStrengthExact = NativeValue.Exact(unitProps.AntiAirCombatStrength),
                UnitUpkeepExact = NativeValue.Exact(unitProps.UnitUpkeep),
                PopCost = UnitPropertiesSnapshot.ReadUnitPopCost(req.UnitDefinition),
                HealthRegenAfterBattleExact = NativeValue.Exact(unitProps.HealthRegenAfterBattle),
                LostAtSeaDamageRatioExact = NativeValue.Exact(unitProps.LostAtSeaDamageRatio),
                TrespassingDamageRatioExact = NativeValue.Exact(unitProps.TrespassingDamageRatio),
                SpyHuntDamageRatioExact = NativeValue.Exact(unitProps.SpyHuntDamageRatio),
                AttritionDamageRatioExact = NativeValue.Exact(unitProps.AttritionDamageRatio),
                HitPointsNetExact = NativeValue.Exact(unitProps.HitPointsNet),
                RemainingHitPointsExact = NativeValue.Exact(unitProps.RemainingHitPoints),
                MissingHitPointsExact = NativeValue.Exact(unitProps.MissingHitPoints),
                StealthValueExact = NativeValue.Exact(unitProps.StealthValue),
                StealthMaxExact = NativeValue.Exact(unitProps.StealthMax),
                StealthRegenExact = NativeValue.Exact(unitProps.StealthRegen),
                StealthDetectionExact = NativeValue.Exact(unitProps.StealthDetection),
                UnitsKilledExact = NativeValue.Exact(unitProps.UnitsKilled),
                VisionRangeExact = NativeValue.Exact(unitProps.VisionRange),
                HealthRegenBreakdown = isInstanceMode
                    ? MapBreakdownLines(req.UnitHealthRegenBreakdown)
                    : new List<NativeBreakdownLineDto>()
            };

            return FinalizeResponse(before, viewer, q, new NativeEmpireQueryResponse
            {
                Selection = q,
                UnitProperties = payload
            });
        }

        // =========================================================================
        // 18. unit_veterancy -> RequestVeterancyEvaluation
        // =========================================================================
        private static NativeEmpireQueryResponse InspectUnitVeterancy(
            int viewer, EmpireCompleteHumanView before, NativeEmpireQueryRequest q)
        {
            ulong unitGuid = q.UnitGuid.Value;
            bool Current() => CityRead.Locked(() => LiveOwnsUnit(viewer, unitGuid, q.Turn, q.LoadId));
            if (!PreviewLockRetry.TryWorkerLocked(() => LiveOwnsUnit(viewer, unitGuid, q.Turn, q.LoadId), out bool vetBusy, q.LoadId))
                return FailEmpirePreview(q, vetBusy ? "DispatchUnavailable" : "OutOfScope");

            // RequestVeterancyEvaluation..ctor() allocates two WorkingEffectEvaluation instances
            // which read Databases.GetDatabase<DescriptorEvaluation>, so construct on main thread.
            RequestVeterancyEvaluation req = null;
            bool allocated = false;
            if (!MainThreadWork.TryRun(() =>
            {
                req = new RequestVeterancyEvaluation
                {
                    Guid = new SimulationEntityGUID(unitGuid)
                };
                allocated = true;
            }, MainThreadWork.DefaultTimeoutMs, out _) || !allocated || req == null)
            {
                return FailEmpirePreview(q, "DispatchUnavailable");
            }

            if (!ReadWithTransientRetry(req, q.Turn, q.LoadId, Current, out string status))
                return FailEmpirePreview(q, status);

            List<string> appliedLines = null;
            List<string> nextLines = null;
            bool filled = false;
            if (!MainThreadWork.TryRun(() =>
            {
                if (!SandboxManager.IsStarted || !SnapshotSyncHook.MatchesLoad(q.LoadId)) return;
                var appliedEval = new EffectEvaluation();
                var nextEval = new EffectEvaluation();
                req.AlreadyAppliedEffects?.FillOutputEvaluation(ref appliedEval);
                req.NextEffectToBeUnlocked?.FillOutputEvaluation(ref nextEval);
                appliedLines = ExtractEffectEvaluationLines(appliedEval);
                nextLines = ExtractEffectEvaluationLines(nextEval);
                filled = true;
            }, MainThreadWork.DefaultTimeoutMs, out _) || !filled)
            {
                return FailEmpirePreview(q, "Stale");
            }

            var payload = new UnitVeterancyPreviewDto
            {
                UnitGuid = unitGuid,
                CurrentVeterancyLevelExact = NativeValue.Exact(req.CurrentVeterancyLevel),
                IsMaxLevel = (bool?)req.IsMaxLevel,
                LowerExperienceThresholdExact = NativeValue.Exact(req.LowerExperienceThreshold),
                UpperExperienceThresholdExact = NativeValue.Exact(req.UpperExperienceThreshold),
                CurrentExperienceExact = NativeValue.Exact(req.CurrentExperience),
                AlreadyAppliedEffects = appliedLines ?? new List<string>(),
                NextEffectsToUnlock = nextLines ?? new List<string>()
            };

            return FinalizeResponse(before, viewer, q, new NativeEmpireQueryResponse
            {
                Selection = q,
                UnitVeterancy = payload
            });
        }

        // =========================================================================
        // 19. status_effects -> RequestStatusInfosEffectsEvaluation
        // =========================================================================
        private static bool LiveCollectOwnedStatusTargets(
            int viewer, ulong entityGuid, int turn, string loadId, List<ulong> targetGuids)
        {
            targetGuids.Clear();
            if (!LiveOwnsEntity(viewer, entityGuid, turn, loadId) ||
                !LiveInScope(viewer, turn, loadId, out var me))
                return false;

            var seen = new HashSet<ulong>();
            if (seen.Add(entityGuid))
                targetGuids.Add(entityGuid);

            // Include child districts if own settlement (mirrors SimulationEvaluator.Evaluate).
            if (LiveTryFindOwnSettlement(viewer, entityGuid, turn, loadId, out var ownSett))
            {
                if (ownSett.Districts != null)
                {
                    for (int i = 0; i < ownSett.Districts.Length; i++)
                    {
                        ulong dGuid = ownSett.Districts[i].SimulationEntityGUID;
                        if (dGuid != 0UL && seen.Add(dGuid))
                            targetGuids.Add(dGuid);
                    }
                }
                if (LateWarL1Pools.TryGetDistrictInfoPool(out var l1DistPool, out int l1DistCap))
                {
                    int distFrame0 = l1DistPool.Frame;
                    if (distFrame0 < 0) return false;
                    for (int i = 0; i < l1DistCap; i++)
                    {
                        var d = l1DistPool[i];
                        if (d.PoolAllocationIndex == i &&
                            d.EmpireIndex == viewer &&
                            (ulong)d.SettlementSimulationEntityGUID == entityGuid &&
                            (ulong)d.SimulationEntityGUID != 0UL &&
                            seen.Add((ulong)d.SimulationEntityGUID))
                            targetGuids.Add((ulong)d.SimulationEntityGUID);
                    }
                    if (l1DistPool.Frame != distFrame0) return false;
                }
                else
                {
                    var frame = UISnapshots.GameSnapshot?.PresentationData;
                    if (frame != null && frame.DistrictInfo.Data != null && frame.DistrictInfo.Length > 0)
                    {
                        int len = Math.Min(frame.DistrictInfo.Length, frame.DistrictInfo.Data.Length);
                        for (int i = 0; i < len; i++)
                        {
                            var d = frame.DistrictInfo[i];
                            if (d.PoolAllocationIndex == i &&
                                d.EmpireIndex == viewer &&
                                (ulong)d.SettlementSimulationEntityGUID == entityGuid &&
                                (ulong)d.SimulationEntityGUID != 0UL &&
                                seen.Add((ulong)d.SimulationEntityGUID))
                                targetGuids.Add((ulong)d.SimulationEntityGUID);
                        }
                    }
                }
            }

            // Include child units if own army (mirrors SimulationEvaluator.Evaluate).
            if (me.Armies != null)
            {
                for (int i = 0; i < me.Armies.Length; i++)
                {
                    var army = me.Armies[i];
                    if (army == null || army.EmpireIndex != viewer ||
                        (ulong)army.SimulationEntityGUID != entityGuid || army.Units == null)
                        continue;
                    for (int u = 0; u < army.Units.Length; u++)
                    {
                        ulong uGuid = (ulong)army.Units[u].SimulationEntityGUID;
                        if (uGuid != 0UL && seen.Add(uGuid))
                            targetGuids.Add(uGuid);
                    }
                }
            }

            // Include child air units if own squadron (mirrors SimulationEvaluator.Evaluate).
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
                        (ulong)sq.SimulationEntityGUID != entityGuid || sq.AirUnitIndexes == null)
                        continue;
                    for (int u = 0; u < sq.AirUnitIndexes.Length; u++)
                    {
                        int uIdx = sq.AirUnitIndexes[u];
                        if (uIdx < 0 || uIdx >= l1SuCap) continue;
                        var su = l1SuPool[uIdx];
                        if (su.PoolAllocationIndex == uIdx && !su.DuplicateInfo &&
                            su.UnitGUID != 0UL &&
                            (ulong)su.UnitInfo.SimulationEntityGUID == su.UnitGUID &&
                            su.UnitInfo.EmpireIndex == viewer &&
                            seen.Add(su.UnitGUID))
                            targetGuids.Add(su.UnitGUID);
                    }
                }
                if (l1SqPool.Frame != sqFrame0 || l1SuPool.Frame != suFrame0) return false;
            }
            else
            {
                var uiFrame = UISnapshots.GameSnapshot?.PresentationData;
                if (uiFrame != null && uiFrame.SquadronInfo.Data != null && uiFrame.SquadronUnitInfo.Data != null &&
                    uiFrame.SquadronInfo.Length > 0 && uiFrame.SquadronUnitInfo.Length > 0)
                {
                    int sqCount = Math.Min(uiFrame.SquadronInfo.Length, uiFrame.SquadronInfo.Data.Length);
                    int suCount = Math.Min(uiFrame.SquadronUnitInfo.Length, uiFrame.SquadronUnitInfo.Data.Length);
                    for (int i = 0; i < sqCount; i++)
                    {
                        var sq = uiFrame.SquadronInfo[i];
                        if (sq.PoolAllocationIndex != i || sq.EmpireIndex != viewer ||
                            (ulong)sq.SimulationEntityGUID != entityGuid || sq.AirUnitIndexes == null)
                            continue;
                        for (int u = 0; u < sq.AirUnitIndexes.Length; u++)
                        {
                            int uIdx = sq.AirUnitIndexes[u];
                            if (uIdx < 0 || uIdx >= suCount) continue;
                            var su = uiFrame.SquadronUnitInfo[uIdx];
                            if (su.PoolAllocationIndex == uIdx && !su.DuplicateInfo &&
                                su.UnitGUID != 0UL &&
                                (ulong)su.UnitInfo.SimulationEntityGUID == su.UnitGUID &&
                                su.UnitInfo.EmpireIndex == viewer &&
                                seen.Add(su.UnitGUID))
                                targetGuids.Add(su.UnitGUID);
                        }
                    }
                }
            }

            return true;
        }

        private static NativeEmpireQueryResponse InspectStatusEffects(
            int viewer, EmpireCompleteHumanView before, NativeEmpireQueryRequest q)
        {
            ulong entityGuid = q.EntityGuid.Value;
            var targetGuids = new List<ulong>();
            if (!PreviewLockRetry.TryWorkerLocked(() => LiveCollectOwnedStatusTargets(viewer, entityGuid, q.Turn, q.LoadId, targetGuids), out bool statusBusy, q.LoadId))
                return FailEmpirePreview(q, statusBusy ? "DispatchUnavailable" : "OutOfScope");

            var categories = new List<StaticString>();
            RequestStatusInfosEffectsEvaluation req = null;
            StatusEvaluations[] outputs = null;
            WorkingCostModifiersEvaluation[] costOutputs = null;
            bool prepared = false;

            if (!MainThreadWork.TryRun(() =>
            {
                var statusDb = Databases.GetDatabase<StatusDefinition>(false);
                var statusCategoryDb = Databases.GetDatabase<StatusCategory>(false);
                var seenCat = new HashSet<string>(StringComparer.Ordinal);
                for (int t = 0; t < targetGuids.Count; t++)
                {
                    var active = SandboxAccess.ExtractActiveStatuses(targetGuids[t]);
                    for (int s = 0; s < active.Count; s++)
                    {
                        var row = active[s];
                        if (row == null) continue;
                        StaticString defKey = string.IsNullOrEmpty(row.DefinitionName)
                            ? StaticString.Empty
                            : new StaticString(row.DefinitionName);
                        StaticString catName = StaticString.Empty;
                        if (statusDb != null && !StaticString.IsNullOrEmpty(defKey) &&
                            statusDb.TryGetValue(defKey, out var def) &&
                            def != null && !StaticString.IsNullOrEmpty(def.Category.ElementName))
                        {
                            catName = def.Category.ElementName;
                        }
                        else if (!string.IsNullOrEmpty(row.CategoryName))
                        {
                            catName = new StaticString(row.CategoryName);
                        }
                        if (StaticString.IsNullOrEmpty(catName)) continue;
                        if (SandboxAccess.IsStatusCategoryHidden(catName, defKey, statusCategoryDb, statusDb))
                            continue;
                        if (seenCat.Add(catName.ToString()))
                            categories.Add(catName);
                    }
                }

                if (categories.Count > 0)
                {
                    int n = categories.Count;
                    var catList = new ListOfStruct<StaticString>(n);
                    outputs = new StatusEvaluations[n];
                    costOutputs = new WorkingCostModifiersEvaluation[n];
                    for (int i = 0; i < n; i++)
                    {
                        StaticString ss = categories[i];
                        catList.Add(ref ss);
                        outputs[i] = new StatusEvaluations();
                        costOutputs[i] = new WorkingCostModifiersEvaluation();
                    }
                    req = new RequestStatusInfosEffectsEvaluation
                    {
                        EntityGuid = new SimulationEntityGUID(entityGuid),
                        StatusCategories = catList,
                        Outputs = outputs,
                        CostModifierOutputs = costOutputs
                    };
                }
                prepared = true;
            }, MainThreadWork.DefaultTimeoutMs, out _) || !prepared)
            {
                return FailEmpirePreview(q, "DispatchUnavailable");
            }

            if (categories.Count == 0)
            {
                return FinalizeResponse(before, viewer, q, new NativeEmpireQueryResponse
                {
                    Selection = q,
                    StatusEffects = new StatusEffectsPreviewDto
                    {
                        EntityGuid = entityGuid
                    }
                });
            }

            bool Current() => CityRead.Locked(() => LiveOwnsEntity(viewer, entityGuid, q.Turn, q.LoadId));
            if (!ReadWithTransientRetry(req, q.Turn, q.LoadId, Current, out string status))
                return FailEmpirePreview(q, status);

            var payload = new StatusEffectsPreviewDto
            {
                EntityGuid = entityGuid
            };
            bool filled = false;
            if (!MainThreadWork.TryRun(() =>
            {
                if (!SandboxManager.IsStarted || !SnapshotSyncHook.MatchesLoad(q.LoadId)) return;
                for (int i = 0; i < categories.Count; i++)
                {
                    var catDto = new StatusCategoryEffectsDto
                    {
                        CategoryName = categories[i].ToString()
                    };
                    if (outputs[i]?.LocalizedEffects != null)
                    {
                        for (int e = 0; e < outputs[i].LocalizedEffects.Count; e++)
                        {
                            string line = outputs[i].LocalizedEffects[e];
                            if (!string.IsNullOrEmpty(line))
                                catDto.LocalizedEffects.Add(line);
                        }
                    }
                    if (costOutputs[i] != null)
                    {
                        var costCol = new LocalizedCostModifierLineCollection();
                        costOutputs[i].FillOutput(ref costCol);
                        catDto.CostModifierLines = ExtractCostModifierLines(costCol);
                    }
                    payload.Categories.Add(catDto);
                }
                filled = true;
            }, MainThreadWork.DefaultTimeoutMs, out _) || !filled)
            {
                return FailEmpirePreview(q, "Stale");
            }

            return FinalizeResponse(before, viewer, q, new NativeEmpireQueryResponse
            {
                Selection = q,
                StatusEffects = payload
            });
        }
    }
}
