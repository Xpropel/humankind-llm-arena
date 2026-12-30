using HumankindArena.Orchestrator.Tools;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunWithdrawalTests(Action<string,Action> run)
    {
        MajorDiplomaticRelationDto Side(bool next)=>new(){OtherEmpireIndex=3,IsAtWar=false,
            AvailableActions=[new(){Action="WithdrawDemands",IsAvailable=!next,FailureFlags="None"}],
            Conflict=new(){ViewerEmpireIndex=2,PartnerEmpireIndex=3,DemandSourcesRead=true,HasStalled=false,
                MustAnswerEnforcedDemand=false,CrisisStatus=next?"None":"OnGoing"}};
        DemandDto Row(int id,bool inbound=false)=>new(){Index=id,TurnCreated=9,Status="Valid",GrievanceType="Trespassing",
            InitiatorEmpireIndex=inbound?3:2,TargetEmpireIndex=inbound?2:3,TargetGainType="Money",TargetTerritoryIndex=-1,
            GrievanceCount=1,MoneyValueExact=100,MoneyValue=100};
        run("SR37 withdrawal tracks both initiators and both active and invalid terms",()=>{
            var x=Side(false);var y=Side(true);var a=Row(0);var b=Row(1);b.Status="Invalid";
            bool Good(List<DemandDto> was,List<DemandDto> now)=>SimulationOrderToolHandler.WithdrawalClosed(2,3,x,y,was,now);
            Assert(Good([a],[]) && Good([b],[]) && Good([a,b],[]) && !Good([a,b],[b]) &&
                SimulationOrderToolHandler.OutboundMoneyFact(b,true)=="","dismissal");
            x.Conflict!.CrisisStatus="DemandRefused";
            Assert(Good([a,b],[]) && !Good([a],[Row(0,true)]),"incoming vs reset");
            y.Conflict!.CrisisStatus="OnGoing";
            Assert(!Good([a],[]) && Good([a,b],[Row(0,true)]) && !Good([a],[Row(1,true),Row(1,true)]),"shared crisis");
        });
        run("SR37 withdrawal refuses residual, contradictory or unbound terms",()=>{
            for(int k=0;k<21;k++){
                var x=Side(false);var y=Side(true);
                List<DemandDto> was=[Row(0)],now=[];
                switch(k){
                    case 0:was.Clear();break;
                    case 1:was.Add(Row(0));break;
                    case 2:was[0].IncomingReference="x";break;
                    case 3:was[0].InitiatorEmpireIndex=1;break;
                    case 4:was[0].Status="other";break;
                    case 5:y.Conflict!.HasStalled=true;break;
                    case 6:y.Conflict!.MustAnswerEnforcedDemand=true;break;
                    case 7:y.Conflict!.LastRefuserEmpireIndex=2;break;
                    case 8:x.Conflict!.CrisisStatus="None";break;
                    case 9:y.Conflict!.CrisisStatus="OnGoing";break;
                    case 10:now.Add(Row(10));break;
                    case 11:x.IsAtWar=true;break;
                    case 12:y.IsAtWar=true;break;
                    case 13:x.AvailableActions[0].FailureFlags="OtherHasDemand";break;
                    case 14:x.AvailableActions[0].IsAvailable=false;break;
                    case 15:x.AvailableActions.Add(x.AvailableActions[0]);break;
                    case 16:x.AvailableActions.Clear();break;
                    case 17:y.OtherEmpireIndex=1;break;
                    case 18:y.Conflict!.DemandSourcesRead=false;break;
                    case 19:x.Conflict!.DemandSourcesRead=false;break;
                    case 20:now.Add(Row(0,true));break;
                }
                Assert(!SimulationOrderToolHandler.WithdrawalClosed(2,3,x,y,was,now),"variant "+k);
            }
        });
    }
}