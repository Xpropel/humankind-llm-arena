#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    /// <summary>
    /// Viewer-scoped PlayerScope guard for <c>POST /army-unit-actions</c> (<c>RequestArmyUnitsAction</c>).
    /// Closes the <c>ArmyDecoy</c> 6-neighbor FoW/stealth radar oracle, gates <c>TrackArmy</c>/
    /// <c>DisorganizeArmy</c> on confirmed visible foreign army contact at target tiles, and rejects any
    /// sensitive failure-flag tokens or redacted entries leaking <c>IsValid</c>.
    /// </summary>
    public static class ArmyActionsGuard
    {
        public const int ArmyDecoyActionValue = 29;

        public static bool IsBlockedAction(string actionName, int actionValue)
        {
            if (actionValue == ArmyDecoyActionValue)
                return true;
            return string.Equals(actionName, "ArmyDecoy", StringComparison.OrdinalIgnoreCase);
        }

        public static bool RequiresVisibleForeignArmyOnTarget(string actionName)
        {
            return string.Equals(actionName, "TrackArmy", StringComparison.Ordinal) ||
                   string.Equals(actionName, "DisorganizeArmy", StringComparison.Ordinal);
        }

        public static bool SafeFailureFlagsText(string flagsText)
        {
            if (flagsText == null)
                return true;
            if (string.IsNullOrWhiteSpace(flagsText))
                return false;
            string[] tokens = flagsText.Split(new[] { '|', ',' });
            for (int i = 0; i < tokens.Length; i++)
            {
                string tok = tokens[i].Trim();
                if (!FormationButtonChecks.Identifier(tok) || FormationButtonChecks.IsSensitiveFlagName(tok))
                    return false;
            }
            return true;
        }

        private static bool SameRequest(ArmyUnitsActionRequestDto a, ArmyUnitsActionRequestDto b)
        {
            return a != null && b != null &&
                   a.Viewer == b.Viewer &&
                   a.Turn == b.Turn &&
                   a.GameId == b.GameId &&
                   a.LoadId == b.LoadId &&
                   a.ArmyGuid == b.ArmyGuid &&
                   a.TargetTileIndex == b.TargetTileIndex;
        }

        private static bool HasUnitGuid(List<UnitCompleteState> units, ulong guid)
        {
            if (units == null || guid == 0UL) return false;
            for (int i = 0; i < units.Count; i++)
            {
                var u = units[i];
                if (u != null && u.UnitGuid.HasValue && u.UnitGuid.Value == guid)
                    return true;
            }
            return false;
        }

        public static bool SafeResponse(
            EmpireCompleteHumanView before,
            EmpireCompleteHumanView after,
            ArmyUnitsActionRequestDto q,
            ArmyUnitsActionResponseDto resp)
        {
            if (before?.Meta == null || after?.Meta == null || q == null || resp == null)
                return false;
            if (!resp.Succeeded || !SameRequest(q, resp.Selection))
                return false;
            if (!q.Viewer.HasValue || q.Viewer.Value < 0 || !q.Turn.HasValue || q.Turn.Value < 0 ||
                string.IsNullOrEmpty(q.GameId) || string.IsNullOrEmpty(q.LoadId) || q.ArmyGuid == 0UL)
                return false;

            int viewer = q.Viewer.Value;
            if (before.Meta.EmpireIndex != viewer || after.Meta.EmpireIndex != viewer ||
                before.Meta.Turn != q.Turn.Value || after.Meta.Turn != q.Turn.Value ||
                before.Meta.GameId != q.GameId || after.Meta.GameId != q.GameId ||
                before.Meta.LoadId != q.LoadId || after.Meta.LoadId != q.LoadId ||
                after.Meta.SandboxFrame < before.Meta.SandboxFrame ||
                !resp.SandboxFrame.HasValue || resp.SandboxFrame.Value != after.Meta.SandboxFrame ||
                resp.ArmyGuid != q.ArmyGuid)
                return false;

            var armyBefore = FieldIdentity.Army(before, q.ArmyGuid);
            var armyAfter = FieldIdentity.Army(after, q.ArmyGuid);
            if (armyBefore?.Units == null || armyAfter?.Units == null ||
                armyBefore.OwnerEmpireIndex != viewer || armyAfter.OwnerEmpireIndex != viewer ||
                resp.Units == null ||
                resp.Units.Count != armyBefore.Units.Count ||
                resp.Units.Count != armyAfter.Units.Count)
                return false;

            bool hasTargetTile = q.TargetTileIndex.HasValue;
            bool hasVisibleForeignArmyAtTarget = false;
            if (hasTargetTile)
            {
                int targetTile = q.TargetTileIndex.Value;
                if (targetTile < 0 || resp.TargetTileIndex != targetTile)
                    return false;
                var hBefore = FieldIdentity.Visible(before, targetTile);
                var hAfter = FieldIdentity.Visible(after, targetTile);
                if (hBefore == null || hAfter == null)
                    return false;
                if (resp.TargetColumn.HasValue && resp.TargetColumn.Value != hAfter.Column)
                    return false;
                if (resp.TargetRow.HasValue && resp.TargetRow.Value != hAfter.Row)
                    return false;
                hasVisibleForeignArmyAtTarget =
                    FieldIdentity.VisibleForeignArmy(before, targetTile) != null &&
                    FieldIdentity.VisibleForeignArmy(after, targetTile) != null;
            }
            else
            {
                if (resp.TargetTileIndex.HasValue || resp.TargetColumn.HasValue || resp.TargetRow.HasValue)
                    return false;
            }

            var seenUnits = new HashSet<ulong>();
            for (int u = 0; u < resp.Units.Count; u++)
            {
                var row = resp.Units[u];
                if (row == null || row.UnitGuid == 0UL || !seenUnits.Add(row.UnitGuid) ||
                    !HasUnitGuid(armyBefore.Units, row.UnitGuid) ||
                    !HasUnitGuid(armyAfter.Units, row.UnitGuid) ||
                    row.Actions == null)
                    return false;

                var seenActions = new HashSet<string>(StringComparer.Ordinal);
                for (int a = 0; a < row.Actions.Count; a++)
                {
                    var entry = row.Actions[a];
                    if (entry == null || !FormationButtonChecks.Identifier(entry.ActionName) ||
                        !seenActions.Add(entry.ActionName))
                        return false;
                    if (IsBlockedAction(entry.ActionName, entry.ActionValue))
                        return false;
                    if (hasTargetTile && RequiresVisibleForeignArmyOnTarget(entry.ActionName) &&
                        !hasVisibleForeignArmyAtTarget)
                        return false;
                    if (entry.FailureFlags == null)
                    {
                        if (entry.IsValid.HasValue)
                            return false;
                    }
                    else if (!SafeFailureFlagsText(entry.FailureFlags))
                    {
                        return false;
                    }
                }
            }

            return true;
        }
    }
}
