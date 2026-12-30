using System;
using System.Reflection;
using Amplitude.Framework.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Synchronous L1 simulation accessors for terminal EndGame scoreboard extraction
    /// (<c>Sandbox.EndGameController</c>, <c>Sandbox.FameRankingController</c>,
    /// <c>Sandbox.MajorEmpires[i].FameScore.Value</c>) and live per-empire readiness/lock/battle
    /// flags (<c>Simulation.Empire.IsReady</c>, <c>IsLockedByMandatories</c>, <c>IsInBattle</c>).
    /// Mirrors <c>EndGameSnapshot.Synchronize</c> (IL_0242..IL_029f) and
    /// <c>GameSnapshot.SynchronizeEmpireInfo</c> without ZeroRender 1Hz UI snapshot lag.
    /// Read-only; never mutates simulation state, never invokes condition trigger APIs, and
    /// never reads any UI snapshot.
    /// </summary>
    internal static class EndGameL1Scoreboard
    {
        private static readonly Type TSandbox = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly Type TEndGameController = AccessTools.TypeByName("Amplitude.Mercury.Simulation.EndGameController");
        private static readonly Type TFameRankingController = AccessTools.TypeByName("Amplitude.Mercury.Simulation.FameRankingController");
        private static readonly Type TEmpire = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly Type TMajorEmpire = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");

        private static readonly FieldInfo FiSandboxEndGameController = TSandbox == null ? null : AccessTools.Field(TSandbox, "EndGameController");
        private static readonly FieldInfo FiSandboxFameRankingController = TSandbox == null ? null : AccessTools.Field(TSandbox, "FameRankingController");
        private static readonly FieldInfo FiSandboxNumberOfMajorEmpires = TSandbox == null ? null : AccessTools.Field(TSandbox, "NumberOfMajorEmpires");
        private static readonly FieldInfo FiSandboxMajorEmpires = TSandbox == null ? null : AccessTools.Field(TSandbox, "MajorEmpires");

        private static readonly FieldInfo FiEndGameStatus = TEndGameController == null ? null : AccessTools.Field(TEndGameController, "EndGameStatus");
        private static readonly FieldInfo FiEndGameIsInPostEndGame = TEndGameController == null ? null : AccessTools.Field(TEndGameController, "IsInPostEndGame");

        private static readonly FieldInfo FiFameRankingFrame = TFameRankingController == null ? null : AccessTools.Field(TFameRankingController, "FameRankingFrame");
        private static readonly FieldInfo FiFameCurrentRanking = TFameRankingController == null ? null : AccessTools.Field(TFameRankingController, "currentFameRanking");
        private static readonly MethodInfo MiFillCurrentEmpireRankings = TFameRankingController == null
            ? null
            : AccessTools.Method(TFameRankingController, "FillCurrentEmpireRankings", new[] { typeof(int[]) });

        private static readonly FieldInfo FiEmpireIndex = TEmpire == null ? null : AccessTools.Field(TEmpire, "Index");
        private static readonly PropertyInfo PiEmpireIsReady = TEmpire == null ? null : AccessTools.Property(TEmpire, "IsReady");
        private static readonly PropertyInfo PiEmpireIsLockedByMandatories = TEmpire == null ? null : AccessTools.Property(TEmpire, "IsLockedByMandatories");
        private static readonly PropertyInfo PiEmpireIsInBattle = TEmpire == null ? null : AccessTools.Property(TEmpire, "IsInBattle");

        private static readonly FieldInfo FiMajorFameScore = TMajorEmpire == null ? null : AccessTools.Field(TMajorEmpire, "FameScore");

        internal struct EmpireTurnFlagsL1
        {
            internal bool? IsReady;
            internal bool? IsLockedByMandatories;
            internal bool? IsInBattle;
        }

        internal static bool TryReadFinalScoreboard(
            int seats,
            SandboxLegalityAccess.EndGameControllerFacts controller,
            out FinalScoreboardDto board)
        {
            board = null;
            if (seats <= 0 || controller == null || controller.Status != EndGameStatus.EndGame ||
                controller.IsInPostEndGame == true)
                return false;
            if (SnapshotSyncHook.Closing || !SandboxManager.IsStarted)
                return false;
            if (FiSandboxEndGameController == null || FiSandboxFameRankingController == null ||
                FiSandboxNumberOfMajorEmpires == null || FiSandboxMajorEmpires == null ||
                FiEndGameStatus == null || FiEndGameIsInPostEndGame == null ||
                FiFameRankingFrame == null || FiFameCurrentRanking == null ||
                MiFillCurrentEmpireRankings == null || FiEmpireIndex == null || FiMajorFameScore == null)
                return false;

            try
            {
                object egc = FiSandboxEndGameController.GetValue(null);
                if (egc == null ||
                    !(FiEndGameStatus.GetValue(egc) is EndGameStatus liveStatus) || liveStatus != EndGameStatus.EndGame ||
                    !(FiEndGameIsInPostEndGame.GetValue(egc) is bool livePostEnd) || livePostEnd)
                    return false;

                if (!(FiSandboxNumberOfMajorEmpires.GetValue(null) is int simSeats) || simSeats != seats)
                    return false;
                Array majorArray = FiSandboxMajorEmpires.GetValue(null) as Array;
                if (majorArray == null || majorArray.Length < seats)
                    return false;

                object fameCtrl = FiSandboxFameRankingController.GetValue(null);
                if (fameCtrl == null || !(FiFameRankingFrame.GetValue(fameCtrl) is uint beforeFrame))
                    return false;
                int[] backingRanks = FiFameCurrentRanking.GetValue(fameCtrl) as int[];
                if (backingRanks == null || backingRanks.Length != seats)
                    return false;

                // Mirror EndGameSnapshot.Synchronize (IL_029f): copy native ranking permutation.
                int[] ranked = new int[seats];
                MiFillCurrentEmpireRankings.Invoke(fameCtrl, new object[] { ranked });

                // Mirror EndGameSnapshot.Synchronize (IL_0242..IL_028d): read MajorEmpires[i].FameScore.Value.
                decimal?[] finalFame = new decimal?[seats];
                for (int i = 0; i < seats; i++)
                {
                    object simMajor = SandboxAccess.TryGetSimMajorEmpire(i);
                    if (simMajor == null || !(FiEmpireIndex.GetValue(simMajor) is int simIdx) || simIdx != i)
                        return false;
                    object rawFame = FiMajorFameScore.GetValue(simMajor);
                    if (!(rawFame is EditableProperty fameProp))
                        return false;
                    decimal? exactFame = NativeValue.Exact(fameProp.Value);
                    if (!exactFame.HasValue)
                        return false;
                    finalFame[i] = exactFame;
                }

                // Re-verify sandbox, controller phase, seat count, and FameRankingFrame against torn reads.
                if (SnapshotSyncHook.Closing || !SandboxManager.IsStarted)
                    return false;
                if (!ReferenceEquals(egc, FiSandboxEndGameController.GetValue(null)) ||
                    !(FiEndGameStatus.GetValue(egc) is EndGameStatus afterStatus) || afterStatus != EndGameStatus.EndGame ||
                    !(FiEndGameIsInPostEndGame.GetValue(egc) is bool afterPostEnd) || afterPostEnd)
                    return false;
                if (!ReferenceEquals(fameCtrl, FiSandboxFameRankingController.GetValue(null)) ||
                    !(FiFameRankingFrame.GetValue(fameCtrl) is uint afterFrame) || afterFrame != beforeFrame)
                    return false;
                if (!(FiSandboxNumberOfMajorEmpires.GetValue(null) is int afterSeats) || afterSeats != seats)
                    return false;

                var candidate = new FinalScoreboardDto
                {
                    EndGameStatus = EndGameStatus.EndGame.ToString(),
                    DefinitionName = string.IsNullOrEmpty(controller.DefinitionName) ? null : controller.DefinitionName,
                    TriggeredConditionType = !controller.TriggeredType.HasValue || controller.TriggeredType.Value == EndGameConditionType.None
                        ? null : controller.TriggeredType.Value.ToString(),
                    RankedEmpireIndexes = ranked,
                    FinalFamePerEmpireIndex = finalFame
                };
                if (!ScoreboardScope.Complete(candidate.EndGameStatus, candidate, seats))
                    return false;

                board = candidate;
                return true;
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return false;
            }
        }

        internal static bool TryReadEmpireTurnFlags(int empireIndex, out EmpireTurnFlagsL1 flags)
        {
            flags = default(EmpireTurnFlagsL1);
            if (empireIndex < 0 || SnapshotSyncHook.Closing || !SandboxManager.IsStarted)
                return false;
            if (FiEmpireIndex == null)
                return false;

            try
            {
                object simMajor = SandboxAccess.TryGetSimMajorEmpire(empireIndex);
                if (simMajor == null || !(FiEmpireIndex.GetValue(simMajor) is int beforeIdx) || beforeIdx != empireIndex)
                    return false;

                var reading = default(EmpireTurnFlagsL1);
                if (PiEmpireIsReady != null && PiEmpireIsReady.GetValue(simMajor, null) is bool isReady)
                    reading.IsReady = isReady;
                if (PiEmpireIsLockedByMandatories != null && PiEmpireIsLockedByMandatories.GetValue(simMajor, null) is bool isLocked)
                    reading.IsLockedByMandatories = isLocked;
                if (PiEmpireIsInBattle != null)
                {
                    try
                    {
                        if (PiEmpireIsInBattle.GetValue(simMajor, null) is bool isInBattle)
                            reading.IsInBattle = isInBattle;
                    }
                    catch (Exception)
                    {
                        CaptureDiagnostics.Unavailable();
                        // Leave IsInBattle null if IsInBattles list is transiently unavailable.
                    }
                }

                if (SnapshotSyncHook.Closing || !SandboxManager.IsStarted)
                    return false;
                if (!ReferenceEquals(simMajor, SandboxAccess.TryGetSimMajorEmpire(empireIndex)) ||
                    !(FiEmpireIndex.GetValue(simMajor) is int afterIdx) || afterIdx != empireIndex)
                    return false;

                flags = reading;
                return reading.IsReady.HasValue || reading.IsLockedByMandatories.HasValue || reading.IsInBattle.HasValue;
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return false;
            }
        }
    }
}
