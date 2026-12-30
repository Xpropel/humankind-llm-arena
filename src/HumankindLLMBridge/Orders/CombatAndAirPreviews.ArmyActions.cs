using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using Math = System.Math;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        // Local reflection handles for RequestArmyUnitsAction (zero cross-partial static-init deps, strict seat-owner checks).
        private static readonly Type SimArmyTypeArmyAct = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Army");
        private static readonly PropertyInfo PiArmyEmpIndexArmyAct = SimArmyTypeArmyAct != null
            ? AccessTools.Property(SimArmyTypeArmyAct, "EmpireIndex")
            : null;
        private static readonly FieldInfo FiArmyEmpRefArmyAct = SimArmyTypeArmyAct != null
            ? AccessTools.Field(SimArmyTypeArmyAct, "Empire")
            : null;
        private static readonly PropertyInfo PiArmyEmpRefEntityArmyAct = FiArmyEmpRefArmyAct != null
            ? FiArmyEmpRefArmyAct.FieldType.GetProperty("Entity", BindingFlags.Public | BindingFlags.Instance)
            : null;
        private static readonly Type SimEmpireTypeArmyAct = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly FieldInfo FiEmpireIndexArmyAct = SimEmpireTypeArmyAct != null
            ? AccessTools.Field(SimEmpireTypeArmyAct, "Index")
            : null;
        private static readonly FieldInfo FiArmyWorldPosArmyAct = SimArmyTypeArmyAct != null
            ? AccessTools.Field(SimArmyTypeArmyAct, "WorldPosition")
            : null;
        private static readonly FieldInfo FiArmyUnitsArmyAct = SimArmyTypeArmyAct != null
            ? AccessTools.Field(SimArmyTypeArmyAct, "Units")
            : null;
        private static readonly Type SimUnitTypeArmyAct = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Unit");
        private static readonly FieldInfo FiUnitGuidArmyAct = SimUnitTypeArmyAct != null
            ? AccessTools.Field(SimUnitTypeArmyAct, "GUID")
            : null;
        private static readonly FieldInfo FiUnitDefArmyAct = SimUnitTypeArmyAct != null
            ? AccessTools.Field(SimUnitTypeArmyAct, "UnitDefinition")
            : null;
        private static readonly MethodInfo MiReqArmyUnitsEnsureSize = AccessTools.Method(
            typeof(RequestArmyUnitsAction),
            "EnsureSize",
            new[] { typeof(int) });

        private static ArmyUnitsActionResponseDto ArmyUnitsActionFail(ArmyUnitsActionRequestDto q, string status) =>
            new ArmyUnitsActionResponseDto
            {
                Selection = q,
                Succeeded = false,
                RequestStatus = status
            };

        private static bool ArmyUnitsActionMatchCurrent(ArmyUnitsActionRequestDto q) =>
            q != null &&
            q.Turn.HasValue &&
            SandboxManager.IsStarted &&
            SnapshotSyncHook.MatchesLoad(q.LoadId) &&
            q.GameId == SandboxAccess.GameId &&
            AISnapshots.Game?.Turn == q.Turn.Value;

        private static string DescribeArmyUnitsActionFlags(ArmyActionFailureFlags flags)
        {
            var parts = PlayerFlags(flags);
            if (parts == null || !FormationButtonChecks.SafeFlags(parts))
                return null;
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int p = 0; p < parts.Count; p++)
            {
                var partNames = parts[p]?.Names;
                if (partNames == null) continue;
                for (int i = 0; i < partNames.Length; i++)
                {
                    if (seen.Add(partNames[i]))
                        names.Add(partNames[i]);
                }
            }
            return names.Count == 0 ? "None" : string.Join("|", names);
        }

        private static bool TryReadOrderedOwnArmyUnits(
            int viewer,
            ulong armyGuid,
            int expectedTile,
            out List<(ulong Guid, string DefName, string LocName)> orderedUnits)
        {
            orderedUnits = null;
            if (viewer < 0 || armyGuid == 0UL || expectedTile < 0 ||
                SimArmyTypeArmyAct == null || PiArmyEmpIndexArmyAct == null ||
                FiArmyEmpRefArmyAct == null || PiArmyEmpRefEntityArmyAct == null || FiEmpireIndexArmyAct == null ||
                FiArmyWorldPosArmyAct == null || FiArmyUnitsArmyAct == null ||
                SimUnitTypeArmyAct == null || FiUnitGuidArmyAct == null)
                return false;
            try
            {
                object simArmy = SandboxAccess.TryGetSimulationEntity(armyGuid);
                if (simArmy == null || !SimArmyTypeArmyAct.IsInstanceOfType(simArmy))
                    return false;

                // Explicit seat-isolation check: both Army.EmpireIndex AND Army.Empire.Entity.Index == viewer.
                if (!(PiArmyEmpIndexArmyAct.GetValue(simArmy, null) is int propOwner) || propOwner != viewer)
                    return false;
                object empRef = FiArmyEmpRefArmyAct.GetValue(simArmy);
                object empEntity = empRef != null ? PiArmyEmpRefEntityArmyAct.GetValue(empRef, null) : null;
                if (empEntity == null || !(FiEmpireIndexArmyAct.GetValue(empEntity) is int empireIdx) || empireIdx != viewer)
                    return false;

                if (!(FiArmyWorldPosArmyAct.GetValue(simArmy) is WorldPosition pos) ||
                    !pos.IsWorldPositionValid() || pos.ToTileIndex() != expectedTile)
                    return false;

                var list = new List<(ulong Guid, string DefName, string LocName)>();
                var seen = new HashSet<ulong>();
                foreach (object simUnit in SandboxAccess.ReadReferenceCollection(FiArmyUnitsArmyAct.GetValue(simArmy)))
                {
                    if (simUnit == null || !SimUnitTypeArmyAct.IsInstanceOfType(simUnit)) return false;
                    if (!(FiUnitGuidArmyAct.GetValue(simUnit) is SimulationEntityGUID rawGuid) || (ulong)rawGuid == 0UL)
                        return false;
                    ulong uGuid = (ulong)rawGuid;
                    if (!seen.Add(uGuid)) return false;
                    var def = FiUnitDefArmyAct?.GetValue(simUnit) as UnitDefinition;
                    StaticString defKey = def != null ? def.Name : StaticString.Empty;
                    string defName = StaticString.IsNullOrEmpty(defKey) ? string.Empty : defKey.ToString();
                    string locName = StaticString.IsNullOrEmpty(defKey) ? string.Empty : LocalizationResolver.LocalizeConstructible(defKey);
                    list.Add((uGuid, defName, locName));
                }

                if (list.Count == 0) return false;
                orderedUnits = list;
                return true;
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                return false;
            }
        }

        private static bool SameOrderedUnits(
            List<(ulong Guid, string DefName, string LocName)> expected,
            List<(ulong Guid, string DefName, string LocName)> current)
        {
            if (expected == null || current == null || expected.Count != current.Count) return false;
            for (int i = 0; i < expected.Count; i++)
            {
                if (expected[i].Guid != current[i].Guid) return false;
            }
            return true;
        }

        private static void PreallocateArmyUnitsActionRequest(RequestArmyUnitsAction req, int unitCount)
        {
            if (req == null || unitCount <= 0) return;
            if (MiReqArmyUnitsEnsureSize != null)
            {
                MiReqArmyUnitsEnsureSize.Invoke(req, new object[] { unitCount });
                return;
            }
            int actionCount = (int)ArmyActionType.Count;
            req.UnitCount = unitCount;
            req.ArmyActionInfoPerUnit = new ArmyActionInfo[unitCount][];
            for (int i = 0; i < unitCount; i++)
            {
                var row = new ArmyActionInfo[actionCount];
                for (int a = 0; a < actionCount; a++)
                    row[a] = new ArmyActionInfo { ArmyAction = (ArmyActionType)a };
                req.ArmyActionInfoPerUnit[i] = row;
            }
        }

        internal static ArmyUnitsActionResponseDto InspectArmyUnitsAction(int viewer, ArmyUnitsActionRequestDto q)
        {
            if (q == null || viewer < 0 || !q.Viewer.HasValue || q.Viewer.Value != viewer ||
                !q.Turn.HasValue || q.Turn.Value < 0 ||
                string.IsNullOrEmpty(q.GameId) || string.IsNullOrEmpty(q.LoadId) ||
                q.ArmyGuid == 0UL || (q.TargetTileIndex.HasValue && q.TargetTileIndex.Value < 0))
                return ArmyUnitsActionFail(q, "InvalidRequest");

            try
            {
                if (!PreviewLockRetry.TryWorkerLocked(() => ArmyUnitsActionMatchCurrent(q), out bool matchBusy, q.LoadId))
                    return ArmyUnitsActionFail(q, matchBusy ? "DispatchUnavailable" : "Stale");

                bool hasTargetTile = q.TargetTileIndex.HasValue;
                int targetTile = hasTargetTile ? q.TargetTileIndex.Value : -1;

                var before = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: hasTargetTile, fresh: true);
                if (before?.Meta == null || before.Meta.EmpireIndex != viewer ||
                    before.Meta.Turn != q.Turn.Value || before.Meta.GameId != q.GameId || before.Meta.LoadId != q.LoadId)
                    return ArmyUnitsActionFail(q, "Stale");

                var armyBefore = FieldIdentity.Army(before, q.ArmyGuid);
                if (armyBefore == null || armyBefore.OwnerEmpireIndex != viewer)
                    return ArmyUnitsActionFail(q, "OutOfScope");

                if (hasTargetTile &&
                    (!CombatPreviewChecks.ExploredTile(before, targetTile) ||
                     !CombatPreviewChecks.VisibleTile(before, targetTile)))
                    return ArmyUnitsActionFail(q, "OutOfScope");

                List<(ulong Guid, string DefName, string LocName)> initialRoster = null;
                int? targetCol = null;
                int? targetRow = null;
                string preFail = null;

                bool preOk = PreviewLockRetry.TryMainThreadLocked(() =>
                {
                    preFail = null;
                    initialRoster = null;
                    targetCol = null;
                    targetRow = null;
                    if (!ArmyUnitsActionMatchCurrent(q))
                    {
                        preFail = "Stale";
                        return true;
                    }
                    if (!TryReadOrderedOwnArmyUnits(viewer, q.ArmyGuid, armyBefore.TileIndex, out var units))
                    {
                        preFail = "OutOfScope";
                        return true;
                    }
                    if (hasTargetTile)
                    {
                        var game = AISnapshots.Game;
                        var world = AISnapshots.World;
                        if (game == null || world?.Tiles == null || targetTile >= world.Tiles.Length)
                        {
                            preFail = "Stale";
                            return true;
                        }
                        if (!game.IsPositionExploredFor(targetTile, viewer) || !game.IsPositionVisibleFor(targetTile, viewer))
                        {
                            preFail = "OutOfScope";
                            return true;
                        }
                        var wp = world.Tiles[targetTile].WorldPosition;
                        if (wp.IsWorldPositionValid() && wp.ToTileIndex() == targetTile)
                        {
                            targetCol = wp.Column;
                            targetRow = wp.Row;
                        }
                    }
                    initialRoster = units;
                    return true;
                }, out _, out _, q.LoadId);

                if (!preOk)
                    return ArmyUnitsActionFail(q, "DispatchUnavailable");
                if (preFail != null || initialRoster == null || initialRoster.Count == 0)
                    return ArmyUnitsActionFail(q, preFail ?? "OutOfScope");

                var req = new RequestArmyUnitsAction
                {
                    ArmyGuid = new SimulationEntityGUID(q.ArmyGuid),
                    TargetTileIndex = targetTile
                };
                PreallocateArmyUnitsActionRequest(req, initialRoster.Count);

                bool Current() => CityRead.Locked(() =>
                {
                    if (!ArmyUnitsActionMatchCurrent(q)) return false;
                    if (!TryReadOrderedOwnArmyUnits(viewer, q.ArmyGuid, armyBefore.TileIndex, out var liveRoster) ||
                        !SameOrderedUnits(initialRoster, liveRoster))
                        return false;
                    if (hasTargetTile)
                    {
                        var game = AISnapshots.Game;
                        var world = AISnapshots.World;
                        if (game == null || world?.Tiles == null || targetTile >= world.Tiles.Length) return false;
                        if (!game.IsPositionExploredFor(targetTile, viewer) || !game.IsPositionVisibleFor(targetTile, viewer))
                            return false;
                    }
                    return true;
                });

                if (!PreviewLockRetry.TryReadPlayerRequestWithRetry(req, q.Turn.Value, q.LoadId, Current, out string status))
                    return ArmyUnitsActionFail(q, status);

                if ((ulong)req.ArmyGuid != q.ArmyGuid ||
                    req.TargetTileIndex != targetTile ||
                    req.UnitCount != initialRoster.Count ||
                    req.ArmyActionInfoPerUnit == null ||
                    req.ArmyActionInfoPerUnit.Length < req.UnitCount)
                    return ArmyUnitsActionFail(q, "Stale");

                var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: hasTargetTile, fresh: true);
                if (after?.Meta == null || after.Meta.EmpireIndex != viewer ||
                    after.Meta.Turn != q.Turn.Value || after.Meta.GameId != q.GameId || after.Meta.LoadId != q.LoadId ||
                    after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                    return ArmyUnitsActionFail(q, "Stale");

                var armyAfter = FieldIdentity.Army(after, q.ArmyGuid);
                if (armyAfter?.Units == null || armyAfter.OwnerEmpireIndex != viewer ||
                    armyAfter.Units.Count != initialRoster.Count)
                    return ArmyUnitsActionFail(q, "Stale");
                for (int i = 0; i < initialRoster.Count; i++)
                {
                    ulong expectedUid = initialRoster[i].Guid;
                    if (!armyAfter.Units.Exists(u => u != null && u.UnitGuid == expectedUid))
                        return ArmyUnitsActionFail(q, "Stale");
                }
                if (hasTargetTile && !CombatPreviewChecks.VisibleTile(after, targetTile))
                    return ArmyUnitsActionFail(q, "OutOfScope");

                bool hasVisibleForeignArmyAtTarget = hasTargetTile &&
                    FieldIdentity.VisibleForeignArmy(before, targetTile) != null &&
                    FieldIdentity.VisibleForeignArmy(after, targetTile) != null;

                var rows = new List<ArmyUnitActionsRowDto>(req.UnitCount);
                for (int u = 0; u < req.UnitCount; u++)
                {
                    var rawActions = req.ArmyActionInfoPerUnit[u];
                    if (rawActions == null) return ArmyUnitsActionFail(q, "Stale");
                    var unitMeta = initialRoster[u];
                    var rowDto = new ArmyUnitActionsRowDto
                    {
                        UnitGuid = unitMeta.Guid,
                        DefinitionName = unitMeta.DefName,
                        LocalizedName = unitMeta.LocName
                    };
                    int actionLen = Math.Min(rawActions.Length, (int)ArmyActionType.Count);
                    for (int a = 0; a < actionLen; a++)
                    {
                        // IL-verified (Amplitude.Mercury.Firstpass.dll):
                        // Sandbox.ProcessRequestArmyUnitsAction calls RequestArmyUnitsAction.EnsureSize()
                        // which runs ArmyActionInfo.Clear() on pre-allocated rows (setting ArmyAction = Count = 33),
                        // and ArmyActionHelper.FillUnitActionInfo evaluates CanExecute(army, unit, (ArmyActionType)a, ...)
                        // into slot index `a` without writing unitActions[a].ArmyAction back.
                        // Slot index `a` (0 <= a < (int)ArmyActionType.Count) is therefore the authoritative action type.
                        var slotAction = (ArmyActionType)a;
                        if (slotAction == ArmyActionType.Count || !Enum.IsDefined(typeof(ArmyActionType), slotAction))
                            continue;
                        // Unconditionally skip ArmyDecoy (6-neighbor TileIsOccupied/TooCloseToEnemy FoW/stealth oracle).
                        if (slotAction == ArmyActionType.ArmyDecoy)
                            continue;
                        if (hasTargetTile &&
                            (slotAction == ArmyActionType.TrackArmy || slotAction == ArmyActionType.DisorganizeArmy) &&
                            !hasVisibleForeignArmyAtTarget)
                            continue;
                        var info = rawActions[a];
                        string flagsDesc = DescribeArmyUnitsActionFlags(info.FailureFlags);
                        bool? valid = flagsDesc == null ? (bool?)null : (bool?)info.IsValid;
                        rowDto.Actions.Add(new ArmyUnitActionEntryDto
                        {
                            ActionName = slotAction.ToString(),
                            ActionValue = (int)slotAction,
                            IsValid = valid,
                            FailureFlags = flagsDesc
                        });
                    }
                    rows.Add(rowDto);
                }

                var resp = new ArmyUnitsActionResponseDto
                {
                    Selection = q,
                    SandboxFrame = after.Meta.SandboxFrame,
                    Succeeded = true,
                    RequestStatus = status,
                    ArmyGuid = q.ArmyGuid,
                    TargetTileIndex = hasTargetTile ? (int?)targetTile : null,
                    TargetColumn = hasTargetTile ? targetCol : null,
                    TargetRow = hasTargetTile ? targetRow : null,
                    Units = rows
                };
                return ArmyActionsGuard.SafeResponse(before, after, q, resp)
                    ? resp
                    : ArmyUnitsActionFail(q, "Stale");
            }
            catch (Exception)
            {
                return ArmyUnitsActionFail(q, "Unavailable");
            }
        }
    }
}
