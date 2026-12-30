using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCivicIdentityTests(Action<string,Action> run)
    {
        RunFixedCivicTests(run);
        CivicStateDto Civic(bool active)=>new(){DefinitionName="Civic",Status=active?"Enacted":"Available",
            ActiveChoiceName=active?"Right":"",Choices=[new(){Name="Left",ChoiceIndex=0},new(){Name="Right",ChoiceIndex=7}]};
        Dictionary<string,string> Pick()=>new(){{"civicName","Civic"},{"choiceIndex","7"}};
        bool OK(CivicStateDto a,CivicStateDto b,Dictionary<string,string> p)=>SimulationOrderToolHandler.ValidCivicSelection(a,b,p);
        run("SR37 civic choice binds the live option ID independently of ordering and a disappearing menu",()=>{
            var x=Civic(false);var y=Civic(true);
            y.Choices.Reverse();
            Assert(OK(x,y,Pick()),"noncontiguous option id");
            y.Choices.Clear();Assert(OK(x,y,Pick()),"enactment may close menu");
            y.Choices=null!;Assert(OK(x,y,Pick()),"absent menu after enactment");
            x.Choices.Clear();Assert(!OK(x,Civic(true),Pick()),"post menu cannot assert prior options");
        });
        run("SR37 civic choice rejects duplicate, missing, stale and reassigned selections",()=>{
            for(int i=0;i<22;i++){
                var x=Civic(false);var y=Civic(true);var p=Pick();
                switch(i){
                    case 0:x.Status="Enacted";break;
                    case 1:y.Status="Available";break;
                    case 2:x.ActiveChoiceName="Right";break;
                    case 3:y.ActiveChoiceName="Left";break;
                    case 4:y.DefinitionName="Different";break;
                    case 5:x.DefinitionName="Different";break;
                    case 6:p.Remove("choiceIndex");break;
                    case 7:p["choiceIndex"]="07";break;
                    case 8:p["choiceIndex"]="1";break;
                    case 9:p["civicName"]="Other";break;
                    case 10:p["legacy"]="third";break;
                    case 11:x.Choices[0].ChoiceIndex=7;break;
                    case 12:y.Choices[0].ChoiceIndex=7;break;
                    case 13:x.Choices[0].Name="Right";break;
                    case 14:y.Choices[0].Name="Right";break;
                    case 15:y.Choices[1].ChoiceIndex=1;break;
                    case 16:x.Choices=null!;break;
                    case 17:x.Choices[0]=null!;break;
                    case 18:y.Choices[0]=null!;break;
                    case 19:y.Choices[1].Name="Renamed";break;
                    case 20:x.Choices[0].Name="right";break;
                    case 21:x.Choices[0].ChoiceIndex=-1;break;
                }
                Assert(!OK(x,y,p),"civic variant "+i);
            }
        });
        run("SR37 repeal separates the cost just observed from the next enactment price",()=>{
            EmpireCompleteHumanView At(bool old)=>new(){
                Meta=new(){EmpireIndex=1,Turn=148,GameId="g",LoadId="l",SandboxFrame=old?67:70,SeatObservationSequence=old?30:31,
                  IsAlive=true,BridgeVersion="0.6.20",WorldWidth=76,WorldHeight=43},
                Economy=new(){InfluenceStockExact=old?11583.256m:11029.256m},
                CultureAndCivics=new(){CanAffordCancelCivic=true,CanAffordEnactCivic=true,
                  CancelCivicInfluenceCostExact=554,EnactCivicInfluenceCostExact=old?2376:2004,
                  Civics=[new(){DefinitionName="Gov",Status=old?"Enacted":"Available",IsReversible=true,
                    ActiveChoiceName=old?"First":"",CancelFailureFlags=old?"None":"",ActivateFailureFlags=old?"MustBeAvailable":"None",
                    Choices=[new(){ChoiceIndex=2,Name="Second",ShiftAxis="GovAxis",ShiftDelta=5},
                        new(){ChoiceIndex=0,Name="First",ShiftAxis="GovAxis",ShiftDelta=-5}]}],
                  IdeologicalAxes=[new(){AxisName="GovAxis",IsActive=true,Value=old?-9:-4}]}
            };
            for(int n=0;n<34;n++){
                var a=At(true);var b=At(false);var first=a.CultureAndCivics.Civics[0];var next=b.CultureAndCivics.Civics[0];
                var q=new GameActionCommandDto{ActionId="order",ActionType="cancel_civic",Parameters=new(){{"civicName","Gov"}}};
                var t=new GameActionResultDto{ActionId="order",ActionType="cancel_civic",OrderType="OrderCancelCivic",
                    Succeeded=true,PostOrderResponse="Valid",PostOrderResponseValue=1,OrderResponse="Valid"};
                switch(n){
                    case 0:next.Choices.Reverse();break;
                    case 1:b.Meta.LoadId="y";break;
                    case 2:b.Meta.Turn++;break;
                    case 3:b.Meta.GameId="z";break;
                    case 4:b.Meta.EmpireIndex=2;break;
                    case 5:b.Meta.SandboxFrame=a.Meta.SandboxFrame;break;
                    case 6:b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence;break;
                    case 7:first.ActiveChoiceName="";break;
                    case 8:first.Status="Available";break;
                    case 9:next.ActiveChoiceName="First";break;
                    case 10:next.Status="Enacted";break;
                    case 11:b.CultureAndCivics.Civics.Add(next);break;
                    case 12:q.ActionId="wrong";break;
                    case 13:t.PostOrderResponseValue=0;break;
                    case 14:t.PostOrderResponse="Invalid";break;
                    case 15:t.IsTimeout=true;break;
                    case 16:t.OrderType="OrderActivateCivic";break;
                    case 17:t.Succeeded=false;break;
                    case 18:q.Parameters["civicName"]="gov";break;
                    case 19:q.Parameters["choice"]="0";break;
                    case 20:first.IsReversible=null;break;
                    case 21:first.CancelFailureFlags="Unavailable";break;
                    case 22:a.Economy.InfluenceStockExact=null;break;
                    case 23:b.Economy.InfluenceStockExact=null;break;
                    case 24:a.CultureAndCivics.CancelCivicInfluenceCostExact=null;break;
                    case 25:a.CultureAndCivics.CanAffordCancelCivic=false;break;
                    case 26:b.CultureAndCivics.IdeologicalAxes[0].Value=-3;break;
                    case 27:next.Choices[1].ShiftDelta=5;break;
                    case 28:next.Choices.Clear();break;
                    case 29:first.Choices[0].ChoiceIndex=0;break;
                    case 30:next.Choices[1].Name="Other";break;
                    case 31:b.CultureAndCivics.IdeologicalAxes[0].IsActive=false;break;
                    case 32:b.CultureAndCivics.IdeologicalAxes.Add(b.CultureAndCivics.IdeologicalAxes[0]);break;
                    case 33:b.Economy.InfluenceStockExact=11030.256m;break;
                }
                bool ok=SimulationOrderToolHandler.RepealReadback(1,q,t,a,b,q.Parameters,out var detail);
                Assert(ok==(n==0 || n>=20),"wrong evidence guard "+n);
                if(n==0)Assert(detail=="Repeal quote 554 Influence, balance 11583.256 -> 11029.256, net decrease 554. Removed choice `First`. GovAxis value -9 -> -4. ",detail);
                if(n is >=1 and <=25)Assert(detail=="","unsupported price "+n);
                if(n is >=26 and <=32)Assert(detail.Contains("net decrease 554.") && !detail.Contains("Removed choice"),"unsupported choice "+n);
                if(n==33)Assert(detail.Contains("net change -553 differs from the quote") && !detail.Contains("net decrease 554"),detail);
            }
        });

    }
}
