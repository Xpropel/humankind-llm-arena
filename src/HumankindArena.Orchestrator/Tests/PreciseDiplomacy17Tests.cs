using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPreciseDiplomacy17Tests(Action<string,Action> Run,Func<EmpireCompleteHumanView> View)
    {
        // 32768.000 and 32768.001 are the same Single but different native prices.
        Run("17 precision binds all reviewed trade amounts and keeps link upkeep separate from the empire",()=>
        {
            var v=View();
            v.Economy.TradeUpkeepExact=null;
            v.Economy.TradeUpkeep=null;
            var r=v.Diplomacy.MajorRelations.Single(x=>x.OtherEmpireIndex==2);
            var et=r.ExternalTrade=new TradePartnerStateDto
            {
                RoadStatus="Active",TradeFailureFlags="None",IsLuxuryTradeAllowed=true,
                CurrentUpkeep=32768,CurrentUpkeepExact=32768.001m,BaseUpkeep=110000,BaseUpkeepExact=110000.001m,
                IncreaseResourceUpkeep=0,IncreaseResourceUpkeepExact=0,
                Offers=[new(){ResourceType="Resource01",ResourceName="Resource01",MoneyCost=32768,MoneyCostExact=32768.001m}]
            };
            string Quote()=>TradeSelection.Review(et,new(){{"resourceType","Resource01"},{"count","1"},{"otherEmpireIndex","2"}});
            string trade=EnginePanelInspector.InspectPanel(v,"trade","2");
            string dip=EnginePanelInspector.InspectPanel(v,"diplomacy","2");
            Assert(trade.Contains("Current=32768.001/t") && trade.Contains("Base=110000.001/t") &&
                trade.Contains("AddType=0/t") && dip.Contains("NextNewTypeLinkUpkeep=`0/t`") &&
                EnginePanelInspector.IsSaneTradeUpkeep(110000) && EnginePanelInspector.ExactTotalTradeUpkeep(v)==null,
                "A zero or large link quote was suppressed or became an empire total. "+trade);
            string first=Quote();
            et.CurrentUpkeepExact=32768;
            Assert(first.Length>0 && Quote()!=first,"A changed maintenance fee reused an earlier quote.");
            et.CurrentUpkeepExact=32768.001m;
            et.Offers[0].MoneyCostExact=32768m;
            Assert(Quote()!=first,"Changing the exact price without changing the Single did not invalidate the quote.");
            Assert(DiplomacyNumbers.Read(null,float.MaxValue)==null && DiplomacyNumbers.Read(null,float.NaN)==null &&
                DiplomacyNumbers.Read(null,-1)==null,"Invalid or unrepresentable fees became real charges.");
        });

        Run("17 precision distinguishes a counter from a proposal and preserves signed war readings",()=>
        {
            var v=View();
            var r=v.Diplomacy.MajorRelations.Single(x=>x.OtherEmpireIndex==2);
            r.PendingAgreementProposition=new(){Category="Economical",Status="Countered",SignerEmpireIndex=1,
                InitiatorEmpireIndex=2,TurnProposed=v.Meta.Turn,Bribe=32768,BribeExact=32768.001m};
            var a=r.PendingAgreementProposition;
            string Sign()=>BilateralOrderRules.Reply(1,r,"SignAgreement");
            decimal? Price()=>DiplomaticViewerRules.SigningMoneyExact(1,r,"SignAgreement");
            string quote=Sign();
            Assert(Price()==32768.001m && quote.Length>0,"A counter was rounded or misclassified.");
            a.BribeExact=32768;
            Assert(Sign()!=quote,"Counter amount changed without a new review.");
            a.BribeExact=null;a.Bribe=null;
            Assert(Price()==null && Sign()=="" && BilateralOrderRules.Reply(1,r,"IgnoreAgreement")!="",
                "Missing counter became free or prevented declining it.");
            a.Status="Proposed";a.BribeExact=32768.001m;a.Bribe=32768;
            Assert(Price()==0,"An optional counter price became a signing charge.");
            var action=new DiplomaticActionOptionDto{HasWarSupportPreview=true,MyWarSupportGain=-1,OtherWarSupportGain=0};
            r.MyCurrentWarScoreExact=-1;r.TheirCurrentWarScoreExact=0;
            Assert(EnginePanelInspector.DiplomaticSupport(action)=="-1" &&
                EnginePanelInspector.DiplomaticSupport(action,true)=="0" && EnginePanelInspector.CurrentWarScore(r)=="-1/0",
                "A real negative or zero was treated as absent.");
            action.MyWarSupportGain=null;
            Assert(EnginePanelInspector.DiplomaticSupport(action)=="unknown","Missing preview became zero.");
        });

        Run("17 precision keeps surrender claims, reparation totals and order review in sync",()=>
        {
            var v=View();
            var d=new DemandDto{InitiatorEmpireIndex=1,TargetEmpireIndex=2,Index=3,TurnCreated=4,
                GrievanceCount=2,TargetGainType="Money"};
            var s=new SurrenderPropositionDto{WinnerEmpireIndex=1,LoserEmpireIndex=2,EmpireToFill=1,IsForced=true,
                EditorSlot="ForcedOtherToSurrenderProposition",Status="None",MoneyRetributionIncluded=true,
                MoneyRetributionCount=2,MoneyRetributionGainPer=32768,MoneyRetributionGainPerExact=32768.001m,
                DemandTerms=[new(){DemandIndex=3,CurrentValidity=true,NumberOfGrievances=2,DemandGainType="Money",
                    WarCostPerGrievance=32768,WarCostPerGrievanceExact=32768.001m}]};
            decimal? Claim()=>DiplomaticViewerRules.DemandWarScoreCostExact(v.Meta,d,[s]);
            Assert(Claim()==65536.002m && SurrenderLedger.Read(s).KnownDebit==65536.002m,
                "An installment or a demand was rounded before multiplication.");
            string quote=SurrenderSelection.Review(s);
            s.DemandTerms[0].WarCostPerGrievanceExact=32768;
            Assert(Claim()==65536m && SurrenderSelection.Review(s)!=quote,"Demand changed without invalidating review.");
            d.Status="Invalid";d.GrievanceType="Trespassing";d.ConversionGain=32768;d.ConversionGainExact=32768.001m;
            SurrenderLedger.Bind(v.Meta,s,s.DemandTerms[0],[d]);
            quote=SurrenderSelection.Review(s);
            Assert(s.DemandTerms[0].ConversionGainExact==32768.001m,"An obsolete claim lost its replacement quote.");
            d.ConversionGainExact=32768m;
            SurrenderLedger.Bind(v.Meta,s,s.DemandTerms[0],[d]);
            Assert(SurrenderSelection.Review(s)!=quote,"The replacement quote changed without invalidating review.");
            s.DemandTerms[0].CurrentValidity=true;
            s.MoneyRetributionGainPer=null;s.MoneyRetributionGainPerExact=null;
            s.DemandTerms[0].WarCostPerGrievanceExact=decimal.MaxValue;
            Assert(SurrenderLedger.Read(s).KnownDebit==null && Claim()==null,"Unknown or overflowing charge was treated as payable.");
        });

        Run("17 precision preserves original whole numbers in monetary demands and grievances",()=>
        {
            var v=View();
            var d=new DemandDto{Index=1,InitiatorEmpireIndex=2,TargetEmpireIndex=1,Status="Valid",TurnCreated=v.Meta.Turn,
                TargetGainType="Money",GrievanceCount=2,MoneyValue=16777216,MoneyValueExact=16777217};
            string Review()=>DemandBundle.Review(v.Meta,[d],2,"AcceptDemands");
            string Text()=>EnginePanelInspector.FormatGrievanceOrDemandGainSummary("Money",null,-1,d.MoneyValue,v,
                moneyValueExact:d.MoneyValueExact);
            string quote=Review();
            Assert(DemandBundle.Amount(d)==33554434m && Text().Contains("16777217") && quote.Length>0,
                "The integer price lost a unit through a Single conversion.");
            d.MoneyValueExact=16777216;
            Assert(Review()!=quote && DemandBundle.Amount(d)==33554432m,"An adjacent integer reused approval.");
            d.MoneyValueExact=0;d.MoneyValue=0;
            Assert(DemandBundle.Amount(d)==0 && Text().Contains("Money=`0`"),"Zero demand was hidden.");
            d.MoneyValueExact=null;d.MoneyValue=null;
            Assert(DemandBundle.Amount(d)==null && Text().Contains("unknown") &&
                DemandBundle.Unit(float.MaxValue,null)==null,"Missing or oversized demand became payable.");
        });

        Run("17 precision keeps sender balances private and shows only observed minor costs",()=>
        {
            var v=View();
            var g=new GiftPropositionDto{InitiatorEmpireIndex=2,OtherEmpireIndex=1,GiftPropositionIndex=3,
                Status="Proposed",MoneyCurrent=1,MoneyExact=1,InfluenceExact=0};
            v.Diplomacy.PendingGifts=[g];
            Assert(!DiplomaticViewerRules.HasPrivateDiplomacyRows(v),"A received gift with private limits absent was rejected.");
            g.MoneyMaxExact=32768.001m;
            Assert(DiplomaticViewerRules.HasPrivateDiplomacyRows(v) &&
                !EnginePanelInspector.InspectPanel(v,"diplomacy","2").Contains("32768"),
                "The recipient can learn the sender's exact balance.");
            g.IsInitiator=true;g.InitiatorEmpireIndex=1;g.OtherEmpireIndex=2;
            Assert(EnginePanelInspector.InspectPanel(v,"diplomacy","2").Contains("MoneyMax=32768.001"),"Own gift limit lost precision.");
            var minor=new MinorFactionRelationDto{MyPatronageShareExact=0.00001m,MyPatronageStockExact=32768.001m,
                PatronageGroups=[new(){Level=1,RequiredStock=1,RequiredShareExact=0.00001m}],
                InvestmentTiers=[new(){Currency="Money",Tier="Low",CostExact=32768.001m,PatronageGainExact=-1},
                    new(){Currency="Money",Tier="High",PatronageGainExact=0}]};
            string panel=EnginePanelInspector.FormatMinorPatronagePanelDetail(minor,32768,32768.001m);
            Assert(panel.Contains("Money/Low 32768.001 => -1") && panel.Contains("Money/High unknown => 0") &&
                panel.Contains("Share>=0.001%") && panel.Contains("YourInfluenceStock=`32768.001`") &&
                DiplomacyNumbers.Share(minor)=="0.001%" && DiplomacyNumbers.Patronage(minor)==32768.001m,
                "The panel changed a live tier's cost, gain or share. "+panel);
        });
    }
}
