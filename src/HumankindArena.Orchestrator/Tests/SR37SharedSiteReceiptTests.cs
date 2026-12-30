using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunSharedSiteReceiptTests(Action<string,Action> run)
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
            var town=new SettlementCompleteState{SettlementGuid=736,Status="City",MainTerritoryIndex=42,ObservedConstructionQueueLength=1,
                ConstructionQueue=[new(){QueueIndex=0,ConstructionId=35,DefinitionName="Infrastructure_Fountain"}],
                AvailableConstructions=[new(){DefinitionName=member,IsAvailable=true,IsSharedParticipation=true}]};
            v.Settlements=[town];v.WondersAndProjects.EmpireWideConstructions.Clear();
            if(state>0){
                v.WondersAndProjects.EmpireWideConstructions.Add(new(){IsAllocated=true,EmpireIndex=2,DefinitionName=parent,
                    ParticipationDefinitionName=member,ProjectReference=new string('A',64),VisibleSiteOnly=false,IsHolySite=true,TileIndex=1947,CostExact=200,InvestedExact=0,
                    Status="InConstruction",ParticipantsObserved=true,IsFrozen=false,ProductionGainPerTurnExact=0});
            }
            if(state==2){
                var p=v.WondersAndProjects.EmpireWideConstructions.Single();
                p.ParticipatingSettlementGuids=[736];p.ProductionGainPerTurnExact=77.04m;
                p.NumberOfRemainingProductionTurns=3;p.RemainingTurns=3;
                town.ObservedConstructionQueueLength=2;town.ConstructionQueue[0].QueueIndex=1;
                town.ConstructionQueue.Insert(0,new(){QueueIndex=0,ConstructionId=98,DefinitionName=member,Category="EmpireWideConstructionParticipation"});
            }
            return v;
        }
        var begin=new GameActionCommandDto{ActionId="open",ActionType="start_empire_wide_construction",
            Parameters=new(){{"settlementGuid","736"},{"constructibleName",parent},{"tileIndex","1947"}}};
        var join=new GameActionCommandDto{ActionId="join",ActionType="participate_shared_project",
            Parameters=new(){{"settlementGuid","736"},{"constructibleName",member}}};
        run("SR37 shared site start reports empty participation even with the same city queue",()=>{
            var b=Site(1);string? Read()=>EditableQueueToolHandler.SharedSiteReceipt(Site(0),b,begin,736);
            var row=Read();
            Assert(row!=null && row.Contains("at (47,25)") && row.Contains("participants 0 | rate 0/t | timer unavailable") &&
                row.Contains("Queue unchanged") && row.Contains("op=\"shared\"") && row.Contains(member),"placed");
            b.Settlements[0].AvailableConstructions[0].IsAvailable=false;
            Assert(Read() is {} blocked && !blocked.Contains("op=\"shared\""),"locked choice");
            b.WondersAndProjects.EmpireWideConstructions[0].ProductionGainPerTurnExact=null;
            Assert(Read()?.Contains("amounts unavailable")==true,"missing rate");
            b=Site(1);b.WondersAndProjects.EmpireWideConstructions[0].ParticipatingSettlementGuids.Add(736);
            Assert(Read()==null,"phantom participation");
        });
        run("SR37 shared site join reports the exact new row and independently published timer",()=>{
            var b=Site(2);string? Read()=>EditableQueueToolHandler.SharedSiteReceipt(Site(1),b,join,736);
            var row=Read();
            Assert(row!=null && row.Contains("city row 98 at [0]") && row.Contains("rate 77.04/t | timer 3t") &&
                !row.Contains("op=\"shared\""),"joined");
            b.WondersAndProjects.EmpireWideConstructions[0].RemainingTurns=2;
            Assert(Read()?.Contains("timer unavailable")==true,"stale timer");
            b=Site(2);b.WondersAndProjects.EmpireWideConstructions[0].ProjectReference=new string('F',64);Assert(Read()==null,"different site instance");
            b=Site(2);b.Meta.SeatObservationSequence=92;Assert(Read()==null,"sequence");
            b=Site(2);b.WondersAndProjects.EmpireWideConstructions[0].VisibleSiteOnly=true;Assert(Read()==null,"not owned");
            b=Site(2);b.WondersAndProjects.EmpireWideConstructions[0].ParticipantsObserved=false;Assert(Read()==null,"missing roster");
        });
    }
}