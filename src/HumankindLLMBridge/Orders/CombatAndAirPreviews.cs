using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using Math = System.Math;
using Amplitude;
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
        private const int CombatPreviewDispatchMaxRetries = PreviewLockRetry.DefaultMaxAttempts;
        private const int CombatPreviewDispatchRetryDelayMs = PreviewLockRetry.DefaultRetryDelayMs;

        private static string DefaultCombatPreviewError(string status)
        {
            if (string.IsNullOrWhiteSpace(status)) return "CombatPreviewUnavailable: combat preview failed.";
            switch (status)
            {
                case "InvalidRequest": return "InvalidRequest: combat preview parameters are missing or invalid.";
                case "OutOfScope": return "OutOfScope: target is outside this viewer's permitted visibility or ownership scope.";
                case "Stale": return "Stale: game state changed while evaluating combat preview.";
                case "Unavailable": return "Unavailable: combat preview data is unavailable.";
                case "DispatchUnavailable": return "DispatchUnavailable: sandbox or main-thread dispatch timed out or was busy.";
                default: return status + ": combat preview request failed.";
            }
        }

        private static NativeCombatQueryResponse CombatPreviewFail(NativeCombatQueryRequest q, string status, string error = null)
        {
            // A private visibility check, missing reflection data and a failed read
            // must not provide different signals about hidden participants.
            bool instant = q != null && q.Kind == CombatPreviewChecks.InstantBattleKind;
            string finalStatus = instant ? "Unavailable" : (string.IsNullOrWhiteSpace(status) ? "Unavailable" : status);
            string finalError = instant
                ? "Unavailable: instant battle preview is unavailable."
                : (!string.IsNullOrWhiteSpace(error) ? error : DefaultCombatPreviewError(finalStatus));
            return new NativeCombatQueryResponse
            {
                Selection = q,
                Succeeded = false,
                RequestStatus = finalStatus,
                Error = finalError
            };
        }

        private static bool CombatPreviewMatchCurrent(NativeCombatQueryRequest q) =>
            q != null &&
            SandboxManager.IsStarted &&
            SnapshotSyncHook.MatchesLoad(q.LoadId) &&
            q.GameId == SandboxAccess.GameId &&
            CityRead.Locked(() => AISnapshots.Game?.Turn == q.Turn);

        private static bool CombatPreviewReadWithRetry(
            Request request,
            int turn,
            string loadId,
            Func<bool> stillCurrent,
            out string status)
        {
            return PreviewLockRetry.TryReadPlayerRequestWithRetry(request, turn, loadId, stillCurrent, out status);
        }

        private static string CombatPreviewDescribeArmyFlags(ArmyActionFailureFlags flags)
        {
            if (flags.Equals(ArmyActionFailureFlags.None))
                return "None";
            string p1 = NativeFlags.Describe(flags.FirstFailureFlags);
            string p2 = NativeFlags.Describe(flags.SecondFailureFlags);
            if (p1 == null || p2 == null)
                return null;
            if (p1 == "None") return p2;
            if (p2 == "None") return p1;
            return p1 + "|" + p2;
        }

        private static bool CombatPreviewTryTileCoords(AIWorldSnapshot world, int tileIndex, out int? col, out int? row)
        {
            col = null;
            row = null;
            if (world?.Tiles == null || tileIndex < 0 || tileIndex >= world.Tiles.Length)
                return false;
            var wp = world.Tiles[tileIndex].WorldPosition;
            if (!wp.IsWorldPositionValid() || wp.ToTileIndex() != tileIndex)
                return false;
            col = wp.Column;
            row = wp.Row;
            return true;
        }

        private static string CombatPreviewResolveTerrainName(AIWorldSnapshot world, byte terrainTypeIndex)
        {
            var defs = world?.TerrainTypeDefinitions;
            if (defs == null || terrainTypeIndex >= defs.Length || defs[terrainTypeIndex] == null)
                return null;
            var name = defs[terrainTypeIndex].Name;
            return StaticString.IsNullOrEmpty(name) ? null : name.ToString();
        }

        private static RewardsRangePreviewDto CombatPreviewBuildRewardsRange(RewardsRange range) =>
            new RewardsRangePreviewDto
            {
                MinExact = NativeValue.Exact(range.Minimum),
                MaxExact = NativeValue.Exact(range.Maximum)
            };

        private static List<UnitSimplifiedPreviewDto> CombatPreviewExtractSimplifiedUnits(
            ListOfStruct<UnitSimplifiedData> list,
            EmpireCompleteHumanView before,
            EmpireCompleteHumanView after)
        {
            var result = new List<UnitSimplifiedPreviewDto>();
            if (list == null || list.Length < 0 || list.Length > (list.Data?.Length ?? 0)) return null;
            int count = list.Length;
            for (int i = 0; i < count; i++)
            {
                var u = list.Data[i];
                ulong rawGuid = (ulong)u.GUID;
                ulong? safeGuid = rawGuid != 0UL &&
                    CombatPreviewChecks.OwnsUnit(before, rawGuid) &&
                    CombatPreviewChecks.OwnsUnit(after, rawGuid)
                    ? (ulong?)rawGuid
                    : null;
                result.Add(new UnitSimplifiedPreviewDto
                {
                    UnitGuid = safeGuid,
                    CombatStrengthExact = NativeValue.Exact(u.CombatStrength),
                    DamageResistanceExact = NativeValue.Exact(u.DamageResistance),
                    HealthRatioExact = NativeValue.Exact(u.HealthRatio),
                    ExperienceToReceiveExact = NativeValue.Exact(u.ExperienceToReceive),
                    AttackRangeExact = NativeValue.Exact(u.AttackRange),
                    IsRanged = u.IsRanged,
                    IsFortification = u.IsFortification,
                    CanRetaliate = u.CanRetaliate,
                    CanAttackUnits = u.CanAttackUnits,
                    CanAttackFortifications = u.CanAttackFortifications,
                    IsOnWater = u.IsOnWater
                });
            }
            return result;
        }

        private static NativeCombatQueryResponse CombatPreviewFinalize(
            EmpireCompleteHumanView before,
            EmpireCompleteHumanView after,
            NativeCombatQueryRequest q,
            NativeCombatQueryResponse resp)
        {
            if (after == null || !CombatPreviewChecks.SafeResponse(before, after, q, resp))
                return CombatPreviewFail(q, "ValidationFailed");
            return resp;
        }

        internal static NativeCombatQueryResponse InspectCombatPreview(int viewer, NativeCombatQueryRequest q)
        {
            if (q == null || viewer < 0 || q.Viewer != viewer || !CombatPreviewChecks.ValidRequest(q))
                return CombatPreviewFail(q, "InvalidRequest");

            try
            {
                if (!SandboxManager.IsStarted || q.GameId != SandboxAccess.GameId || !SnapshotSyncHook.MatchesLoad(q.LoadId))
                    return CombatPreviewFail(q, "Stale");

                bool needHexes =
                    q.Kind == CombatPreviewChecks.JoinBattleKind ||
                    q.Kind == CombatPreviewChecks.UseAirportKind ||
                    q.Kind == CombatPreviewChecks.RansackTargetsKind ||
                    q.Kind == CombatPreviewChecks.InfiltrationCandidatesKind ||
                    q.Kind == CombatPreviewChecks.CutForestKind ||
                    (q.Kind == CombatPreviewChecks.InfiltrationEffectsKind && !q.InfiltrationInfoIndex.HasValue && q.TileIndex.HasValue) ||
                    q.Kind == CombatPreviewChecks.TerritoryStealthKind ||
                    q.Kind == CombatPreviewChecks.AntiAirKind ||
                    q.Kind == CombatPreviewChecks.RansackTradeNodeKind ||
                    q.Kind == CombatPreviewChecks.StealTargetKind ||
                    q.Kind == CombatPreviewChecks.LeechTargetsKind ||
                    q.Kind == CombatPreviewChecks.ManipulatedStatusKind ||
                    (q.Kind == CombatPreviewChecks.NuclearReadinessKind && q.TileIndex.HasValue);

                var before = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: needHexes, fresh: true);
                if (!CombatPreviewChecks.MatchesView(before, q))
                    return CombatPreviewFail(q, "Stale");

                switch (q.Kind)
                {
                    case CombatPreviewChecks.RetreatKind:
                        return InspectRetreatPreview(viewer, q, before);
                    case CombatPreviewChecks.InstantBattleKind:
                        return InspectInstantBattlePreview(viewer, q, before);
                    case CombatPreviewChecks.JoinBattleKind:
                        return InspectJoinBattlePreview(viewer, q, before);
                    case CombatPreviewChecks.SquadronPatrolKind:
                        return InspectSquadronPatrolPreview(viewer, q, before);
                    case CombatPreviewChecks.UseAirportKind:
                        return InspectUseAirportPreview(viewer, q, before);
                    case CombatPreviewChecks.RansackTargetsKind:
                        return InspectRansackTargetsPreview(viewer, q, before);
                    case CombatPreviewChecks.InfiltrationCandidatesKind:
                        return InspectInfiltrationCandidatesPreview(viewer, q, before);
                    case CombatPreviewChecks.InfiltrationEffectsKind:
                        return InspectInfiltrationEffectsPreview(viewer, q, before);
                    case CombatPreviewChecks.StealthRegenKind:
                        return InspectStealthRegenPreview(viewer, q, before);
                    case CombatPreviewChecks.TerritoryStealthKind:
                        return InspectTerritoryStealthPreview(viewer, q, before);
                    case CombatPreviewChecks.CutForestKind:
                        return InspectCutForestPreview(viewer, q, before);
                    case CombatPreviewChecks.AntiAirKind:
                        return InspectAntiAirPreview(viewer, q, before);
                    case CombatPreviewChecks.RansackTradeNodeKind:
                        return InspectRansackTradeNodePreview(viewer, q, before);
                    case CombatPreviewChecks.StealTargetKind:
                        return InspectStealTargetPreview(viewer, q, before);
                    case CombatPreviewChecks.LeechTargetsKind:
                        return InspectLeechTargetsPreview(viewer, q, before);
                    case CombatPreviewChecks.StealingTradeKind:
                        return InspectStealingTradePreview(viewer, q, before);
                    case CombatPreviewChecks.ManipulatedStatusKind:
                        return InspectManipulatedStatusPreview(viewer, q, before);
                    case CombatPreviewChecks.TerritoryStealthBreakdownKind:
                        // This territory pin has no IStealthDetectionTerritoryProvider.
                        return CombatPreviewFail(q,"OutOfScope");
                    case CombatPreviewChecks.NuclearReadinessKind:
                        return InspectNuclearReadinessPreview(viewer, q, before);
                    default:
                        return CombatPreviewFail(q, "InvalidRequest");
                }
            }
            catch (SnapshotSyncHook.SnapshotUnavailableException) { throw; }
            catch (Exception)
            {
                return CombatPreviewFail(q, "Unavailable");
            }
        }

        private static NativeCombatQueryResponse InspectRetreatPreview(
            int viewer, NativeCombatQueryRequest q, EmpireCompleteHumanView before)
        {
            if (!q.BattleGuid.HasValue || q.BattleGuid.Value == 0UL)
                return CombatPreviewFail(q, "InvalidRequest");
            ulong battleGuid = q.BattleGuid.Value;
            var chosen=TacticalGuard.Find(before,battleGuid);
            if (!CombatPreviewChecks.ParticipatesInBattle(before, battleGuid) ||
                !BattleViewerProjection.RetreatVisible(chosen,viewer))
                return CombatPreviewFail(q, "OutOfScope");

            var req = new RequestCanRetreatBattle
            {
                BattleGUID = new SimulationEntityGUID(battleGuid),
                EmpireIndex = viewer
            };

            bool Current() => CityRead.Locked(() =>
                CombatPreviewMatchCurrent(q) &&
                BattleRoundReader.TryRead(battleGuid, viewer, out var facts) &&
                facts.IsFinished == false &&
                BattleReportL1Reader.CurrentRetreatWindow(chosen,facts.LiveBattle,viewer) &&
                CompleteHumanStateExtractor.IsBattleContender(battleGuid, viewer));

            if (!CombatPreviewReadWithRetry(req, q.Turn, q.LoadId, Current, out string status))
                return CombatPreviewFail(q, status);

            if ((ulong)req.BattleGUID != battleGuid || req.EmpireIndex != viewer)
                return CombatPreviewFail(q, "Stale");

            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: false, fresh: true);
            if (after == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return CombatPreviewFail(q, "Stale");

            string flagsDesc = NativeFlags.Describe(req.FailureFlags);
            bool? canRetreat = flagsDesc == null
                ? (bool?)null
                : (bool?)(req.FailureFlags == BattleRetreatFailureFlags.None);

            var resp = new NativeCombatQueryResponse
            {
                Selection = q,
                SandboxFrame = after.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = status,
                Retreat = new BattleRetreatPreviewDto
                {
                    BattleGuid = battleGuid,
                    FailureFlags = flagsDesc,
                    CanRetreat = canRetreat
                }
            };
            return CombatPreviewFinalize(before, after, q, resp);
        }

        private static NativeCombatQueryResponse InspectInstantBattlePreview(
            int viewer, NativeCombatQueryRequest q, EmpireCompleteHumanView before)
        {
            if (!q.BattleGuid.HasValue || q.BattleGuid.Value == 0UL)
                return CombatPreviewFail(q, "InvalidRequest");
            ulong battleGuid = q.BattleGuid.Value;

            string mode=CombatPreviewChecks.InstantMode(before,battleGuid);
            if (mode==null || mode!=q.BattleType || LlmTurnBarrierController.IsManualBattleSeat(viewer) ||
                !Enum.TryParse(mode,false,out RequestInstantBattleResult.InstantBattleType battleType) ||
                !Enum.IsDefined(typeof(RequestInstantBattleResult.InstantBattleType),battleType))
                return CombatPreviewFail(q,"Unavailable");

            string preFail = null;
            if (!PreviewLockRetry.TryMainThreadLocked(() =>
            {
                preFail = null;
                if (!CombatPreviewMatchCurrent(q) || LlmTurnBarrierController.IsManualBattleSeat(viewer) ||
                    !BattleRoundReader.TryRead(battleGuid, viewer, out var preFacts) ||
                    preFacts.BattleState != BattlePhase.StateConfirmation || preFacts.IsFinished != false || preFacts.CanHumanInstantResolve != true ||
                    !CompleteHumanStateExtractor.IsBattleContender(battleGuid, viewer))
                {
                    preFail = "OutOfScope";
                    return true;
                }
                if (!CombatPreviewAllEnemyContendersVisible(preFacts.LiveBattle, viewer))
                {
                    preFail = "Unavailable";
                    return true;
                }
                return true;
            }, out _, out _, q.LoadId))
                return CombatPreviewFail(q, "DispatchUnavailable");
            if (preFail != null)
                return CombatPreviewFail(q, preFail);

            // Critical pre-allocation: Sandbox.ProcessInstantBattleResult immediately invokes
            // Result.InstantResolveContext.Clear() on the sandbox thread.
            var req = new RequestInstantBattleResult();
            req.Result = new RequestInstantBattleResult.InstantBattleResult
            {
                BattleGuid = battleGuid,
                BattleType = battleType,
                // The native hover request leaves additional participants unset.
                InstantResolveContext = new InstantResolveBattleContext()
            };

            bool Current() => CityRead.Locked(() =>
                CombatPreviewMatchCurrent(q) &&
                !LlmTurnBarrierController.IsManualBattleSeat(viewer) &&
                BattleRoundReader.TryRead(battleGuid, viewer, out var facts) &&
                facts.BattleState == BattlePhase.StateConfirmation && facts.IsFinished == false &&
                facts.CanHumanInstantResolve == true &&
                CompleteHumanStateExtractor.IsBattleContender(battleGuid, viewer) &&
                CombatPreviewAllEnemyContendersVisible(facts.LiveBattle, viewer));

            if (!CombatPreviewReadWithRetry(req, q.Turn, q.LoadId, Current, out string status))
                return CombatPreviewFail(q, status);

            if (req.Result.BattleGuid != battleGuid ||
                req.Result.BattleType != battleType ||
                req.Result.AdditionalAttackerGuid != 0UL ||
                req.Result.AdditionalDefenderGuid != 0UL)
                return CombatPreviewFail(q, "Stale");

            if (req.Result.RequestSuccess && req.Result.InstantResolveContext != null)
            {
                string postFail = null;
                if (!PreviewLockRetry.TryMainThreadLocked(() =>
                {
                    postFail = null;
                    if (!CombatPreviewMatchCurrent(q) || LlmTurnBarrierController.IsManualBattleSeat(viewer) ||
                        !BattleRoundReader.TryRead(battleGuid, viewer, out var postFacts) ||
                        postFacts.BattleState != BattlePhase.StateConfirmation || postFacts.IsFinished != false || postFacts.CanHumanInstantResolve != true ||
                        !CompleteHumanStateExtractor.IsBattleContender(battleGuid, viewer))
                    {
                        postFail = "Stale";
                        return true;
                    }
                    var ctxCheck = req.Result.InstantResolveContext;
                    if (!CombatPreviewAllEnemyContendersVisible(postFacts.LiveBattle, viewer) ||
                        !CombatPreviewAllSimplifiedEnemiesVisible(ctxCheck.AttackerUnits, viewer, postFacts.LiveBattle) ||
                        !CombatPreviewAllSimplifiedEnemiesVisible(ctxCheck.DefenderUnits, viewer, postFacts.LiveBattle))
                    {
                        postFail = "Unavailable";
                        return true;
                    }
                    return true;
                }, out bool postBusy, out bool postDispatchBusy, q.LoadId))
                    return CombatPreviewFail(q, (postBusy || postDispatchBusy) ? "DispatchUnavailable" : "Stale");
                if (postFail != null)
                    return CombatPreviewFail(q, postFail);
            }

            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: false, fresh: true);
            if (after == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return CombatPreviewFail(q, "Stale");

            var dto = new InstantBattlePreviewDto
            {
                BattleGuid = battleGuid,
                BattleType = battleType.ToString(),
                RequestSuccess = req.Result.RequestSuccess
            };

            if (req.Result.RequestSuccess && req.Result.InstantResolveContext != null)
            {
                var ctx = req.Result.InstantResolveContext;
                dto.Winner = Enum.IsDefined(typeof(InteropBattleGroupRoleType), ctx.Winner)
                    ? ctx.Winner.ToString()
                    : null;
                dto.TotalFortificationDamageExact = NativeValue.Exact(ctx.TotalFortificationDamage);
                dto.AttackerUnits = CombatPreviewExtractSimplifiedUnits(ctx.AttackerUnits, before, after);
                dto.DefenderUnits = CombatPreviewExtractSimplifiedUnits(ctx.DefenderUnits, before, after);
            }

            var resp = new NativeCombatQueryResponse
            {
                Selection = q,
                SandboxFrame = after.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = status,
                InstantBattle = dto
            };
            return CombatPreviewFinalize(before, after, q, resp);
        }

        private static NativeCombatQueryResponse InspectJoinBattlePreview(
            int viewer, NativeCombatQueryRequest q, EmpireCompleteHumanView before)
        {
            if (!q.BattleGuid.HasValue || q.BattleGuid.Value == 0UL ||
                !q.ArmyGuid.HasValue || q.ArmyGuid.Value == 0UL ||
                !q.TileIndex.HasValue || q.TileIndex.Value < 0)
                return CombatPreviewFail(q, "InvalidRequest");

            ulong battleGuid = q.BattleGuid.Value;
            ulong armyGuid = q.ArmyGuid.Value;
            int targetTile = q.TileIndex.Value;

            var armyBefore = FieldIdentity.Army(before, armyGuid);
            if (armyBefore == null ||
                !CombatPreviewChecks.VisibleBattle(before, battleGuid) ||
                !CombatPreviewChecks.ExploredTile(before, targetTile) ||
                !CombatPreviewChecks.VisibleTile(before, targetTile))
                return CombatPreviewFail(q, "OutOfScope");

            var req = new RequestJoinBattleAvailability();
            req.Clear();
            req.BattleGuid = new SimulationEntityGUID(battleGuid);
            req.ArmyGuid = new SimulationEntityGUID(armyGuid);
            req.TargetTileIndex = targetTile;

            bool Current() => CityRead.Locked(() =>
            {
                if (!CombatPreviewMatchCurrent(q)) return false;
                var game = AISnapshots.Game;
                var world = AISnapshots.World;
                if (game == null || world?.Tiles == null || targetTile >= world.Tiles.Length)
                    return false;
                if (!game.IsPositionExploredFor(targetTile, viewer) ||
                    game.VisibilityMap == null || targetTile >= game.VisibilityMap.Length ||
                    !game.IsPositionVisibleFor(targetTile, viewer))
                    return false;
                if (!CompleteHumanStateExtractor.TryOwnCollection(viewer, armyGuid, armyBefore.TileIndex, false, out _))
                    return false;
                return BattleRoundReader.TryRead(battleGuid, viewer, out var facts) && facts.IsFinished == false;
            });

            if (!CombatPreviewReadWithRetry(req, q.Turn, q.LoadId, Current, out string status))
                return CombatPreviewFail(q, status);

            if ((ulong)req.BattleGuid != battleGuid || (ulong)req.ArmyGuid != armyGuid || req.TargetTileIndex != targetTile)
                return CombatPreviewFail(q, "Stale");

            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: true, fresh: true);
            if (after == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame ||
                !CombatPreviewChecks.VisibleTile(after, targetTile))
                return CombatPreviewFail(q, "Stale");

            var publicFlags = req.FailureFlags;
            string flagsDesc;
            bool? canJoin;
            if ((publicFlags & BattleReinforcementFailureFlags.OccupiedPosition) != 0 &&
                (!CombatPreviewChecks.CanExplainJoinBattleOccupiedPosition(before, targetTile) ||
                 !CombatPreviewChecks.CanExplainJoinBattleOccupiedPosition(after, targetTile)))
            {
                // A-P2-3: DepartmentOfBattles.GetBattleReinforcementFailureFlag early-returns
                // OccupiedPosition before fortified-district and GetCommonBattleReinforcementFailureFlag
                // checks. Never turn an unexplained/stealth OccupiedPosition into CanJoin = true;
                // fail closed instead.
                flagsDesc = null;
                canJoin = null;
            }
            else
            {
                flagsDesc = NativeFlags.Describe(publicFlags);
                canJoin = flagsDesc == null
                    ? (bool?)null
                    : (bool?)(publicFlags == BattleReinforcementFailureFlags.None);
            }

            var resp = new NativeCombatQueryResponse
            {
                Selection = q,
                SandboxFrame = after.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = status,
                JoinBattle = new JoinBattlePreviewDto
                {
                    BattleGuid = battleGuid,
                    ArmyGuid = armyGuid,
                    TargetTileIndex = targetTile,
                    FailureFlags = flagsDesc,
                    CanJoin = canJoin
                }
            };
            return CombatPreviewFinalize(before, after, q, resp);
        }

        private static NativeCombatQueryResponse InspectSquadronPatrolPreview(
            int viewer, NativeCombatQueryRequest q, EmpireCompleteHumanView before)
        {
            if (!q.SquadronGuid.HasValue || q.SquadronGuid.Value == 0UL)
                return CombatPreviewFail(q, "InvalidRequest");
            ulong squadronGuid = q.SquadronGuid.Value;

            var sqBefore = FieldIdentity.Squadron(before, squadronGuid);
            if (sqBefore == null)
                return CombatPreviewFail(q, "OutOfScope");

            var req = new RequestSquadronPatrolFailures
            {
                SquadronGuid = new SimulationEntityGUID(squadronGuid)
            };
            if (req.PatrolFailuresPerUnit == null)
                req.PatrolFailuresPerUnit = new Dictionary<ulong, SquadronActionFailureFlags>();

            bool Current() => CityRead.Locked(() =>
                CombatPreviewMatchCurrent(q) &&
                CompleteHumanStateExtractor.TryOwnCollection(viewer, squadronGuid, sqBefore.TileIndex, true, out _));

            if (!CombatPreviewReadWithRetry(req, q.Turn, q.LoadId, Current, out string status))
                return CombatPreviewFail(q, status);

            if ((ulong)req.SquadronGuid != squadronGuid || req.PatrolFailuresPerUnit == null)
                return CombatPreviewFail(q, "Stale");

            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: false, fresh: true);
            if (after == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return CombatPreviewFail(q, "Stale");

            var sqAfter = FieldIdentity.Squadron(after, squadronGuid);
            if (sqAfter?.Units == null)
                return CombatPreviewFail(q, "Stale");

            var units = new List<SquadronPatrolUnitPreviewDto>(req.PatrolFailuresPerUnit.Count);
            foreach (var kvp in req.PatrolFailuresPerUnit.OrderBy(k => k.Key))
            {
                if (kvp.Key == 0UL || !sqAfter.Units.Exists(u => u != null && u.UnitGuid == kvp.Key))
                    return CombatPreviewFail(q, "Stale");
                string flagsDesc = NativeFlags.Describe(kvp.Value);
                bool? canPatrol = flagsDesc == null
                    ? (bool?)null
                    : (bool?)(kvp.Value == SquadronActionFailureFlags.None);
                units.Add(new SquadronPatrolUnitPreviewDto
                {
                    UnitGuid = kvp.Key,
                    FailureFlags = flagsDesc,
                    CanPatrol = canPatrol
                });
            }

            var resp = new NativeCombatQueryResponse
            {
                Selection = q,
                SandboxFrame = after.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = status,
                SquadronPatrol = new SquadronPatrolPreviewDto
                {
                    SquadronGuid = squadronGuid,
                    Units = units
                }
            };
            return CombatPreviewFinalize(before, after, q, resp);
        }

        private static NativeCombatQueryResponse InspectUseAirportPreview(
            int viewer, NativeCombatQueryRequest q, EmpireCompleteHumanView before)
        {
            if (!q.ArmyGuid.HasValue || q.ArmyGuid.Value == 0UL ||
                !q.DepartureTileIndex.HasValue || q.DepartureTileIndex.Value < 0 ||
                !q.ArrivalTileIndex.HasValue || q.ArrivalTileIndex.Value < 0)
                return CombatPreviewFail(q, "InvalidRequest");

            ulong armyGuid = q.ArmyGuid.Value;
            int departureTile = q.DepartureTileIndex.Value;
            int arrivalTile = q.ArrivalTileIndex.Value;

            var armyBefore = FieldIdentity.Army(before, armyGuid);
            if (armyBefore == null ||
                !CombatPreviewChecks.CanInspectAirportTile(before, departureTile) ||
                !CombatPreviewChecks.CanInspectAirportTile(before, arrivalTile))
                return CombatPreviewFail(q, "OutOfScope");

            bool depIsOwnAirport = CombatPreviewChecks.OwnAirportTile(before, departureTile);
            bool arrIsOwnAirport = CombatPreviewChecks.OwnAirportTile(before, arrivalTile);

            var req = new RequestUseAirportFailures
            {
                ArmyGuid = new SimulationEntityGUID(armyGuid),
                DepartureTileIndex = departureTile,
                ArrivalTileIndex = arrivalTile
            };

            bool Current() => CityRead.Locked(() =>
            {
                if (!CombatPreviewMatchCurrent(q)) return false;
                var game = AISnapshots.Game;
                var world = AISnapshots.World;
                if (game == null || world?.Tiles == null ||
                    departureTile >= world.Tiles.Length || arrivalTile >= world.Tiles.Length)
                    return false;
                if (!game.IsPositionExploredFor(departureTile, viewer) ||
                    (!game.IsPositionVisibleFor(departureTile, viewer) && !depIsOwnAirport))
                    return false;
                if (!game.IsPositionExploredFor(arrivalTile, viewer) ||
                    (!game.IsPositionVisibleFor(arrivalTile, viewer) && !arrIsOwnAirport))
                    return false;
                return CompleteHumanStateExtractor.TryOwnCollection(viewer, armyGuid, armyBefore.TileIndex, false, out _);
            });

            if (!CombatPreviewReadWithRetry(req, q.Turn, q.LoadId, Current, out string status))
                return CombatPreviewFail(q, status);

            if ((ulong)req.ArmyGuid != armyGuid ||
                req.DepartureTileIndex != departureTile ||
                req.ArrivalTileIndex != arrivalTile)
                return CombatPreviewFail(q, "Stale");

            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: true, fresh: true);
            if (after == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return CombatPreviewFail(q, "Stale");

            bool arrVisible = CombatPreviewChecks.VisibleTile(before, arrivalTile) &&
                CombatPreviewChecks.VisibleTile(after, arrivalTile);
            var effectiveArrivalFailures = req.ArrivalFailures;
            if (!arrVisible && req.IsArrivalAirport)
            {
                // Strict FoW: a fogged/blinded own airport must never reveal a foreign army
                // or battle standing on top via ArrivalFailures or CanUse, nor leak a foreign
                // army's size or nomadic/mercenary type via ArmyOnTopIsFull / IncompatibleArmyOnTop.
                const AvailableAirportFailureFlags hiddenOccupancyMask =
                    AvailableAirportFailureFlags.ForeignArmyOnTop |
                    AvailableAirportFailureFlags.BattleOnTop;
                const AvailableAirportFailureFlags foreignArmyDetailMask =
                    AvailableAirportFailureFlags.ArmyOnTopIsFull |
                    AvailableAirportFailureFlags.IncompatibleArmyOnTop;
                bool ownArmyOnArrival = CombatPreviewChecks.OwnArmyAtTile(before, arrivalTile) &&
                    CombatPreviewChecks.OwnArmyAtTile(after, arrivalTile);
                if ((req.ArrivalFailures & AvailableAirportFailureFlags.ForeignArmyOnTop) != 0 ||
                    !ownArmyOnArrival)
                {
                    effectiveArrivalFailures &= ~foreignArmyDetailMask;
                }
                effectiveArrivalFailures &= ~hiddenOccupancyMask;
            }

            string depFlags = CombatPreviewDescribeArmyFlags(req.UseDepartureAirportFailures);
            string arrFlags = req.IsArrivalAirport ? NativeFlags.Describe(effectiveArrivalFailures) : null;
            bool? canUse = depFlags == null || (req.IsArrivalAirport && arrFlags == null)
                ? (bool?)null
                : (bool?)(req.IsArrivalAirport &&
                    req.UseDepartureAirportFailures.Equals(ArmyActionFailureFlags.None) &&
                    effectiveArrivalFailures == AvailableAirportFailureFlags.None);

            var resp = new NativeCombatQueryResponse
            {
                Selection = q,
                SandboxFrame = after.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = status,
                UseAirport = new UseAirportPreviewDto
                {
                    ArmyGuid = armyGuid,
                    DepartureTileIndex = departureTile,
                    ArrivalTileIndex = arrivalTile,
                    IsArrivalAirport = req.IsArrivalAirport,
                    DepartureFailureFlags = depFlags,
                    ArrivalFailureFlags = arrFlags,
                    CanUse = canUse
                }
            };
            return CombatPreviewFinalize(before, after, q, resp);
        }

        private static NativeCombatQueryResponse InspectRansackTargetsPreview(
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

            var req = new RequestRansackTargetsOnTerritory();
            req.Request.TerritoryIndex = (uint)territoryIndex;
            req.Request.EmpireIndex = viewer;
            req.Request.ArmyGuid = armyGuid;

            bool Current() => CityRead.Locked(() =>
            {
                if (!CombatPreviewMatchCurrent(q)) return false;
                var game = AISnapshots.Game;
                var world = AISnapshots.World;
                if (game?.MajorEmpires == null || viewer >= game.MajorEmpires.Length ||
                    world?.Territories == null || territoryIndex >= world.Territories.Length)
                    return false;
                return CompleteHumanStateExtractor.TryOwnCollection(viewer, armyGuid, armyBefore.TileIndex, false, out _);
            });

            if (!CombatPreviewReadWithRetry(req, q.Turn, q.LoadId, Current, out string status))
                return CombatPreviewFail(q, status);

            if (req.Request.TerritoryIndex != (uint)territoryIndex ||
                req.Request.EmpireIndex != viewer ||
                req.Request.ArmyGuid != armyGuid)
                return CombatPreviewFail(q, "Stale");

            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: true, fresh: true);
            if (after == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return CombatPreviewFail(q, "Stale");

            List<RansackTargetPreviewDto> targets = null;
            bool extracted = PreviewLockRetry.TryMainThreadLocked(() =>
            {
                targets = null;
                if (!Current()) return false;
                var game = AISnapshots.Game;
                var world = AISnapshots.World;
                if (game == null || world?.Tiles == null) return false;
                int worldSize = world.Tiles.Length;
                var arr = req.Request.RansackInfoPreviews;
                int count = arr == null ? 0 : Math.Min(Math.Max(0, req.Request.RansackInfoPreviewsLength), arr.Length);
                var list = new List<RansackTargetPreviewDto>(count);
                for (int i = 0; i < count; i++)
                {
                    var raw = arr[i];
                    if ((ulong)raw.ArmyGUID != 0UL && ((ulong)raw.ArmyGUID != armyGuid || raw.ArmyEmpireIndex != viewer))
                        return false;
                    int tile = raw.TileIndex;
                    if (tile < 0 || tile >= worldSize) continue;
                    // Strict FoW gate: only tiles explored and currently visible to this viewer.
                    if (!game.IsPositionExploredFor(tile, viewer) ||
                        !game.IsPositionVisibleFor(tile, viewer) ||
                        !CombatPreviewChecks.VisibleTile(before, tile) ||
                        !CombatPreviewChecks.VisibleTile(after, tile))
                        continue;

                    CombatPreviewTryTileCoords(world, tile, out int? col, out int? row);
                    int? safeTargetEmpire = raw.TargetEmpireIndex >= 0 &&
                        CombatPreviewChecks.KnowsAnyEmpire(before, raw.TargetEmpireIndex) &&
                        CombatPreviewChecks.KnowsAnyEmpire(after, raw.TargetEmpireIndex)
                        ? (int?)raw.TargetEmpireIndex
                        : null;
                    bool redactUnmetTargetDiplomacy = raw.TargetEmpireIndex >= 0 && !safeTargetEmpire.HasValue;

                    ulong rawPopDest = (ulong)raw.PopulationReward.ResourceDestination;
                    ulong? safePopDest = rawPopDest != 0UL && CombatPreviewChecks.OwnsSettlement(after, rawPopDest)
                        ? (ulong?)rawPopDest
                        : null;

                    list.Add(new RansackTargetPreviewDto
                    {
                        TileIndex = tile,
                        Column = col,
                        Row = row,
                        TargetEmpireIndex = safeTargetEmpire,
                        TargetType = NativeFlags.Describe(raw.TargetType),
                        DistrictDefinitionName = StaticString.IsNullOrEmpty(raw.DistrictDefinitionName)
                            ? null
                            : raw.DistrictDefinitionName.ToString(),
                        IsAdministrativeCenter = raw.IsAdministrativeCenter,
                        InitialDuration = NativeValue.FiniteTurns(raw.InitialDuration),
                        HealthRatioExact = NativeValue.Exact(raw.HealthRatio),
                        ExtraHealthRatioExact = raw.ExtraHealthRatio >= FixedPoint.Zero ? NativeValue.Exact(raw.ExtraHealthRatio) : null,
                        ScienceRewards = CombatPreviewBuildRewardsRange(raw.ScienceRewards),
                        FoodRewards = CombatPreviewBuildRewardsRange(raw.FoodRewards),
                        MoneyRewards = CombatPreviewBuildRewardsRange(raw.MoneyRewards),
                        FameRewards = CombatPreviewBuildRewardsRange(raw.FameRewards),
                        InfluenceRewards = CombatPreviewBuildRewardsRange(raw.InfluenceRewards),
                        PopulationReward = new PopulationRewardPreviewDto
                        {
                            MinExact = NativeValue.Exact(raw.PopulationReward.ResourceEstimation.Minimum),
                            MaxExact = NativeValue.Exact(raw.PopulationReward.ResourceEstimation.Maximum),
                            DestinationSettlementGuid = safePopDest
                        },
                        DiplomaticMoralGainForInitiatorExact = redactUnmetTargetDiplomacy
                            ? (decimal?)null
                            : NativeValue.Exact(raw.DiplomaticMoralGainForInitiator),
                        DiplomaticMoralGainForTargetExact = redactUnmetTargetDiplomacy
                            ? (decimal?)null
                            : NativeValue.Exact(raw.DiplomaticMoralGainForTarget),
                        AffectedTradeRouteCount = raw.TradeRoutesAffectedCount >= 0 ? (int?)raw.TradeRoutesAffectedCount : null,
                        FailureFlags = CombatPreviewDescribeArmyFlags(raw.FailureFlags),
                        EstimatedRansackDamagePerTurn = redactUnmetTargetDiplomacy
                            ? (float?)null
                            : TryReadRansackDamagePerTurn(viewer, armyGuid, tile)
                    });
                }
                targets = list;
                return true;
            }, out bool extBusy, out bool extDispatchBusy, q.LoadId);
            if (!extracted || targets == null)
                return CombatPreviewFail(q, (extBusy || extDispatchBusy) ? "DispatchUnavailable" : "Stale");

            var resp = new NativeCombatQueryResponse
            {
                Selection = q,
                SandboxFrame = after.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = status,
                RansackTargets = new RansackTargetsPreviewDto
                {
                    ArmyGuid = armyGuid,
                    TerritoryIndex = territoryIndex,
                    Targets = targets
                }
            };
            return CombatPreviewFinalize(before, after, q, resp);
        }

        private static readonly Type RansackCtrlSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.RansackController");
        private static readonly Type RansackArmySimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Army");
        private static readonly Type RansackTargetSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.IRansackableEntity");
        private static readonly FieldInfo FiRansackArmyEmpire = RansackArmySimType == null ? null : AccessTools.Field(RansackArmySimType, "Empire");
        private static readonly PropertyInfo PiRansackArmyEmpireEntity = FiRansackArmyEmpire?.FieldType == null ? null : AccessTools.Property(FiRansackArmyEmpire.FieldType, "Entity");
        private static readonly FieldInfo FiRansackArmyUnits = RansackArmySimType == null ? null : AccessTools.Field(RansackArmySimType, "Units");
        private static readonly PropertyInfo PiRansackUnitsCount = FiRansackArmyUnits?.FieldType == null ? null : AccessTools.Property(FiRansackArmyUnits.FieldType, "Count");
        private static readonly MethodInfo MiRansackGetTargetAt = RansackCtrlSimType == null
            ? null
            : AccessTools.Method(RansackCtrlSimType, "GetRansackTargetAt", new[] { typeof(int) });
        private static readonly MethodInfo MiRansackGetDamage =
            (RansackCtrlSimType != null && RansackArmySimType != null && RansackTargetSimType != null)
                ? AccessTools.Method(RansackCtrlSimType, "GetRansackDamage", new[] { RansackArmySimType, RansackTargetSimType })
                : null;

        // Read-only main-thread lookup of native RansackController.GetRansackDamage(army, target)
        // strictly for already-visible own-army targets. Fails closed to null; zero guessing.
        private static float? TryReadRansackDamagePerTurn(int viewer, ulong armyGuid, int tileIndex)
        {
            if (viewer < 0 || armyGuid == 0UL || tileIndex < 0 ||
                RansackArmySimType == null || FiRansackArmyEmpire == null || PiRansackArmyEmpireEntity == null ||
                FiRansackArmyUnits == null || PiRansackUnitsCount == null ||
                MiRansackGetTargetAt == null || !MiRansackGetTargetAt.IsStatic ||
                MiRansackGetDamage == null || !MiRansackGetDamage.IsStatic ||
                MiRansackGetDamage.ReturnType != typeof(FixedPoint))
                return null;
            try
            {
                var simArmy = SandboxAccess.TryGetSimulationEntity(armyGuid);
                var simViewer = SandboxAccess.TryGetSimMajorEmpire(viewer);
                if (simArmy == null || simViewer == null || !RansackArmySimType.IsInstanceOfType(simArmy))
                    return null;
                object empRef = FiRansackArmyEmpire.GetValue(simArmy);
                object empEntity = empRef == null ? null : PiRansackArmyEmpireEntity.GetValue(empRef, null);
                if (!ReferenceEquals(empEntity, simViewer))
                    return null;
                object unitsObj = FiRansackArmyUnits.GetValue(simArmy);
                if (unitsObj == null || !(PiRansackUnitsCount.GetValue(unitsObj, null) is int unitCount) || unitCount <= 0)
                    return null;
                object simTarget = MiRansackGetTargetAt.Invoke(null, new object[] { tileIndex });
                if (simTarget == null || !RansackTargetSimType.IsInstanceOfType(simTarget))
                    return null;
                object dmgRaw = MiRansackGetDamage.Invoke(null, new object[] { simArmy, simTarget });
                if (!(dmgRaw is FixedPoint fp))
                    return null;
                float? dmg = NativeValue.Number(fp);
                return dmg.HasValue && !float.IsNaN(dmg.Value) && !float.IsInfinity(dmg.Value) ? dmg : (float?)null;
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

    }
}
