using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunFundingShiftTests(Action<string,Action> run)
    {
        const string parent="Extension_HolySite_Polytheism",member="EmpireWideConstructionParticipation_Extension_HolySite_Polytheism";
        EmpireCompleteHumanView Site(int state)
        {
            var v=FieldView(2);var m=v.Meta;m.WorldWidth=76;m.WorldHeight=43;m.Turn=12;
            m.BridgeVersion=ArenaRelease.Current;m.SandboxFrame=283+3*state;m.SeatObservationSequence=91+state;m.IsAlive=true;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(280+3*state);v.UnavailableSections.Clear();
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[new(){TileIndex=1947,Column=47,Row=25,TerritoryIndex=42,VisibilityState="LiveVisible"}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=42,OwnerEmpireIndex=2,SettlementGuid=736}];
            var town=new SettlementCompleteState{SettlementGuid=736,Status="City",TileIndex=1946,Column=46,Row=25,MainTerritoryIndex=42,ObservedConstructionQueueLength=1,
                ConstructionQueue=[new(){QueueIndex=0,ConstructionId=35,DefinitionName="Infrastructure_Fountain",TargetColumn=-1,TargetRow=-1,TargetTileIndex=-1}],
                AvailableConstructions=[new(){DefinitionName=member,IsAvailable=true,IsSharedParticipation=true}]};
            v.Settlements=[town];v.WondersAndProjects.EmpireWideConstructions.Clear();
            if(state>0){
                v.WondersAndProjects.EmpireWideConstructions.Add(new(){IsAllocated=true,EmpireIndex=2,DefinitionName=parent,
                    ParticipationDefinitionName=member,ProjectReference=new string('A',64),VisibleSiteOnly=false,IsHolySite=true,TileIndex=1947,CostExact=200,InvestedExact=0,
                    Status="InConstruction",ParticipantsObserved=true,IsFrozen=false,ProductionGainPerTurnExact=0});
            }
            if(state>=2){
                var p=v.WondersAndProjects.EmpireWideConstructions.Single();
                p.ParticipatingSettlementGuids=[736];p.ProductionGainPerTurnExact=77.04m;
                p.NumberOfRemainingProductionTurns=3;p.RemainingTurns=3;
                town.ObservedConstructionQueueLength=2;town.ConstructionQueue[0].QueueIndex=1;
                town.ConstructionQueue.Insert(0,new(){QueueIndex=0,ConstructionId=98,DefinitionName=member,TargetColumn=-1,TargetRow=-1,TargetTileIndex=-1,ProductionCostExact=200,InvestedProductionExact=0,Category="EmpireWideConstructionParticipation"});
            }
            if(state>2){
                var p=v.WondersAndProjects.EmpireWideConstructions.Single();
                p.ProductionGainPerTurnExact=0;p.NumberOfRemainingProductionTurns=null;p.RemainingTurns=null;
                town.ConstructionQueue.Reverse();
                town.ConstructionQueue[0].QueueIndex=0;town.ConstructionQueue[1].QueueIndex=1;
            }
            return v;
        }
        var a=Site(2);var b=Site(3);
        GameActionCommandDto Order(EmpireCompleteHumanView v,int from,int to)=>new(){ActionId="move",ActionType="reorder_construction",
            Parameters=new(){{"settlementGuid","736"},{"fromIndex",from.ToString()},{"toIndex",to.ToString()},
                {"expectedQueue",HumankindArena.PlayerScope.QueueIdentity.For(v,736)}}};
        string? Read(int from=0)=>EditableQueueToolHandler.ProjectFundingAfterMove(a,b,Order(a,from,1-from),736);
        run("SR37 project funding follows both explicit and displaced participation rows",()=>{
            foreach(int from in new[]{0,1}){
                var row=Read(from);
                Assert(row!=null && row.Contains("row 98 [0] -> [1]") && row.Contains("rate 77.04/t -> 0/t") &&
                    row.Contains("timer 3t -> unavailable") && row.Contains("still enrolled, behind the head"),"paused "+from);
            }
            a=Site(3);b=Site(2);b.Meta.SandboxFrame+=6;b.Meta.SeatObservationSequence+=2;b.Meta.CapturedAtUtc=b.Meta.CapturedAtUtc.AddSeconds(6);
            Assert(Read(1) is {} back && back.Contains("rate 0/t -> 77.04/t") && back.Contains("still enrolled, at the head"),"resumed");
        });
        run("SR37 project funding withholds an estimate for stale split or unverified project data",()=>{
            a=Site(2);b=Site(3);
            b.WondersAndProjects.EmpireWideConstructions[0].ProductionGainPerTurnExact=77.04m;
            Assert(Read()==null,"stale gain");
            b=Site(3);b.WondersAndProjects.EmpireWideConstructions[0].ProjectReference=new string('C',64);
            Assert(Read()==null,"another project");
            b=Site(3);b.WondersAndProjects.EmpireWideConstructions[0].ParticipatingSettlementGuids.Add(801);
            Assert(Read()==null,"new member");
            b=Site(3);b.Settlements[0].ConstructionQueue[1].ProductionCostExact=80;
            Assert(Read()==null,"different total");
            b=Site(3);a.WondersAndProjects.EmpireWideConstructions[0].RemainingTurns=null;
            Assert(Read()?.Contains("timer unavailable -> unavailable")==true,"partial clock");
        });
    }
}