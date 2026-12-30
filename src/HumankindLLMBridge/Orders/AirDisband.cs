using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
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
        private static GameActionResultDto DisbandAirSelection(int viewer,int turn,string id,string action,
            Dictionary<string,string> p)
        {
            StrictInput.Only(p,"squadronGuid","unitGuids");
            ulong squadron=RequireUlong(p,"squadronGuid");
            var selected=ParseGuidList(RequireString(p,"unitGuids"));
            var view=SnapshotSyncHook.GetEmpireHumanView(viewer,true,true);
            var source=FormationRoster.AirDisbandSource(view,squadron);
            const string unavailable="Refresh the air panel and choose units from one available own squadron.";
            if (source==null || source.Viewer!=viewer || source.Turn!=turn || source.LoadId!=activeCommand?.Load ||
                selected.Length==0 || selected.Distinct().Count()!=selected.Length ||
                !selected.All(g=>source.Units.Contains((ulong)g)))return Fail(id,action,unavailable);

            // ProcessRequestArmyAction reads the same formation button as the air
            // cursor. DisbandUnits has no extra per-unit or selection flags.
            bool Current()=>CompleteHumanStateExtractor.OwnDisbandObserver.CurrentAir(source);
            var query=new RequestArmyAction{SquadronGuid=new SimulationEntityGUID(squadron)};
            if (!PlayerRequest.Read(query,turn,source.LoadId,Current) || query.SquadronGuid!=squadron ||
                query.SquadronActions==null)return Fail(id,action,unavailable);
            var buttons=query.SquadronActions.Where(a=>a.SquadronAction==SquadronActionType.DisbandUnits).ToArray();
            if (buttons.Length!=1 || !buttons[0].IsValid || buttons[0].FailureFlags!=SquadronActionFailureFlags.None)
                return Fail(id,action,unavailable);
            return PostDisband(viewer,turn,id,action,source.Tile,
                new OrderDisbandUnits(new SimulationEntityGUID(squadron),selected),Current,source);
        }
    }

    internal static partial class CompleteHumanStateExtractor
    {
        internal static partial class OwnDisbandObserver
        {
            private const string Destroying="SimulationEvent_SquadronDestroying";
            private const string SizeChanged="SimulationEvent_SquadronSizeChanged";
            private static volatile bool airEnabled;
            private static FieldInfo squadrons,airState,unitParent,airEmpire;
            private static PropertyInfo battleLock;

            private static bool InstallAir(Harmony harmony)
            {
                try
                {
                    if (AirCollectionType==null || AirOwner==null || UnitSimType==null || ArmySightMembers.Slot==null)
                        return false;
                    squadrons=AccessTools.Field(EmpireSimType,"Squadrons");
                    airState=AccessTools.Field(AirCollectionType,"State");
                    battleLock=AccessTools.Property(UnitCollectionSimType,"IsLockedByBattle");
                    unitParent=AccessTools.Field(UnitSimType,"UnitCollection");
                    airEmpire=AccessTools.Field(UnitCollectionSimType,"Empire");
                    if (squadrons==null || airState==null || battleLock==null || unitParent==null || airEmpire==null)
                        return false;
                    MethodInfo Raise(string name,params Type[] args)
                    {
                        var type=AccessTools.TypeByName("Amplitude.Mercury.Simulation."+name);
                        return type?.GetMethod("Raise",BindingFlags.Static|BindingFlags.Public|
                            BindingFlags.NonPublic|BindingFlags.DeclaredOnly,null,args,null);
                    }
                    var destroying=Raise(Destroying,typeof(object),AirCollectionType);
                    var resized=Raise(SizeChanged,typeof(object),AirCollectionType,typeof(int));
                    if (destroying?.IsStatic!=true || resized?.IsStatic!=true ||
                        destroying.ReturnType!=typeof(void) || resized.ReturnType!=typeof(void))return false;
                    foreach (var method in new[]{destroying,resized})
                        harmony.Patch(method,postfix:new HarmonyMethod(typeof(OwnDisbandObserver),nameof(AirEvent)));
                    return true;
                }
                catch (Exception) { CaptureDiagnostics.Unavailable(); return false; }
            }

            private static object Entity(object reference)=>
                reference?.GetType().GetProperty("Entity")?.GetValue(reference,null);

            private static bool BelongsTo(object unit,object squadron)=>
                ReferenceEquals(Entity(unitParent.GetValue(unit)),squadron);

            private static bool AirIdentity(FormationSelection q,object owner,object squadron) =>
                AirCollectionType.IsInstanceOfType(squadron) && TryGetUnitGuid(squadron)==q.Formation &&
                ReferenceEquals(Entity(airEmpire.GetValue(squadron)),owner) &&
                AirOwner.GetValue(squadron) is int seat && seat==q.Viewer &&
                ArmySightMembers.Slot.GetValue(squadron) is int slot && slot>=0 &&
                FiUnitCollectionWorldPos.GetValue(squadron) is WorldPosition pos &&
                pos.IsWorldPositionValid() && pos.ToTileIndex()==q.Tile;

            private static bool MatchesAir(FormationSelection q,object owner,object squadron)
            {
                if (!AirIdentity(q,owner,squadron) || !(battleLock.GetValue(squadron) is bool locked) || locked ||
                    !(airState.GetValue(squadron) is SquadronState state) || state==SquadronState.OnMission)return false;
                var members=Roster(FiUnitCollectionUnits.GetValue(squadron));
                return members!=null && members.Count==q.Units.Length &&
                    q.Units.All(id=>members.TryGetValue(id,out var unit) && BelongsTo(unit,squadron));
            }

            internal static bool CurrentAir(FormationSelection q)
            {
                try
                {
                    if (!airEnabled || !q.Air || q.GameId!=SandboxAccess.GameId ||
                        !SnapshotSyncHook.MatchesLoad(q.LoadId) || AISnapshots.Game?.Turn!=q.Turn)return false;
                    var owner=SandboxAccess.TryGetSimMajorEmpire(q.Viewer);
                    var own=owner==null?null:Roster(squadrons.GetValue(owner));
                    if (own==null || !own.TryGetValue(q.Formation,out var squadron) ||
                        !MatchesAir(q,owner,squadron) ||
                        !ReferenceEquals(squadron,SandboxAccess.TryGetSimulationEntity(q.Formation)))return false;
                    var all=Roster(units.GetValue(owner));
                    return all!=null && q.Units.All(id=>all.TryGetValue(id,out var unit) &&
                        BelongsTo(unit,squadron) && ReferenceEquals(unit,SandboxAccess.TryGetSimulationEntity(id)));
                }
                catch (Exception) { CaptureDiagnostics.Unavailable(); return false; }
            }

            // Both Raise methods execute within ProcessOrderDisbandUnits. Ignore
            // other senders and subjects, including changes to a carrier's group.
            private static void AirEvent(MethodBase __originalMethod,object[] __args)
            {
                var w=active;
                if (w?.Air==null)return;
                try
                {
                    if (__args==null || __args.Length<2 || !ReferenceEquals(__args[0],w.Department) ||
                        !ReferenceEquals(__args[1],w.Collection))return;
                    if (++w.AirEvents!=1)return;
                    string name=__originalMethod.DeclaringType.Name;
                    if (name==Destroying && __args.Length==2 ||
                        name==SizeChanged && __args.Length==3 && __args[2] is int old && old==w.Source.Count)
                        w.Receipt.SquadronEvent=name;
                }
                catch (Exception) { w.AirEvents=-1; }
            }
        }
    }
}
