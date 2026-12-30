using System;
using System.Collections.Generic;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class ZeroRenderBattleAckShim
    {
        private const int MaxOrder137InitiatorEntries = 256;
        private static readonly Queue<BattleResultAckAttributionDto> Order137Initiators =
            new Queue<BattleResultAckAttributionDto>();

        internal static void RecordOrder137Initiator(
            ulong battleGuid,
            int empireIndex,
            string initiator,
            string actionId = null)
        {
            if (battleGuid == 0UL || string.IsNullOrEmpty(initiator))
                return;
            try
            {
                var game = AISnapshots.Game;
                var entry = new BattleResultAckAttributionDto
                {
                    GameId = SandboxAccess.GameId,
                    LoadId = SnapshotSyncHook.CurrentRulesLoadId,
                    Turn = game != null ? (int?)game.Turn : null,
                    SandboxFrame = game != null && game.SandboxFrame >= 0 ? (int?)game.SandboxFrame : null,
                    BattleGuid = battleGuid,
                    EmpireIndex = empireIndex,
                    OrderId = BattleAckShimConstants.OrderIdResultAck,
                    Initiator = initiator,
                    ActionId = actionId,
                    UtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                };
                lock (StatsLock)
                {
                    while (Order137Initiators.Count >= MaxOrder137InitiatorEntries)
                        Order137Initiators.Dequeue();
                    Order137Initiators.Enqueue(entry);
                }
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
            }
        }

        private static void ApplyOrder137InitiatorsTo(BattleAckShimStatsDto dto)
        {
            if (dto == null)
                return;
            var list = new List<BattleResultAckAttributionDto>(Order137Initiators.Count);
            foreach (BattleResultAckAttributionDto e in Order137Initiators)
            {
                list.Add(new BattleResultAckAttributionDto
                {
                    GameId = e.GameId,
                    LoadId = e.LoadId,
                    Turn = e.Turn,
                    SandboxFrame = e.SandboxFrame,
                    BattleGuid = e.BattleGuid,
                    EmpireIndex = e.EmpireIndex,
                    OrderId = e.OrderId,
                    Initiator = e.Initiator,
                    ActionId = e.ActionId,
                    UtcMs = e.UtcMs
                });
            }
            dto.RecentOrder137Initiators = list;
        }
    }
}
