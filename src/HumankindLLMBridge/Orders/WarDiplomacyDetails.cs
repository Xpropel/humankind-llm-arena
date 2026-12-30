using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class DiplomacyL1Access
    {
        internal static bool IsDirectWarActive(int viewer, int peer)
        {
            if (viewer < 0 || peer < 0 || viewer == peer) return false;
            if (!TryGetRelationContext(viewer, peer, out var relation, out _) || relation == null)
                return false;
            try
            {
                if (!(FiRelationCurrentState?.GetValue(relation) is DiplomaticStateType.War))
                    return false;
                var stateObj = FiRelationDiplomaticState?.GetValue(relation);
                return stateObj != null && stateObj.GetType().Name == "DiplomaticState_War";
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return false; }
        }
    }

    internal static partial class OrderExecutor
    {
        private const string SharedUnitsKind = "shared_units";

        private static readonly Regex MoraleRichTextRegex = new Regex(
            @"</?[A-Za-z][A-Za-z0-9_-]*(?:=[^>\r\n]*)?\s*/?>|<#[0-9A-Fa-f]{3,8}>",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex MoraleBracketTokenRegex = new Regex(
            @"\[([A-Za-z][A-Za-z0-9_]*)\]",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex MoraleWhitespaceRegex = new Regex(
            @"\s+",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static string CleanMoraleLabel(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            string s = MoraleRichTextRegex.Replace(raw, string.Empty);
            s = MoraleBracketTokenRegex.Replace(s, m =>
            {
                string tok = m.Groups[1].Value;
                string mapped;
                if (tok.Equals("Turn", StringComparison.OrdinalIgnoreCase) || tok.Equals("TurnColored", StringComparison.OrdinalIgnoreCase))
                    mapped = "Turn";
                else if (tok.Equals("Morale", StringComparison.OrdinalIgnoreCase) || tok.Equals("MoraleColored", StringComparison.OrdinalIgnoreCase) || tok.Equals("WarSupport", StringComparison.OrdinalIgnoreCase))
                    mapped = "War Support";
                else if (tok.Length > 7 && tok.EndsWith("Colored", StringComparison.OrdinalIgnoreCase))
                    mapped = tok.Substring(0, tok.Length - 7);
                else
                    return m.Value;
                bool lead = m.Index > 0 && (char.IsLetterOrDigit(s[m.Index - 1]) || s[m.Index - 1] == '%');
                int afterIdx = m.Index + m.Length;
                bool trail = afterIdx < s.Length && char.IsLetterOrDigit(s[afterIdx]);
                return (!lead && !trail) ? mapped : (lead ? " " : string.Empty) + mapped + (trail ? " " : string.Empty);
            });
            return MoraleWhitespaceRegex.Replace(s, " ").Trim();
        }

        private static decimal? TryReadEmbassyMoraleMultiplier(int ownerIdx, int otherIdx)
        {
            var empires = AISnapshots.Game?.MajorEmpires;
            if (empires == null || ownerIdx < 0 || ownerIdx >= empires.Length || otherIdx < 0 || otherIdx >= empires.Length)
                return null;
            var owner = empires[ownerIdx];
            if (owner == null || !owner.IsAlive || owner.EmbassiesByEmpireIndex == null || otherIdx >= owner.EmbassiesByEmpireIndex.Length)
                return null;
            var emb = owner.EmbassiesByEmpireIndex[otherIdx];
            if (emb == null || emb.OwnerEmpireIndex != ownerIdx || emb.OtherEmpireIndex != otherIdx)
                return null;
            float? reading = NativeValue.Reading(emb.MoraleDeltaMultiplier);
            if (!reading.HasValue) return null;
            if (decimal.TryParse(reading.Value.ToString("R", CultureInfo.InvariantCulture),
                NumberStyles.Float, CultureInfo.InvariantCulture, out decimal parsed) &&
                (parsed != 0m || reading.Value == 0f))
                return parsed;
            return null;
        }

        private static class MoraleReflection
        {
            private static readonly Type WorkType = typeof(WorkingDiplomaticMoraleEvaluation);
            internal static readonly FieldInfo OverTimeField = AccessTools.Field(WorkType, "overTimeDeltaEntries");
            internal static readonly FieldInfo InstantField = AccessTools.Field(WorkType, "instantDeltaEntries");
            private static readonly Type EntryType = WorkType.GetNestedType("MoraleDeltaEntry", BindingFlags.NonPublic | BindingFlags.Public);
            internal static readonly FieldInfo InfluenceField = EntryType == null ? null : AccessTools.Field(EntryType, "InfluenceType");
            internal static readonly FieldInfo OccurrencesField = EntryType == null ? null : AccessTools.Field(EntryType, "Occurences");
            internal static readonly FieldInfo ValueField = EntryType == null ? null : AccessTools.Field(EntryType, "Value");
        }

        private static bool LiveDiplomacyContactCurrent(int viewer, int peer, string loadId, bool requireDirectWar) =>
            CityRead.Locked(() =>
            {
                if (viewer < 0 || peer < 0 || viewer == peer || !SnapshotSyncHook.MatchesLoad(loadId))
                    return false;
                var game = AISnapshots.Game;
                var empires = game?.MajorEmpires;
                if (empires == null || viewer >= empires.Length || peer >= empires.Length)
                    return false;
                var me = empires[viewer];
                var them = empires[peer];
                if (me == null || them == null || !me.IsAlive || !them.IsAlive)
                    return false;
                if (me.EmbassiesByEmpireIndex == null || peer >= me.EmbassiesByEmpireIndex.Length ||
                    them.EmbassiesByEmpireIndex == null || viewer >= them.EmbassiesByEmpireIndex.Length)
                    return false;
                var ownEmb = me.EmbassiesByEmpireIndex[peer];
                var peerEmb = them.EmbassiesByEmpireIndex[viewer];
                if (ownEmb == null || peerEmb == null) return false;
                if (!DiplomaticViewerRules.BoundContact(viewer, peer, ownEmb.OwnerEmpireIndex, ownEmb.OtherEmpireIndex, ownEmb.IsKnown))
                    return false;
                if (!DiplomaticViewerRules.BoundContact(peer, viewer, peerEmb.OwnerEmpireIndex, peerEmb.OtherEmpireIndex, peerEmb.IsKnown))
                    return false;
                if (DiplomacyRelationFacts.FullyKnown(ownEmb) != true)
                    return false;
                return !requireDirectWar || DiplomacyL1Access.IsDirectWarActive(viewer, peer);
            });

        /// <summary>
        /// Maps all 8 native output fields of <c>Amplitude.Mercury.Interop.RequestWarScoreBreakdown</c>.
        /// IL-verified against <c>SimulationEvaluator.Evaluate(RequestWarScoreBreakdown)</c> and
        /// <c>DiplomaticRelation.FindWarScoreDetails</c> (RVA=0xCA618) / <c>GetWarScoreFor</c> (RVA=0xCA5B8)
        /// in <c>Amplitude.Mercury.Firstpass.dll</c>: exact formula is
        /// <c>(demands*10 + captured*25 + whitePeaceBonus) * mult</c> (plus editor-only debug bonus,
        /// returning 0 when not in <c>DiplomaticState_War</c>). <c>FromPreviousWhitePeace</c> is populated
        /// from <c>WarScoreWhitePeaceBonus</c> and fails closed (<c>null</c>) when unreadable;
        /// <c>WarScoreGlobalMultiplierExact</c> stays nullable when unreadable. <c>Moral</c>/<c>MoralAtWarStart</c>
        /// are set to 0 by the evaluator and no per-battle or occupied-outpost war score fields exist.
        /// </summary>
        private static WarScoreSideBreakdownDto BuildWarScoreSide(
            RequestWarScoreBreakdown req, int empire, int opponent, decimal? totalExact)
        {
            var moral = NativeValue.Exact(req.Moral);
            var moralAtWarStart = NativeValue.Exact(req.MoralAtWarStart);
            var fromDemands = NativeValue.Exact(req.FromDemands);
            var fromCapturedCities = NativeValue.Exact(req.FromCapturedEnemyCities);
            var fromPreviousWhitePeace = NativeValue.Exact(req.FromPreviousWhitePeace);
            var globalMultiplier = NativeValue.Exact(req.WarScoreGlobalMultiplier);
            if (!moral.HasValue || !moralAtWarStart.HasValue || !fromDemands.HasValue ||
                !fromCapturedCities.HasValue || !fromPreviousWhitePeace.HasValue)
                return null;
            return new WarScoreSideBreakdownDto
            {
                EmpireIndex = empire,
                OpponentEmpireIndex = opponent,
                TotalWarScoreExact = totalExact,
                MoralExact = moral.Value,
                MoralAtWarStartExact = moralAtWarStart.Value,
                FromDemandsExact = fromDemands.Value,
                DemandsCount = req.DemandsCount,
                FromCapturedCitiesExact = fromCapturedCities.Value,
                CapturedCityTerritoriesCount = req.NumberOfCapturedEnemyCities,
                FromPreviousWhitePeaceExact = fromPreviousWhitePeace.Value,
                WarScoreGlobalMultiplierExact = globalMultiplier
            };
        }

        private static List<MoraleDeltaLineDto> ExtractMoraleLines(
            WorkingDiplomaticMoraleEvaluation working,
            FieldInfo entriesField,
            FixedPoint[] values,
            string[] labels,
            int count,
            bool isOverTime)
        {
            var result = new List<MoraleDeltaLineDto>(count);
            var entries = entriesField?.GetValue(working) as Array;
            if (entries == null || entries.Length < count ||
                MoraleReflection.InfluenceField == null || MoraleReflection.OccurrencesField == null)
                return null;
            for (int i = 0; i < count; i++)
            {
                var entry = entries.GetValue(i);
                if (entry == null || !(MoraleReflection.InfluenceField.GetValue(entry) is int codeVal))
                    return null;
                int occ = MoraleReflection.OccurrencesField.GetValue(entry) is int o ? o : -1;
                decimal? val = NativeValue.Exact(values[i]);
                if (!val.HasValue || val.Value == 0m) return null;
                string code = isOverTime
                    ? Enum.GetName(typeof(DiplomaticMoralOvertimeInfluenceType), codeVal) ?? ("Overtime_" + codeVal)
                    : Enum.GetName(typeof(DiplomaticMoralInfluenceType), codeVal) ?? ("Instant_" + codeVal);
                result.Add(new MoraleDeltaLineDto
                {
                    InfluenceCode = code,
                    Occurrences = occ > 0 ? (int?)occ : null,
                    ValueExact = val.Value,
                    Label = CleanMoraleLabel(labels != null && i < labels.Length ? (labels[i] ?? string.Empty) : string.Empty)
                });
            }
            return result;
        }

        private static int MoraleBufferCapacity<TEnum>(int enumCount, FieldInfo entriesField,
            WorkingDiplomaticMoraleEvaluation working) where TEnum : struct, Enum
        {
            int fromEnum = enumCount > 0 ? enumCount : Math.Max(1, Enum.GetValues(typeof(TEnum)).Length);
            var workingEntries = entriesField != null ? entriesField.GetValue(working) as Array : null;
            int fromWorking = workingEntries != null ? workingEntries.Length : 0;
            return Math.Max(1, Math.Max(fromEnum, fromWorking));
        }

        private static MoraleSideBreakdownDto FillMoraleOnMainThread(
            WorkingDiplomaticMoraleEvaluation working, int empire, int opponent)
        {
            int overTimeCap = MoraleBufferCapacity<DiplomaticMoralOvertimeInfluenceType>(
                (int)DiplomaticMoralOvertimeInfluenceType.Count, MoraleReflection.OverTimeField, working);
            int instantCap = MoraleBufferCapacity<DiplomaticMoralInfluenceType>(
                (int)DiplomaticMoralInfluenceType.Count, MoraleReflection.InstantField, working);
            var eval = new DiplomaticMoraleEvaluation
            {
                DeltaOverTimeValues = new FixedPoint[overTimeCap],
                DeltaOverTimeLines = new string[overTimeCap],
                DeltaInstantValues = new FixedPoint[instantCap],
                DeltaInstantLines = new string[instantCap]
            };
            working.Fill(ref eval);
            if (eval.DeltaOverTimeCount < 0 || eval.DeltaOverTimeCount > overTimeCap ||
                eval.DeltaInstantCount < 0 || eval.DeltaInstantCount > instantCap)
                return null;
            var overTime = ExtractMoraleLines(working, MoraleReflection.OverTimeField,
                eval.DeltaOverTimeValues, eval.DeltaOverTimeLines, eval.DeltaOverTimeCount, isOverTime: true);
            var instant = ExtractMoraleLines(working, MoraleReflection.InstantField,
                eval.DeltaInstantValues, eval.DeltaInstantLines, eval.DeltaInstantCount, isOverTime: false);
            if (overTime == null || instant == null) return null;
            var morale = NativeValue.Exact(eval.Morale);
            var maxMorale = NativeValue.Exact(eval.MaxMorale);
            var defaultMorale = NativeValue.Exact(eval.DefaultMorale);
            var bonusFromAffinity = NativeValue.Exact(eval.BonusDefaultMoraleFromAffinity);
            var deltaOverTime = NativeValue.Exact(eval.DeltaOverTime);
            var deltaInstant = NativeValue.Exact(eval.DeltaInstant);
            if (!morale.HasValue || !maxMorale.HasValue || !defaultMorale.HasValue ||
                !bonusFromAffinity.HasValue || !deltaOverTime.HasValue || !deltaInstant.HasValue)
                return null;
            return new MoraleSideBreakdownDto
            {
                EmpireIndex = empire,
                OpponentEmpireIndex = opponent,
                MoraleExact = morale.Value,
                MaxMoraleExact = maxMorale.Value,
                DefaultMoraleExact = defaultMorale.Value,
                BonusDefaultMoraleFromAffinityExact = bonusFromAffinity.Value,
                DeltaOverTimeTotalExact = deltaOverTime.Value,
                OverTimeLines = overTime,
                DeltaInstantTotalExact = deltaInstant.Value,
                InstantLines = instant
            };
        }

        // Keep retryable read contention distinct from a changed seat, stale game or
        // invalid selection. The player HTTP client retries a 503 once, never a 409.
        private static bool ReadDiplomaticDetail<T>(T request, DiplomaticDetailRequest q, Func<bool> current)
            where T : Amplitude.Mercury.Interop.Request
        {
            if (PreviewLockRetry.TryReadPlayerRequestWithRetry(request, q.Turn, q.LoadId, current,
                out string status, out bool busy)) return true;
            if (status == "Timeout" || (busy && status == "DispatchUnavailable"))
                throw new SnapshotSyncHook.SnapshotUnavailableException();
            Plugin.Log?.LogWarning("[DiplomacyDetails] Read-only request failed at " + status);
            return false;
        }

        internal static DiplomaticDetailResponse InspectDiplomacyDetails(int viewer, DiplomaticDetailRequest q)
        {
            if (q == null || viewer < 0 || q.Viewer != viewer) return null;
            try
            {
                var before = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: false, fresh: true);
                if (before == null) return null;

                if (q.Kind == WarDiplomacyDetailChecks.WarScoreKind)
                {
                    if (!WarDiplomacyDetailChecks.CanQueryWarScore(before, q, out var beforeRel))
                        return null;
                    var mine = new RequestWarScoreBreakdown { MyEmpireIndex = viewer, OtherEmpireIndex = q.Partner };
                    var theirs = new RequestWarScoreBreakdown { MyEmpireIndex = q.Partner, OtherEmpireIndex = viewer };
                    bool Current() => LiveDiplomacyContactCurrent(viewer, q.Partner, q.LoadId, requireDirectWar: true);
                    if (!ReadDiplomaticDetail(mine, q, Current) ||
                        !ReadDiplomaticDetail(theirs, q, Current))
                        return null;
                    var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: false, fresh: true);
                    if (after == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame ||
                        !WarDiplomacyDetailChecks.CanQueryWarScore(after, q, out var afterRel) ||
                        afterRel.MyCurrentWarScoreExact != beforeRel.MyCurrentWarScoreExact ||
                        afterRel.TheirCurrentWarScoreExact != beforeRel.TheirCurrentWarScoreExact)
                        return null;
                    var myWarScore = BuildWarScoreSide(mine, viewer, q.Partner, afterRel.MyCurrentWarScoreExact);
                    var theirWarScore = BuildWarScoreSide(theirs, q.Partner, viewer, afterRel.TheirCurrentWarScoreExact);
                    if (myWarScore == null || theirWarScore == null)
                    {
                        Plugin.Log?.LogWarning("[DiplomacyDetails] Incomplete native score components.");
                        return null;
                    }
                    var response = new DiplomaticDetailResponse
                    {
                        Selection = q,
                        SandboxFrame = after.Meta.SandboxFrame,
                        MyWarScore = myWarScore,
                        TheirWarScore = theirWarScore
                    };
                    if (WarDiplomacyDetailChecks.Safe(before, q, response) &&
                        WarDiplomacyDetailChecks.Safe(after, q, response)) return response;
                    Plugin.Log?.LogWarning("[DiplomacyDetails] Score failed the snapshot consistency check.");
                    return null;
                }

                if (q.Kind == WarDiplomacyDetailChecks.MoraleKind)
                {
                    if (!WarDiplomacyDetailChecks.CanQueryMorale(before, q, out _))
                        return null;
                    WorkingDiplomaticMoraleEvaluation workMine = null;
                    WorkingDiplomaticMoraleEvaluation workTheirs = null;
                    bool allocated = false;
                    if (!MainThreadWork.TryRun(() =>
                    {
                        workMine = new WorkingDiplomaticMoraleEvaluation();
                        workMine.Clear();
                        workTheirs = new WorkingDiplomaticMoraleEvaluation();
                        workTheirs.Clear();
                        allocated = true;
                    }, MainThreadWork.DefaultTimeoutMs, out _) || !allocated)
                        return null;

                    var mine = new RequestDiplomaticMoraleDetails
                    {
                        MyEmpireIndex = viewer,
                        OtherEmpireIndex = q.Partner,
                        Output = workMine
                    };
                    var theirs = new RequestDiplomaticMoraleDetails
                    {
                        MyEmpireIndex = q.Partner,
                        OtherEmpireIndex = viewer,
                        Output = workTheirs
                    };
                    bool Current() => LiveDiplomacyContactCurrent(viewer, q.Partner, q.LoadId, requireDirectWar: false);
                    if (!ReadDiplomaticDetail(mine, q, Current) ||
                        !ReadDiplomaticDetail(theirs, q, Current))
                        return null;

                    MoraleSideBreakdownDto myDto = null;
                    MoraleSideBreakdownDto theirDto = null;
                    if (!PreviewLockRetry.TryMainThreadLocked(() =>
                    {
                        myDto = null;
                        theirDto = null;
                        if (!Current()) return false;
                        myDto = FillMoraleOnMainThread(workMine, viewer, q.Partner);
                        theirDto = FillMoraleOnMainThread(workTheirs, q.Partner, viewer);
                        if (myDto != null && theirDto != null)
                        {
                            if (DiplomacyL1Access.TryGetNoDemandsWarSupportMultipliers(viewer, q.Partner, out var myMult, out var theirMult))
                            {
                                myDto.MoraleDeltaMultiplierExact = myMult;
                                theirDto.MoraleDeltaMultiplierExact = theirMult;
                            }
                            if (!myDto.MoraleDeltaMultiplierExact.HasValue)
                                myDto.MoraleDeltaMultiplierExact = TryReadEmbassyMoraleMultiplier(viewer, q.Partner);
                            if (!theirDto.MoraleDeltaMultiplierExact.HasValue)
                                theirDto.MoraleDeltaMultiplierExact = TryReadEmbassyMoraleMultiplier(q.Partner, viewer);
                        }
                        return myDto != null && theirDto != null;
                    }, out _, out _, q.LoadId))
                        return null;

                    var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: false, fresh: true);
                    if (after == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame ||
                        !WarDiplomacyDetailChecks.CanQueryMorale(after, q, out _))
                        return null;
                    var response = new DiplomaticDetailResponse
                    {
                        Selection = q,
                        SandboxFrame = after.Meta.SandboxFrame,
                        MyMorale = myDto,
                        TheirMorale = theirDto
                    };
                    return WarDiplomacyDetailChecks.Safe(before, q, response) &&
                        WarDiplomacyDetailChecks.Safe(after, q, response) ? response : null;
                }

                if (q.Kind == SharedUnitsKind)
                    return InspectSharedUnitsDetails(viewer, before, q);

                return null;
            }
            catch (SnapshotSyncHook.SnapshotUnavailableException) { throw; }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning("[DiplomacyDetails] Read-only evaluation unavailable (" + ex.GetType().Name + ")");
                return null;
            }
        }

        private static bool CanQuerySharedUnitsLocal(EmpireCompleteHumanView view, DiplomaticDetailRequest q) =>
            view?.Diplomacy?.ExpansionActive == true &&
            WarDiplomacyDetailChecks.CanQuerySharedUnits(view, q, out _);

        private const ConsulatActionFailureFlags SharedUnitsLiveBlockingFlags =
            ConsulatActionFailureFlags.InitiatorHasNoFunctionalConsulat |
            ConsulatActionFailureFlags.OtherHasNoFunctionalConsulat |
            ConsulatActionFailureFlags.AtWar |
            ConsulatActionFailureFlags.EmpiresDontKnowEachOthers |
            ConsulatActionFailureFlags.ActionLocked |
            ConsulatActionFailureFlags.WrongEmpire |
            ConsulatActionFailureFlags.FeatureNotImplemented |
            ConsulatActionFailureFlags.InitiatorConsulatIsInactive |
            ConsulatActionFailureFlags.OtherConsulatIsInactive |
            ConsulatActionFailureFlags.AtWarBetweenOurLiege |
            ConsulatActionFailureFlags.AtWarWithMyLiege |
            ConsulatActionFailureFlags.AtWarWithYourLiege;

        private static bool LiveSharedUnitsScopeCurrent(int viewer, int peer, string loadId) =>
            CityRead.Locked(() =>
            {
                if (!LiveDiplomacyContactCurrent(viewer, peer, loadId, requireDirectWar: false))
                    return false;
                var empires = AISnapshots.Game?.MajorEmpires;
                if (empires == null || viewer >= empires.Length || peer >= empires.Length)
                    return false;
                var me = empires[viewer];
                var them = empires[peer];
                if (me == null || them == null || !me.HasConsulate)
                    return false;
                var ownEmb = me.EmbassiesByEmpireIndex != null && peer < me.EmbassiesByEmpireIndex.Length
                    ? me.EmbassiesByEmpireIndex[peer] : null;
                if (ownEmb == null || ownEmb.UsedState == DiplomaticStateType.War || ownEmb.CurrentState == DiplomaticStateType.War)
                    return false;
                var rel = ownEmb.Relation;
                if (rel?.ConsulateAgreementsInfo != null)
                {
                    for (int i = 0; i < rel.ConsulateAgreementsInfo.Length; i++)
                    {
                        var ag = rel.ConsulateAgreementsInfo[i];
                        if (ag.AgreementType == DiplomaticConsulatAgreement.BuildOtherEmblematicUnit &&
                            (ag.State == ConsulatAgreementState.Accepted || ag.State == ConsulatAgreementState.Proposed))
                            return true;
                    }
                }
                if (rel != null)
                {
                    var prop = rel.ConsulateAgreementProposition;
                    if (prop.AgreementType == DiplomaticConsulatAgreement.BuildOtherEmblematicUnit &&
                        (prop.Status == TreatyStatus.Proposed || prop.Status == TreatyStatus.Countered))
                        return true;
                }
                int idx = (int)DiplomaticConsulatAgreement.BuildOtherEmblematicUnit;
                int proposeIdx = (int)ConsulatAgreementAction.Propose;
                var matrix = ownEmb.ConsulateFailuresPerAgreementPerAction;
                if (matrix != null && idx >= 0 && idx < matrix.Length &&
                    matrix[idx] != null && proposeIdx >= 0 && proposeIdx < matrix[idx].Length)
                {
                    return (matrix[idx][proposeIdx] & SharedUnitsLiveBlockingFlags) == ConsulatActionFailureFlags.None;
                }
                return false;
            });

        private static DiplomaticDetailResponse InspectSharedUnitsDetails(
            int viewer, EmpireCompleteHumanView before, DiplomaticDetailRequest q)
        {
            if (!CanQuerySharedUnitsLocal(before, q))
                return null;

            bool Current() => ConsulateFacts.Expansion() == true &&
                LiveSharedUnitsScopeCurrent(viewer, q.Partner, q.LoadId);

            ulong partnerGuid = 0UL;
            if (!PreviewLockRetry.TryMainThreadLocked(() =>
            {
                partnerGuid = 0UL;
                if (!Current()) return false;
                var empires = AISnapshots.Game?.MajorEmpires;
                if (empires == null || q.Partner < 0 || q.Partner >= empires.Length) return false;
                var partnerEmp = empires[q.Partner];
                if (partnerEmp != null && partnerEmp.IsAlive && partnerEmp.EmpireIndex == q.Partner)
                    partnerGuid = partnerEmp.SimulationEntityGUID;
                return partnerGuid != 0UL;
            }, out _, out _, q.LoadId) || partnerGuid == 0UL)
                return null;

            var req = new RequestSharedUnitsInfo
            {
                OtherEmpireGUID = new SimulationEntityGUID(partnerGuid)
            };
            if (!ReadDiplomaticDetail(req, q, Current))
                return null;

            SharedUnitsPreviewDto preview = null;
            if (!PreviewLockRetry.TryMainThreadLocked(() =>
            {
                preview = null;
                if (!Current() || req.OtherEmpireIndex != q.Partner) return false;
                var built = new SharedUnitsPreviewDto
                {
                    ViewerEmpireIndex = viewer,
                    OtherEmpireIndex = q.Partner
                };
                var infos = req.SharedUnitInfos;
                if (infos != null && infos.Data != null && infos.Length > 0)
                {
                    int len = Math.Min(infos.Length, infos.Data.Length);
                    for (int i = 0; i < len; i++)
                    {
                        var item = infos.Data[i];
                        if (item.UnitDefinition == null) continue;
                        string defName = StaticString.IsNullOrEmpty(item.UnitDefinition.Name)
                            ? string.Empty : item.UnitDefinition.Name.ToString();
                        string locName = string.IsNullOrEmpty(defName)
                            ? string.Empty : LocalizationResolver.LocalizeKey(defName, defName);
                        var props = item.UnitPropertiesEvaluation;
                        built.Units.Add(new SharedUnitOptionDto
                        {
                            UnitDefinitionName = defName,
                            LocalizedName = locName,
                            IsAvailable = item.IsAvailable,
                            IsProhibited = item.IsProhibited,
                            IsAir = props != null ? (bool?)props.IsAir : null,
                            IsNaval = props != null ? (bool?)props.IsNaval : null,
                            IsVehicle = props != null ? (bool?)props.IsVehicle : null,
                            CombatStrengthExact = props != null ? NativeValue.Exact(props.CombatStrength) : null,
                            BaseStrengthExact = props != null ? NativeValue.Exact(props.BaseStrength) : null,
                            LandSpeedExact = props != null ? NativeValue.Exact(props.LandSpeed) : null,
                            NavalSpeedExact = props != null ? NativeValue.Exact(props.NavalSpeed) : null,
                            AttackRangeExact = props != null ? NativeValue.Exact(props.AttackRange) : null,
                            VisionRangeExact = props != null ? NativeValue.Exact(props.VisionRange) : null,
                            UnitUpkeepExact = props != null ? NativeValue.Exact(props.UnitUpkeep) : null,
                            AntiAirCombatStrengthExact = props != null ? NativeValue.Exact(props.AntiAirCombatStrength) : null
                        });
                    }
                }
                preview = built;
                return true;
            }, out _, out _, q.LoadId) || preview == null)
                return null;

            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: false, fresh: true);
            if (after == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame ||
                !CanQuerySharedUnitsLocal(after, q))
                return null;

            var response = new DiplomaticDetailResponse
            {
                Selection = q,
                SandboxFrame = after.Meta.SandboxFrame,
                SharedUnits = preview
            };
            return WarDiplomacyDetailChecks.Safe(before, q, response) &&
                   WarDiplomacyDetailChecks.Safe(after, q, response)
                ? response
                : null;
        }
    }
}
