using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSpawnReceiptTests(Action<string,Action> Run)
    {
        const string action="change_unit_spawn_position";
        static EmpireCompleteHumanView City(bool changed)
        {
            var view=ExplicitQueueView(changed?156:153);
            var meta=view.Meta;
            meta.GameId="spawn";meta.LoadId="release";meta.BridgeVersion=ArenaRelease.Current;
            meta.EmpireIndex=1;meta.EmpireGuid=89;meta.IsAlive=true;meta.Turn=20;
            meta.SeatObservationSequence=changed?82:81;meta.WorldWidth=76;meta.WorldHeight=43;
            meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(changed?56:53);
            var s=view.Settlements[0];
            s.SettlementGuid=801;s.Status="City";s.UnitSpawnSlots=[
                new(){UnitSpawnType="Land",TileIndex=changed?2389:2539,Column=changed?33:31,Row=changed?31:33,
                    IsSelected=true,HasSpawnPoint=true,CanSelectNow=true,IsValidForSelection=true,
                    BuildAvailabilityKnown=true,HasAvailableUnitToBuild=true}];
            s.AvailableSpawns=[
                new(){UnitSpawnType="Land",TileIndex=2539,Column=31,Row=33,FailureFlags="None",CanSelectNow=true,IsSelected=!changed},
                new(){UnitSpawnType="Land",TileIndex=2389,Column=33,Row=31,FailureFlags="None",CanSelectNow=true,IsSelected=changed}];
            return view;
        }
        static (OrderOutcomeKind Outcome,string Feedback) Read(EmpireCompleteHumanView a,EmpireCompleteHumanView b,
            int viewer=1,string type="Land",string cell="2389")
        {
            var cmd=new GameActionCommandDto{ActionId="picked",ActionType=action,
                Parameters=new(){["settlementGuid"]="801",["spawnType"]=type,["tileIndex"]=cell}};
            var ticket=new GameActionResultDto{ActionId="picked",ActionType=action,Succeeded=true,
                OrderType="OrderChangeUnitSpawnPosition",OrderResponse="Valid",PostOrderResponse="Valid"};
            return SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(viewer,cmd,ticket,a,b);
        }
        Run("Spawn receipt points at the exact persisted slot and distinguishes unavailable production",()=>
        {
            var before=City(false);var after=City(true);
            var ok=Read(before,after);
            Assert(ok.Outcome==OrderOutcomeKind.Applied && ok.Feedback.Contains("moved to (33,31)") &&
                ok.Feedback.Contains("Earlier (31,33) at F153") && ok.Feedback.Contains("tile #2389 at F156") &&
                ok.Feedback.Contains("still buildable") && !ok.Feedback.Contains("queue"),"Wrong target or extra outcome.");
            after.Settlements[0].UnitSpawnSlots[0].BuildAvailabilityKnown=false;
            Assert(!Read(before,after).Feedback.Contains("buildable"),"A missing build flag became an assertion.");
            foreach(var spawnType in new[]{"Maritime","Air","Missile"}){
                before=City(false);after=City(true);
                foreach(var v in new[]{before,after}){
                    v.Settlements[0].UnitSpawnSlots[0].UnitSpawnType=spawnType;
                    foreach(var p in v.Settlements[0].AvailableSpawns)p.UnitSpawnType=spawnType;
                }
                Assert(Read(before,after,type:spawnType).Outcome==OrderOutcomeKind.Applied,"Another slot kind.");
            }
        });
        Run("Spawn receipt rejects mixed owners, duplicate pins, invalid clocks and conflicting slots",()=>
        {
            foreach(var mutate in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.EmpireIndex=2,v=>v.Meta.EmpireGuid=77,v=>v.Meta.GameId="other",v=>v.Meta.LoadId="other",
                v=>v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch,v=>v.Meta.SeatObservationSequence=81,
                v=>v.Meta.SeatObservationSequence=null,v=>v.Meta.WorldWidth=75,v=>v.Meta.Turn=21,
                v=>v.UnavailableSections.Add("Settlements"),v=>v.Settlements.Add(v.Settlements[0]),
                v=>v.Settlements[0].SettlementGuid=43,v=>v.Settlements[0].Status="Outpost",
                v=>v.Settlements[0].UnitSpawnSlots.Clear(),
                v=>v.Settlements[0].UnitSpawnSlots.Add(v.Settlements[0].UnitSpawnSlots[0]),
                v=>v.Settlements[0].UnitSpawnSlots[0].TileIndex=2539,
                v=>v.Settlements[0].UnitSpawnSlots[0].Column=34,
                v=>v.Settlements[0].UnitSpawnSlots[0].HasSpawnPoint=false,
                v=>v.Settlements[0].UnitSpawnSlots[0].IsSelected=false,
                v=>v.Settlements[0].AvailableSpawns.Clear(),
                v=>v.Settlements[0].AvailableSpawns.RemoveAt(1),
                v=>v.Settlements[0].AvailableSpawns[0].IsSelected=true,
                v=>v.Settlements[0].AvailableSpawns[1].IsSelected=false,
                v=>v.Settlements[0].AvailableSpawns[1].Column=31,
                v=>v.Settlements[0].AvailableSpawns[1].UnitSpawnType="Air",
                v=>v.Settlements[0].AvailableSpawns.Add(v.Settlements[0].AvailableSpawns[1])})
            {
                var after=City(true);mutate(after);
                Assert(Read(City(false),after).Outcome!=OrderOutcomeKind.Applied,"Changed endpoint was accepted.");
            }
            var a=City(false);var b=City(true);
            Assert(Read(a,b,viewer:0).Outcome!=OrderOutcomeKind.Applied &&
                Read(a,b,cell:"2539").Outcome!=OrderOutcomeKind.Applied && Read(a,b,type:"Other").Outcome!=OrderOutcomeKind.Applied,
                "Unbound command.");
            a.Settlements[0].AvailableSpawns[1].CanSelectNow=false;
            Assert(Read(a,b).Outcome!=OrderOutcomeKind.Applied,"Blocked pin.");
            a=City(false);a.Settlements[0].AvailableSpawns[1].IsSelected=true;
            Assert(Read(a,b).Outcome!=OrderOutcomeKind.Applied,"Duplicated initial selection.");
        });
    }
}
