using System.Text.Json;
using HumankindArena.Contracts;
using PreparedOffers = HumankindArena.Orchestrator.PreparationOrder.PreparedOffers;
using Step = HumankindArena.Orchestrator.PreparationOrder.SettlementStep;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSettlement19Tests(Action<string,Action> run)
    {
        RunSettlement20JournalTests(run);
        static void Reject(Action work)
        {
            try {work();}catch(InvalidDataException){return;}
            throw new InvalidOperationException("The trial consumed an unfounded surrender.");
        }

        static PreparationOrder Order(int me,int peer,string op,bool? submit=null,decimal? claims=null,decimal? reparations=null)
        {
            var input=new PreparationOrder {Seat=me,Tool="surrender_terms",
                Args=new(){{"op",op},{"empireId",peer.ToString()}},ExpectedClaimMoney=claims,ExpectedReparations=reparations};
            if (submit.HasValue)input.Args["submit"]=submit.Value?"true":"false";
            return input;
        }
        static ScenarioPlan Plan(params PreparationOrder[] orders)=>new()
            {SourceTitle="controlled",SourceTurn=356,TargetTurn=356,SeatCount=4,AtHandoff=orders.ToList()};
        var draft=Order(2,1,"propose",false);
        var send=Order(2,1,"propose",true,150m,10.25m);
        var accept=Order(1,2,"accept",null,150m,10.25m);
        run("Audit19 Voluntary settlements can use only new held drafts and matching itemized amounts",()=>{
            foreach(var name in new[]{"surrender19-draft","surrender19-cancel"})
            {
                var path=Path.Combine(TestProjectRoot,"docs","cases",name+".example.json");
                var plan=JsonSerializer.Deserialize<ScenarioPlan>(File.ReadAllText(path),ScenarioPlan.Options)!;
                plan.Validate();
                Assert(plan.SourceSha256?.Length==64 && plan.TargetTurn==356 && plan.Stocks.Count==0,"Missing source.");
            }
            Plan(draft,send,accept).Validate();
            Plan(draft,send,Order(1,2,"refuse",null,150m,10.25m)).Validate();
            Reject(()=>Plan(send,accept).Validate());
            Reject(()=>Plan(draft,accept).Validate());
            Reject(()=>Plan(draft,send,accept,accept).Validate());
            Reject(()=>Plan(draft,send,Order(1,3,"accept",null,150m,10.25m)).Validate());
            Reject(()=>Plan(draft,send,Order(1,2,"accept",null,149,11.25m)).Validate());
            Reject(()=>Plan(draft,Order(2,1,"propose",true)).Validate());
            Reject(()=>Plan(Order(2,1,"force",false)).Validate());
            Reject(()=>Plan(Order(2,1,"propose")).Validate());
            Reject(()=>Plan(Order(2,1,"cancel")).Validate());
            var mixed=Order(2,1,"propose",false);mixed.Args.Add("territories","1");
            Reject(()=>Plan(mixed).Validate());
            var stray=Order(2,1,"propose",false);stray.Turn=355;
            Assert(!stray.IsValid(4),"A voluntary draft escaped the held turn.");
        });
        run("Audit19 Historical draft cache cannot veto current bilateral compensation",()=>Rehearse("0.6.19"));
        run("Audit20 Settlement requires the same direct war, private editor and reciprocal debit and credit",()=>Rehearse("0.6.20"));
        void Rehearse(string version){
            var plan=Plan(draft,send,accept);
            var trial=new PreparedOffers(new GameOverviewDto{GameId="g",LoadId="a",Turn=356},plan);
            EmpireCompleteHumanView View(int me,int other)
            {
                var v=FieldView(me);v.Meta.BridgeVersion=version;v.Meta.GameId="g";v.Meta.LoadId="a";
                v.Meta.Turn=356;v.Meta.IsAlive=true;v.Meta.KnownFameStandings=[new(){EmpireIndex=other,IsAlive=true}];
                v.Economy.MoneyStockExact=300;
                v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=other,OtherIsAlive=true,IsAtWar=true,
                    DiplomaticState="War",WarScoreStatus="Direct",WarInitiatorEmpireIndex=1,WarStartingTurn=350,
                    Conflict=new(){ViewerEmpireIndex=me,PartnerEmpireIndex=other,DemandSourcesRead=true,SurrenderSlotsRead=true},
                    AvailableActions=new[]{"StartToFillSurrenderProposition","ProposeToSurrender","AcceptSurrender","RefuseSurrender"}
                        .Select(k=>new DiplomaticActionOptionDto{Action=k,IsAvailable=true,CanAfford=true,FailureFlags="None"}).ToList()}];
                var claim=new DemandDto{InitiatorEmpireIndex=1,TargetEmpireIndex=2,GrievanceCount=2,GrievanceType="Disagreement",
                    TargetGainType="Money",Status="Valid",TurnCreated=344,MoneyValueExact=75m};
                Assert(DemandIdentity.Bind(v.Meta,claim,13,"a"),"Missing claim.");
                v.Diplomacy.Demands=[claim];
                return v;
            }
            static SurrenderPropositionDto Terms(EmpireCompleteHumanView v,bool submitted)
            {
                int me=v.Meta.EmpireIndex;
                var claim=v.Diplomacy.Demands.Single();
                var t=new SurrenderDemandTermDto{DemandIndex=claim.Index,IncomingReference=claim.IncomingReference,
                    DemandGainType="Money",Included=true,WarCostPerGrievanceExact=5,NumberOfGrievances=2};
                var row=new SurrenderPropositionDto {WinnerEmpireIndex=1,LoserEmpireIndex=2,EmpireToFill=2,
                    Status=submitted?"Proposed":"None",EditorSlot=submitted?null:"CurrentSurrenderToOtherProposition",
                    ReceivesEdits=submitted?null:true,IsForced=submitted?false:null,ProposedAtTurn=submitted?356:null,
                    IncludedTermsComplete=true,WinnerWarScoreExact=12,IncludedDemandCostExact=10,IncludedTerritoriesCostExact=0,
                    MoneyRetributionIncluded=true,MoneyRetributionCount=2,MoneyRetributionGainPerExact=5.125m,
                    MoneyRetributionWarCostPerExact=1,DemandTerms=[t],OfferReference=SurrenderBinding.OfferKey("a",me,356,1,2,51)};
                // T356 archived editors recorded an obsolete bit and zero from
                // initialization even though the current Money claim was valid.
                if (!DemandIdentity.ActiveList(v.Meta)){t.IsObsolete=true;t.MoneyGainedForObsolescence=0;}
                SurrenderBinding.Bind(v.Meta,row,t,v.Diplomacy.Demands);return row;
            }
            static GameActionCommandDto Cmd(PreparedOffers.SettlementCheck c)
            {
                var p=new Dictionary<string,string>{{"op",c.Step.Op},{"otherEmpireIndex",c.Step.Peer.ToString()}};
                if (c.Step.Submit.HasValue)p["submit"]=c.Step.Sending?"true":"false";
                if (c.Review!=null)p["review"]=c.Review;
                return new(){ActionId=c.Call,ActionType="configure_surrender_terms",Parameters=p};
            }
            var winner=View(1,2);var loser=View(2,1);
            var ticket=new GameActionResultDto{Succeeded=true,OutcomeKind=OrderOutcomeKind.Applied,OrderType="OrderDiplomaticAction"};
            var open=new Step(2,1,"propose",false,null,null);
            var submit=new Step(2,1,"propose",true,150m,10.25m);
            var receive=new Step(1,2,"accept",null,150m,10.25m);
            loser.Diplomacy.SurrenderPropositions=[Terms(loser,false)];
            Reject(()=>trial.CheckSettlement(open,loser,winner,"saved"));
            Reject(()=>trial.CheckSettlement(submit,loser,winner,"saved"));
            loser.Diplomacy.SurrenderPropositions.Clear();
            var start=trial.CheckSettlement(open,loser,winner,"start");
            loser.Meta.SandboxFrame++;loser.Diplomacy.SurrenderPropositions=[Terms(loser,false)];
            var editor=loser.Diplomacy.SurrenderPropositions.Single();editor.SubmissionIncluded=true;
            trial.ConfirmSettlement(start,loser,winner,Cmd(start),ticket);
            Reject(()=>trial.CheckSettlement(submit,loser,winner,"vassal"));
            trial=new PreparedOffers(new GameOverviewDto{GameId="g",LoadId="a",Turn=356},plan);
            loser.Diplomacy.SurrenderPropositions.Clear();
            start=trial.CheckSettlement(open,loser,winner,"start");
            loser.Meta.SandboxFrame++;loser.Diplomacy.SurrenderPropositions=[Terms(loser,false)];
            winner.Diplomacy.SurrenderPropositions=[Terms(winner,false)];
            Reject(()=>trial.ConfirmSettlement(start,loser,winner,Cmd(start),ticket));
            winner.Diplomacy.SurrenderPropositions.Clear();
            trial.ConfirmSettlement(start,loser,winner,Cmd(start),ticket);
            Reject(()=>trial.CheckSettlement(submit with{Claims=149,Reparations=11.25m},loser,winner,"wrong"));
            if (DemandIdentity.ActiveList(loser.Meta))
            {
                var old=winner.Meta.BridgeVersion;
                winner.Meta.BridgeVersion="0.6.19";
                Reject(()=>trial.CheckSettlement(submit,loser,winner,"mixed-versions"));
                winner.Meta.BridgeVersion=old;
                var side=winner.Diplomacy.MajorRelations.Single().Conflict!;
                side.DemandSourcesRead=false;
                Reject(()=>trial.CheckSettlement(submit,loser,winner,"incomplete-direction"));
                side.DemandSourcesRead=true;
            }
            var principal=loser.Diplomacy.Demands.Single();
            principal.Status="Invalid";
            Reject(()=>trial.CheckSettlement(submit,loser,winner,"invalid"));
            principal.Status="Valid";
            if (DemandIdentity.ActiveList(loser.Meta))
            {
                var selected=loser.Diplomacy.SurrenderPropositions.Single().DemandTerms.Single();
                selected.IsObsolete=false;
                Reject(()=>trial.CheckSettlement(submit,loser,winner,"restore-cache"));
                selected.IsObsolete=null;
                selected.MoneyGainedForObsolescence=0;
                Reject(()=>trial.CheckSettlement(submit,loser,winner,"zero-placeholder"));
                selected.MoneyGainedForObsolescence=null;
            }
            var sent=trial.CheckSettlement(submit,loser,winner,"send");
            loser.Meta.SandboxFrame++;loser.Diplomacy.SurrenderPropositions=[Terms(loser,true)];
            Reject(()=>trial.ConfirmSettlement(sent,loser,winner,Cmd(sent),ticket));
            winner.Diplomacy.SurrenderPropositions=[Terms(winner,true)];
            var inbound=winner.Diplomacy.SurrenderPropositions.Single();
            inbound.MoneyRetributionGainPerExact=6;
            Reject(()=>trial.ConfirmSettlement(sent,loser,winner,Cmd(sent),ticket));
            inbound.MoneyRetributionGainPerExact=5.125m;
            trial.ConfirmSettlement(sent,loser,winner,Cmd(sent),ticket);
            var sign=trial.CheckSettlement(receive,winner,loser,"accept");
            Assert(sign.Review==SurrenderBinding.Review(inbound) && sign.Review!=sent.Review,"Cross-seat review.");
            foreach(var v in new[]{winner,loser})
            {
                v.Meta.SandboxFrame++;v.Diplomacy.SurrenderPropositions.Clear();v.Diplomacy.Demands.Clear();
                var r=v.Diplomacy.MajorRelations.Single();r.DiplomaticState="Peace";r.IsAtWar=false;
            }
            loser.Economy.MoneyStockExact-=160.25m;
            Reject(()=>trial.ConfirmSettlement(sign,winner,loser,Cmd(sign),ticket));
            winner.Economy.MoneyStockExact+=160.25m;
            var wrong=Cmd(sign);wrong.Parameters["review"]=sent.Review!;
            Reject(()=>trial.ConfirmSettlement(sign,winner,loser,wrong,ticket));
            trial.ConfirmSettlement(sign,winner,loser,Cmd(sign),ticket);
            Reject(()=>trial.ConfirmSettlement(sign,winner,loser,Cmd(sign),ticket));
        }
    }
}
