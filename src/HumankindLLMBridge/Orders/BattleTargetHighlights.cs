using System;
using System.Collections.Generic;
using System.Linq;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        // Match BattleUnitCursor.AskForAvailableTargetsAround. The player picks
        // a cursor cell, never an arbitrary center or another player's target ID.
        internal static BattleTargetHighlights InspectBattleTargets(int viewer,BattleCellRequest q)
        {
            if (q==null || viewer<0 || q.Viewer!=viewer || !LlmTurnBarrierController.HasBattleInput(viewer))return null;
            try
            {
                var before=SnapshotSyncHook.PlayerBattle(viewer);
                var view=before?.View;
                if (!BattleHighlightChecks.CanQuery(view,q))return null;
                var cursor=EvaluateCell(before,q,out var action,out ulong selected,preview:true,deferPostCapture:true);
                if (action==null || !TacticalGuard.SafeAnswer(view,q,cursor) ||
                    action.BattleGUID!=q.BattleGuid || action.EntityGUID!=q.Unit)return null;
                // FillMoveTo IL_01f7-0220 marks the actor's tile CannotTargetYourself.
                // BattleUnitActionAt_UponCompletion IL_00b7 still queries highlights.
                var flags=action.ActionFlagsAtPosition;
                string cursorFlags=action.ActionFailureFlags.ToString();
                if (!BattleHighlightChecks.CursorPermitsHighlights(q,action.TargetTileIndex,
                    flags==BattleUnitActionFlags.Move && action.ForcedActionFlagsAtPosition==BattleUnitActionFlags.Move,
                    cursorFlags))return null;
                int center=q.From;
                if (flags==BattleUnitActionFlags.Move)center=action.TargetTileIndex;
                else if ((flags & BattleUnitActionFlags.Attack)!=0 && action.PathToTarget.StepCount>1)
                {
                    var path=action.PathToTarget;
                    if (path.Steps==null || path.StepCount>path.Steps.Length || path.StepCount!=cursor.Path.Count)return null;
                    center=path.Steps[path.StepCount-2].TileIndex;
                }
                if (!TacticalGuard.LiveCell(view,TacticalGuard.Find(view,q.BattleGuid),center))return null;
                // BattleUnitAvailableTargetsAroundAsyncOperation.Start@IL_003a always passes
                // Hostile | EmptyTile (5), while ProcessBattleUnitAvailableTargetsAroundRequest
                // branches solely on battle.IsDeployment (and CanQuery enforces ContenderRound).
                const TargetQualification qualification=TargetQualification.Hostile|TargetQualification.EmptyTile;
                var engine=new RequestBattleUnitAvailableTargetsAround
                {
                    BattleGUID=new SimulationEntityGUID(q.BattleGuid),
                    BattleUnitGUID=new SimulationEntityGUID(q.Unit),
                    BattleUnitTileIndex=center,TargetQualification=qualification
                };
                bool Current()=>engine.BattleGUID==q.BattleGuid && engine.BattleUnitGUID==q.Unit &&
                    engine.BattleUnitTileIndex==center && engine.TargetQualification==qualification &&
                    BattleSelectionCurrent(q,out var id,cursor.Path) && id==selected &&
                    BattleObservation.Matches(before,q,id);
                if (!PreviewLockRetry.TryReadPlayerRequestWithRetry(engine, q.Turn, q.LoadId,
                    () => CityRead.Locked(Current), out _, out _,
                    MainThreadWork.DefaultTimeoutMs, waitForDispatchMutex: true)) return null;
                var targets=engine.AvailableTargets;
                int count=engine.AvailableTargetCount;
                if (targets==null || count<0 || count>targets.Length)return null;
                var after=SnapshotSyncHook.PlayerBattle(viewer);
                var fresh=after?.View;
                if (!BattleHighlightChecks.CanQuery(fresh,q) || !SamePreviewState(view,fresh,q) ||
                    fresh.Meta.SandboxFrame<cursor.SandboxFrame ||
                    !BattleObservation.Matches(after,q,selected))return null;
                cursor.SandboxFrame=fresh.Meta.SandboxFrame;
                if (!TacticalGuard.SafeAnswer(fresh,q,cursor) ||
                    ((action.ActionFlagsAtPosition & BattleUnitActionFlags.Swap)!=0 && !VerifySwapPath(fresh,q,action)))return null;

                // The completion callback passes allowLineOfSight=false. Only
                // target-bearing highlights survive. Bind the private identity
                // to both seat observations before asking for a final live check.
                var accepted=new SortedDictionary<int,(BattleCellRequest Contact,ulong Entity)>();
                for (int i=0;i<count;i++)
                {
                    var row=targets[i];
                    if (!row.TargetGuid.IsValid)continue;
                    int tile=row.TargetTileIndex;
                    var contact=BattleHighlightChecks.Contact(view,q,tile);
                    if (contact==null || !TacticalGuard.Same(contact,BattleHighlightChecks.Contact(fresh,q,tile)) ||
                        !BattleObservation.Matches(before,contact,row.TargetGuid) ||
                        !BattleObservation.Matches(after,contact,row.TargetGuid))continue;
                    accepted[tile]=(contact,row.TargetGuid);
                }
                // Return an identical empty list for both genuine count==0 and all-masked so
                // query failures stay distinct from 0 visible targets without leaking stealth/FoW.
                if (!PreviewLockRetry.TryMainThreadLocked(
                    () => Current() && accepted.Values.All(hit =>
                        BattleSelectionCurrent(hit.Contact, out var entity) && entity == hit.Entity),
                    out _, out _, q.LoadId, MainThreadWork.DefaultTimeoutMs, waitForTargetMutex: true)) return null;
                var result=new BattleTargetHighlights{Cursor=cursor,CursorFailureFlags=cursorFlags,
                    OriginTileIndex=center,Tiles=accepted.Keys.ToList()};
                return BattleHighlightChecks.Safe(view,q,result) && BattleHighlightChecks.Safe(fresh,q,result) ? result : null;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }
    }
}
