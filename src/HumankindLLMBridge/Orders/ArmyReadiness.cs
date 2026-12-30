using System;
using System.Collections.Generic;
using System.Linq;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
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

        private static bool SameRoutes(int viewer,ulong[] requested,int[] origins)
        {
            // MandatoryFurtherableArmies.RefreshData uses these two live player fields.
            // Do not resume a new army that appeared after the player's selection.
            bool hasL1=MilitaryL1Pools.TryGetArmyInfoPool(out var l1Pool,out int l1Cap);
            int frame0=hasL1 ? l1Pool.Frame : -1;
            var data=hasL1 ? null : UISnapshots.GameSnapshot?.PresentationData;
            if(!hasL1 && (data?.ArmyInfo.Data==null || data.ArmyInfo.Length>data.ArmyInfo.Data.Length))return false;
            int len=hasL1 ? l1Cap : data.ArmyInfo.Length;
            var seen=new HashSet<ulong>();
            for(int i=0;i<len;i++)
            {
                var row=hasL1 ? l1Pool[i] : data.ArmyInfo[i];
                if(row.PoolAllocationIndex!=i || row.EmpireIndex!=viewer || row.SimulationEntityGUID==0 ||
                    !row.HasGoToAction || !row.CanFurtherGoToAction)continue;
                ulong next=row.SimulationEntityGUID;
                int at=Array.IndexOf(requested,next);
                if(at<0 || row.TileIndex!=origins[at] || !seen.Add(next) ||
                    !CurrentMilitaryActor(viewer,next,row.TileIndex))return false;
            }
            if(hasL1 && l1Pool.Frame!=frame0)return false;
            // The engine checks ActionController.NeedFurtheringForEmpire during validation.
            return seen.Count==requested.Length;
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
            return PostAndWaitOrder(viewer,id,type,new OrderFurtherActions(),stillCurrent:()=>
                SameRoutes(viewer,ids,origins));
        }
    }
}
