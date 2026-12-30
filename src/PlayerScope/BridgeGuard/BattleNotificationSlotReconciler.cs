using System;
using System.Collections.Generic;
using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Transient per-capture binding for notifications whose ViewerBattleId depends on
    // BattlefieldVisibility.Project(view) assigning post-projection ViewerBattleSlot indices.
    public struct PendingBattleSlotNotice
    {
        public ulong BattleGuid;
        public bool OtherFieldsComplete;
    }

    public static class BattleNotificationSlotReconciler
    {
        public static void Reconcile(
            EmpireCompleteHumanView view,
            IReadOnlyDictionary<TurnNotificationDto, PendingBattleSlotNotice> pending)
        {
            if (pending == null || pending.Count == 0) return;
            var battles = view?.Military?.ActiveBattles;
            foreach (var kv in pending)
            {
                var row = kv.Key;
                var item = kv.Value;
                if (row == null) continue;
                int resolvedSlot = -1;
                if (item.BattleGuid != 0UL && battles != null)
                {
                    for (int i = 0; i < battles.Count; i++)
                    {
                        var b = battles[i];
                        if (b != null && b.BattleGuid == item.BattleGuid &&
                            b.ViewerBattleSlot.HasValue && b.ViewerBattleSlot.Value >= 0)
                        {
                            resolvedSlot = b.ViewerBattleSlot.Value;
                            break;
                        }
                    }
                }
                if (resolvedSlot >= 0)
                {
                    if (row.Payload == null)
                        row.Payload = new Dictionary<string, object>(StringComparer.Ordinal);
                    if (row.Fields == null)
                        row.Fields = new Dictionary<string, string>(StringComparer.Ordinal);
                    row.Payload["ViewerBattleId"] = resolvedSlot;
                    row.Fields["ViewerBattleId"] = resolvedSlot.ToString(CultureInfo.InvariantCulture);
                    if (item.OtherFieldsComplete)
                        row.PayloadComplete = true;
                }
                else
                {
                    row.PayloadComplete = false;
                }
            }
        }
    }
}
