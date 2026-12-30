using System;
using System.Collections.Generic;
using Math = System.Math;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Framework.Localization;
using Amplitude.Framework.Simulation.Description;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private static NativeExtraQueryResponse InspectConstructibleEffects(
            int viewer, EmpireCompleteHumanView before, NativeExtraQueryRequest q)
        {
            string requestedName = (q.ConstructibleName ?? string.Empty).Trim();
            string requestedFaction = string.IsNullOrWhiteSpace(q.FactionDefinitionName) ? null : q.FactionDefinitionName.Trim();
            if (requestedName.Length == 0) return FailExtraPreview(q, "InvalidRequest", "InvalidConstructibleName: constructible name is required.");

            int turn = q.Turn.Value;
            ulong? settlementGuid = q.SettlementGuid;
            if (settlementGuid.HasValue && !TryCheckScopeLockedWithRetry(() =>
                    LiveOwnsSettlement(viewer, settlementGuid.Value, turn, q.LoadId), out bool busy))
                return FailExtraPreview(q, busy ? "DispatchUnavailable" : "OutOfScope");

            ConstructibleDefinition definition = null;
            FactionDefinition factionDef = null;
            WorkingEffectEvaluation workOut = null;
            WorkingCostModifiersEvaluation costWork = null;
            bool hiddenWonder = false;
            bool prepared = false;
            if (!MainThreadWork.TryRun(() =>
            {
                definition = ResolveConstructibleDefinition(requestedName);
                if (definition is ArtificialWonderDefinition wonder &&
                    !SandboxWondersL1Access.ReadVisibleClaim(viewer, wonder.Name, out _, out _))
                { hiddenWonder = true; definition = null; }
                if (definition != null && requestedFaction != null)
                {
                    var fDb = Databases.GetDatabase<FactionDefinition>(false);
                    if (fDb != null) fDb.TryGetValue(new StaticString(requestedFaction), out factionDef);
                }
                workOut = new WorkingEffectEvaluation();
                costWork = new WorkingCostModifiersEvaluation();
                prepared = true;
            }, MainThreadWork.DefaultTimeoutMs, out _) || !prepared)
                return FailExtraPreview(q, "DispatchUnavailable");

            if (hiddenWonder || definition == null)
                return FailExtraPreview(q, "DefinitionNotFound", "DefinitionNotFound: constructible definition was not found.");
            if (requestedFaction != null && factionDef == null) return FailExtraPreview(q, "DefinitionNotFound", "DefinitionNotFound: requested faction definition was not found.");

            var req = new RequestConstructibleEffectEvaluation
            {
                DatatableElement = definition,
                ContextGuid = settlementGuid.HasValue ? new SimulationEntityGUID(settlementGuid.Value) : SimulationEntityGUID.Zero,
                FactionDefinition = factionDef,
                Output = workOut,
                CostModifierOutput = costWork
            };

            bool Current() => CityRead.Locked(() =>
                LiveInScope(viewer, turn, q.LoadId, out _) &&
                (!settlementGuid.HasValue || LiveOwnsSettlement(viewer, settlementGuid.Value, turn, q.LoadId)));

            if (!ReadWithTransientRetry(req, turn, q.LoadId, Current, out string status))
                return FailExtraPreview(q, status);

            ConstructibleEffectsPreviewDto dto = null;
            bool filled = false;
            if (!MainThreadWork.TryRun(() =>
            {
                if (!SandboxManager.IsStarted || !SnapshotSyncHook.MatchesLoad(q.LoadId)) return;
                var eval = new EffectEvaluation();
                var costCol = new LocalizedCostModifierLineCollection();
                workOut.FillOutputEvaluation(ref eval);
                costWork.FillOutput(ref costCol);
                ExtractSeparateEffectEvaluationLines(eval, out var simple, out var fx, out var brk);
                dto = new ConstructibleEffectsPreviewDto
                {
                    DefinitionName = StaticStringOrNull(definition.Name) ?? requestedName,
                    ContextSettlementGuid = settlementGuid,
                    FactionDefinitionName = factionDef != null ? StaticStringOrNull(factionDef.Name) : null,
                    SimpleEffectLines = simple ?? new List<string>(),
                    EffectLines = fx ?? new List<string>(),
                    Conditions = CopyCountedStrings(eval.Conditions, eval.ConditionCount),
                    ConditionIndexPerEffect = CopyCountedInts(eval.ConditionIndexPerEffect, eval.EffectCount),
                    BreakdownLines = brk ?? new List<string>(),
                    CostModifierLines = ExtractCostModifierLines(costCol) ?? new List<string>()
                };
                filled = true;
            }, MainThreadWork.DefaultTimeoutMs, out _) || !filled || dto == null)
                return FailExtraPreview(q, "Stale");

            return FinalizeExtraPreview(before, viewer, q, new NativeExtraQueryResponse
            {
                Selection = q,
                ConstructibleEffects = dto
            });
        }

        private static NativeExtraQueryResponse InspectStatusEffectsPreview(
            int viewer, EmpireCompleteHumanView before, NativeExtraQueryRequest q)
        {
            string requestedName = (q.StatusDefinitionName ?? string.Empty).Trim();
            if (requestedName.Length == 0 || !q.StatusDuration.HasValue || q.StatusDuration.Value < 0 || q.StatusDuration.Value > NativeExtrasChecks.MaxStatusPreviewDuration)
                return FailExtraPreview(q, "InvalidRequest", "InvalidStatusPreviewRequest: status name must be non-empty and duration in 0.." + NativeExtrasChecks.MaxStatusPreviewDuration + ".");
            int duration = q.StatusDuration.Value;

            int turn = q.Turn.Value;
            StaticString resolvedName = StaticString.Empty;
            bool found = false;
            StatusEvaluations output = null;
            WorkingCostModifiersEvaluation costWork = null;
            bool prepared = false;
            if (!MainThreadWork.TryRun(() =>
            {
                var db = Databases.GetDatabase<StatusDefinition>(false);
                if (db != null)
                {
                    if (db.TryGetValue(new StaticString(requestedName), out StatusDefinition exact) && exact != null)
                    { resolvedName = exact.Name; found = true; }
                    else
                    {
                        foreach (StatusDefinition item in db)
                        {
                            if (item != null && !StaticString.IsNullOrEmpty(item.Name) &&
                                string.Equals(item.Name.ToString(), requestedName, StringComparison.OrdinalIgnoreCase))
                            { resolvedName = item.Name; found = true; break; }
                        }
                    }
                }
                output = new StatusEvaluations { LocalizedEffects = new List<string>() };
                costWork = new WorkingCostModifiersEvaluation();
                prepared = true;
            }, MainThreadWork.DefaultTimeoutMs, out _) || !prepared)
                return FailExtraPreview(q, "DispatchUnavailable");

            if (!found)
            {
                return FinalizeExtraPreview(before, viewer, q, new NativeExtraQueryResponse
                {
                    Selection = q,
                    StatusPreview = new StatusInfosEffectsPreviewDto
                    {
                        StatusDefinitionName = requestedName,
                        StatusDuration = duration,
                        Found = false
                    }
                });
            }

            var req = new RequestStatusInfosEffectsPreview
            {
                StatusDefinitionName = resolvedName,
                StatusDuration = duration,
                Output = output,
                CostModifierOutput = costWork
            };

            bool Current() => CityRead.Locked(() => LiveInScope(viewer, turn, q.LoadId, out _));
            if (!ReadWithTransientRetry(req, turn, q.LoadId, Current, out string status))
                return FailExtraPreview(q, status);

            List<string> costLines = null;
            bool filled = false;
            if (!MainThreadWork.TryRun(() =>
            {
                if (!SandboxManager.IsStarted || !SnapshotSyncHook.MatchesLoad(q.LoadId)) return;
                var costCol = new LocalizedCostModifierLineCollection();
                costWork.FillOutput(ref costCol);
                costLines = ExtractCostModifierLines(costCol);
                filled = true;
            }, MainThreadWork.DefaultTimeoutMs, out _) || !filled)
                return FailExtraPreview(q, "Stale");

            return FinalizeExtraPreview(before, viewer, q, new NativeExtraQueryResponse
            {
                Selection = q,
                StatusPreview = new StatusInfosEffectsPreviewDto
                {
                    StatusDefinitionName = StaticStringOrNull(resolvedName) ?? requestedName,
                    StatusDuration = duration,
                    Found = true,
                    LocalizedEffects = output.LocalizedEffects != null ? new List<string>(output.LocalizedEffects) : new List<string>(),
                    CostModifierLines = costLines ?? new List<string>()
                }
            });
        }

        private static NativeExtraQueryResponse InspectUnlockEmpireBonus(
            int viewer, EmpireCompleteHumanView before, NativeExtraQueryRequest q)
        {
            string requestedName = (q.DescriptorName ?? string.Empty).Trim();
            if (requestedName.Length == 0) return FailExtraPreview(q, "InvalidRequest", "InvalidDescriptorName: descriptor name is required.");

            int turn = q.Turn.Value;
            StaticString descName = new StaticString(requestedName);
            bool found = false;
            WorkingEffectEvaluation workOut = null;
            bool prepared = false;
            if (!MainThreadWork.TryRun(() =>
            {
                var evalDb = Databases.GetDatabase<DescriptorEvaluation>(false);
                var descDb = Databases.GetDatabase<Descriptor>(false);
                if (evalDb != null && evalDb.TryGetValue(descName, out DescriptorEvaluation ev) && ev != null)
                { descName = ev.Name; found = true; }
                else if (descDb != null && descDb.TryGetValue(descName, out Descriptor d) && d != null)
                { descName = d.Name; found = true; }
                workOut = new WorkingEffectEvaluation();
                prepared = true;
            }, MainThreadWork.DefaultTimeoutMs, out _) || !prepared)
                return FailExtraPreview(q, "DispatchUnavailable");

            if (!found) return FailExtraPreview(q, "DescriptorNotFound", "DescriptorNotFound: descriptor was not found in DescriptorEvaluation or Descriptor database.");

            var req = new RequestUnlockEmpireBonusEffectEvaluation
            {
                DescriptorName = descName,
                Output = workOut
            };

            bool Current() => CityRead.Locked(() => LiveInScope(viewer, turn, q.LoadId, out _));
            if (!ReadWithTransientRetry(req, turn, q.LoadId, Current, out string status))
                return FailExtraPreview(q, status);

            UnlockEmpireBonusPreviewDto dto = null;
            bool filled = false;
            if (!MainThreadWork.TryRun(() =>
            {
                if (!SandboxManager.IsStarted || !SnapshotSyncHook.MatchesLoad(q.LoadId)) return;
                var eval = new EffectEvaluation();
                workOut.FillOutputEvaluation(ref eval);
                ExtractSeparateEffectEvaluationLines(eval, out var simple, out var fx, out _);
                dto = new UnlockEmpireBonusPreviewDto
                {
                    DescriptorName = StaticStringOrNull(descName) ?? requestedName,
                    SimpleEffectLines = simple ?? new List<string>(),
                    EffectLines = fx ?? new List<string>(),
                    Conditions = CopyCountedStrings(eval.Conditions, eval.ConditionCount)
                };
                filled = true;
            }, MainThreadWork.DefaultTimeoutMs, out _) || !filled || dto == null)
                return FailExtraPreview(q, "Stale");

            return FinalizeExtraPreview(before, viewer, q, new NativeExtraQueryResponse
            {
                Selection = q,
                UnlockEmpireBonus = dto
            });
        }

        private static NativeExtraQueryResponse InspectSimEventEffects(
            int viewer, EmpireCompleteHumanView before, NativeExtraQueryRequest q)
        {
            string sourceKind = q.SourceKind;
            string sourceKey = (q.SourceKey ?? string.Empty).Trim();
            int? choiceIndex = q.ChoiceIndex;
            int turn = q.Turn.Value;
            if (!NativeExtrasChecks.IsAllowedSimEventSourceKind(sourceKind) || sourceKey.Length == 0)
                return FailExtraPreview(q, "InvalidRequest", "InvalidSimEventSource: sourceKind is not allowed or sourceKey is empty.");
            if ((sourceKind == "narrative_event" || sourceKind == "civic") && !choiceIndex.HasValue)
                return FailExtraPreview(q, "InvalidRequest", "InvalidChoiceIndex: choiceIndex is required for " + sourceKind + " previews.");

            // Load SimulationEventEffect[] strictly server-side; never accept arbitrary client effect lists.
            SimulationEventEffect[] effects = null;
            bool forbidden = false;
            bool found = false;
            WorkingEffectEvaluation workOut = null;
            WorkingCostModifiersEvaluation costWork = null;
            bool prepared = false;
            if (sourceKind == "narrative_event")
            {
                if (!ulong.TryParse(sourceKey, out ulong evGuid) || evGuid == 0UL ||
                    !EmpirePreviewChecks.OwnsNarrativeEvent(before, evGuid))
                    return FailExtraPreview(q, "OutOfScope");
                NarrativeEventDefinition evDef = null;
                if (!PreviewLockRetry.TryWorkerLocked(
                        () => LiveFindPendingNarrativeEvent(viewer, evGuid, turn, q.LoadId, out evDef),
                        out bool busy, q.LoadId) || evDef == null)
                    return FailExtraPreview(q, busy ? "DispatchUnavailable" : "OutOfScope");
                int idx = choiceIndex.Value;
                if (evDef.Choices == null || idx < 0 || idx >= evDef.Choices.Length || evDef.Choices[idx] == null)
                    return FailExtraPreview(q, "OutOfScope");
                var choiceFx = evDef.Choices[idx].NarrativeEventEffects;
                var list = new List<SimulationEventEffect>();
                if (choiceFx != null)
                {
                    for (int i = 0; i < choiceFx.Length; i++)
                        if (choiceFx[i]?.SimulationEventEffect != null)
                            list.Add(choiceFx[i].SimulationEventEffect);
                }
                effects = list.ToArray();
                found = true;
            }

            if (!MainThreadWork.TryRun(() =>
            {
                if (!found)
                    effects = LoadServerSideSimEventEffects(viewer, sourceKind, sourceKey, choiceIndex, out found, out forbidden);
                workOut = new WorkingEffectEvaluation();
                costWork = new WorkingCostModifiersEvaluation();
                prepared = true;
            }, MainThreadWork.DefaultTimeoutMs, out _) || !prepared)
                return FailExtraPreview(q, "DispatchUnavailable");

            if (forbidden) return FailExtraPreview(q, "OutOfScope", "SimEventSourceOutOfScope: requested simulation-event source or choice is outside viewer scope.");
            if (!found) return FailExtraPreview(q, "DefinitionNotFound", "DefinitionNotFound: requested simulation-event source definition was not found.");

            var req = new RequestSimulationEventEffectsEvaluation
            {
                SimulationEventEffects = effects ?? new SimulationEventEffect[0],
                EmpireIndex = viewer,
                EffectOutput = workOut,
                CostModifierOutput = costWork
            };

            bool Current() => CityRead.Locked(() =>
                LiveInScope(viewer, turn, q.LoadId, out _) &&
                (sourceKind != "narrative_event" ||
                 (ulong.TryParse(sourceKey, out ulong g) && LiveFindPendingNarrativeEvent(viewer, g, turn, q.LoadId, out _))));

            if (!ReadWithTransientRetry(req, turn, q.LoadId, Current, out string status))
                return FailExtraPreview(q, status);
            if (req.EmpireIndex != viewer) return FailExtraPreview(q, "Stale");

            SimulationEventEffectsPreviewDto dto = null;
            bool filled = false;
            if (!MainThreadWork.TryRun(() =>
            {
                if (!SandboxManager.IsStarted || !SnapshotSyncHook.MatchesLoad(q.LoadId)) return;
                var eval = new EffectEvaluation();
                var costCol = new LocalizedCostModifierLineCollection();
                workOut.FillOutputEvaluation(ref eval);
                costWork.FillOutput(ref costCol);
                ExtractSeparateEffectEvaluationLines(eval, out var simple, out var fx, out _);
                dto = new SimulationEventEffectsPreviewDto
                {
                    SourceKind = sourceKind,
                    SourceKey = sourceKey,
                    ChoiceIndex = choiceIndex,
                    SimpleEffectLines = simple ?? new List<string>(),
                    EffectLines = fx ?? new List<string>(),
                    CostModifierLines = ExtractCostModifierLines(costCol) ?? new List<string>()
                };
                filled = true;
            }, MainThreadWork.DefaultTimeoutMs, out _) || !filled || dto == null)
                return FailExtraPreview(q, "Stale");

            return FinalizeExtraPreview(before, viewer, q, new NativeExtraQueryResponse
            {
                Selection = q,
                SimEventEffects = dto
            });
        }

        private static SimulationEventEffect[] LoadServerSideSimEventEffects(
            int viewer, string sourceKind, string sourceKey, int? choiceIndex, out bool found, out bool forbidden)
        {
            found = false;
            forbidden = false;
            var key = new StaticString(sourceKey);
            switch (sourceKind)
            {
                case "civic":
                {
                    var db = Databases.GetDatabase<CivicDefinition>(false);
                    if (db == null || !db.TryGetValue(key, out CivicDefinition civic) || civic == null) return null;
                    if (!choiceIndex.HasValue)
                    { forbidden = true; return null; }
                    int idx = choiceIndex.Value;
                    if (civic.Choices == null || idx < 0 || idx >= civic.Choices.Length || civic.Choices[idx] == null)
                    { forbidden = true; return null; }
                    found = true;
                    return civic.Choices[idx].SimulationEventEffects;
                }
                case "technology":
                {
                    var db = Databases.GetDatabase<TechnologyDefinition>(false);
                    if (db == null || !db.TryGetValue(key, out TechnologyDefinition tech) || tech == null) return null;
                    found = true;
                    return tech.SimulationEventEffects;
                }
                case "faction_trait":
                {
                    var db = Databases.GetDatabase<FactionTrait>(false);
                    if (db == null || !db.TryGetValue(key, out FactionTrait trait) || trait == null) return null;
                    found = true;
                    return trait.SimulationEventEffects;
                }
                case "era":
                {
                    var db = Databases.GetDatabase<EraDefinition>(false);
                    if (db == null || !db.TryGetValue(key, out EraDefinition era) || era == null) return null;
                    found = true;
                    return era.EmpireEventEffects;
                }
                case "wonder_overall":
                case "wonder_owner":
                case "wonder_first_owner":
                {
                    var db = Databases.GetDatabase<ConstructibleDefinition>(false);
                    if (db == null || !db.TryGetValue(key, out ConstructibleDefinition cdef) ||
                        !(cdef is ArtificialWonderDefinition wonder))
                        return null;
                    if (!SandboxWondersL1Access.ReadVisibleClaim(viewer, wonder.Name, out _, out _))
                    { forbidden = true; return null; }
                    found = true;
                    if (sourceKind == "wonder_overall") return wonder.OverallSimulationEventEffects;
                    if (sourceKind == "wonder_owner") return wonder.OwnerSimulationEventEffects;
                    return wonder.FirstOwnerSimulationEventEffects;
                }
                default:
                    forbidden = true;
                    return null;
            }
        }

        internal static AllTechnologiesSnapshotDto InspectAllTechnologies(int viewer, string gameId, string loadId, int turn)
        {
            if (viewer < 0 || turn < 0 || string.IsNullOrEmpty(gameId) || string.IsNullOrEmpty(loadId))
                return null;
            var q = new NativeExtraQueryRequest
            {
                Viewer = viewer,
                GameId = gameId,
                LoadId = loadId,
                Turn = turn,
                Kind = NativeExtrasChecks.AllTechnologiesKind
            };
            var resp = InspectExtraPreview(viewer, q);
            return resp != null && resp.Succeeded == true ? resp.AllTechnologies : null;
        }

        private static NativeExtraQueryResponse InspectAllTechnologiesPreview(
            int viewer, EmpireCompleteHumanView before, NativeExtraQueryRequest q)
        {
            int turn = q.Turn.Value;
            int? majorCount = SandboxAccess.NumberOfMajorEmpires;
            if (!majorCount.HasValue || viewer < 0 || viewer >= majorCount.Value ||
                SandboxAccess.TryGetSimMajorEmpire(viewer) == null)
                return FailExtraPreview(q, "OutOfScope");

            // Force EmpireIndex strictly to viewer seat; never read an implicit viewer slot.
            var req = new RequestAllTechnologies
            {
                EmpireIndex = viewer,
                AllTechnologies = null,
                AllTechnologyEras = null
            };

            bool Current() => CityRead.Locked(() => LiveInScope(viewer, turn, q.LoadId, out _));
            if (!ReadWithTransientRetry(req, turn, q.LoadId, Current, out string status))
                return FailExtraPreview(q, status);
            if (req.EmpireIndex != viewer)
                return FailExtraPreview(q, "Stale");

            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: false, fresh: true);
            if (after?.Meta == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return FailExtraPreview(q, "Stale");

            var snap = new AllTechnologiesSnapshotDto
            {
                GameId = q.GameId,
                LoadId = q.LoadId,
                Turn = turn,
                EmpireIndex = viewer,
                SandboxFrame = after.Meta.SandboxFrame
            };

            if (req.AllTechnologyEras != null)
            {
                for (int i = 0; i < req.AllTechnologyEras.Length; i++)
                {
                    var era = req.AllTechnologyEras[i];
                    snap.Eras.Add(new TechnologyTreeEraDto
                    {
                        EraDefinitionName = StaticStringOrNull(era.EraDefinitionName),
                        State = era.TechnologicalEraState.ToString()
                    });
                }
            }

            if (req.AllTechnologies != null)
            {
                for (int i = 0; i < req.AllTechnologies.Length; i++)
                {
                    var t = req.AllTechnologies[i];
                    string defName = StaticStringOrNull(t.TechnologyDefinitionName);
                    if (string.IsNullOrEmpty(defName)) continue;
                    var node = new TechnologyTreeNodeDto
                    {
                        DefinitionName = defName,
                        State = t.TechnologyState.ToString(),
                        ResearchCostExact = NativeValue.Exact(t.ResearchCost),
                        ResearchInvestedInPercentExact = NativeValue.Exact(t.ResearchInvestedInPercent),
                        ResearchGainInPercentExact = NativeValue.Exact(t.ResearchGainInPercent),
                        RemainingTurns = NativeValue.FiniteTurns(t.NumberOfRemainingResearchTurn),
                        EraIndex = t.TechnologyEraIndex,
                        IndexInQueue = t.IndexInQueue
                    };

                    if (t.OtherEmpireContributingFlag == 0)
                    {
                        node.OtherEmpireContributingFlag = 0;
                        node.HasUnidentifiedContributor = false;
                    }
                    else
                    {
                        var anon = ResearchVisibility.Project(after.Meta, viewer, defName, t.OtherEmpireContributingFlag, out int? publicMask);
                        if (publicMask.HasValue)
                        {
                            node.OtherEmpireContributingFlag = publicMask.Value;
                            node.HasUnidentifiedContributor = false;
                        }
                        else if (anon != null)
                        {
                            node.OtherEmpireContributingFlag = null;
                            node.HasUnidentifiedContributor = true;
                            if (anon.KnownEmpireIndices != null)
                                node.KnownContributorEmpireIndices.AddRange(anon.KnownEmpireIndices);
                        }
                        else
                        {
                            node.OtherEmpireContributingFlag = null;
                            node.HasUnidentifiedContributor = true;
                        }
                    }

                    if (t.PrerequisiteTechnologyNames != null)
                    {
                        for (int p = 0; p < t.PrerequisiteTechnologyNames.Length; p++)
                        {
                            string pre = StaticStringOrNull(t.PrerequisiteTechnologyNames[p]);
                            if (!string.IsNullOrEmpty(pre)) node.PrerequisiteTechnologyNames.Add(pre);
                        }
                    }
                    if (t.UnlockInfo != null)
                    {
                        for (int u = 0; u < t.UnlockInfo.Length; u++)
                        {
                            string un = StaticStringOrNull(t.UnlockInfo[u].UnlockElementName) ?? NativeFlags.Describe(t.UnlockInfo[u].UnlockType);
                            if (!string.IsNullOrEmpty(un)) node.UnlockNames.Add(un);
                        }
                    }
                    snap.Technologies.Add(node);
                }
            }

            return FinalizeExtraPreview(before, viewer, q, new NativeExtraQueryResponse
            {
                Selection = q,
                AllTechnologies = snap
            });
        }

        [NativeSentinel("Maps nullable WithEmpireIndex onto native RequestDiplomaticAbility.WithEmpireIndex (-1 = unset).")]
        private static int ResolveNativeWithEmpireIndex(int? withEmpireIndex) =>
            withEmpireIndex.HasValue ? withEmpireIndex.Value : -1;

        private static NativeExtraQueryResponse InspectDiplomaticAbilityGate(
            int viewer, EmpireCompleteHumanView before, NativeExtraQueryRequest q)
        {
            if (!q.AbilityType.HasValue) return FailExtraPreview(q, "InvalidRequest", "InvalidAbilityType: AbilityType is required.");
            int abilityCode = q.AbilityType.Value;
            string abilityName = NativeExtrasChecks.DiplomaticAbilityName(abilityCode);
            if (abilityName == null) return FailExtraPreview(q, "InvalidRequest", "InvalidAbilityType: AbilityType is Unset or unsupported.");

            int turn = q.Turn.Value;
            int? majorCount = SandboxAccess.NumberOfMajorEmpires;
            if (!majorCount.HasValue || viewer < 0 || viewer >= majorCount.Value ||
                SandboxAccess.TryGetSimMajorEmpire(viewer) == null)
                return FailExtraPreview(q, "OutOfScope", "InvalidViewerSeat: viewer must be a valid MajorEmpire seat.");

            if (NativeExtrasChecks.RequiresWithEmpire(abilityCode))
            {
                // Guard both engine bugs: non-MajorEmpire silently true, and WithEmpireIndex < 0 NRE.
                if (!q.WithEmpireIndex.HasValue || q.WithEmpireIndex.Value < 0 || q.WithEmpireIndex.Value >= majorCount.Value || q.WithEmpireIndex.Value == viewer ||
                    SandboxAccess.TryGetSimMajorEmpire(q.WithEmpireIndex.Value) == null ||
                    !DiplomaticViewerRules.KnowsMajor(before.Meta, q.WithEmpireIndex.Value))
                    return FailExtraPreview(q, "OutOfScope", "InvalidWithEmpireIndex: WithEmpireIndex must be a known other MajorEmpire.");
            }
            else if (NativeExtrasChecks.RequiresTargetGuid(abilityCode))
            {
                if (!q.TargetGuid.HasValue || q.TargetGuid.Value == 0UL ||
                    !NativeExtrasChecks.IsVisibleDiplomaticAbilityTarget(before, q.TargetGuid.Value))
                    return FailExtraPreview(q, "OutOfScope", "InvalidTargetGuid: target entity is missing, fogged, or belongs to an unmet MajorEmpire.");
                if (q.WithEmpireIndex is int optWithIdx && (optWithIdx < 0 || optWithIdx >= majorCount.Value || optWithIdx == viewer ||
                    SandboxAccess.TryGetSimMajorEmpire(optWithIdx) == null ||
                    !DiplomaticViewerRules.KnowsMajor(before.Meta, optWithIdx)))
                    return FailExtraPreview(q, "OutOfScope", "InvalidWithEmpireIndex: optional WithEmpireIndex must be a known other MajorEmpire.");
            }
            else
            {
                return FailExtraPreview(q, "InvalidRequest", "InvalidAbilityType: unsupported diplomatic ability category.");
            }

            int withIdx = ResolveNativeWithEmpireIndex(q.WithEmpireIndex);
            var req = new RequestDiplomaticAbility
            {
                EmpireIndex = viewer,
                Ability = (RequestDiplomaticAbility.AbilityType)abilityCode,
                WithEmpireIndex = withIdx,
                TargetGUID = q.TargetGuid.HasValue ? new SimulationEntityGUID(q.TargetGuid.Value) : SimulationEntityGUID.Zero
            };

            bool Current() => CityRead.Locked(() =>
                LiveInScope(viewer, turn, q.LoadId, out var me) &&
                (withIdx < 0 || LiveKnowsMajor(me, viewer, withIdx)));

            if (!ReadWithTransientRetry(req, turn, q.LoadId, Current, out string status))
                return FailExtraPreview(q, status);
            if (req.EmpireIndex != viewer || (int)req.Ability != abilityCode || req.WithEmpireIndex != withIdx)
                return FailExtraPreview(q, "Stale");

            return FinalizeExtraPreview(before, viewer, q, new NativeExtraQueryResponse
            {
                Selection = q,
                DiplomaticAbilityGate = new DiplomaticAbilityGateDto
                {
                    AbilityCode = abilityCode,
                    Ability = abilityName,
                    WithEmpireIndex = q.WithEmpireIndex,
                    TargetGuid = q.TargetGuid,
                    HasAbility = req.HasAbility
                }
            });
        }

        private static NativeExtraQueryResponse InspectNarrativeEventParams(
            int viewer, EmpireCompleteHumanView before, NativeExtraQueryRequest q)
        {
            if (!q.NarrativeEventGuid.HasValue || q.NarrativeEventGuid.Value == 0UL)
                return FailExtraPreview(q, "InvalidRequest", "InvalidNarrativeEventGuid: NarrativeEventGuid must be non-zero.");
            ulong evGuid = q.NarrativeEventGuid.Value;
            int turn = q.Turn.Value;
            if (!EmpirePreviewChecks.OwnsNarrativeEvent(before, evGuid))
                return FailExtraPreview(q, "OutOfScope", "NarrativeEventOutOfScope: pending narrative event does not belong to this viewer.");

            NarrativeEventDefinition evDef = null;
            if (!PreviewLockRetry.TryWorkerLocked(
                    () => LiveFindPendingNarrativeEvent(viewer, evGuid, turn, q.LoadId, out evDef),
                    out bool busy, q.LoadId) || evDef == null)
                return FailExtraPreview(q, busy ? "DispatchUnavailable" : "OutOfScope");

            var story = before.EventsAndNotifications?.PendingNarrativeEvents?.Find(e => e != null && e.EventGuid == evGuid);
            if (story == null || StaticStringOrNull(evDef.Name) != story.DefinitionName)
                return FailExtraPreview(q, "Stale");

            var req = new RequestNarrativeEventLocalizedStringParameters
            {
                NarrativeEventGUID = evGuid,
                LocalizedStringParameters = null
            };

            bool Current() => CityRead.Locked(() =>
                LiveFindPendingNarrativeEvent(viewer, evGuid, turn, q.LoadId, out var live) && ReferenceEquals(live, evDef));

            if (!ReadWithTransientRetry(req, turn, q.LoadId, Current, out string status))
                return FailExtraPreview(q, status);

            var outParams = new List<LocalizedStringParamDto>();
            var native = req.LocalizedStringParameters;
            if (native != null && native.Length > 0 && story.LocalizationArgs != null && story.LocalizationArgs.Count == native.Length)
            {
                bool allMatched = true;
                for (int i = 0; i < native.Length; i++)
                {
                    LocalizedStringParameter p = native[i];
                    if (string.IsNullOrWhiteSpace(story.LocalizationArgs[i]) || story.LocalizationArgs[i] != p.StringValue)
                    { allMatched = false; break; }
                    outParams.Add(new LocalizedStringParamDto
                    {
                        StringValue = p.StringValue,
                        FloatValue = p.FloatValue,
                        OptionalTags = p.OptionalTags,
                        Prefix = p.Prefix,
                        Suffix = p.Suffix
                    });
                }
                if (!allMatched) outParams.Clear();
            }

            return FinalizeExtraPreview(before, viewer, q, new NativeExtraQueryResponse
            {
                Selection = q,
                NarrativeEventParams = new NarrativeEventLocalizedParamsDto
                {
                    NarrativeEventGuid = evGuid,
                    Parameters = outParams
                }
            });
        }

        private static List<string> CopyCountedStrings(string[] source, int count)
        {
            var list = new List<string>();
            if (source == null || count <= 0) return list;
            int n = Math.Min(count, source.Length);
            for (int i = 0; i < n; i++) list.Add(source[i] ?? string.Empty);
            return list;
        }

        private static List<int> CopyCountedInts(int[] source, int count)
        {
            var list = new List<int>();
            if (source == null || count <= 0) return list;
            int n = Math.Min(count, source.Length);
            for (int i = 0; i < n; i++) list.Add(source[i]);
            return list;
        }
    }
}
