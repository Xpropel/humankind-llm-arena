using System;
using System.Collections.Generic;
using System.Linq;
using Amplitude.Mercury.Data.World;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private static bool CursorRequestBound(ArmyCursorSelection select) => CityRead.Locked(() =>
        {
            var src=select.Source;
            bool Current(FormationSelection f) =>
                CompleteHumanStateExtractor.TryOwnCollection(f.Viewer,f.Formation,f.Tile,f.Air,out var r) &&
                r.Count==f.Units.Length && f.Units.All(r.ContainsKey);
            var army=FindOwnArmy(src.Viewer,src.Formation);
            return SnapshotSyncHook.MatchesLoad(src.LoadId) && src.GameId==SandboxAccess.GameId &&
                AISnapshots.Game?.Turn==src.Turn && army!=null && army.EmpireIndex==src.Viewer &&
                army.TileIndex==src.Tile && army.PathfindContext.EmpireIndex==src.Viewer &&
                NormalRouteContext(army.PathfindContext.PathfindingFlags) &&
                VisibleRouteTile(src.Viewer,src.Tile) && VisibleRouteTile(src.Viewer,select.Target.Value) &&
                (!select.Penultimate.HasValue || select.Penultimate.Value==-1 ||
                    (select.Penultimate.Value>=0 && select.Penultimate.Value!=select.Target.Value &&
                     VisibleRouteTile(src.Viewer,select.Penultimate.Value))) &&
                Current(src) && (select.Receiver==null || Current(select.Receiver));
        });

        private const int NativeUnsetPenultimateTile = -1;
        private const bool NativeDefaultIsRangedAction = false;

        [NativeSentinel("Maps nullable ArmyCursorSelection.Penultimate onto native RequestArmyActionAt.PenultimateTileIndex (-1 = unset).")]
        private static int ResolveNativePenultimate(int? penultimate)
        {
            return penultimate.HasValue ? penultimate.Value : NativeUnsetPenultimateTile;
        }

        private static bool ResolveNativeIsRanged(bool? ranged)
        {
            return ranged.HasValue ? ranged.Value : NativeDefaultIsRangedAction;
        }

        // The Transfer cursor supplies a combined mask. Resolve the game's own field. Its
        // result can still be Move, which is not authority to merge or post a substitute.
        private static bool ConfigureArmyCursor(ArmyCursorSelection selection,RequestArmyActionAt request)
        {
            var src=selection.Source;
            int expectedPenultimate = ResolveNativePenultimate(selection.Penultimate);
            bool expectedRanged = ResolveNativeIsRanged(selection.Ranged);
            if (expectedRanged || expectedPenultimate < NativeUnsetPenultimateTile || !CursorRequestBound(selection))return false;
            string cursor=selection.Cursor;
            if (cursor=="Move")
            {
                // ArmyMoveCursor asks for the natural action. Use the unforced native request.
                if (request.ForcedPathArmyActionAtPosition!=PathArmyAction.None ||
                    selection.SelectedUnits.Length>=src.Units.Length || selection.Receiver!=null)return false;
            }
            else
            {
                if (cursor!="Transfer" && cursor!="Ransack" && cursor!="StealTerritory" && cursor!="StealTrade" &&
                    cursor!="WatchCity" && cursor!="ManipulateCity" && cursor!="ExploitDistrict" &&
                    cursor!="DisruptDistrict")return false;
                if ((cursor=="Transfer")!=(selection.Receiver!=null) ||
                    cursor!="Transfer" && selection.SelectedUnits.Length!=src.Units.Length)return false;
                string name=cursor=="Transfer" ? "TransferUnits" : cursor;
                var type=AccessTools.TypeByName("Amplitude.Mercury.Presentation.Army"+name+"Cursor");
                if (type==null || !(AccessTools.Field(type,"forcedArmyAction")?.GetValue(null) is PathArmyAction mask) ||
                    !Enum.TryParse(cursor,false,out PathArmyAction choice) || (mask & choice)!=choice)return false;
                request.ForcedPathArmyActionAtPosition=mask;
            }
            request.EntityGUID=new SimulationEntityGUID(src.Formation);
            request.SelectedUnits=selection.SelectedUnits.Select(g=>new SimulationEntityGUID(g)).ToArray();
            request.SelectedUnitsCount=request.SelectedUnits.Length;
            request.TargetTileIndex=selection.Target.Value;
            request.PenultimateTileIndex=expectedPenultimate;
            request.IsRangedAction=expectedRanged;
            return true;
        }

        private static bool CursorPathVisible(int viewer,AStarResults result,int sourceTile,int targetTile)
        {
            // A-P0-2: Never treat a 0-step Fail/empty result as visible when source != target.
            if (sourceTile != targetTile && result.StepCount == 0) return false;
            return CursorPathVisible(viewer, result);
        }

        private static bool CursorPathVisible(int viewer,AStarResults result)
        {
            if(result.StepCount<0 || result.StepCount>(result.Steps == null ? 0 : result.Steps.Length))return false;
            for(int i=0;i<result.StepCount;i++)
            {
                var step=result.Steps[i];
                if(!VisibleRouteTile(viewer,step.TileIndex) ||
                    (step.TileFlags&DestinationFlags.UnderFogOfWar)!=0)return false;
            }
            return true;
        }

        // Copy no simulation target identity, trade partner, occupancy mask or diplomatic
        // party list out of the request. Only a selected own receiver can be compared by ID.
        private static ArmyCursorAnswer ReadArmyCursor(int viewer,ArmyCursorSelection selection,
            out RequestArmyActionAt native,Action<string,int,long> review=null)
        {
            native=null;
            var src=selection?.Source;
            int expectedPenultimate = ResolveNativePenultimate(selection?.Penultimate);
            bool expectedRanged = ResolveNativeIsRanged(selection?.Ranged);
            if(src==null || viewer<0 || viewer!=src.Viewer || src.GameId!=SandboxAccess.GameId ||
                !SnapshotSyncHook.MatchesLoad(src.LoadId) || expectedPenultimate < NativeUnsetPenultimateTile || expectedRanged)return null;
            var before=SnapshotSyncHook.GetEmpireHumanView(viewer,true,true);
            if (!selection.Bound(before))
            {
                // Only the read-only caller supplies this callback. No path has been requested yet.
                if (review!=null && before?.Meta?.BridgeVersion==ArenaRelease.Current)
                {
                    var reason=TransferRosterReview.BeforePath(viewer,selection,before);
                    var scope=SnapshotSyncHook.ObservedScope;
                    if (reason!=null && !SnapshotSyncHook.Closing && scope?.Matches(src.GameId)==true &&
                        scope.LoadId==src.LoadId)
                        review(reason,before.Meta.SandboxFrame,before.Meta.SeatObservationSequence.Value);
                }
                return null;
            }
            RequestArmyActionAt q=null;
            if (!PreviewLockRetry.TryMainThreadLocked(() =>
            {
                if (!CursorRequestBound(selection)) return false;
                q = new RequestArmyActionAt();
                return true;
            }, out _, out _, src.LoadId) || q == null) return null;
            if (!PreviewLockRetry.TryReadPlayerRequestWithRetry(q,src.Turn,src.LoadId,()=>ConfigureArmyCursor(selection,q),out string status))
                return null;
            if (!PreviewLockRetry.TryMainThreadLocked(()=>CursorRequestBound(selection) &&
                    CursorPathVisible(viewer,q.PathToTarget,src.Tile,selection.Target.Value),
                    out _, out _, src.LoadId) || q.SelectedUnitsCount!=selection.SelectedUnits.Length ||
                q.SelectedUnits==null || q.EntityGUID!=src.Formation || q.TargetTileIndex!=selection.Target ||
                q.PenultimateTileIndex!=expectedPenultimate || q.IsRangedAction!=expectedRanged ||
                !q.SelectedUnits.Take(q.SelectedUnitsCount).Select(id=>(ulong)id).SequenceEqual(selection.SelectedUnits))
                return null;
            // A-P0-2: Fail closed on non-Success cursor paths and cross-check multi-step paths
            // against a LiveVisible-scoped pathfind to block fogged-battle/closed-border detour oracles.
            if (q.PathToTarget.ResultStatus != PathResultStatus.Success)
                return null;
            if (q.PathToTarget.StepCount > 1 && !MatchesLiveVisibleCursorPath(viewer, selection, q))
                return null;
            var now=SnapshotSyncHook.GetEmpireHumanView(viewer,true,true);
            if (!selection.Bound(now) || now.Meta.SandboxFrame<before.Meta.SandboxFrame)return null;
            string action=NativeFlags.Describe(q.PathArmyActionAtPosition);
            // An unforced move may resolve to another target-specific action.
            if (action!=selection.Cursor && action!="None" && action!="ActionFailed")return null;
            if (action=="Transfer" && (selection.Receiver==null || (ulong)q.TargetGUID!=selection.Receiver.Formation))return null;
            var path=q.PathToTarget;
            var answer=new ArmyCursorAnswer {
                Selection=selection,Frame=now.Meta.SandboxFrame,RequestStatus=status,
                ForcedAction=NativeFlags.Describe(q.ForcedPathArmyActionAtPosition),ActionAtPosition=action,
                PathResult=path.ResultStatus.ToString(),
                PathFailures=new List<EngineFlags>{NativeFlags.Read(q.PathActionFailureFlags)},
                Conditions=new List<EngineFlags>{NativeFlags.Read(q.PathActionConditionFlags)},
                ArmyFailures=PlayerFlags(q.ArmyActionFailureFlags),Steps=new List<ArmyCursorStep>()
            };
            for(int i=0;i<path.StepCount;i++)
            {
                var step=path.Steps[i];
                var cost=NativeValue.Exact(step.TransitionCost);
                answer.Steps.Add(new ArmyCursorStep {
                    Tile=step.TileIndex,TurnIndex=step.Turn,Transition=NativeFlags.Describe(step.Transition),
                    TransitionCost=cost,TransitionCostRaw=cost.HasValue ? (int?)step.TransitionCost.Raw : null
                });
            }
            if (!answer.InScope(selection,before) || !answer.InScope(selection,now))return null;
            native=q;
            return answer;
        }

        internal static ArmyCursorAnswer PreviewArmyCursor(int viewer,ArmyCursorSelection q,Action<string,int,long> review=null) =>
            ReadArmyCursor(viewer,q,out _,review);

        private static GameActionResultDto SubmitArmyCursor(int viewer,int turn,string id,string action,
            Dictionary<string,string> p)
        {
            var command=activeCommand;
            var input=ArmyCursorWire.Read(p,viewer,SandboxAccess.GameId,command.Load,turn,out string accepted);
            var observation=ReadArmyCursor(viewer,input,out var native);
            if(observation==null || native==null)return NoPost(id,action,"CursorUnavailable");
            command.PathResult=observation.PathResult;
            if(observation.ActionAtPosition!=input.Cursor)return NoPost(id,action,"CursorActionChanged");
            if(native.PathActionFailureFlags!=PathArmyActionFailureFlags.None ||
                native.ArmyActionFailureFlags!=ArmyActionFailureFlags.None || native.PathToTarget.ResultStatus!=PathResultStatus.Success)
                return NoPost(id,action,"CursorNotConfirmed");
            var condition=native.PathActionConditionFlags;
            if(NativeFlags.Describe(condition)!=accepted)return NoPost(id,action,"CursorConditionsChanged");
            if((condition & PathArmyActionConditionFlags.NeedToDeclareWar)!=0)
                return NoPost(id,action,"SeparateDiplomaticOrderRequired");
            var path=native.PathToTarget;
            if(path.StepCount<1 || (input.Cursor=="Move" || input.Cursor=="Transfer") && path.StepCount<=1)
                return NoPost(id,action,"DirectOrderRequired");
            var source=native.EntityGUID;
            var ids=native.SelectedUnits.Take(native.SelectedUnitsCount).ToArray();
            // These are the distinct multi-step constructors in BaseArmyCursor.
            // An invalid or shorter route cannot fall back to a different order.
            Order order;
            switch(input.Cursor)
            {
                case "Move": order=new OrderSplitAndGoTo(source,ref path,ids);break;
                case "Transfer": order=new OrderGoToAndMerge(source,ref path,native.TargetGUID,ids);break;
                case "Ransack": order=new OrderGoToAndRansack(source,ref path);break;
                case "StealTerritory": order=new OrderGoToAndStealTerritory(source,ref path);break;
                case "StealTrade": order=new OrderGoToAndStealTrade(source,ref path);break;
                case "WatchCity": order=new OrderGoToAndWatchCity(source,ref path);break;
                case "ManipulateCity": order=new OrderGoToAndManipulateCity(source,ref path);break;
                case "DisruptDistrict": order=new OrderGoToAndDisruptDistrict(source,ref path);break;
                case "ExploitDistrict": order=new OrderGoToAndExploitDistrict(source,ref path);break;
                default:return NoPost(id,action,"CursorActionUnavailable");
            }
            return PostAndWaitOrder(viewer,id,action,order,stillCurrent:()=>
                CityRead.Locked(()=>CursorRequestBound(input) && CursorPathVisible(viewer,path,input.Source.Tile,input.Target.Value)));
        }
    }
}
