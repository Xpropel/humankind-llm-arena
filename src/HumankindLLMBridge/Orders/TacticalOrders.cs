using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private const string RefreshBattle = "Battle selection unavailable. Refresh your military panel and verify the phase, acting side, battle unit and visible cell.";

        // A main-thread check immediately before a request or order. An HTTP preflight alone
        // cannot establish that the same actor, target and phase still exist at dispatch.
        private static bool BattleSelectionCurrent(BattleCellRequest q, out ulong privateTarget,
            IEnumerable<int> path = null, BattleCompleteState selected = null)
        {
            privateTarget = 0;
            if (q == null || !SnapshotSyncHook.MatchesLoad(q.LoadId) || q.GameId != SandboxAccess.GameId ||
                AISnapshots.Game?.Turn != q.Turn || !LlmTurnBarrierController.HasBattleInput(q.Viewer)) return false;
            var snap = AISnapshots.Battle;
            if (snap?.Battles == null || snap.BattleCount > snap.Battles.Length) return false;
            for (int i = 0; i < snap.BattleCount; i++)
            {
                var row = snap.Battles[i];
                if (row.SimulationEntityGUID != q.BattleGuid) continue;
                if (row.IsFinished || (!row.Participates(q.Viewer) && !CompleteHumanStateExtractor.IsBattleContender(q.BattleGuid,q.Viewer)) || row.State.ToString() != q.Phase ||
                    (row.State == BattleState.ContenderRound && row.EmpirePlayingIndex != q.Viewer)) return false;
                if (!BattleReportL1Reader.TryRead(q.BattleGuid, q.Viewer, out var live, false) || live.ViewerTurn == null ||
                    live.ViewerTurn.EmpireIndex != q.Viewer || live.ViewerTurn.CurrentTurn != q.BattleTurn ||
                    !BattlePhase.MatchesRound(q.Phase, live.CurrentRound, q.Round) ||
                    live.ViewerTurn.BattleState != q.Phase || live.ViewerTurn.ForceAIControl != false ||
                    (row.State == BattleState.Deployment && live.ViewerTurn.DeploymentReady != false)) return false;
                if (!row.Participates(q.Viewer) && (live.ViewerTurn.EmpireIndex!=q.Viewer ||
                    live.ViewerTurn.OwnContenderVerified!=true || live.ViewerTurn.OwnGroupRole==null))return false;
                if (selected!=null && (!DeploymentEndChecks.OwnParticipant(selected,q.Viewer) ||
                    selected.BattleGuid!=q.BattleGuid || selected.BattleState!=q.Phase ||
                    live.ViewerTurn.OwnContenderVerified!=true || !live.ViewerTurn.PlayerControlEnabled ||
                    live.ViewerTurn.OwnGroupRole!=selected.ViewerTurn.OwnGroupRole ||
                    selected.AttackerEmpireIndex>=0 && row.AttackerEmpireIndex!=selected.AttackerEmpireIndex ||
                    selected.DefenderEmpireIndex>=0 && row.DefenderEmpireIndex!=selected.DefenderEmpireIndex))return false;
                if (q.Unit == 0) return q.To == -1;
                var units = live.Units.Where(u => u.BattleUnitGuid == q.Unit).Take(2).ToArray();
                if (units.Length != 1 || !units[0].FillOk || units[0].IsDead ||
                    units[0].EmpireIndex != q.Viewer || units[0].TileIndex != q.From) return false;
                if (q.Target.StartsWith("reserve:",StringComparison.Ordinal))
                {
                    var current=live.ViewerTurn.OwnReserves.SingleOrDefault(x=>x.Units.Contains(q.Unit));
                    return current!=null && current.ReceiptKey()==q.Target && q.ReservePosition>=0 &&
                        q.ReservePosition<=current.Units.Count;
                }
                if (q.To < 0) return !q.PenultimateTileIndex.HasValue;
                var sight=SeatBattleSight.Read(live,q.Viewer);
                var game = AISnapshots.Game;
                if (game.Empires == null || q.Viewer < 0 || q.Viewer >= game.Empires.Length ||
                    !(game.Empires[q.Viewer] is Amplitude.Mercury.Interop.AI.Entities.MajorEmpire seat) ||
                    seat.EmpireIndex != q.Viewer || slotMismatch(seat.EmpireBits) ||
                    !BattleRoundReader.TryRead(q.BattleGuid, q.Viewer, out var facts) || facts.ArenaTileIndices == null ||
                    !object.ReferenceEquals(facts.LiveBattle,live.LiveBattle) || facts.IsFinished==true ||
                    facts.BattleState != q.Phase || facts.CurrentRound != q.Round) return false;
                bool slotMismatch(int bits) => q.Viewer >= sizeof(int) * 8 || unchecked((uint)bits) != (1u << q.Viewer);
                bool Live(int tile) => tile >= 0 && facts.ArenaTileIndices.Contains(tile) &&
                    game.ExplorationMap!=null && tile<game.ExplorationMap.Length &&
                    game.VisibilityMap!=null && tile<game.VisibilityMap.Length &&
                    (sight.Visible.Contains(tile) || game.IsPositionExploredFor(tile, q.Viewer) && game.IsPositionVisibleFor(tile, q.Viewer));
                if (!Live(q.To) || q.PenultimateTileIndex is int via && !Live(via) ||
                    path != null && path.Any(tile => !Live(tile))) return false;
                // Occupancy is a statement about visible contacts only. A hidden
                // unit must not change whether we ask the native player cursor.
                var targets = live.Units.Where(u => u.OnField && !u.IsDead && !u.IsUndeployed && u.TileIndex == q.To &&
                    CompleteHumanStateExtractor.ObservedBattleContact(live,sight,game,q.Viewer,u)).Take(2).ToArray();
                if (q.Target == "open") return live.UnitRowsRead && targets.Length == 0;
                if (q.Target!=null && q.Target.StartsWith("fort:",StringComparison.Ordinal))
                {
                    if (!live.UnitRowsRead || targets.Length>1 || !sight.Visible.Contains(q.To) ||
                        !AISnapshots.Game.IsPositionExploredFor(q.To,q.Viewer) ||
                        !AISnapshots.Game.IsPositionVisibleFor(q.To,q.Viewer))return false;
                    if (targets.Length==1)
                    {
                        var own=live.ViewerTurn.OwnGroupRole;
                        var other=BattleReportL1Reader.ObservedGroup(live.LiveBattle,targets[0].EmpireIndex);
                        if (!targets[0].FillOk || own==null || other==null || own==other ||
                            units[0].CannotAttackUnits!=true)return false;
                    }
                    var district=ParticipantWalls.Read(live.LiveBattle,q.To,out privateTarget);
                    if (privateTarget==0 || district==null || !(district.HealthRatio>0) || district.EmpireIndex==q.Viewer ||
                        q.Target!=TacticalGuard.WallTag(district.EmpireIndex))return false;
                    var group=BattleReportL1Reader.ObservedGroup(live.LiveBattle,district.EmpireIndex);
                    return group!=null && live.ViewerTurn.OwnGroupRole!=null && group!=live.ViewerTurn.OwnGroupRole;
                }
                if (targets.Length != 1 || !targets[0].FillOk) return false;
                var at = targets[0];
                if (at.EmpireIndex!=q.Viewer)
                {
                    string own=BattleReportL1Reader.ObservedGroup(live.LiveBattle,q.Viewer);
                    string other=BattleReportL1Reader.ObservedGroup(live.LiveBattle,at.EmpireIndex);
                    if (own==null || other==null || own==other)return false;
                }
                privateTarget = at.BattleUnitGuid;
                return privateTarget != 0 && q.Target == (at.EmpireIndex == q.Viewer ? "own:" + at.BattleUnitGuid :
                    TacticalGuard.ContactTag(at.EmpireIndex,at.DefinitionName));
            }
            return false;
        }

        internal static BattleCellResult InspectBattleCell(int viewer, BattleCellRequest input)
        {
            if (input == null || input.Viewer != viewer || !LlmTurnBarrierController.HasBattleInput(viewer))
                return new BattleCellResult();
            var observed=SnapshotSyncHook.PlayerBattle(viewer);
            var v=observed?.View;
            if (!TacticalGuard.Same(input, TacticalGuard.Select(v, input.BattleGuid, input.Unit, input.To, "inspect", 0, input.PenultimateTileIndex)))
            {
                BattleObservation.Rejected("selection");
                return new BattleCellResult();
            }
            var result=EvaluateCell(observed,input,out _,out var target,preview:true);
            if (result==null)
            {
                BattleObservation.Rejected("cursor");
                return new BattleCellResult();
            }
            if (TacticalGuard.AttackAction(result.Action) && !TryReadForecast(v,input,result,target))
                return new BattleCellResult();
            return result;
        }

        internal static BattleCellBatchResult InspectBattleCellsBatch(int viewer, BattleCellBatchRequest request)
        {
            if (viewer < 0 || request?.Items == null || request.Items.Count < 1 || request.Items.Count > BattleScopeGuard.MaxBattleCellBatchSize)
                return null;
            var first = request.Items[0];
            if (first == null || first.Viewer != viewer ||
                string.IsNullOrWhiteSpace(first.GameId) || string.IsNullOrWhiteSpace(first.LoadId) ||
                first.Turn < 0 || first.BattleGuid == 0UL || string.IsNullOrWhiteSpace(first.Phase))
                return null;
            for (int i = 1; i < request.Items.Count; i++)
            {
                var item = request.Items[i];
                if (item == null || item.Viewer != viewer || item.GameId != first.GameId ||
                    item.LoadId != first.LoadId || item.Turn != first.Turn ||
                    item.BattleGuid != first.BattleGuid || item.Phase != first.Phase ||
                    item.Round != first.Round || item.BattleTurn != first.BattleTurn)
                    return null;
            }

            int count = request.Items.Count;
            var output = new BattleCellBatchResult();
            for (int i = 0; i < count; i++) output.Items.Add(new BattleCellResult());

            if (!LlmTurnBarrierController.HasBattleInput(viewer))
                return output;

            var before = SnapshotSyncHook.PlayerBattle(viewer);
            var beforeView = before?.View;
            if (before == null || beforeView == null)
                return output;

            var pendingResults = new BattleCellResult[count];
            var pendingTargets = new ulong[count];
            var pendingEngines = new RequestBattleUnitActionAt[count];
            var pendingForecasts = new BattleExchangeForecast[count];
            var isBlocked = new bool[count];
            bool anyPending = false;

            for (int i = 0; i < count; i++)
            {
                try
                {
                    var q = request.Items[i];
                    if (!TacticalGuard.Same(q, TacticalGuard.Select(beforeView, q.BattleGuid, q.Unit, q.To, "inspect", 0, q.PenultimateTileIndex)))
                    {
                        BattleObservation.Rejected("selection");
                        continue;
                    }
                    if (q.To < 0 && q.Phase == BattlePhase.StateDeployment)
                    {
                        var b = TacticalGuard.Find(beforeView, q.BattleGuid);
                        if (b?.ViewerTurn?.ViewerDeploymentTiles == null) continue;
                        var area = new BattleCellResult
                        {
                            Succeeded = true,
                            Selection = q,
                            SandboxFrame = beforeView.Meta.SandboxFrame,
                            Reachable = b.ViewerTurn.ViewerDeploymentTiles
                                .Where(t => t != q.From && TacticalGuard.LiveCell(beforeView, b, t))
                                .Distinct().OrderBy(t => t).ToList()
                        };
                        if (!TacticalGuard.SafeAnswer(beforeView, q, area)) continue;
                        pendingResults[i] = area;
                        anyPending = true;
                        continue;
                    }

                    var engine = new RequestBattleUnitActionAt
                    {
                        BattleGUID = new SimulationEntityGUID(q.BattleGuid),
                        EntityGUID = new SimulationEntityGUID(q.Unit),
                        TargetTileIndex = q.To < 0 ? q.From : q.To,
                        PenultimateTileIndex = NativePenultimateTile(q.PenultimateTileIndex),
                        ForcedActionFlagsAtPosition = q.To < 0 ? BattleUnitActionFlags.Move : BattleUnitActionFlags.None
                    };
                    ulong selected = 0;
                    if (!BattleQueryViewer.Evaluate(engine, q, () =>
                        (BattleSelectionCurrent(q, out selected) || BattleObservation.Rejected("dispatch.changed")) &&
                        (BattleObservation.Matches(before, q, selected) || BattleObservation.Rejected("dispatch.observation"))))
                    {
                        BattleObservation.Rejected("cursor");
                        continue;
                    }
                    if (!PreviewLockRetry.TryMainThreadLocked(
                            () => BattleSelectionCurrent(q, out var id) && id == selected,
                            out _, out _, q.LoadId, MainThreadWork.DefaultTimeoutMs, waitForTargetMutex: true))
                    {
                        BattleObservation.Rejected("post-request.changed");
                        continue;
                    }

                    if (q.To >= 0 && engine.ActionFailureFlags != 0)
                    {
                        pendingTargets[i] = selected;
                        pendingEngines[i] = engine;
                        isBlocked[i] = true;
                        anyPending = true;
                        continue;
                    }

                    var cursorResult = DecodeCursorResult(beforeView, beforeView, q, engine, null);
                    if (cursorResult == null || !TacticalGuard.SafeAnswer(beforeView, q, cursorResult))
                    {
                        BattleObservation.Rejected("cursor");
                        continue;
                    }

                    BattleExchangeForecast estimate = null;
                    if (TacticalGuard.AttackAction(cursorResult.Action))
                    {
                        if (!TryExecuteForecastRequest(beforeView, q, cursorResult, selected, out estimate))
                            continue;
                    }

                    pendingResults[i] = cursorResult;
                    pendingTargets[i] = selected;
                    pendingEngines[i] = engine;
                    pendingForecasts[i] = estimate;
                    anyPending = true;
                }
                catch
                {
                    CaptureDiagnostics.Unavailable();
                    // Isolate single-item exceptions so sibling items in the batch remain unaffected.
                }
            }

            if (!anyPending)
                return output;

            var after = SnapshotSyncHook.PlayerBattle(viewer);
            var afterView = after?.View;
            if (after == null || afterView == null || afterView.Meta.SandboxFrame < beforeView.Meta.SandboxFrame)
                return output;

            for (int i = 0; i < count; i++)
            {
                if (!isBlocked[i] && pendingResults[i] == null) continue;
                try
                {
                    var q = request.Items[i];
                    ulong target = pendingTargets[i];
                    if (!TacticalGuard.Same(q, TacticalGuard.Select(afterView, q.BattleGuid, q.Unit, q.To, "inspect", 0, q.PenultimateTileIndex)) ||
                        !BattleObservation.Matches(after, q, target))
                    {
                        BattleObservation.Rejected("refresh.changed");
                        continue;
                    }

                    if (isBlocked[i])
                    {
                        var blocked = BuildBlockedFailure(beforeView, afterView, q, pendingEngines[i]);
                        if (blocked != null) output.Items[i] = blocked;
                        continue;
                    }

                    var res = pendingResults[i];
                    if (q.To < 0)
                    {
                        if (pendingEngines[i] != null)
                        {
                            res = DecodeCursorResult(beforeView, afterView, q, pendingEngines[i], null);
                            if (res == null) continue;
                        }
                        else if (q.Phase == BattlePhase.StateDeployment)
                        {
                            var afterBattle = TacticalGuard.Find(afterView, q.BattleGuid);
                            if (afterBattle?.ViewerTurn?.ViewerDeploymentTiles == null) continue;
                            res = new BattleCellResult
                            {
                                Succeeded = true,
                                Selection = q,
                                SandboxFrame = afterView.Meta.SandboxFrame,
                                Reachable = afterBattle.ViewerTurn.ViewerDeploymentTiles
                                    .Where(t => t != q.From && TacticalGuard.LiveCell(afterView, afterBattle, t))
                                    .Distinct().OrderBy(t => t).ToList()
                            };
                        }
                    }
                    if (TacticalGuard.AttackAction(res.Action))
                    {
                        if (!SamePreviewState(beforeView, afterView, q))
                        {
                            BattleObservation.Rejected("forecast.changed");
                            continue;
                        }
                        if (!TacticalGuard.VisibleAttackTarget(afterView, q))
                        {
                            BattleObservation.Rejected("forecast.hidden");
                            continue;
                        }
                    }

                    if (res.Action == TacticalGuard.Swap && pendingEngines[i] != null &&
                        !VerifySwapPath(afterView, q, pendingEngines[i]))
                        continue;

                    res.SandboxFrame = afterView.Meta.SandboxFrame;
                    var estimate = pendingForecasts[i];
                    if (estimate != null && estimate.Matches(beforeView, q, res.Action) && estimate.Matches(afterView, q, res.Action))
                        res.Forecast = estimate;

                    if (!TacticalGuard.SafeAnswer(beforeView, q, res) || !TacticalGuard.SafeAnswer(afterView, q, res))
                        continue;
                    output.Items[i] = res;
                }
                catch
                {
                    CaptureDiagnostics.Unavailable();
                    // Keep slot i failed without affecting verified siblings.
                }
            }

            return output;
        }

        private static bool VerifySwapPath(EmpireCompleteHumanView view, BattleCellRequest q, RequestBattleUnitActionAt engine)
        {
            if (view == null || q == null || engine == null) return false;
            var battle = TacticalGuard.Find(view, q.BattleGuid);
            var path = engine.TargetSwapPath;
            if (battle == null || path.StepCount <= 0 || path.Steps == null || path.StepCount > path.Steps.Length)
                return false;
            for (int i = 0; i < path.StepCount; i++)
            {
                int tile = path.Steps[i].TileIndex;
                if (!TacticalGuard.LiveCell(view, battle, tile) ||
                    (q.Phase == BattlePhase.StateDeployment && battle.ViewerTurn.ViewerDeploymentTiles?.Contains(tile) != true))
                    return false;
            }
            return true;
        }

        private static BattleCellResult BuildBlockedFailure(EmpireCompleteHumanView view, EmpireCompleteHumanView fresh,
            BattleCellRequest q, RequestBattleUnitActionAt engine)
        {
            var blocked=new BattleCellResult {Selection=q,SandboxFrame=fresh.Meta.SandboxFrame};
            if ((engine.ActionFailureFlags & BattleAttackFailureFlags.OutOfSight) != 0 &&
                (engine.ActionFlagsAtPosition & BattleUnitActionFlags.RangedAttack) != 0 &&
                !q.PenultimateTileIndex.HasValue && TacticalGuard.VisibleAttackTarget(view,q) &&
                TacticalGuard.VisibleAttackTarget(fresh,q))
            {
                blocked.OutOfSight = true;
                int tile = engine.LineOfSightObstructionTileIndex;
                if (TacticalGuard.KnownObstruction(view,q,tile) && TacticalGuard.KnownObstruction(fresh,q,tile) ||
                    TacticalGuard.VisibleTerrain(view,q,tile) && TacticalGuard.VisibleTerrain(fresh,q,tile))
                    blocked.LineOfSightObstructionTileIndex = tile;
            }
            // Redact a contact-dependent bit in both representations.
            // A missing contact must never be usable as a map sensor.
            var failures=engine.ActionFailureFlags;
            if (blocked.OutOfSight!=true)failures&=~BattleAttackFailureFlags.OutOfSight;
            if (!TacticalGuard.VisibleNeighbour(view,q) || !TacticalGuard.VisibleNeighbour(fresh,q))
                failures&=~BattleAttackFailureFlags.BlockedByNeighbour;
            if (!q.Target.StartsWith("visible:",StringComparison.Ordinal))
                failures&=~BattleAttackFailureFlags.EnemyUnitAtDestination;
            if (!TacticalGuard.VisibleAttackTarget(view,q) || !TacticalGuard.VisibleAttackTarget(fresh,q))
                failures&=~(BattleAttackFailureFlags.NoEnemyTarget | BattleAttackFailureFlags.AlreadyDestroyed);
            if (failures==0)return null;
            blocked.ActionFailureMask=NativeFlags.Read(failures);
            if (blocked.ActionFailureMask==null)return null;
            blocked.ActorRestriction=string.Join(", ",blocked.ActionFailureMask.Names);
            return TacticalGuard.SafeFailure(view,q,blocked) && TacticalGuard.SafeFailure(fresh,q,blocked) ? blocked : null;
        }

        private static BattleCellResult DecodeCursorResult(EmpireCompleteHumanView view, EmpireCompleteHumanView fresh,
            BattleCellRequest q, RequestBattleUnitActionAt engine, List<int> dispatchTiles)
        {
            var battle = TacticalGuard.Find(fresh, q.BattleGuid);
            var result = new BattleCellResult { Succeeded = true, Selection = q, SandboxFrame = fresh.Meta.SandboxFrame };
            bool Allowed(int tile) => TacticalGuard.LiveCell(fresh, battle, tile) &&
                (q.Phase != BattlePhase.StateDeployment || battle.ViewerTurn.ViewerDeploymentTiles?.Contains(tile) == true);

            if (q.To < 0)
            {
                // Asking for a tile occupied by the actor is a cursor query for the movement
                // overlay, never an instruction to move. Only the bounded reach list is used.
                var reach = engine.ReachableTiles;
                if (reach.NumberOfTiles <= 0 || reach.ReachableTileIndexes == null ||
                    reach.NumberOfTiles > reach.ReachableTileIndexes.Length) return null;
                var seen = new HashSet<int>();
                for (int i = 0; i < reach.NumberOfTiles; i++)
                {
                    int tile = reach.ReachableTileIndexes[i];
                    if (tile != q.From && Allowed(tile) && seen.Add(tile)) result.Reachable.Add(tile);
                }
                result.Reachable.Sort();
                return result;
            }

            var flags = engine.ActionFlagsAtPosition;
            bool wall=q.Target.StartsWith("fort:",StringComparison.Ordinal);
            // Both unit and fortified district cursors return Attack. The
            // target was independently bound to its live entity above.
            bool attack = (flags & BattleUnitActionFlags.Attack) != 0;
            bool move = (flags & BattleUnitActionFlags.Move) != 0;
            bool swap = (flags & BattleUnitActionFlags.Swap) != 0;
            if (!attack && !move && !swap || swap && (attack || move)) return null;
            result.Action = attack && wall ? (move ? TacticalGuard.MoveBreach : TacticalGuard.Breach) :
                attack ? (move ? TacticalGuard.MoveAttack : TacticalGuard.Attack)
                : (move ? TacticalGuard.Move : TacticalGuard.Swap);
            result.Ranged = attack && (flags & BattleUnitActionFlags.RangedAttack) != 0;
            if (!TacticalGuard.Same(q, TacticalGuard.Select(fresh, q.BattleGuid, q.Unit, q.To, result.Action, 0, q.PenultimateTileIndex))) return null;
            bool ReadPath(AStarResults path, bool expose)
            {
                if (path.StepCount <= 0 || path.Steps == null || path.StepCount > path.Steps.Length) return false;
                for (int i = 0; i < path.StepCount; i++)
                {
                    int tile = path.Steps[i].TileIndex;
                    // Check the initially selected seat as well as the fresh one, including
                    // the reverse path of a swap, which is never returned to the model.
                    if (!Allowed(tile) || !TacticalGuard.LiveCell(view,TacticalGuard.Find(view,q.BattleGuid),tile))
                        return false;
                    dispatchTiles?.Add(tile);
                    if (expose) result.Path.Add(tile);
                }
                return true;
            }
            if ((move || swap) && !ReadPath(engine.PathToTarget, true) ||
                swap && !ReadPath(engine.TargetSwapPath, false)) return null;
            if (result.Ranged) result.OutOfSight = false;
            if (TacticalGuard.MovingAttack(result.Action) && !result.Ranged && engine.PenultimateTileIndex >= 0)
                result.PenultimateTileIndex = engine.PenultimateTileIndex;
            // A rejected forced approach may be replaced with another path by
            // FillAttackAt. Never post the substitute as the player's selection.
            if (q.PenultimateTileIndex.HasValue && (result.PenultimateTileIndex != q.PenultimateTileIndex ||
                TacticalGuard.AttackOrigin(q, result) != q.PenultimateTileIndex)) return null;
            return result;
        }

        [NativeSentinel("Maps nullable BattleCellRequest.PenultimateTileIndex onto native RequestBattleUnitActionAt.PenultimateTileIndex (-1 = unset).")]
        private static int NativePenultimateTile(int? penultimateTileIndex)
        {
            return penultimateTileIndex.HasValue ? penultimateTileIndex.Value : -1;
        }

        private static BattleCellResult EvaluateCell(PlayerObservation observed, BattleCellRequest q,
            out RequestBattleUnitActionAt request, out ulong privateTarget, List<int> dispatchTiles = null,
            bool preview = false, bool deferPostCapture = false)
        {
            var view=observed.View;
            privateTarget = 0;
            var engine = new RequestBattleUnitActionAt
            {
                BattleGUID = new SimulationEntityGUID(q.BattleGuid),
                EntityGUID = new SimulationEntityGUID(q.Unit),
                TargetTileIndex = q.To < 0 ? q.From : q.To,
                PenultimateTileIndex = NativePenultimateTile(q.PenultimateTileIndex),
                ForcedActionFlagsAtPosition = q.To < 0 ? BattleUnitActionFlags.Move : BattleUnitActionFlags.None
            };
            request = null;
            if (q.To<0 && q.Phase==BattlePhase.StateDeployment)
            {
                // Deployment uses the group's allowed area. A move cursor centered on its own
                // unit returns no reachable-tiles array during this phase.
                var b=TacticalGuard.Find(view,q.BattleGuid);
                if (b?.ViewerTurn?.ViewerDeploymentTiles==null) return null;
                var area=new BattleCellResult {Succeeded=true,Selection=q,SandboxFrame=view.Meta.SandboxFrame,
                    Reachable=b.ViewerTurn.ViewerDeploymentTiles.Where(t=>t!=q.From && TacticalGuard.LiveCell(view,b,t))
                        .Distinct().OrderBy(t=>t).ToList()};
                return TacticalGuard.SafeAnswer(view,q,area)?area:null;
            }
            ulong selected = 0;
            if (!BattleQueryViewer.Evaluate(engine, q, () =>
                (BattleSelectionCurrent(q, out selected) || BattleObservation.Rejected("dispatch.changed")) &&
                (BattleObservation.Matches(observed,q,selected) || BattleObservation.Rejected("dispatch.observation")))) return null;
            if (!PreviewLockRetry.TryMainThreadLocked(
                    () => BattleSelectionCurrent(q, out var id) && id == selected,
                    out _, out _, q.LoadId, MainThreadWork.DefaultTimeoutMs, waitForTargetMutex: true))
            { BattleObservation.Rejected("post-request.changed"); return null; }
            privateTarget = selected;

            // Preview paths that immediately take a post-capture (attack forecast or target highlights)
            // skip the redundant middle capture while keeping full 2-capture bracketing.
            bool willForecast = preview && !deferPostCapture && q.Phase == "ContenderRound" && q.To >= 0 && selected != 0 &&
                engine.ActionFailureFlags == 0 && (engine.ActionFlagsAtPosition & BattleUnitActionFlags.Attack) != 0;
            if (deferPostCapture || willForecast)
            {
                if (q.To >= 0 && engine.ActionFailureFlags != 0) return null;
                var deferred = DecodeCursorResult(view, view, q, engine, dispatchTiles);
                if (deferred == null || !TacticalGuard.SafeAnswer(view, q, deferred)) return null;
                request = engine;
                return deferred;
            }

            // Re-read the seat before exporting anything. Drop the whole selection on any
            // change of load, phase, round, subject or target, even inside a single world turn.
            var next = preview ? SnapshotSyncHook.PlayerBattle(q.Viewer) : SnapshotSyncHook.Player(q.Viewer, true, true);
            var fresh=next?.View;
            if (!TacticalGuard.Same(q, TacticalGuard.Select(fresh, q.BattleGuid, q.Unit, q.To, "inspect", 0, q.PenultimateTileIndex)) ||
                !BattleObservation.Matches(next,q,selected))
            { BattleObservation.Rejected("refresh.changed"); return null; }
            if (q.To >= 0 && engine.ActionFailureFlags != 0)
                return BuildBlockedFailure(view, fresh, q, engine);
            var result = DecodeCursorResult(view, fresh, q, engine, dispatchTiles);
            if (result == null) return null;
            if (preview && TacticalGuard.AttackAction(result.Action) && !SamePreviewState(view,fresh,q))
            { BattleObservation.Rejected("cursor.changed"); return null; }
            if (!TacticalGuard.SafeAnswer(view, q, result) || !TacticalGuard.SafeAnswer(fresh, q, result)) return null;
            request = engine;
            return result;
        }

        private static GameActionResultDto ExecuteTacticalOrder(int viewer, int turn, string id, string type,
            Dictionary<string,string> parameters)
        {
            GameActionResultDto Reject() => Fail(id, type, RefreshBattle);
            if (!LlmTurnBarrierController.HasBattleInput(viewer)) return Reject();
            var observed=SnapshotSyncHook.Player(viewer,true,true);
            var v=observed?.View;
            if (v?.Meta.Turn != turn || v.Meta.EmpireIndex != viewer) return Reject();
            var q = TacticalGuard.Resolve(v, parameters);
            if (q == null) return Reject();
            string op = parameters["operation"];
            var bg = new SimulationEntityGUID(q.BattleGuid);
            var unit = new SimulationEntityGUID(q.Unit);
            Order order;
            ulong privateTarget = 0;
            var dispatchTiles = new List<int>();
            int? attackOrigin=null;
            if (TacticalGuard.IsCellAction(op))
            {
                var result = EvaluateCell(observed, q, out var engine, out privateTarget, dispatchTiles);
                if (result == null || result.Action != op || engine == null)
                {
                    if (!TacticalGuard.SafeFailure(v,q,result))return Reject();
                    var error=Fail(id,type,result.ActorRestriction);
                    error.OrderResponse="BattleCursorUnavailable";
                    error.ValidationFrame=result.SandboxFrame;
                    error.EngineFailureFlags=result.ActionFailureMask.Names.ToList();
                    error.ValidationReadings=new List<OrderValidationReading> {
                        new OrderValidationReading {Source="RequestBattleUnitActionAt.ActionFailureFlags",
                            Masks=new List<EngineFlags>{result.ActionFailureMask}} };
                    return error;
                }
                attackOrigin=TacticalGuard.AttackOrigin(q,result);
                switch (op)
                {
                    case TacticalGuard.Move: order = new OrderBattleMove(bg, unit, engine.PathToTarget); break;
                    case TacticalGuard.Breach:
                    case TacticalGuard.Attack: order = new OrderBattleAttack(bg, unit, q.To); break;
                    case TacticalGuard.MoveBreach:
                    case TacticalGuard.MoveAttack:
                        order = new OrderBattleMoveAndAttack(q.BattleGuid, unit, q.To, engine.PathToTarget);
                        break;
                    case TacticalGuard.Swap:
                        var other = TacticalGuard.UnitAt(TacticalGuard.Find(v, q.BattleGuid), q.To);
                        if (other == null || other.EmpireIndex != viewer || other.BattleUnitGuid == 0) return Reject();
                        order = new OrderBattleMoveSwap(bg, unit, new SimulationEntityGUID(other.BattleUnitGuid),
                            engine.PathToTarget, engine.TargetSwapPath);
                        break;
                    default: return Reject();
                }
            }
            else
            {
                switch (op)
                {
                    case TacticalGuard.EndUnit: order = new OrderBattleEndUnitRound(bg, unit, true); break;
                    case TacticalGuard.Reorder:
                        var queue=ReserveQueueChecks.Find(TacticalGuard.Find(v,q.BattleGuid),viewer,q.Unit);
                        if (queue==null || q.ReservePosition<=0 || q.ReservePosition>queue.Units.Count)return Reject();
                        order=new OrderBattleChangeReserveUnitOrder{BattleGUID=bg,BattleUnitGUID=unit,
                            IndexToMoveFrom=queue.Units.IndexOf(q.Unit),IndexToMoveTo=q.ReservePosition-1};
                        break;
                    case TacticalGuard.Deploy: order = new OrderBattleUnitConfirmDeployment(bg, unit); break;
                    case TacticalGuard.EndPlacement: order = new OrderBattleEndDeployment(bg, viewer); break;
                    case TacticalGuard.EndRound: order = new OrderBattleEndRound(bg, viewer); break;
                    default: return Reject();
                }
            }
            var selected=TacticalGuard.Find(v,q.BattleGuid);
            if (!DeploymentEndChecks.OwnParticipant(selected,viewer))return Reject();
            using (var deployment=OwnDeploymentEndObserver.Observe(order as OrderBattleEndDeployment,v,q,id))
            using (var watch=OwnEndRoundObserver.Observe(order as OrderBattleEndRound,q,id))
            using (var move=OwnBattleMoveObserver.Observe(order as OrderBattleMove,observed,q,id,privateTarget))
            using (var death=OwnBattleDeathObserver.Observe(order,observed,q,id,privateTarget,attackOrigin))
            {
                int orderTimeoutMs = (order is OrderBattleEndRound || order is OrderBattleEndDeployment) ? 5500 : DefaultOrderTimeoutMs;
                var ticket=PostAndWaitOrder(viewer, id, type, order, timeoutMs: orderTimeoutMs, stillCurrent: () =>
                    CityRead.Locked(() => BattleSelectionCurrent(q, out var idNow, dispatchTiles, selected) && idNow == privateTarget));
                deployment?.Complete(ticket);
                watch?.Complete(ticket);
                move?.Complete(ticket);
                death?.Complete(ticket);
                return ticket;
            }
        }
    }
}
