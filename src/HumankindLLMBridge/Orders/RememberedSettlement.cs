using System;
using System.Collections.Generic;
using System.Linq;
using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        // The settlement cursor uses the complete selected formation with its native
        // unforced approach and non-ranged state. Borrow neither a live UI cursor nor
        // the local empire. Reset a private, unstarted operation to obtain the inputs.
        private static RequestArmyActionAt NewSettlementCursor()
        {
            var type=AccessTools.TypeByName("Amplitude.Mercury.Presentation.ArmyActionAtAsyncOperation");
            if (type==null)return null;
            var ctr=AccessTools.GetDeclaredConstructors(type).SingleOrDefault(c=>!c.IsStatic && c.GetParameters().Length==1 &&
                typeof(Delegate).IsAssignableFrom(c.GetParameters()[0].ParameterType));
            var field=AccessTools.Field(type,"ArmyActionAtRequest");
            var reset=AccessTools.Method(type,"Reset",Type.EmptyTypes);
            if (ctr==null || field?.FieldType!=typeof(RequestArmyActionAt) || reset==null ||
                reset.DeclaringType!=type || reset.IsStatic || reset.ReturnType!=typeof(void))return null;
            var operation=ctr.Invoke(new object[]{null});
            reset.Invoke(operation,null);
            var q=field.GetValue(operation) as RequestArmyActionAt;
            return q!=null && q.PenultimateTileIndex<0 && !q.IsRangedAction &&
                q.ForcedPathArmyActionAtPosition==PathArmyAction.None ? q : null;
        }

        // Only an actual order submission may evaluate a remembered destination.
        // The result never becomes a route, an occupancy query, a price or a
        // validator readout. Every unconfirmed result follows the same path.
        private static GameActionResultDto PostRememberedSettlement(int seat,int turn,string id,string action,
            Dictionary<string,string> args,ulong selected,int tile,bool city)
        {
            GameActionResultDto Unknown()=>NoPost(id,action,"SettlementCursorUnconfirmed");
            var command=activeCommand;
            var input=SettlementCursorBinding.Read(args,seat,SandboxAccess.GameId,command.Load,turn);
            if (input==null || input.Formation!=selected || input.Tile==tile)return Unknown();
            var horizon=StrictInput.Positive(args,"maxTurns");
            var choice=city?PathArmyAction.SettleCity:PathArmyAction.SettleCamp;
            RequestArmyActionAt query=null;
            SimulationEntityGUID[] roster=null;
            int submittedFrame;
            bool Current()
            {
                var game=AISnapshots.Game;
                if (game==null || !command.Current() || SandboxAccess.GameId!=input.GameId ||
                    game.SandboxFrame<input.FromFrame || game.VisibilityMap==null || tile<0 ||
                    tile>=game.VisibilityMap.Length || !IsRouteTileExploredForViewer(game,tile,seat) ||
                    game.IsPositionVisibleFor(tile,seat) || !VisibleRouteTile(seat,input.Tile))return false;
                var army=FindOwnArmy(seat,selected);
                if (army?.Units==null || army.TileIndex!=input.Tile || army.EmpireIndex!=seat ||
                    army.PathfindContext.EmpireIndex!=seat || !NormalRouteContext(army.PathfindContext.PathfindingFlags) ||
                    army.Units.Length!=input.Units.Length ||
                    !CompleteHumanStateExtractor.TryOwnCollection(seat,selected,input.Tile,false,out var live) ||
                    live.Count!=input.Units.Length || !input.Units.All(live.ContainsKey))return false;
                var ids=army.Units.Select(u=>new SimulationEntityGUID(u.SimulationEntityGUID)).ToArray();
                if (!ids.Select(x=>(ulong)x).OrderBy(x=>x).SequenceEqual(input.Units))return false;
                if (roster==null)roster=ids;
                return roster.SequenceEqual(ids);
            }

            bool Bind()=>CityRead.Locked(()=>
            {
                if(!Current() || query==null)return false;
                query.EntityGUID=new SimulationEntityGUID(selected);
                query.SelectedUnits=roster.ToArray();
                query.SelectedUnitsCount=roster.Length;
                query.ForcedPathArmyActionAtPosition=choice;
                query.TargetTileIndex=tile;
                return true;
            });
            bool Ready()
            {
                if (!Current() || query==null || (ulong)query.EntityGUID!=selected || query.TargetTileIndex!=tile ||
                    query.PenultimateTileIndex>=0 || query.IsRangedAction || query.SelectedUnitsCount!=roster.Length ||
                    query.SelectedUnits==null || !query.SelectedUnits.SequenceEqual(roster) ||
                    query.ForcedPathArmyActionAtPosition!=choice || query.PathArmyActionAtPosition!=choice ||
                    query.PathActionFailureFlags!=PathArmyActionFailureFlags.None ||
                    query.ArmyActionFailureFlags!=ArmyActionFailureFlags.None ||
                    query.PathActionConditionFlags!=PathArmyActionConditionFlags.None)return false;
                var path=query.PathToTarget;
                if (path.ResultStatus!=PathResultStatus.Success || path.Steps==null ||
                    path.StepCount<=0 || path.StepCount>path.Steps.Length)return false;
                var last=path.Steps[path.StepCount-1];
                return last.TileIndex==tile && last.Turn>=0 && last.Turn<=horizon;
            }
            try
            {
                if (!PreviewLockRetry.TryMainThreadLocked(()=>
                    {
                        if(!Current())return false;
                        query=NewSettlementCursor();
                        return query!=null;
                    },out _,out _,input.LoadId) || query==null)return Unknown();
                if (!PreviewLockRetry.TryReadPlayerRequestWithRetry(query,turn,input.LoadId,Bind,out string status) ||
                    status!="Completed")return Unknown();
                int? frame=null;
                if (!PreviewLockRetry.TryMainThreadLocked(()=>
                    {
                        if (!Ready())return false;
                        frame=AISnapshots.Game.SandboxFrame;
                        return true;
                    },out _,out _,input.LoadId))return Unknown();
                if(!frame.HasValue)return Unknown();
                submittedFrame=frame.Value;
            }
            catch(Exception){return Unknown();}
            var route=query.PathToTarget;
            // Never switch to a stationary settlement, an ordinary move or a
            // diplomatic decision when the combined player cursor is unavailable.
            return PostAndWaitOrder(seat,id,action,
                new OrderGoToAndSettle(query.EntityGUID,ref route,city),
                stillCurrent:()=>CityRead.Locked(()=>Ready() && AISnapshots.Game.SandboxFrame==submittedFrame));
        }
    }
}
