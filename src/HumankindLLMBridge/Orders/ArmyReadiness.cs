using System;
using System.Collections.Generic;
using System.Linq;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private static class ArmyReadinessChecks
        {
            private static readonly Type Scenario = AccessTools.TypeByName("Amplitude.Mercury.UI.Helpers.ScenarioUtils");
            private static readonly System.Reflection.MethodInfo EnabledMethod = Scenario == null ? null :
                AccessTools.Method(Scenario, "IsArmyActionEnabled", new[] { typeof(ArmyActionType) });
            private static readonly Type EmpireType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
            private static readonly System.Reflection.FieldInfo FiDeptLabour = EmpireType == null ? null :
                AccessTools.Field(EmpireType, "DepartmentOfLabour");
            private static readonly Type DeptLabourType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfLabour");
            private static readonly System.Reflection.MethodInfo MiValidateAwakeState = DeptLabourType == null ? null :
                AccessTools.Method(DeptLabourType, "ValidateOrderChangeEntityAwakeState", new[] { typeof(OrderChangeEntityAwakeState) });

            internal static bool IsLocked(object live)
            {
                if (live == null) return true;
                var type = live.GetType();
                bool Flag(string name)
                {
                    object val = AccessTools.Property(type, name)?.GetValue(live, null)
                        ?? AccessTools.Field(type, name)?.GetValue(live);
                    return val is bool b && b;
                }
                return Flag("IsLocked") || Flag("IsLockedByBattle");
            }

            internal static bool ActionEnabled(ArmyActionType action)
            {
                if (ScenarioL1Access.TryIsArmyActionEnabled(action, out bool l1Enabled))
                    return l1Enabled;
                if (EnabledMethod == null) return false;
                try { return EnabledMethod.Invoke(null, new object[] { action }) is bool ok && ok; }
                catch (Exception) { CaptureDiagnostics.Unavailable(); return false; }
            }

            internal static bool CanWakeWithNativeValidator(int viewer, OrderChangeEntityAwakeState order)
            {
                if (viewer < 0 || order == null || FiDeptLabour == null || MiValidateAwakeState == null) return false;
                if (!SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                {
                    object simEmp = SandboxAccess.TryGetSimMajorEmpire(viewer);
                    object dept = simEmp != null ? FiDeptLabour.GetValue(simEmp) : null;
                    if (dept == null) return false;
                    return MiValidateAwakeState.Invoke(dept, new object[] { order }) is bool ok && ok;
                }, out bool valid))
                {
                    return false;
                }
                return valid;
            }
        }

        private static ArmyActionType? MapAwakeToggleButton(AwakeState state)
        {
            switch (state)
            {
                case AwakeState.SkipOneTurn: return ArmyActionType.SkipTurn;
                case AwakeState.Sleep: return ArmyActionType.Sleep;
                case AwakeState.SleepUntilHealed: return ArmyActionType.SleepUntilHealed;
                default: return null;
            }
        }

        private static bool SameOwnOrderArmy(int viewer,ulong actor,int tile,AwakeState state,ulong[] members)
        {
            if(!CompleteHumanStateExtractor.TryOwnCollection(viewer,actor,tile,false,out var roster) ||
                roster.Count!=members.Length || !members.All(roster.ContainsKey))return false;
            object live=SandboxAccess.TryGetSimulationEntity(actor);
            if (live==null || ArmyReadinessChecks.IsLocked(live)) return false;
            bool hasL1=MilitaryL1Pools.TryGetArmyInfoPool(out var l1Pool,out int l1Cap);
            int frame0=hasL1 ? l1Pool.Frame : -1;
            var data=hasL1 ? null : UISnapshots.GameSnapshot?.PresentationData;
            int len=hasL1 ? l1Cap : (data?.ArmyInfo.Data!=null && data.ArmyInfo.Length<=data.ArmyInfo.Data.Length ? data.ArmyInfo.Length : 0);
            for (int i=0;i<len;i++)
            {
                var row=hasL1 ? l1Pool[i] : data.ArmyInfo[i];
                if (row.PoolAllocationIndex==i && row.SimulationEntityGUID==actor && row.EmpireIndex==viewer && (row.IsLocked || row.IsLockedByBattle))
                    return false;
            }
            if (hasL1 && l1Pool.Frame!=frame0) return false;
            return AccessTools.Field(live.GetType(),"AwakeState")?.GetValue(live) is AwakeState current &&
                current==state;
        }

        private static GameActionResultDto SetArmyAwakeState(int viewer,int turn,string id,string type,
            Dictionary<string,string> p)
        {
            if(p.Count!=5)return NoPost(id,type,"InvalidAwakeSelection");
            ulong actor=RequireUlong(p,"armyGuid");
            int tile=StrictInput.NonNegative(p,"expectedOrigin");
            var before=StrictInput.Named<AwakeState>(StrictInput.Text(p,"expectedState"));
            var selected=StrictInput.Named<AwakeState>(StrictInput.Text(p,"awakeState"));
            var members=StrictInput.Identifiers(StrictInput.Text(p,"observedRoster"),"observedRoster");
            if(before==selected)return NoPost(id,type,"AwakeStateUnchanged");
            // The panel switches off the currently selected toggle to wake a formation.
            ArmyActionType? button=MapAwakeToggleButton(selected==AwakeState.Awake?before:selected);
            if(!button.HasValue)return NoPost(id,type,"UnknownArmyButton");
            if(!ArmyReadinessChecks.ActionEnabled(button.Value))return NoPost(id,type,"ArmyButtonUnavailable");
            bool Current()=>SameOwnOrderArmy(viewer,actor,tile,before,members);
            var order=new OrderChangeEntityAwakeState
            {
                EntityGuid=new SimulationEntityGUID(actor),
                AwakeState=selected
            };
            var q=new RequestArmyAction{ArmyGuid=new SimulationEntityGUID(actor)};
            if(!PlayerRequest.Read(q,turn,activeCommand.Load,Current) || q.ArmyGuid!=actor ||
                q.ArmyActions==null)return NoPost(id,type,"ArmyMenuUnavailable");
            var actual=q.ArmyActions.Where(a=>a.ArmyAction==button.Value).ToArray();
            bool buttonReady=actual.Length==1 && actual[0].IsValid && actual[0].FailureFlags==ArmyActionFailureFlags.None;
            if(!buttonReady)
            {
                // When waking (selected == Awake), the prior sleep/skip toggle may currently be invalid
                // (e.g. SleepUntilHealed once healed or outside healing area); allow waking whenever
                // native DepartmentOfLabour.ValidateOrderChangeEntityAwakeState accepts the order.
                if (selected==AwakeState.Awake)
                {
                    if (!ArmyReadinessChecks.CanWakeWithNativeValidator(viewer,order))
                        return NoPost(id,type,"ArmyButtonUnavailable");
                }
                else
                {
                    var rejected=NoPost(id,type,"ArmyButtonUnavailable");
                    if (actual.Length==1)
                    {
                        string flagsText=CombatPreviewDescribeArmyFlags(actual[0].FailureFlags);
                        if (!string.IsNullOrEmpty(flagsText) &&
                            !string.Equals(flagsText,"None",StringComparison.Ordinal))
                        {
                            rejected.EngineFailureFlags=new List<string>{flagsText};
                            rejected.Message="ArmyButtonUnavailable ("+flagsText+"). No order sent. Refresh the relevant player panel before deciding.";
                        }
                    }
                    return rejected;
                }
            }
            return PostAndWaitOrder(viewer,id,type,order,stillCurrent:Current);
        }

        // GoToAction belongs to the synchronized army projection, not ArmyInfo.
        // Copy only the requested own formations. Never retain an AI object after
        // the read. CityRead uses TryEnter(0) during the main-thread review.
        private static RouteDispatchSelection ReadArmyRoutes(int viewer,int turn,ulong[] requested,
            int[] origins,out bool busy)
        {
            RouteDispatchSelection result=null;
            var selected=new HashSet<ulong>(requested);
            bool valid=CityRead.Locked(()=>{
                var game=AISnapshots.Game;
                var world=AISnapshots.World;
                if(game?.MajorEmpires==null || game.Turn!=turn || world?.Tiles==null)return false;
                int frame=game.SandboxFrame;
                AIEmpire owner=null;
                foreach(var empire in game.MajorEmpires)
                {
                    if(empire==null || empire.EmpireIndex!=viewer)continue;
                    if(owner!=null)return false;
                    owner=empire;
                }
                if(owner?.Armies==null || !owner.IsAlive)return false;
                var rows=new List<(int Seat,ulong Id,int At,int Goal,ulong[] Units)>();
                foreach(var army in owner.Armies)
                {
                    if(army==null || !selected.Contains((ulong)army.SimulationEntityGUID))continue;
                    if(army.EmpireIndex!=viewer || army.Units==null || (object)army.GoToAction==null)return false;
                    var members=new ulong[army.Units.Length];
                    for(int i=0;i<members.Length;i++)
                    {
                        var unit=army.Units[i];
                        if((object)unit==null)return false;
                        members[i]=(ulong)unit.SimulationEntityGUID;
                    }
                    rows.Add((viewer,(ulong)army.SimulationEntityGUID,army.TileIndex,
                        army.GoToAction.DestinationTileIndex,members));
                }
                result=RouteDispatchSelection.Capture(viewer,turn,(ulong)owner.SimulationEntityGUID,
                    frame,world.Tiles.Length,requested,origins,rows);
                return result!=null && ReferenceEquals(game,AISnapshots.Game) && game.SandboxFrame==frame &&
                    game.Turn==turn && ReferenceEquals(world,AISnapshots.World);
            },out busy);
            return valid ? result : null;
        }

        private static Func<bool> ReviewArmyRoutes(int viewer,int turn,ulong[] ids,int[] origins,out bool busy)
        {
            var initial=ReadArmyRoutes(viewer,turn,ids,origins,out busy);
            if(initial==null)return null;
            // A busy frame rechecks the original selection; it must not rebase it.
            return ()=>SameRoutes(viewer,turn,ids,origins,initial);
        }

        private static bool SameRoutes(int viewer,int turn,ulong[] requested,int[] origins,RouteDispatchSelection initial)
        {
            // MandatoryFurtherableArmies.RefreshData uses these two live player fields.
            // Do not resume a new army that appeared after the player's selection.
            bool hasL1=MilitaryL1Pools.TryGetArmyInfoPool(out var l1Pool,out int l1Cap);
            int frame0=hasL1 ? l1Pool.Frame : -1;
            var data=hasL1 ? null : UISnapshots.GameSnapshot?.PresentationData;
            if(!hasL1 && (data?.ArmyInfo.Data==null || data.CurrentTurn!=turn ||
                data.ArmyInfo.Length<0 || data.ArmyInfo.Length>data.ArmyInfo.Data.Length))return false;
            var buffer=hasL1 ? null : data.ArmyInfo.Data;
            int len=hasL1 ? l1Cap : data.ArmyInfo.Length;
            var seen=new HashSet<ulong>();
            for(int i=0;i<len;i++)
            {
                var row=hasL1 ? l1Pool[i] : data.ArmyInfo[i];
                if(row.PoolAllocationIndex!=i || row.EmpireIndex!=viewer)continue;
                ulong next=row.SimulationEntityGUID;
                if(!initial.Observe(seen,next,row.TileIndex,row.NumberOfUnits,
                    row.HasGoToAction,row.CanFurtherGoToAction))return false;
                if(seen.Contains(next) &&
                    (!CompleteHumanStateExtractor.TryOwnCollection(viewer,next,row.TileIndex,false,out var live) ||
                     !initial.HasRoster(next,row.TileIndex,live.Keys)))return false;
            }
            if(!initial.Complete(seen))return false;
            var current=ReadArmyRoutes(viewer,turn,requested,origins,out bool busy);
            if(current==null)return CheckUnavailable(busy);
            if(hasL1)
            {
                if(l1Pool.Frame!=frame0 || !MilitaryL1Pools.TryGetArmyInfoPool(out var end,out int count) ||
                    !ReferenceEquals(l1Pool,end) || count!=len || end.Frame!=frame0)return false;
            }
            else if(!ReferenceEquals(data,UISnapshots.GameSnapshot?.PresentationData) || data.CurrentTurn!=turn ||
                !ReferenceEquals(buffer,data.ArmyInfo.Data) || data.ArmyInfo.Length!=len)return false;
            // The engine checks ActionController.NeedFurtheringForEmpire during validation.
            return initial.Matches(current);
        }

        private static GameActionResultDto ContinueArmyRoutes(int viewer,int turn,string id,string type,
            Dictionary<string,string> p)
        {
            if(p.Count!=2)return NoPost(id,type,"InvalidRouteGroup");
            var ids=StrictInput.Identifiers(StrictInput.Text(p,"armyIds"),"armyIds");
            var tiles=StrictInput.Text(p,"origins").Split(',');
            if(tiles.Length!=ids.Length)return NoPost(id,type,"InvalidRouteGroup");
            var origins=new int[tiles.Length];
            for(int i=0;i<tiles.Length;i++)
                if(!int.TryParse(tiles[i],System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture,out origins[i]) || origins[i]<0)
                    throw new PlayerInputError("Supply one current tile per selected army.");
            var check=ReviewArmyRoutes(viewer,turn,ids,origins,out bool busy);
            if(check==null)return NoPost(id,type,busy ? "SnapshotBusy" : "SelectionUnconfirmed");
            return PostAndWaitOrder(viewer,id,type,new OrderFurtherActions(),stillCurrent:check);
        }
    }
}
