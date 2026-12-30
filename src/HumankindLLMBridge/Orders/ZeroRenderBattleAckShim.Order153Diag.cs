using System;
using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class ZeroRenderBattleAckShim
    {
        /// <summary>
        /// Pure C# 7.3 diagnostic formatting helper for Order 153 retry investigations (kept separate
        /// from <c>ZeroRenderBattleAckShim.cs</c> 959/960L and <c>Telemetry.cs</c> 171/200L caps;
        /// never changes backoff constants 3000ms / 20000ms / 2 retries).
        /// </summary>
        internal static string FormatOrder153DiagLine(
            BattleAckOrderSnapshot ord,
            int queueIndex,
            int queueCount,
            uint networkId,
            int requiredWaitMs,
            long elapsedActiveMs)
        {
            if (ord == null)
                return "diag=missingOrder";
            string needHex = "0x" + ord.NeedAckBits.ToString("X8", CultureInfo.InvariantCulture);
            string hasHex = "0x" + ord.HasAckBits.ToString("X8", CultureInfo.InvariantCulture);
            return "status=" + ord.Status.ToString(CultureInfo.InvariantCulture) +
                " needBits=" + needHex +
                " hasBits=" + hasHex +
                " qIdx=" + queueIndex.ToString(CultureInfo.InvariantCulture) +
                "/" + queueCount.ToString(CultureInfo.InvariantCulture) +
                " netId=" + networkId.ToString(CultureInfo.InvariantCulture) +
                " activeWaitMs=" + requiredWaitMs.ToString(CultureInfo.InvariantCulture) +
                " elapsedActiveMs=" + elapsedActiveMs.ToString(CultureInfo.InvariantCulture);
        }

        internal static string ClassifyOrder153WaitReason(
            BattleAckOrderSnapshot ord,
            int playerBits,
            long elapsedActiveMs,
            int requiredWaitMs)
        {
            if (ord == null)
                return "MissingOrder";
            if (ord.Status != BattleAckShimConstants.OrderStatusActive)
                return "OrderNotActive";
            if (playerBits == 0)
                return "MissingPlayerBits";
            if ((ord.NeedAckBits & playerBits) == 0)
                return "NoAckRequiredForMember";
            if ((ord.HasAckBits & playerBits) != 0)
                return "AlreadyAckedInSnapshot";
            if (elapsedActiveMs < requiredWaitMs)
                return "AwaitingActiveWait";
            return "PendingAckBitFromSessionMember";
        }

        /// <summary>
        /// Diagnostic classifier for <c>SR17-P1-1</c> (<c>battle=27877</c> <c>state=8/9</c>
        /// <c>Validate</c> 5000ms saturation observed exclusively in manual battles).
        /// </summary>
        internal static string ClassifyBattleValidateSaturation(
            int timeoutCount,
            int queueDepth,
            int battleState,
            int battleRound,
            bool isManualBattle)
        {
            if (timeoutCount <= 0)
                return "Healthy";
            bool inActiveBattleRound = battleState == BattleAckShimConstants.StateSiege ||
                battleState == BattleAckShimConstants.StateContenderRound;
            if (isManualBattle && inActiveBattleRound)
            {
                string depthTag = queueDepth >= 3 ? "QueueDepthBurst" : "SingleQueue";
                return "ManualBattleValidateSaturation(" + depthTag +
                    ",state=" + battleState.ToString(CultureInfo.InvariantCulture) +
                    ",round=" + battleRound.ToString(CultureInfo.InvariantCulture) +
                    ",timeouts=" + timeoutCount.ToString(CultureInfo.InvariantCulture) + ")";
            }
            if (queueDepth >= 3)
                return "QueueBacklog(depth=" + queueDepth.ToString(CultureInfo.InvariantCulture) +
                    ",timeouts=" + timeoutCount.ToString(CultureInfo.InvariantCulture) + ")";
            return "IsolatedTimeout(timeouts=" + timeoutCount.ToString(CultureInfo.InvariantCulture) + ")";
        }
    }
}
