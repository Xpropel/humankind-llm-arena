using System.Text.Json;
using HumankindArena.Contracts;
using Offers = HumankindArena.Orchestrator.PreparationOrder.PreparedOffers;
using Step = HumankindArena.Orchestrator.PreparationOrder.SettlementStep;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSettlement20JournalTests(Action<string,Action> run)
    {
        static void Stop(Action action)
        {
            try {action();}
            catch(InvalidDataException){return;}
            catch(IOException){return;}
            throw new InvalidOperationException("Accepted incomplete or mixed evidence.");
        }
        static ScenarioPlan Plan(string variant)
        {
            var path=Path.Combine(TestProjectRoot,"docs","cases","surrender20-"+variant+".example.json");
            var plan=JsonSerializer.Deserialize<ScenarioPlan>(File.ReadAllText(path),ScenarioPlan.Options)!;
            plan.Validate();return plan;
        }
        run("Audit20 T356 controlled surrender plans verify the exact new pair and separate both amounts",()=>{
            foreach(var disposition in new[]{"pending","accept","refuse"})
            {
                var p=Plan(disposition);
                Assert(p.AtHandoff.Count==(disposition=="pending"?3:4) && p.BeforeHandoff.Count==0 && p.Stocks.Count==0 &&
                    p.Players==null && p.TargetTurn==356 && p.SeatCount==4 && p.SourceTurn==p.TargetTurn &&
                    p.AtHandoff.All(x=>x.Seat is 1 or 2 && x.Args["empireId"]==(x.Seat==1?"2":"1")) &&
                    p.AtHandoff.Skip(2).All(x=>x.ExpectedClaimMoney==3000 && x.ExpectedReparations==60),
                    "Preexisting E3 terms or a balance mutation became an operator order.");
                if (disposition!="pending")
                {
                    p.AtHandoff.Last().ExpectedReparations=61;
                    Stop(()=>p.Validate());
                }
            }
        });
        foreach(bool accept in new[]{true,false})
        run(accept?"Audit20 Settlement receipt requires synchronized parties, actor evidence and both exact balance movements":
            "Audit20 Refusal preserves a direct war, current balances and single-use signed receipts",()=>{
            var fixture=Plan(accept?"accept":"refuse");
            string id=Guid.NewGuid().ToString("N");
            var root=Path.Combine(Path.GetTempPath(),"settlement20-"+id);
            var folder=Path.Combine(root,id,"synthetic");
            Directory.CreateDirectory(folder);
            try
            {
                var stamp=DateTimeOffset.UtcNow;
                GameOverviewDto Overview(int f)=>new(){GameId="test",LoadId=id,Turn=356,SandboxFrame=f,
                    PluginVersion="0.6.20",IsInGame=true,WorldWidth=10,WorldHeight=10,
                    CurrentSandboxState="SandboxState_TurnMain",CapturedAtUtc=stamp.AddSeconds(f),
                    Session=new(){PreparationId=id,PreparationTurn=356,PreparationState="Held"}};
                var trial=new Offers(Overview(42),fixture);
                var open=new Step(2,1,"propose",false,null,null);
                var submit=new Step(2,1,"propose",true,3000m,60m);
                var reply=new Step(1,2,accept?"accept":"refuse",null,3000m,60m);
                var ticket=new GameActionResultDto{Succeeded=true,OutcomeKind=OrderOutcomeKind.Applied,
                    ActionType="configure_surrender_terms",OrderType="OrderDiplomaticAction",OrderResponse="Valid",PostOrderResponse="Valid"};
                EmpireCompleteHumanView Side(int me,int f,int phase)
                {
                    int other=3-me;
                    bool settled=phase==3 && accept;
                    var v=FieldView(me);
                    var m=v.Meta;
                    m.BridgeVersion="0.6.20";m.GameId="test";m.LoadId=id;m.Turn=356;m.IsAlive=true;
                    m.SandboxFrame=f;m.CapturedAtUtc=stamp.AddSeconds(f);m.WorldWidth=10;m.WorldHeight=10;
                    v.Map.HexTilesIncluded=true;
                    m.KnownFameStandings=[new(){EmpireIndex=other,IsAlive=true}];
                    v.Economy.MoneyStockExact=me==1 ? settled?31280.874m:28220.874m : settled?-1942.6m:1117.4m;
                    v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=other,OtherIsAlive=true,IsAtWar=!settled,
                        DiplomaticState=settled?"Peace":"War",WarScoreStatus=settled?"None":"Direct",
                        WarStartingTurn=settled?-1:356,WarInitiatorEmpireIndex=settled?-1:1,
                        Conflict=new(){ViewerEmpireIndex=me,PartnerEmpireIndex=other,DemandSourcesRead=true,
                            SurrenderSlotsRead=settled?null:true},
                        AvailableActions=new[]{"StartToFillSurrenderProposition","ProposeToSurrender","AcceptSurrender","RefuseSurrender"}
                            .Select(k=>new DiplomaticActionOptionDto{Action=k,IsAvailable=true,CanAfford=true,FailureFlags="None"}).ToList()}];
                    if (settled)return v;
                    var d=new DemandDto{InitiatorEmpireIndex=1,TargetEmpireIndex=2,GrievanceCount=1,
                        GrievanceType="Synthetic",TargetGainType="Money",Status="Valid",TurnCreated=229,MoneyValueExact=3000};
                    Assert(DemandIdentity.Bind(v.Meta,d,13,id),"Synthetic claim absent.");
                    v.Diplomacy.Demands=[d];
                    bool sent=phase==2;
                    if (sent || phase==1 && me==2)
                    {
                        var term=new SurrenderDemandTermDto{DemandIndex=d.Index,IncomingReference=d.IncomingReference,
                            DemandGainType="Money",Included=true,WarCostPerGrievanceExact=10,NumberOfGrievances=1};
                        var p=new SurrenderPropositionDto{WinnerEmpireIndex=1,LoserEmpireIndex=2,EmpireToFill=2,
                            Status=sent?"Proposed":"None",EditorSlot=sent?null:"CurrentSurrenderToOtherProposition",
                            ReceivesEdits=sent?null:true,IsForced=sent?false:null,ProposedAtTurn=sent?356:null,
                            IncludedTermsComplete=true,WinnerWarScoreExact=12.5m,IncludedDemandCostExact=10,IncludedTerritoriesCostExact=0,
                            MoneyRetributionIncluded=true,MoneyRetributionCount=2,MoneyRetributionGainPerExact=30m,
                            MoneyRetributionWarCostPerExact=1,DemandTerms=[term],OfferReference=SurrenderBinding.OfferKey(id,me,356,1,2,51)};
                        SurrenderBinding.Bind(v.Meta,p,term,v.Diplomacy.Demands);v.Diplomacy.SurrenderPropositions=[p];
                    }
                    return v;
                }
                Offers.SettlementPair Pair(Step s,int f,int phase)=>new(s,Overview(f),Side(s.Seat,f,phase),Side(s.Peer,f,phase));
                int round=1;
                foreach(var step in new[]{open,submit,reply})
                {
                    ++round;
                    int frame=40+5*round;
                    var input=Pair(step,frame,round-2);
                    var check=trial.CheckSettlement(step,input.Actor,input.Peer,"operator-"+round);
                    var parameters=new Dictionary<string,string>{{"op",step.Op},{"otherEmpireIndex",step.Peer.ToString()}};
                    if (step.Submit.HasValue)parameters["submit"]=step.Sending?"true":"false";
                    if (check.Review!=null)parameters["review"]=check.Review;
                    var cmd=new GameActionCommandDto{ActionId=check.Call,ActionType=ticket.ActionType,Parameters=parameters};
                    ticket.ActionId=cmd.ActionId;
                    input.Peer.Meta.SandboxFrame++;
                    Stop(()=>trial.ReserveSettlement(check,input,folder,id,round));
                    input.Peer.Meta.SandboxFrame--;
                    input.Actor.Meta.CapturedAtUtc=stamp;
                    Stop(()=>trial.ReserveSettlement(check,input,folder,id,round));
                    input.Actor.Meta.CapturedAtUtc=input.Frame.CapturedAtUtc;
                    using (var ledger=trial.ReserveSettlement(check,input,folder,id,round))
                    {
                        Stop(()=>trial.ReserveSettlement(check,input,folder,id,round));
                        var group=Pair(step,frame+3,round-1);
                        var returned=Side(step.Seat,frame+2,round-1);
                        void Record()=>trial.RecordSettlement(ledger,check,group,returned,cmd,ticket);
                        group.Peer.Meta.LoadId="other";
                        Stop(Record);
                        group.Peer.Meta.LoadId=id;
                        ticket.PostOrderResponse="Invalid";
                        Stop(Record);
                        ticket.PostOrderResponse="Valid";
                        var actual=returned.Economy.MoneyStockExact;
                        returned.Economy.MoneyStockExact+=0.001m;
                        Stop(Record);returned.Economy.MoneyStockExact=actual;
                        group.Peer.Economy.MoneyStockExact+=1m;
                        Stop(Record);group.Peer.Economy.MoneyStockExact-=1m;
                        Assert(ledger.Empty,"Failed attempt wrote a proof.");
                        Record();Stop(Record);
                    }
                    string text=File.ReadAllText(Path.Combine(folder,$"settlement-{round:D4}.json"));
                    using var doc=JsonDocument.Parse(text);
                    var row=doc.RootElement;var after=row.GetProperty("After");
                    Assert(row.GetProperty("Call").GetString()==check.Call &&
                        after.GetProperty("Frame").GetInt32()==frame+3 &&
                        row.GetProperty("ReturnedFrame").GetInt32()==frame+2 &&
                        !text.Contains("IncomingReference") && !text.Contains("DemandIndex") && !text.Contains("Synthetic") &&
                        !text.Contains(id) && (check.Review==null || !text.Contains(check.Review)),"Mixed report or private fields.");
                    if (round==4)Assert(after.GetProperty("LoserMoneyExact").GetDecimal()==(accept?-1942.6m:1117.4m),
                        "Reciprocal receipt lost a negative balance.");
                }
            }
            finally {Directory.Delete(root,true);}
        });
    }
}
