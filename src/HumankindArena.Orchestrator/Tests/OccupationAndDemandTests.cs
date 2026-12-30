using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunOccupationAndDemandTests(Action<string,Action> Run)
    {
        RunRefusedDemandQuoteTests(Run);
        RunNegotiationAlert286Tests(Run);
        static EmpireCompleteHumanView Claim()
        {
            var v=FieldView();v.Meta.Turn=356;
            v.Economy.MoneyStock=1117.4f;
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=2,DiplomaticState="VassalToLiege",IsAtWar=false,
                AvailableActions=[new(){Action="AcceptDemands",IsAvailable=true,CanAfford=true,FailureFlags="None"},
                    new(){Action="RefuseDemands",IsAvailable=true,CanAfford=true,FailureFlags="None"}]}];
            v.Diplomacy.Demands=[new(){Index=0,InitiatorEmpireIndex=2,TargetEmpireIndex=1,TargetGainType="Money",
                Status="Valid",TurnCreated=229,GrievanceType="StoleMyPopulation",GrievanceCount=1,MoneyValue=3000}];
            return v;
        }
        Run("T356 a legal payment can exceed the payer's stock, preserving the fractional balance",()=>
        {
            var v=Claim();
            var receipt=DemandBundle.Payment(v,2);
            Assert(receipt is {MoneyDueOnAcceptance:3000,AfterMoneyTerms:-1882.6m,WouldEnterOrIncreaseDebt:true},"Incorrect liability.");
            var panel=EnginePanelInspector.InspectPanel(v,"diplomacy","2");
            Assert(panel.Contains("-1882.6") && panel.Contains("Debt allowed") && panel.Contains("without concessions"),"No payment preview.");
            Assert(!OpeningDecisions.Check(new(){Seat=1,CanAcceptDemandIntoDebt=true},v).Any(),"Debt scenario missed.");
            v.Diplomacy.Demands[0].GrievanceCount=2;
            Assert(DemandBundle.Payment(v,2).MoneyDueOnAcceptance==6000,"Grouped grievances counted once.");
            v.Diplomacy.Demands[0].GrievanceCount=-1;
            Assert(DemandBundle.Payment(v,2)==null,"Missing quantity replaced by one.");
        });
        Run("No demand preview against an unseen party, a stale bundle or frozen war claim",()=>
        {
            var v=Claim();var r=v.Diplomacy.MajorRelations[0];
            r.IncomingPayment=DemandBundle.Payment(v,2);
            Assert(DemandBundle.Payment(v,0)==null && !DiplomaticViewerRules.HasPrivateDiplomacyRows(v),"Valid terms failed.");
            r.IncomingPayment.ViewerEmpireIndex=2;
            Assert(DiplomaticViewerRules.HasPrivateDiplomacyRows(v),"Foreign budget passed.");
            r.IsAtWar=true;
            Assert(DemandBundle.Payment(v,2)==null,"Frozen balance.");
            r.IsAtWar=false;r.AvailableActions[0].FailureFlags="DemandRefused";
            Assert(DemandBundle.Payment(v,2)==null,"Refused terms still payable.");
        });
        Run("Bilateral responses bind the entire matching demand bundle and notice a changed grievance count",()=>
        {
            var v=Claim();
            var cmd=SimulationOrderToolHandler.TranslateToBridgeCommand("approved","diplomacy",
                new(){{"empireId","2"},{"action","AcceptDemands"}},v).Cmd!;
            string Key()=>DemandBundle.Review(v.Meta,v.Diplomacy.Demands,2,"AcceptDemands");
            Assert(cmd.Parameters["review"]==Key() && Key().Length==64,"Review not bound.");
            v.Diplomacy.Demands.Add(new(){Index=3,InitiatorEmpireIndex=3,TargetEmpireIndex=1,Status="Valid"});
            Assert(cmd.Parameters["review"]==Key(),"Other claim polluted this bill.");
            v.Diplomacy.Demands[0].GrievanceCount++;
            Assert(cmd.Parameters["review"]!=Key(),"Bigger payment accepted.");
            v.Diplomacy.Demands[0].GrievanceCount--;
            v.Diplomacy.Demands.Add(new(){Index=5,InitiatorEmpireIndex=2,TargetEmpireIndex=1,Status="Valid",TargetGainType="Territory"});
            Assert(DemandBundle.Payment(v,2).IncludesOtherTerms && cmd.Parameters["review"]!=Key(),"New territory ignored.");
        });
        Run("T356 closing a private draft suppresses stale instructions without attributing it to another seat",()=>
        {
            var v=NegotiationView();
            var state=new NegotiationUpdates();
            var list=new List<string>();
            v.Diplomacy.SurrenderPropositions=[new(){WinnerEmpireIndex=2,LoserEmpireIndex=1,EmpireToFill=1,Status="Draft",WinnerWarScore=12.5f}];
            state.Seed(v);
            v.Diplomacy.SurrenderPropositions.Clear();
            v.Diplomacy.MajorRelations[0].AvailableActions.Clear();
            state.Update(v,list);state.Update(v,list);
            Assert(list.Count==1 && list[0].Contains("no longer open") && !list[0].Contains("force"),"Disappearance missed or disclosed another editor.");
            var action=new SurrenderSelection{Other=2,Op="propose",Submission=false};
            Assert(action.Check(v).Contains("No current surrender control"),"Repeated the stale instruction.");
            v.Diplomacy.SurrenderPropositions=[new(){WinnerEmpireIndex=2,LoserEmpireIndex=1,EmpireToFill=2,Status="Draft",IsForced=true}];
            state.Update(v,list);Assert(list.Count==1,"Unsubmitted rival draft disclosed.");
            v.Diplomacy.SurrenderPropositions[0].Status="Proposed";
            state.Update(v,list);Assert(list.Count==2 && list[1].Contains("incoming"),"Published term missed.");
        });
        Run("Surrender choices follow the viewer and disappear as soon as another action closes the window",()=>
        {
            var v=NegotiationView();
            var rel=v.Diplomacy.MajorRelations[0];
            Assert(NegotiationMenu.Available(v,false)[2].SequenceEqual(["propose"]) &&
                NegotiationMenu.Available(v,true).Count==0,"A reply-only seat could open a negotiation.");
            var d=new SurrenderPropositionDto{WinnerEmpireIndex=2,LoserEmpireIndex=1,EmpireToFill=1,Status="Draft",
                WinnerWarScore=12.5f,MoneyRetributionCount=2,MoneyRetributionGainPer=30,MoneyRetributionIncluded=true};
            v.Diplomacy.SurrenderPropositions.Add(d);
            rel.AvailableActions=[new(){Action="CancelSurrenderProposition",IsAvailable=true,CanAfford=true},
                new(){Action="ProposeToSurrender",IsAvailable=true,CanAfford=true}];
            Assert(NegotiationMenu.Available(v,false)[2].SequenceEqual(["propose","cancel"]) &&
                  NegotiationMenu.Available(v,true).Count==0 && NegotiationMenu.Describe(v,d,2).Contains("12.5"),
                  "Voluntary editing was hidden during normal play or leaked into the reply phase.");
            var menu=TurnToolCatalog.EvaluateDynamicPalette(v,new HashSet<string>());
            NegotiationMenu.Apply(menu,v,false);
            int at=menu.ActiveToolNames.IndexOf("surrender_terms");
            Assert(at>=0 && System.Text.Json.JsonSerializer.Serialize(menu.OpenAiTools[at]).Contains("draft open"),"Missing editor details.");
            v.Diplomacy.SurrenderPropositions.Clear();
            rel.AvailableActions.Clear();
            NegotiationMenu.Apply(menu,v,false);
            Assert(!menu.ActiveToolNames.Contains("surrender_terms"),"Closed draft remained callable.");
        });
        Run("T356 vassalization restrictions refer only to the term in the current personal draft",()=>
        {
            var v=NegotiationView();
            var d=new SurrenderPropositionDto{WinnerEmpireIndex=1,LoserEmpireIndex=2,EmpireToFill=1,Status="None",
                EditorSlot="ForcedOtherToSurrenderProposition",ReceivesEdits=true,SubmissionFailureFlags="FixtureA, FixtureB",
                IncludedTermsComplete=true};
            v.Diplomacy.SurrenderPropositions=[d];
            v.Diplomacy.MajorRelations[0].AvailableActions=[new(){Action="DeclareSurrender",IsAvailable=true,CanAfford=true}];
            var add=new SurrenderSelection{Other=2,Op="force",Submission=true};
            var send=new SurrenderSelection{Other=2,Op="force",Submit=true};
            string message=add.Check(v)??"";
            Assert(message.Contains("vassalize=true") && message.Contains("FixtureA, FixtureB") &&
                NegotiationMenu.Describe(v,d,2).Contains("Vassalization flags=FixtureA, FixtureB") &&
                send.Check(v)==null,"Confused a blocked vassalization edit with final approval.");
            d.SubmissionFailureFlags="";
            Assert(add.Check(v)?.Contains("flags unavailable")==true &&
                !NegotiationMenu.Describe(v,d,2).Contains("FixtureA"),"Missing status was presented as permission or stale data.");
            d.SubmissionFailureFlags="None";
            Assert(add.Check(v)==null && NegotiationMenu.Describe(v,d,2).Contains("Vassalization flags=None"),
                "Current native permission was ignored.");
            d.SubmissionIncluded=true;
            d.SubmissionFailureFlags="FixtureOnly";
            add.Submission=false;
            Assert(add.Check(v)==null,"A restriction on adding the term blocked removal.");
            d.EmpireToFill=2;
            Assert(add.Check(v)!=null && !NegotiationMenu.Available(v,false).Values.Any(x=>x.Contains("force")),
                "Another editor authorized a change.");
        });
        Run("A submission review changes even at constant score when territorial restrictions or demanded terms change",()=>
        {
            var s=new SurrenderPropositionDto{Status="Draft",WinnerEmpireIndex=1,LoserEmpireIndex=2,EmpireToFill=1,
                TerritoryTerms=[new(){TerritoryIndex=7,WarCost=10,FailureFlags="None"}],
                DemandTerms=[new(){DemandIndex=1,DemandGainType="Money",Included=true}]};
            string x=SurrenderSelection.Review(s);
            s.TerritoryTerms[0].FailureFlags="WrongOwner";
            Assert(SurrenderSelection.Review(s)!=x,"Territory restriction ignored.");
            s.TerritoryTerms[0].FailureFlags="None";s.DemandTerms[0].DemandGainType="Territory";
            Assert(SurrenderSelection.Review(s)!=x,"Term type ignored.");
        });
        Run("A large endgame balance retains engine thousandths even when distinct values share a Single",()=>
        {
            var v=Claim();
            var e=v.Economy;
            e.MoneyStockExact=BalanceReading.FromRaw(-27803324,1000);
            e.MoneyStock=(float)e.MoneyStockExact;
            var r=v.Diplomacy.MajorRelations.Single(x=>x.OtherEmpireIndex==2);
            v.Diplomacy.Demands.Single().MoneyValue=4200;
            r.IncomingPayment=DemandBundle.Payment(v,2);
            Assert(r.IncomingPayment?.AfterMoneyTerms==-32003.324m && !DiplomaticViewerRules.HasPrivateDiplomacyRows(v),
                "Same price failed across the wire.");
            r.IncomingPayment!.CurrentStock-=0.001m;
            Assert(DiplomaticViewerRules.HasPrivateDiplomacyRows(v),"Tampered payment passed.");
            decimal first=136939.921m,second=136939.922m;
            Assert((float)first==(float)second && !BalanceReading.Matches((float)first,first,second) &&
                BalanceReading.Matches((float)first,first,first),"False precision on experimental balance.");
            Assert(!BalanceReading.Consistent((float)first,first+1m) &&
                !BalanceReading.Consistent((float)first,first+0.0001m,136939921,1000),
                "Conflicting stock data accepted.");
            foreach (int scale in new[]{1,10,128,1000,4096,100000})
            {
                foreach(int raw in new[]{int.MinValue+1,-100,0,100,int.MaxValue-1})
                {
                    decimal n=BalanceReading.FromRaw(raw,scale);
                    Assert(n==raw/(decimal)scale && BalanceReading.Consistent((float)n,n,raw,scale),"Dynamic game precision.");
                }
            }
            Assert(!BalanceReading.Consistent(0f,null,null,100) && BalanceReading.Consistent(null,null,null,100),
                "Missing balance turned into zero.");
            foreach(var pair in new[]{(0,0),(0,-1),(int.MaxValue,100),(int.MinValue,100)})
            {
                try { BalanceReading.FromRaw(pair.Item1,pair.Item2);throw new Exception("Invalid observation."); }
                catch(ArgumentOutOfRangeException){}
            }
        });
        Run("T356 lets a winner edit an over-budget draft without suggesting an unavailable submission",()=>
        {
            var v=NegotiationView();
            var p=new SurrenderPropositionDto{WinnerEmpireIndex=1,LoserEmpireIndex=2,Status="Draft",IsForced=true,
                EmpireToFill=1,WinnerWarScore=12.5f,SubmissionIncluded=true,SubmissionWarCost=25,IncludedDemandCost=10};
            v.Diplomacy.SurrenderPropositions=[p];
            var rel=v.Diplomacy.MajorRelations.First(r=>r.OtherEmpireIndex==2);
            rel.IsAtWar=true;
            rel.AvailableActions=[new(){Action="DeclareSurrender",FailureFlags="NotEnoughWarScore"},
                new(){Action="CancelSurrenderProposition",IsAvailable=true,CanAfford=true}];
            string msg=SurrenderBalance.DraftStatus(v,p);
            Assert(msg.Contains("NotEnoughWarScore") && msg.Contains("vassalize=false") && !msg.Contains("submit=true") &&
                msg.Contains("op=cancel") && msg.Contains("25"),"Offered an unavailable or misleading submission.");
            p.EmpireToFill=2;
            Assert(SurrenderBalance.DraftStatus(v,p)=="","Disclosed an unsubmitted offer.");
        });
        Run("Restored cash keeps the observed T300 city penalty and live training catalog until they change",()=>
        {
            var v=Claim();
            v.Economy.MoneyStock=10000;
            v.Economy.ConsecutiveTurnsInMoneyDeficit=127;
            v.Settlements=[new(){Status="City",SettlementGuid=939,
                StabilityBreakdown=[new(){Label=TreasuryReading.Effect,Gain=-127}],
                AvailableConstructions=[new(){Category="Unit",IsAvailable=true},new(){Category="Unit",IsAvailable=false}]}];
            string text=TreasuryReading.Explain(v);
            Assert(!TreasuryReading.Badge(v.Economy).Contains("BANKRUPT") && text.Contains("#939 -127") &&
                text.Contains("1 available out of 2") && text.Contains("Money now 10000"),"History confused with current money.");
            v.Economy.MoneyStock=-0.001f;
            v.Settlements.Clear();
            Assert(TreasuryReading.Badge(v.Economy).Contains("BANKRUPT") && !TreasuryReading.Explain(v).Contains("#939"),
                "Claimed a penalty after loss of the last city.");
            v.Economy.ConsecutiveTurnsInMoneyDeficit=0;
            Assert(!TreasuryReading.Badge(v.Economy).Contains("BANKRUPT"),"Predicted the turn-end calculation.");
        });
        Run("A JSON decimal scale cannot invalidate T356 consent, but an actual price change must",()=>
        {
            var term=new SurrenderDemandTermDto{DemandIndex=1,MoneyAmount=4200m,DemandGainType="Money",Included=true};
            var draft=new SurrenderPropositionDto{WinnerEmpireIndex=1,LoserEmpireIndex=3,Status="Draft",DemandTerms=[term],
                MoneyRetributionGainPer=30,WinnerWarScore=12.5f};
            string key=SurrenderSelection.Review(draft);
            term.MoneyAmount=System.Text.Json.JsonSerializer.Deserialize<decimal>("4200.0");
            Assert(key==SurrenderSelection.Review(draft),"Trailing decimal zero invalidated consent.");
            term.MoneyAmount=4200.000m;
            Assert(key==SurrenderSelection.Review(draft),"Scale affected decimal.");
            term.MoneyAmount=4200.001m;
            Assert(key!=SurrenderSelection.Review(draft),"Fractional increase lost.");
            term.MoneyAmount=4200m;
            draft.MoneyRetributionGainPer=MathF.BitIncrement(30f);
            Assert(key!=SurrenderSelection.Review(draft),"Binary price change rounded off.");
            draft.MoneyRetributionGainPer=30;
            term.MoneyAmount=null;
            Assert(key!=SurrenderSelection.Review(draft),"Unknown claim equated to known claim.");
        });
        Run("T356 binds active claims independently of the old surrender flag and optional reparations",()=>
        {
            var v=NegotiationView();v.Meta.Turn=356;
            var d=new DemandDto{Index=1,InitiatorEmpireIndex=2,TargetEmpireIndex=1,GrievanceCount=1,MoneyValue=4200,
                TurnCreated=352,Status="Valid",TargetGainType="Money"};
            var term=new SurrenderDemandTermDto{DemandIndex=1,NumberOfGrievances=1,IsObsolete=true,Included=true,
                WarCostPerGrievance=10,DemandGainType="Money"};
            var s=new SurrenderPropositionDto{WinnerEmpireIndex=2,LoserEmpireIndex=1,EmpireToFill=1,Status="Draft",
                MoneyRetributionCount=2,MoneyRetributionGainPer=30,MoneyRetributionIncluded=true,DemandTerms=[term]};
            SurrenderLedger.Bind(v.Meta,s,term,[d]);
            Assert(term.IsObsolete==true && term.CurrentValidity==true && SurrenderLedger.Read(s).KnownDebit==4260 &&
                DiplomaticViewerRules.DemandWarScoreCost(v.Meta,d,[s])==10,"Omitted a valid claim.");
            s.MoneyRetributionIncluded=false;
            string key=SurrenderSelection.Review(s);
            Assert(SurrenderLedger.Read(s).KnownDebit==4200 &&
                SurrenderBalance.Explain(s,1,-15716.515f).Contains("-19916.515") &&
                SurrenderBalance.Explain(s,2).Length==0 && SurrenderBalance.Explain(s,3).Length==0,"Wrong charge or scope.");
            d.MoneyValue=3900;SurrenderLedger.Bind(v.Meta,s,term,[d]);
            Assert(SurrenderSelection.Review(s)!=key,"Changed payment retained consent.");
            d.Status="Invalid";d.ConversionGain=50;SurrenderLedger.Bind(v.Meta,s,term,[d]);
            Assert(term.CurrentValidity==false && term.MoneyAmount==null && term.ConversionGain==50 &&
                SurrenderLedger.Read(s).KnownDebit==null,"Used a stale nominal amount in a total.");
        });
        Run("Surrender money cannot bind duplicate IDs, future claims or different parties",()=>
        {
            var m=NegotiationView().Meta;
            var p=new SurrenderPropositionDto{WinnerEmpireIndex=2,LoserEmpireIndex=1,EmpireToFill=1,Status="Draft"};
            var c=new SurrenderDemandTermDto{DemandIndex=9,DemandGainType="Money",NumberOfGrievances=1,Included=true};
            p.DemandTerms=[c];
            var d=new DemandDto{Index=9,InitiatorEmpireIndex=2,TargetEmpireIndex=1,TargetGainType="Money",GrievanceCount=1,MoneyValue=50,Status="Valid"};
            SurrenderLedger.Bind(m,p,c,[d,d]);
            Assert(!c.CurrentValidity.HasValue && !SurrenderLedger.Read(p).KnownDebit.HasValue,"Duplicate.");
            d.TurnCreated=m.Turn+1;SurrenderLedger.Bind(m,p,c,[d]);
            Assert(c.MoneyAmount==null,"Future demand.");
            d.TurnCreated=0;d.TargetEmpireIndex=3;SurrenderLedger.Bind(m,p,c,[d]);
            Assert(c.MoneyAmount==null,"Wrong payer.");
        });
        Run("T356 separates occupation, captured cities and vassal conflict from city cap and direct wars",()=>
        {
            var v=NegotiationView();
            v.Economy.CityCountingTowardCap=2;v.Economy.CityCounts=new(){OccupiedCityCount=2,CapturedCityCount=0};
            v.Diplomacy.MajorRelations.Add(new(){OtherEmpireIndex=0,IsAtWar=true,WarScoreStatus="Linked"});
            v.Diplomacy.SurrenderPropositions=[new(){WinnerEmpireIndex=2,LoserEmpireIndex=1,EmpireToFill=1,Status="Draft"}];
            var r=new SeatConditions{Seat=1,MinDirectWars=1,MinWars=2,MinLinkedConflicts=1,MinOccupiedCities=2,
                MaxControlledCities=0,MinSurrenderDrafts=1};
            Assert(!OpeningDecisions.Check(r,v).Any() && OccupationReading.Status(v).Contains("occupation=2"),"Occupation misreported.");
            r.MinDirectWars=2;v.Economy.CityCounts=null;
            Assert(OpeningDecisions.Check(r,v).Count()==2,"Linked war credited to a principal or missing counts treated as facts.");
            var city=new SettlementCompleteState{CityFlags="Captured, Capital",OriginalEmpireIndex=3,Status="City",IsAbleToProduce=false};
            Assert(OccupationReading.Captured(city) && !OccupationReading.City(v,city).Contains("E3"),"Unmet origin exposed.");
        });
    }
}
