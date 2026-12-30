using HumankindArena.Contracts;
using System.Text.Json;
using OfferStep = HumankindArena.Orchestrator.PreparationOrder.OfferStep;
using PreparedOffers = HumankindArena.Orchestrator.PreparationOrder.PreparedOffers;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPreparedOffers19Tests(Action<string,Action> run)
    {
        RunSettlement19Tests(run);
        static PreparationOrder Action(int me,int other,string action,decimal? transfer=null)=>
            new(){Seat=me,Tool="diplomacy",Args=new(){{"action",action},{"empireId",other.ToString()}},ExpectedTransfer=transfer};
        static void Reject(System.Action work)
        {
            try{work();}catch(InvalidDataException){return;}
            throw new InvalidOperationException("An unrelated or unpriced offer was accepted.");
        }
        static ScenarioPlan Plan(params PreparationOrder[] steps)=>new(){SourceTitle="controlled",SourceTurn=147,
            TargetTurn=147,SeatCount=4,AtHandoff=steps.ToList()};
        run("Audit19 Only newly proposed bilateral offers can be answered by their named signer",()=>{
            var send=Action(0,3,"ProposeAllianceTreaty");
            var sign=Action(3,0,"SignTreaty");
            var counter=Action(3,0,"CounterTreaty");
            Plan(send,sign).Validate();
            Plan(send,counter,Action(0,3,"SignTreaty",97.5m)).Validate();
            Reject(()=>Plan(sign).Validate());
            Reject(()=>Plan(send,Action(0,3,"SignTreaty")).Validate());
            Reject(()=>Plan(send,Action(3,0,"SignAgreement")).Validate());
            Reject(()=>Plan(send,Action(1,0,"SignTreaty")).Validate());
            Reject(()=>Plan(send,sign,sign).Validate());
            Reject(()=>Plan(send,Action(3,0,"SignTreaty",97.5m)).Validate());
            Reject(()=>Plan(send,counter,Action(0,3,"SignTreaty")).Validate());
            Reject(()=>Plan(send,counter,Action(0,3,"CounterTreaty")).Validate());
            Reject(()=>Plan(Action(1,0,"OpenGift",1)).Validate());
            foreach(string path in new[]{"diplomacy19-pending","diplomacy19-replies","trade19-roundtrip"})
            {
                var json=File.ReadAllText(Path.Combine(TestProjectRoot,"docs","cases",path+".example.json"));
                var plan=JsonSerializer.Deserialize<ScenarioPlan>(json,ScenarioPlan.Options)!;
                plan.Validate();
                Assert(plan.SourceSha256?.Length==64 && plan.SeatCount==4 && plan.TargetTurn==147 && plan.Stocks.Count==0,
                    "The scenario lost its source or started writing the world.");
            }
        });
        run("Audit19 White peace requires the original direct war, a current signature and both peace states",()=>{
            var text=File.ReadAllText(Path.Combine(TestProjectRoot,"docs","cases","diplomacy19-whitepeace.example.json"));
            var plan=JsonSerializer.Deserialize<ScenarioPlan>(text,ScenarioPlan.Options)!;
            plan.Validate();
            var trial=new PreparedOffers(new GameOverviewDto{GameId="g",LoadId="a",Turn=356},plan);
            EmpireCompleteHumanView View(int one,int two)
            {
                var v=FieldView(one);v.Meta.BridgeVersion="0.6.19";v.Meta.GameId="g";v.Meta.LoadId="a";
                v.Meta.Turn=356;v.Meta.IsAlive=true;v.Meta.KnownFameStandings=[new(){EmpireIndex=two,IsAlive=true}];
                v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=two,OtherIsAlive=true,IsAtWar=true,
                    DiplomaticState="War",WarScoreStatus="Direct",WarInitiatorEmpireIndex=0,WarStartingTurn=350,
                    Conflict=new(){ViewerEmpireIndex=one,PartnerEmpireIndex=two,SurrenderSlotsRead=true},
                    AvailableActions=new[]{"ProposeEndWarTreaty","SignTreaty"}.Select(k=>
                        new DiplomaticActionOptionDto{Action=k,IsAvailable=true,CanAfford=true,FailureFlags="None"}).ToList()}];
                return v;
            }
            var a=View(0,3);var b=View(3,0);var left=a.Diplomacy.MajorRelations[0];var right=b.Diplomacy.MajorRelations[0];
            var send=new OfferStep(0,3,"ProposeEndWarTreaty",null);var sign=new OfferStep(3,0,"SignTreaty",null);
            var ticket=new GameActionResultDto{Succeeded=true,OutcomeKind=OrderOutcomeKind.Applied,OrderType="OrderDiplomaticAction"};
            GameActionCommandDto Command(PreparedOffers.Check c)
            {
                var p=new Dictionary<string,string>{{"action",c.Step.Action},{"otherEmpireIndex",c.Step.Peer.ToString()}};
                if (c.Review!=null)p["review"]=c.Review;
                return new(){ActionId=c.Id,ActionType="diplomatic_action",Parameters=p};
            }
            right.WarScoreStatus="Linked";Reject(()=>trial.Review(send,a,b,"x"));right.WarScoreStatus="Direct";
            b.Diplomacy.SurrenderPropositions=[new(){WinnerEmpireIndex=3,LoserEmpireIndex=0}];
            Reject(()=>trial.Review(send,a,b,"x"));b.Diplomacy.SurrenderPropositions.Clear();
            var proposal=trial.Review(send,a,b,"send");
            var row=new PendingTreatyPropositionDto {TreatyType="EndWar",PropositionStatus="Proposed",
                InitiatorEmpireIndex=0,SignerEmpireIndex=3,TurnProposed=356};
            a.Meta.SandboxFrame++;left.PendingTreatyPropositions=[row];right.PendingTreatyPropositions=[row];
            trial.Confirm(proposal,a,b,Command(proposal),ticket);
            left.WarStartingTurn=right.WarStartingTurn=351;Reject(()=>trial.Review(sign,b,a,"x"));
            left.WarStartingTurn=right.WarStartingTurn=350;var accept=trial.Review(sign,b,a,"accept");
            b.Meta.SandboxFrame++;left.PendingTreatyPropositions=[];right.PendingTreatyPropositions=[];
            right.IsAtWar=false;right.DiplomaticState="Peace";
            Reject(()=>trial.Confirm(accept,b,a,Command(accept),ticket));
            left.IsAtWar=false;left.DiplomaticState="Peace";
            trial.Confirm(accept,b,a,Command(accept),ticket);
        });
        run("Audit19 A paid agreement verifies both current offers, exact price, level and both stock changes",()=>{
            var plan=Plan(Action(1,2,"ProposeEconomicalAgreement"),Action(2,1,"CounterAgreement"),Action(1,2,"SignAgreement",20.125m));
            var ledger=new PreparedOffers(new GameOverviewDto{GameId="game",LoadId="load",Turn=147},plan);
            EmpireCompleteHumanView View(int me,int other)
            {
                var v=BuildBaseEra1View();
                v.Meta.EmpireIndex=me;v.Meta.BridgeVersion="0.6.19";v.Meta.NumberOfMajorEmpires=4;
                v.Meta.Turn=147;v.Meta.GameId="game";v.Meta.LoadId="load";v.Meta.SandboxFrame=91;v.Meta.IsAlive=true;
                v.Meta.KnownFameStandings=[new(){EmpireIndex=other,IsAlive=true}];
                v.Economy.MoneyStockExact=100;
                v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=other,OtherIsAlive=true,DiplomaticState="Peace",
                    CurrentLevels=new(){Economical="ForbidNewTrade"},NextLevels=new(){Economical="LuxuryTrade"},
                    AvailableActions=new[]{"SignAgreement","CounterAgreement","ProposeEconomicalAgreement"}.Select(n=>
                        new DiplomaticActionOptionDto{Action=n,CanAfford=true,IsAvailable=true,FailureFlags="None"}).ToList()}];
                return v;
            }
            var a=View(1,2);var b=View(2,1);
            var left=a.Diplomacy.MajorRelations[0];var right=b.Diplomacy.MajorRelations[0];
            OfferStep propose=new(1,2,"ProposeEconomicalAgreement",null),counter=new(2,1,"CounterAgreement",null),
                sign=new(1,2,"SignAgreement",20.125m);
            var ticket=new GameActionResultDto{Succeeded=true,OutcomeKind=OrderOutcomeKind.Applied,OrderType="OrderDiplomaticAction"};
            GameActionCommandDto Command(PreparedOffers.Check c)
            {
                var p=new Dictionary<string,string>{{"action",c.Step.Action},{"otherEmpireIndex",c.Step.Peer.ToString()}};
                if (c.Review!=null)p["review"]=c.Review;
                return new(){ActionId=c.Id,ActionType="diplomatic_action",Parameters=p};
            }
            DiplomaticPropositionDto Proposed()=>new(){Category="Economical",Status="Proposed",TurnProposed=147,
                InitiatorEmpireIndex=1,SignerEmpireIndex=2,BribeExact=20.125m,Bribe=20.125f};
            var make=ledger.Review(propose,a,b,"A");
            a.Meta.SandboxFrame++;
            left.PendingAgreementProposition=Proposed();
            Reject(()=>ledger.Confirm(make,a,b,Command(make),ticket));
            right.PendingAgreementProposition=Proposed();
            Reject(()=>ledger.Review(propose,a,b,"saved"));
            ledger.Confirm(make,a,b,Command(make),ticket);
            var price=ledger.Review(counter,b,a,"B");
            b.Meta.SandboxFrame++;
            foreach(var row in new[]{left.PendingAgreementProposition,right.PendingAgreementProposition})
            {
                row.SignerEmpireIndex=1;row.Status="Countered";
            }
            var wrong=Command(price);wrong.Parameters["review"]="other";
            Reject(()=>ledger.Confirm(price,b,a,wrong,ticket));
            ledger.Confirm(price,b,a,Command(price),ticket);
            Reject(()=>ledger.Review(sign with{Transfer=20.124m},a,b,"C"));
            b.Meta.LoadId="replacement";Reject(()=>ledger.Review(sign,a,b,"C"));b.Meta.LoadId="load";
            var accept=ledger.Review(sign,a,b,"C");a.Meta.SandboxFrame++;
            left.PendingAgreementProposition=null;right.PendingAgreementProposition=null;
            left.CurrentLevels.Economical=right.CurrentLevels.Economical="LuxuryTrade";
            a.Economy.MoneyStockExact-=20.125m;
            Reject(()=>ledger.Confirm(accept,a,b,Command(accept),ticket));
            b.Economy.MoneyStockExact+=20.125m;
            ledger.Confirm(accept,a,b,Command(accept),ticket);
            Reject(()=>ledger.Review(sign,a,b,"repeat"));
        });
    }
}
