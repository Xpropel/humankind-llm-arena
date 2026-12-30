using System;
using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public static class BattleAckShimConstants
    {
        // Exact IL-verified BattleState enum values (07_mr03_05_gaps.il.txt:23-45).
        public const int StateSiege = 2;
        public const int StateConfirmation = 3;
        public const int StateUnstack = 4;
        public const int StateUnstackAcknowledge = 5;
        public const int StateDeployment = 6;
        public const int StateDeploymentAcknowledge = 7;
        public const int StateContenderRound = 8;
        public const int StateContenderRoundAcknowledge = 9;
        public const int StateWaitingStrike = 11;
        public const int StateResult = 16;
        public const int StateResultAcknowledge = 17;
        public const int StateCancelled = 18;
        public const int StateFinished = 19;
        public const int StateSiegeContinued = 20;

        // Exact IL-verified BattleOrderStatus enum values (07_mr03_05_gaps.il.txt:17-22).
        public const int OrderStatusActive = 1;

        // Exact IL-verified OrderIdentifier values.
        public const int OrderIdEndUnstack = 132;
        public const int OrderIdUnstackAck = 134;
        public const int OrderIdDeploymentAck = 135;
        public const int OrderIdResultAck = 137;
        public const int OrderIdRoundAck = 138;
        public const int OrderIdUnitActionClientAck = 153;

        public const int DefaultMinPumpIntervalMs = 100;
        public const int DefaultActiveOrderWaitMs = 250;
        public const int DefaultRetryBackoffMs = 3000;
        public const int DefaultStuckOrderThresholdMs = 20000;
        public const int DefaultAutoAckBattleResultDelayMs = 1500;
        public const int MaxAutoAckBattleResultDelayMs = 10000;
    }

    public sealed class BattleAckConfigUpdateRequest
    {
        public bool? AutoAckBattleResult { get; set; }
        public int? AutoAckBattleResultDelayMs { get; set; }

        public bool TryValidate(out string error)
        {
            if (!AutoAckBattleResult.HasValue && !AutoAckBattleResultDelayMs.HasValue)
            {
                error = "Specify autoAckBattleResult and/or autoAckBattleResultDelayMs.";
                return false;
            }
            if (AutoAckBattleResultDelayMs.HasValue &&
                (AutoAckBattleResultDelayMs.Value < 0 ||
                 AutoAckBattleResultDelayMs.Value > BattleAckShimConstants.MaxAutoAckBattleResultDelayMs))
            {
                error = "autoAckBattleResultDelayMs must be within 0..10000.";
                return false;
            }
            error = null;
            return true;
        }
    }

    public sealed class BattleAckShimStatsDto
    {
        public bool Enabled { get; set; }
        public bool AutoAckBattleResult { get; set; }
        public int AutoAckBattleResultDelayMs { get; set; }
        public int ActiveBattleCount { get; set; }
        public long Order132EndUnstackCount { get; set; }
        public long Order134UnstackAckCount { get; set; }
        public long Order135DeploymentAckCount { get; set; }
        public long Order137ResultAckCount { get; set; }
        public long State17SeenCount { get; set; }
        public long? LastState17SeenUtcMs { get; set; }
        public long Order138RoundAckCount { get; set; }
        public long Order153ClientAckCount { get; set; }
        public long Order153InitialCount { get; set; }
        public long Order153RetryCount { get; set; }
        public long Order153UniqueOrderCount { get; set; }
        public int MaxOrder153PostsPerUid { get; set; }
        public Dictionary<string, long> CountsByOrderId { get; set; } = new Dictionary<string, long>();
        public ulong? LastBattleGuid { get; set; }
        public int? LastBattleState { get; set; }
        public string LastBattleStateName { get; set; }
        public int? LastCurrentRound { get; set; }
        public List<ulong> StuckOrderUniqueIds { get; set; } = new List<ulong>();
        public long LastPumpUtcMs { get; set; }
        public string LastError { get; set; }
        public List<BattleResultAckAttributionDto> RecentOrder137Initiators { get; set; } = new List<BattleResultAckAttributionDto>();
    }

    public sealed class TurnBarrierStatusWithBattleAckDto
    {
        public string GameId { get; set; }
        public string LoadId { get; set; }
        public int? SandboxFrame { get; set; }
        public int? Turn { get; set; }
        public bool BarrierEnabled { get; set; }
        public bool? SnapshotReadable { get; set; }
        public string SnapshotUnavailableReason { get; set; }
        public ManualBattleWaitStatusDto ManualBattleWait { get; set; }
        public bool AllLlmEmpiresReady { get; set; }
        public PreArmTurnBarrierProofDto PreArmProof { get; set; }
        public TurnBarrierConfigDto Config { get; set; } = new TurnBarrierConfigDto();
        public List<TurnBarrierEmpireStateDto> Empires { get; set; } = new List<TurnBarrierEmpireStateDto>();
        public BattleAckShimStatsDto BattleAckShim { get; set; }
    }

    public sealed class BattleAckEmpireSnapshot
    {
        public int EmpireIndex { get; set; }
        public bool IsControlledByHuman { get; set; }
        public bool HasAcknowledged { get; set; }
        public bool IsParticipant { get; set; }
    }

    public sealed class BattleAckOrderSnapshot
    {
        public ulong UniqueId { get; set; }
        public int Status { get; set; }
        public int NeedAckBits { get; set; }
        public int HasAckBits { get; set; }
    }

    public sealed class BattleAckSessionMemberSnapshot
    {
        public ulong NetworkId { get; set; }
        public int PlayerBits { get; set; }
    }

    public sealed class BattleAckBattleSnapshot
    {
        public ulong BattleGuid { get; set; }
        public int BattleState { get; set; }
        public int CurrentRound { get; set; }
        public List<KeyValuePair<int, bool>> UnstackReadyByEmpire { get; set; } = new List<KeyValuePair<int, bool>>();
        public HashSet<int> EmpiresOrdered { get; set; } = new HashSet<int>();
        public List<BattleAckEmpireSnapshot> MajorEmpires { get; set; } = new List<BattleAckEmpireSnapshot>();
        public List<BattleAckOrderSnapshot> OngoingOrders { get; set; } = new List<BattleAckOrderSnapshot>();
    }

    public sealed class BattleAckPlanOptions
    {
        public bool IsZeroRenderOrHeadless { get; set; }
        public bool BarrierEnabled { get; set; }
        public bool AutoAckBattleResult { get; set; }
        public int AutoAckBattleResultDelayMs { get; set; } = BattleAckShimConstants.DefaultAutoAckBattleResultDelayMs;
        public int ActiveOrderWaitMs { get; set; } = BattleAckShimConstants.DefaultActiveOrderWaitMs;
        public int RetryBackoffMs { get; set; } = BattleAckShimConstants.DefaultRetryBackoffMs;
        public int StuckOrderThresholdMs { get; set; } = BattleAckShimConstants.DefaultStuckOrderThresholdMs;
    }

    public sealed class BattleAckPlannedOrder
    {
        public int OrderId { get; set; }
        public ulong BattleGuid { get; set; }
        public int EmpireIndex { get; set; }
        public ulong BattleOrderUniqueId { get; set; }
        public ulong NetworkId { get; set; }
        public int BattleState { get; set; }
        public int CurrentRound { get; set; }
        public string DedupKey { get; set; }
    }

    public struct BattleAckDedupKey : IEquatable<BattleAckDedupKey>
    {
        public readonly string GameId;
        public readonly string LoadId;
        public readonly ulong BattleGuid;
        public readonly int BattleState;
        public readonly int CurrentRound;
        public readonly string Key;

        public BattleAckDedupKey(string gameId, string loadId, ulong battleGuid, int battleState, int currentRound, string key)
        {
            GameId = gameId ?? string.Empty;
            LoadId = loadId ?? string.Empty;
            BattleGuid = battleGuid;
            BattleState = battleState;
            CurrentRound = currentRound;
            Key = key ?? string.Empty;
        }

        public bool Equals(BattleAckDedupKey other) =>
            BattleGuid == other.BattleGuid && BattleState == other.BattleState && CurrentRound == other.CurrentRound &&
            string.Equals(GameId, other.GameId, StringComparison.Ordinal) &&
            string.Equals(LoadId, other.LoadId, StringComparison.Ordinal) &&
            string.Equals(Key, other.Key, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is BattleAckDedupKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + StringComparer.Ordinal.GetHashCode(GameId);
                hash = hash * 31 + StringComparer.Ordinal.GetHashCode(LoadId);
                hash = hash * 31 + BattleGuid.GetHashCode();
                hash = hash * 31 + BattleState;
                hash = hash * 31 + CurrentRound;
                hash = hash * 31 + StringComparer.Ordinal.GetHashCode(Key);
                return hash;
            }
        }
    }

    public struct BattleAckOrderKey : IEquatable<BattleAckOrderKey>
    {
        public readonly ulong BattleGuid;
        public readonly ulong BattleOrderUniqueId;

        public BattleAckOrderKey(ulong battleGuid, ulong battleOrderUniqueId)
        {
            BattleGuid = battleGuid;
            BattleOrderUniqueId = battleOrderUniqueId;
        }

        public bool Equals(BattleAckOrderKey other) =>
            BattleGuid == other.BattleGuid && BattleOrderUniqueId == other.BattleOrderUniqueId;

        public override bool Equals(object obj) => obj is BattleAckOrderKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked { return (BattleGuid.GetHashCode() * 397) ^ BattleOrderUniqueId.GetHashCode(); }
        }
    }

    public struct BattleAckBattleStateKey : IEquatable<BattleAckBattleStateKey>
    {
        public readonly ulong BattleGuid;
        public readonly int BattleState;
        public readonly int CurrentRound;

        public BattleAckBattleStateKey(ulong battleGuid, int battleState, int currentRound)
        {
            BattleGuid = battleGuid;
            BattleState = battleState;
            CurrentRound = currentRound;
        }

        public bool Equals(BattleAckBattleStateKey other) =>
            BattleGuid == other.BattleGuid && BattleState == other.BattleState && CurrentRound == other.CurrentRound;

        public override bool Equals(object obj) => obj is BattleAckBattleStateKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = BattleGuid.GetHashCode();
                hash = (hash * 397) ^ BattleState;
                return (hash * 397) ^ CurrentRound;
            }
        }
    }

    public sealed class BattleAckPlanResult
    {
        public List<BattleAckPlannedOrder> Orders { get; set; } = new List<BattleAckPlannedOrder>();
        public List<ulong> StuckOrderUniqueIds { get; set; } = new List<ulong>();
        public HashSet<BattleAckOrderKey> ActiveOrderKeys { get; set; } = new HashSet<BattleAckOrderKey>();
        public HashSet<BattleAckBattleStateKey> ActiveResultStateKeys { get; set; } = new HashSet<BattleAckBattleStateKey>();
    }
}
