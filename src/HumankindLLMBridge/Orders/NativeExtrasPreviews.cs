using System;
using System.Collections.Generic;
using System.Threading;
using Math = System.Math;
using Amplitude;
using Amplitude.Framework;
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
        private static string DefaultExtraPreviewError(string status)
        {
            if (string.IsNullOrWhiteSpace(status)) return "ExtraPreviewFailed: preview request failed.";
            switch (status)
            {
                case "InvalidRequest": return "InvalidRequest: request envelope or parameters are missing or invalid.";
                case "OutOfScope": return "OutOfScope: requested target or context is outside this viewer's permitted scope.";
                case "Stale": return "Stale: game, load, turn, or sandbox frame changed during preview.";
                case "Unavailable": return "Unavailable: preview data is unavailable on this frame.";
                case "DispatchUnavailable": return "DispatchUnavailable: main-thread or sandbox dispatch timed out or was busy.";
                case "DefinitionNotFound": return "DefinitionNotFound: requested definition was not found in the database.";
                case "DescriptorNotFound": return "DescriptorNotFound: requested descriptor was not found in the database.";
                case "ValidationFailed": return "ValidationFailed: preview response failed viewer seat/FoW validation.";
                case NativeExtrasChecks.StatusSeatUnsafeHandlerUnsupported:
                    return NativeExtrasChecks.StatusSeatUnsafeHandlerUnsupported + ": native handler reads implicit local empire and is blocked for seat fairness.";
                default: return status + ": preview request failed.";
            }
        }

        private static NativeExtraQueryResponse FailExtraPreview(NativeExtraQueryRequest q, string status, string error = null) =>
            new NativeExtraQueryResponse
            {
                Selection = q,
                SandboxFrame = null,
                Succeeded = false,
                RequestStatus = string.IsNullOrWhiteSpace(status) ? "Unavailable" : status,
                Error = !string.IsNullOrWhiteSpace(error) ? error : DefaultExtraPreviewError(status)
            };

        private static string DescribeExtraOutOfScope(EmpireCompleteHumanView before, NativeExtraQueryRequest q)
        {
            if (q == null || before?.Meta == null) return "OutOfScope: viewer snapshot or request missing.";
            if (q.Kind == NativeExtrasChecks.DiplomaticAbilityGateKind)
            {
                if (!q.AbilityType.HasValue || NativeExtrasChecks.DiplomaticAbilityName(q.AbilityType.Value) == null)
                    return "InvalidAbilityType: diplomatic ability code is missing, Unset, or unsupported.";
                int code = q.AbilityType.Value;
                if (NativeExtrasChecks.RequiresWithEmpire(code))
                {
                    if (!q.WithEmpireIndex.HasValue || q.WithEmpireIndex.Value < 0 || q.WithEmpireIndex.Value >= before.Meta.NumberOfMajorEmpires || q.WithEmpireIndex.Value == before.Meta.EmpireIndex)
                        return "InvalidWithEmpireIndex: WithEmpireIndex must be another major empire index.";
                    if (!DiplomaticViewerRules.KnowsMajor(before.Meta, q.WithEmpireIndex.Value))
                        return "InvalidWithEmpireIndex: target major empire is not known to this viewer.";
                }
                if (NativeExtrasChecks.RequiresTargetGuid(code))
                {
                    if (!q.TargetGuid.HasValue || q.TargetGuid.Value == 0UL ||
                        !NativeExtrasChecks.IsVisibleDiplomaticAbilityTarget(before, q.TargetGuid.Value))
                        return "InvalidTargetGuid: target entity is missing, fogged, or belongs to an unmet major empire.";
                    if (q.WithEmpireIndex.HasValue && (q.WithEmpireIndex.Value < 0 ||
                        q.WithEmpireIndex.Value >= before.Meta.NumberOfMajorEmpires ||
                        q.WithEmpireIndex.Value == before.Meta.EmpireIndex ||
                        !DiplomaticViewerRules.KnowsMajor(before.Meta, q.WithEmpireIndex.Value)))
                        return "InvalidWithEmpireIndex: optional WithEmpireIndex must be a known other major empire.";
                }
            }
            if (q.Kind == NativeExtrasChecks.NarrativeEventParamsKind)
                return "NarrativeEventOutOfScope: pending narrative event does not belong to this viewer.";
            if (q.Kind == NativeExtrasChecks.SimEventEffectsKind && q.SourceKind == "narrative_event")
                return "NarrativeEventOutOfScope: narrative_event source does not belong to this viewer.";
            if (q.Kind == NativeExtrasChecks.ConstructibleEffectsKind && q.SettlementGuid.HasValue)
                return "SettlementOutOfScope: context settlement is not owned by this viewer.";
            if (q.Kind == NativeExtrasChecks.ConstructibleUnlockKind && q.SettlementGuid.HasValue)
                return "SettlementOutOfScope: context settlement is not owned by this viewer.";
            return "OutOfScope: requested target or parameters are outside this viewer's permitted scope.";
        }

        /// <summary>
        /// Dispatches verified seat-safe Part B native preview requests on the sandbox thread.
        ///
        /// IL verification summary (Amplitude.Mercury.Firstpass.dll):
        /// - RequestDiplomaticAbilityEffectEvaluation: SEAT-SAFE. SimulationEvaluator.Evaluate checks
        ///   only Category and Level and writes static descriptors to pre-allocated WorkingEffectEvaluation.
        /// - RequestConstructibleUnlockFailureFlags: SEAT-SAFE. Sandbox.ProcessRequestConstructibleUnlockFailureFlags
        ///   indexes Sandbox.Empires[request.EmpireIndex] explicitly using viewer seat.
        /// - RequestWorldPositionEvaluation: REJECTED (SeatUnsafeHandlerUnsupported). SimulationEvaluator.Evaluate
        ///   reads SandboxManager.Sandbox.get_LocalEmpireIndex() at IL_001C..0027 and IL_0334..033E
        ///   (movement cost, TileInfo, FillRansackableTargetInfo, district FIMS/ruin, liege/settlement evaluation).
        /// - RequestBattleWorldPositionEvaluation: REJECTED (SeatUnsafeHandlerUnsupported). SimulationEvaluator.Evaluate
        ///   reads SandboxManager.Sandbox.get_LocalEmpireIndex() at IL_001C..003C (MajorEmpire.TileInfo).
        /// </summary>
        internal static NativeExtraQueryResponse InspectExtraPreview(int viewer, NativeExtraQueryRequest q)
        {
            if (q == null || viewer < 0 || !q.Viewer.HasValue || q.Viewer.Value != viewer ||
                !NativeExtrasChecks.ValidRequestEnvelope(q))
                return FailExtraPreview(q, "InvalidRequest", "InvalidRequest: viewer, gameId, loadId, turn, or kind is missing or invalid.");

            if (!NativeExtrasChecks.IsSeatSafeKind(q.Kind))
                return FailExtraPreview(q, NativeExtrasChecks.StatusSeatUnsafeHandlerUnsupported);

            try
            {
                if (!SandboxManager.IsStarted || q.GameId != SandboxAccess.GameId || !SnapshotSyncHook.MatchesLoad(q.LoadId))
                    return FailExtraPreview(q, "Stale", "Stale: active sandbox game or load does not match request.");

                var before = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: false, fresh: true);
                if (before == null)
                    return FailExtraPreview(q, "Unavailable", "Unavailable: could not capture viewer snapshot before preview.");
                if (!NativeExtrasChecks.MatchesView(before, q))
                    return FailExtraPreview(q, "Stale", "Stale: viewer snapshot identity or turn does not match request.");
                if (!NativeExtrasChecks.CanQuery(before, q))
                    return FailExtraPreview(q, "OutOfScope", DescribeExtraOutOfScope(before, q));

                switch (q.Kind)
                {
                    case NativeExtrasChecks.DiplomaticAbilityKind:
                        return InspectDiplomaticAbilityEffect(viewer, before, q);
                    case NativeExtrasChecks.ConstructibleUnlockKind:
                        return InspectConstructibleUnlockFlags(viewer, before, q);
                    case NativeExtrasChecks.ConstructibleEffectsKind:
                        return InspectConstructibleEffects(viewer, before, q);
                    case NativeExtrasChecks.StatusPreviewKind:
                        return InspectStatusEffectsPreview(viewer, before, q);
                    case NativeExtrasChecks.UnlockEmpireBonusKind:
                        return InspectUnlockEmpireBonus(viewer, before, q);
                    case NativeExtrasChecks.SimEventEffectsKind:
                        return InspectSimEventEffects(viewer, before, q);
                    case NativeExtrasChecks.AllTechnologiesKind:
                        return InspectAllTechnologiesPreview(viewer, before, q);
                    case NativeExtrasChecks.DiplomaticAbilityGateKind:
                        return InspectDiplomaticAbilityGate(viewer, before, q);
                    case NativeExtrasChecks.NarrativeEventParamsKind:
                        return InspectNarrativeEventParams(viewer, before, q);
                    default:
                        return FailExtraPreview(q, "InvalidRequest", "InvalidRequest: unsupported extra-preview kind.");
                }
            }
            catch (Exception)
            {
                return FailExtraPreview(q, "Unavailable", "Unavailable: unexpected error while evaluating extra-preview request.");
            }
        }

        private static bool TryCheckScopeLockedWithRetry(Func<bool> predicate, out bool busy)
        {
            busy = false;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int attempt = 0; attempt <= TransientDispatchRetryCount; attempt++)
            {
                if (CityRead.Locked(predicate, out busy))
                    return true;
                if (!busy || MainThreadWork.IsInsideDispatchedWork ||
                    attempt == TransientDispatchRetryCount || sw.ElapsedMilliseconds >= MainThreadWork.DefaultTimeoutMs)
                    return false;
                Thread.Sleep(TransientDispatchRetryDelayMs);
            }
            return false;
        }

        private static NativeExtraQueryResponse FinalizeExtraPreview(
            EmpireCompleteHumanView before,
            int viewer,
            NativeExtraQueryRequest q,
            NativeExtraQueryResponse resp)
        {
            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: false, fresh: true);
            if (after == null || after.Meta == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return FailExtraPreview(q, "Stale", "Stale: viewer snapshot missing or regressed after preview.");

            resp.SandboxFrame = after.Meta.SandboxFrame;
            resp.Succeeded = true;
            resp.RequestStatus = "Completed";
            resp.Error = null;
            return NativeExtrasChecks.SafeResponse(before, after, q, resp)
                ? resp
                : FailExtraPreview(q, "ValidationFailed", "ValidationFailed: extra-preview response failed viewer seat/FoW validation.");
        }

        // =========================================================================
        // 1. diplomatic_ability -> RequestDiplomaticAbilityEffectEvaluation
        // =========================================================================
        private static NativeExtraQueryResponse InspectDiplomaticAbilityEffect(
            int viewer, EmpireCompleteHumanView before, NativeExtraQueryRequest q)
        {
            if (!NativeExtrasChecks.TryResolveAgreementPair(before.Diplomacy?.AgreementCatalog,
                    q.AgreementCategory, q.AgreementLevel, q.DiplomaticAbilityName,
                    out string canonicalCat, out int resolvedLevel, out string levelName))
                return FailExtraPreview(q, "InvalidRequest", "InvalidAgreementPair: agreement category, level, or ability name is unknown.");

            if (!Enum.TryParse<AgreementCategory>(canonicalCat, false, out AgreementCategory engineCategory) ||
                engineCategory == AgreementCategory.Count)
                return FailExtraPreview(q, "InvalidRequest", "InvalidAgreementCategory: agreement category is not supported by the engine.");

            int turn = q.Turn.Value;

            // Pre-allocation on Unity main thread: WorkingEffectEvaluation.ctor binds DescriptorEvaluation DB.
            WorkingEffectEvaluation workOut = null;
            bool allocated = false;
            if (!MainThreadWork.TryRun(() =>
            {
                workOut = new WorkingEffectEvaluation();
                allocated = true;
            }, MainThreadWork.DefaultTimeoutMs, out _) || !allocated || workOut == null)
            {
                return FailExtraPreview(q, "DispatchUnavailable");
            }

            var req = new RequestDiplomaticAbilityEffectEvaluation
            {
                Category = engineCategory,
                Level = resolvedLevel,
                Output = workOut
            };

            bool Current() => CityRead.Locked(() => LiveInScope(viewer, turn, q.LoadId, out _));

            if (!ReadWithTransientRetry(req, turn, q.LoadId, Current, out string status))
                return FailExtraPreview(q, status);

            if (req.Category != engineCategory || req.Level != resolvedLevel)
                return FailExtraPreview(q, "Stale");

            List<string> simpleLines = null;
            List<string> effectLines = null;
            List<string> breakdownLines = null;
            bool filled = false;
            if (!MainThreadWork.TryRun(() =>
            {
                if (!SandboxManager.IsStarted || !SnapshotSyncHook.MatchesLoad(q.LoadId)) return;
                var eval = new EffectEvaluation();
                workOut.FillOutputEvaluation(ref eval);
                ExtractSeparateEffectEvaluationLines(eval, out simpleLines, out effectLines, out breakdownLines);
                filled = true;
            }, MainThreadWork.DefaultTimeoutMs, out _) || !filled)
            {
                return FailExtraPreview(q, "Stale");
            }

            return FinalizeExtraPreview(before, viewer, q, new NativeExtraQueryResponse
            {
                Selection = q,
                DiplomaticAbility = new DiplomaticAbilityEffectPreviewDto
                {
                    AgreementCategory = canonicalCat,
                    AgreementLevel = resolvedLevel,
                    AgreementLevelName = levelName,
                    SimpleEffectLines = simpleLines ?? new List<string>(),
                    EffectLines = effectLines ?? new List<string>(),
                    BreakdownLines = breakdownLines ?? new List<string>()
                }
            });
        }

        // =========================================================================
        // 2. constructible_unlock -> RequestConstructibleUnlockFailureFlags
        // =========================================================================
        private static NativeExtraQueryResponse InspectConstructibleUnlockFlags(
            int viewer, EmpireCompleteHumanView before, NativeExtraQueryRequest q)
        {
            string requestedName = (q.ConstructibleName ?? string.Empty).Trim();
            if (requestedName.Length == 0)
                return FailExtraPreview(q, "InvalidRequest");

            int turn = q.Turn.Value;
            ulong? settlementGuid = q.SettlementGuid;

            if (!TryCheckScopeLockedWithRetry(() =>
                LiveInScope(viewer, turn, q.LoadId, out _) &&
                (!settlementGuid.HasValue || LiveOwnsSettlement(viewer, settlementGuid.Value, turn, q.LoadId)),
                out bool scopeBusy))
            {
                return FailExtraPreview(q, scopeBusy ? "DispatchUnavailable" : "OutOfScope");
            }

            ConstructibleDefinition definition = null;
            bool hiddenWonder = false;
            bool lookedUp = false;
            if (!MainThreadWork.TryRun(() =>
            {
                definition = ResolveConstructibleDefinition(requestedName);
                if (definition is ArtificialWonderDefinition wonder &&
                    !SandboxWondersL1Access.ReadVisibleClaim(viewer, wonder.Name, out _, out _))
                {
                    hiddenWonder = true;
                    definition = null;
                }
                lookedUp = true;
            }, MainThreadWork.DefaultTimeoutMs, out _) || !lookedUp)
            {
                return FailExtraPreview(q, "DispatchUnavailable");
            }

            if (hiddenWonder || definition == null)
                return FailExtraPreview(q, "DefinitionNotFound", "DefinitionNotFound: constructible definition was not found.");

            var req = new RequestConstructibleUnlockFailureFlags
            {
                EmpireIndex = viewer,
                ConstructibleDefinition = definition
            };

            bool Current() => CityRead.Locked(() =>
                LiveInScope(viewer, turn, q.LoadId, out _) &&
                (!settlementGuid.HasValue || LiveOwnsSettlement(viewer, settlementGuid.Value, turn, q.LoadId)));

            if (!ReadWithTransientRetry(req, turn, q.LoadId, Current, out string status))
                return FailExtraPreview(q, status);

            if (req.EmpireIndex != viewer || !ReferenceEquals(req.ConstructibleDefinition, definition))
                return FailExtraPreview(q, "Stale");

            string flagsDesc = NativeFlags.Describe(req.FailureFlags);
            EngineFlags rawFlags = NativeFlags.Read(req.FailureFlags);
            bool? isUnlocked = flagsDesc == null
                ? (bool?)null
                : (bool?)(req.FailureFlags == ConstructionFailureFlags.None);

            return FinalizeExtraPreview(before, viewer, q, new NativeExtraQueryResponse
            {
                Selection = q,
                ConstructibleUnlock = new ConstructibleUnlockPreviewDto
                {
                    SettlementGuid = settlementGuid,
                    ConstructibleName = StaticString.IsNullOrEmpty(definition.Name) ? requestedName : definition.Name.ToString(),
                    FailureFlags = flagsDesc,
                    FailureFlagsRaw = rawFlags,
                    IsUnlocked = isUnlocked
                }
            });
        }

        private static ConstructibleDefinition ResolveConstructibleDefinition(string name)
        {
            var db = Databases.GetDatabase<ConstructibleDefinition>(false);
            if (db == null) return null;
            if (db.TryGetValue(new StaticString(name), out ConstructibleDefinition exact) && exact != null)
                return exact;
            foreach (ConstructibleDefinition candidate in db)
            {
                if (candidate != null && !StaticString.IsNullOrEmpty(candidate.Name) &&
                    string.Equals(candidate.Name.ToString(), name, StringComparison.OrdinalIgnoreCase))
                    return candidate;
            }
            return null;
        }

        private static void ExtractSeparateEffectEvaluationLines(
            EffectEvaluation eval,
            out List<string> simpleLines,
            out List<string> effectLines,
            out List<string> breakdownLines)
        {
            simpleLines = new List<string>();
            effectLines = new List<string>();
            breakdownLines = new List<string>();

            if (eval.SimpleEffectLines != null && eval.SimpleEffectsCount > 0)
            {
                int count = Math.Min(eval.SimpleEffectsCount, eval.SimpleEffectLines.Length);
                for (int i = 0; i < count; i++)
                {
                    if (!string.IsNullOrEmpty(eval.SimpleEffectLines[i]))
                        simpleLines.Add(eval.SimpleEffectLines[i]);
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
                            effectLines.Add(eval.Conditions[condIdx]);
                        }
                    }
                    if (!string.IsNullOrEmpty(eval.EffectLines[i]))
                        effectLines.Add(eval.EffectLines[i]);
                }
            }

            if (eval.BreakdownLines != null && eval.BreakdownCount > 0)
            {
                int count = Math.Min(eval.BreakdownCount, eval.BreakdownLines.Length);
                for (int i = 0; i < count; i++)
                {
                    if (!string.IsNullOrEmpty(eval.BreakdownLines[i]))
                        breakdownLines.Add(eval.BreakdownLines[i]);
                }
            }
        }
    }
}
