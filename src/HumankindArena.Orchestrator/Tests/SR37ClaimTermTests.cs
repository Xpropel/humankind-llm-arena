using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunClaimTermTests(Action<string,Action> run)
    {
        run("SR37 claim terms separate an outgoing request from payment",()=>{
            DemandDto Row()=>new(){Index=0,InitiatorEmpireIndex=2,TargetEmpireIndex=3,TurnCreated=9,Status="Valid",
                TargetGainType="Money",GrievanceType="Trespassing",TargetTerritoryIndex=-1,GrievanceCount=2,
                MoneyValueExact=100,MoneyValue=100};
            string Read(DemandDto? row)=>SimulationOrderToolHandler.OutboundMoneyFact(row,false);
            Assert(Read(Row())==" Demand#0 Money requested=200 (2 x 100). A request does not confirm payment." &&
                Read(null)=="","amount and type");
            for(int n=0;n<15;n++){
                var d=Row();
                switch(n){
                    case 0:d.TargetTerritoryIndex=4;break;
                    case 1:d.GrievanceCount=0;break;
                    case 2:d.MoneyValue=101;break;
                    case 3:d.Index=-1;break;
                    case 4:d.TargetGainType="Territory";break;
                    case 5:d.MoneyValueExact=100.1m;break;
                    case 6:d.MoneyValueExact=null;break;
                    case 7:d.MoneyValue=null;break;
                    case 8:d.MoneyValue=float.NaN;break;
                    case 9:d.Status="Invalid";break;
                    case 10:d.MoneyValue=-3;d.MoneyValueExact=-3;break;
                    case 11:d.TargetGainParamName="A";break;
                    case 12:d.IncomingReference="x";break;
                    case 13:d.ConversionGainExact=9;break;
                    case 14:d.ConversionGain=9;break;
                }
                Assert(Read(d)=="","unconfirmed quote "+n);
            }
        });
        run("SR37 claim terms bind an available current grievance to the selected partner",()=>{
            GrievanceDto Grievance(int id)=>new(){AggrievedEmpireIndex=2,OffenderEmpireIndex=3,TurnCreated=5,Index=0,
                MaxDuration=10,GrievanceType="Trespassing",LinkedDemandIndex=id,Renounced=false,OverridedByDemand=false};
            for(int i=-1;i<17;i++){
                var a=Grievance(-1);var b=Grievance(0);
                var peer=new MajorDiplomaticRelationDto{OtherEmpireIndex=3,GrievanceOpportunities=[new(){
                    Action="CreateDemand",GrievanceIndex=0,IsAvailable=true,TurnObserved=5,GrievanceType="Trespassing",FailureFlags="None"}]};
                var x=peer.GrievanceOpportunities[0];
                switch(i){
                    case 0:a.Renounced=true;break;
                    case 1:b.Renounced=null;break;
                    case 2:b.OverridedByDemand=true;break;
                    case 3:a.OverridedByDemand=true;break;
                    case 4:a.LinkedDemandIndex=1;break;
                    case 5:b.LinkedDemandIndex=-1;break;
                    case 6:b.MaxDuration=12;break;
                    case 7:b.Index=1;break;
                    case 8:peer.OtherEmpireIndex=0;break;
                    case 9:x.IsAvailable=false;break;
                    case 10:x.GrievanceIndex=1;break;
                    case 11:x.GrievanceType="BorderFriction";break;
                    case 12:x.FailureFlags="OwnerHasDemand";break;
                    case 13:x.Action="RenounceGrievance";break;
                    case 14:x.TurnObserved=6;break;
                    case 15:peer.GrievanceOpportunities.Add(x);break;
                    case 16:peer.GrievanceOpportunities.Clear();break;
                }
                Assert(SimulationOrderToolHandler.ClaimSelected(a,b,peer)==(i<0),"selection "+i);
            }
        });
    }
}