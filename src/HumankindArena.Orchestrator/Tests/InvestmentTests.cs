using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunInvestmentTests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView View(bool later=false,int owner=1)
        {
            var v=FieldView();
            if (later)v.Meta.SandboxFrame++;
            v.EraAndCulture.AffinityOrientation="Merchant";
            v.Economy.InfluenceStock=10.625f;
            v.Economy.Resources=[new(){MapResourceName="Resource47",Name="Tungsten",HasAppeared=true}];
            v.Map.ExploredHexTiles[0].ResourceDepositIndex=43;
            v.Map.ExploredHexTiles[0].ResourceDepositName="Resource47";
            v.Map.ExploredTerritories=[new(){TerritoryIndex=1,OwnerEmpireIndex=owner,ExploredResourceDeposits=[
                new(){TerritoryIndex=1,OwnerEmpireIndex=owner,DepositIndex=43,TileIndex=0,ResourceName="Resource47",HasExtractor=true,ExtractorStateKnown=true,IsRansacked=false}]}];
            v.EraAndCulture.PowerInvestor=new(){ViewerEmpireIndex=1,Turn=127,CompletedInvestments=3,Stock=5,Threshold=5,
                FailureFlags="None",InfluenceCost=10.625f,Deposits=[new(){ViewerEmpireIndex=1,DepositIndex=43,TileIndex=0,
                    OwnerEmpireIndex=owner,Outcome=owner==1?"InvestInMyExtractor":"InvestInOtherMajorExtractor",
                    Resource="Resource47",AffinityFlags="None",FailureFlags="None",InfluenceCost=10.625f,MoneyGain=26.1f}]};
            return v;
        }
        static GameActionCommandDto? Act(EmpireCompleteHumanView v)=>
            SimulationOrderToolHandler.TranslateToBridgeCommand("mine","develop_deposit",new(){{"op","invest"},{"x","0"},{"y","0"}},v).Cmd;
        static bool Applied(EmpireCompleteHumanView b,EmpireCompleteHumanView a,GameActionCommandDto cmd,string order="OrderResourceDepositInvestment")=>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,
                new(){OrderResponse="Valid",OrderType=order,Succeeded=true},b,a).Outcome==OrderOutcomeKind.Applied;
        Run("Investor quote uses this tile and actual resource definition with a fractional price",()=>
        {
            var v=View();var x=v.EraAndCulture.PowerInvestor;
            Assert(Act(v)?.Parameters["depositIndex"]=="43" && Act(v)?.Parameters["buyout"]=="false" &&
                InvestmentPanel.Render(v).Contains("Tungsten") && InvestmentPanel.Render(v).Contains("10.625"),"Exact quote lost.");
            var deposit = v.Map.ExploredTerritories.Single().ExploredResourceDeposits.Single();
            deposit.IsRansacked=null;
            Assert(Act(v)==null,"Unknown ransack state should not prove a current investment quote.");
            deposit.IsRansacked=false;
            v.Economy.InfluenceStock=10.624f;
            Assert(Act(v)==null,"Rounding granted an unaffordable action.");
            v.Economy.InfluenceStock=100;
            x.FailureFlags="ActionNotReady";x.InfluenceCost=null;x.Deposits.Clear();
            Assert(Act(v)==null && !InvestmentPanel.Render(v).Contains("· 0 Influence"),"Unknown quote became free.");
        });
        Run("A later investment after T35 returns the observed shared meter and flags for either tool name",()=>
        {
            var v=View(true);
            var x=v.EraAndCulture.PowerInvestor;
            x.FailureFlags="ActionNotReady";x.CompletedInvestments=1;
            x.InfluenceCost=null;x.InfluenceCostExact=null;x.Stock=0;x.StockExact=0;x.Threshold=2.5f;x.ThresholdExact=2.5m;
            x.Deposits.Clear();v.Economy.InfluenceStock=99;v.Economy.InfluenceStockExact=99;
            string Message()=>SimulationOrderToolHandler.TranslateToBridgeCommand("deposit","develop_deposit",
                new(){{"op","invest"},{"x","0"},{"y","0"}},v).Error??"";
            var message=Message();
            Assert(message.Contains("ActionNotReady") && message.Contains("0/2.5") && message.Contains("uses=1") &&
                message.Contains("stock 99") && message.Contains("cost unknown") && message==InvestmentPanel.Unavailable(v,0) &&
                !message.Contains("Tungsten") && Act(v)==null,"Native cooldown or missing quote misreported.");
            x.ViewerEmpireIndex=2;
            Assert(!Message().Contains("ActionNotReady") && !Message().Contains("stock 99"),"Foreign meter disclosed.");
            x.ViewerEmpireIndex=1;v.UnavailableSections.Add("Domain3.Economy");
            Assert(!Message().Contains("meter="),"Incomplete balance surfaced as a quote.");
        });
        Run("Current merchant banner amount belongs to its failure and supplies no future readiness turn",()=>
        {
            var v=View();
            var x=v.EraAndCulture.PowerInvestor;
            x.Deposits.Clear();
            x.FailureFlags="ActionNotReady"; x.InfluenceCost=x.Stock=null;
            x.StockExact=2.25m; x.ThresholdExact=2.5m;
            var state=v.EraAndCulture.AffinityStatus;
            state["FailureFlags"]=x.FailureFlags;
            state["InvestmentFailureAmount"]="0";
            string Show()=>InvestmentPanel.Summary(v);
            Assert(Show().Contains("banner amount 0") && !Show().Contains("until ready") &&
                !Show().Contains("Ready Turn") && !Show().Contains("cooldown") &&
                InvestmentPanel.Render(v).Contains("banner amount 0"),"The native amount was promoted to a clock.");
            state["InvestmentFailureAmount"]="2147483647";
            Assert(!Show().Contains("banner amount"),"A missing banner became a number.");
            state["InvestmentFailureAmount"]="1";
            state["FailureFlags"]="None";
            Assert(!Show().Contains("banner amount"),"Mismatched eligibility inherited a banner.");
            state["FailureFlags"]=x.FailureFlags;
            x.StockExact=null;
            Assert(!Show().Contains("banner amount"),"A missing meter inherited a banner.");
            x.StockExact=2.25m;x.ViewerEmpireIndex=2;
            Assert(!Show().Contains("banner amount"),"Foreign merchant banner disclosed.");
        });
        Run("Power Investor never reveals foreign improvements obscured by fog or a missing resource unlock",()=>
        {
            var v=View(owner:2);
            Assert(Act(v)!=null,"Known foreign investment unavailable.");
            v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";
            Assert(!PowerInvestorRules.Scoped(v) && !InvestmentPanel.Render(v).Contains("Tungsten") && Act(v)==null,
                "Foreign investment leaked through fog.");
            v=View(owner:3);
            Assert(!PowerInvestorRules.Scoped(v),"Unmet empire quote.");
            v=View();
            v.Economy.Resources[0].HasAppeared=false;
            Assert(!PowerInvestorRules.Scoped(v) && Act(v)==null,"Unrevealed deposit quoted.");
        });
        Run("A foreign investment requires one consistent visible site before quoting or issuing",()=>
        {
            static void NoForeignQuote(EmpireCompleteHumanView v)
            {
                Assert(!PowerInvestorRules.Scoped(v) && PowerInvestorRules.Deposit(v,0)==null &&
                    !InvestmentPanel.Render(v).Contains("Tungsten") && Act(v)==null,"Unverified foreign deposit.");
            }
            var disabled=View(owner:2);
            disabled.Map.ExploredHexTiles=null!;
            NoForeignQuote(disabled);
            var legacy=View(owner:2);
            legacy.Map.ExploredHexTiles[0].ResourceDepositName="";
            Assert(PowerInvestorRules.Scoped(legacy) && Act(legacy)!=null,
                "An absent optional hex label must not override the territory and exact deposit ID.");
            var ambiguous=View(owner:2);
            ambiguous.Map.ExploredHexTiles.Add(ambiguous.Map.ExploredHexTiles[0]);
            NoForeignQuote(ambiguous);
            var stale=View(owner:2);
            stale.Map.ExploredHexTiles[0].ResourceDepositName="Resource99";
            NoForeignQuote(stale);
            var conflicting=View(owner:2);
            conflicting.Map.ExploredHexTiles.Add(new(){TileIndex=1,Column=1,Row=0,ResourceDepositIndex=43});
            NoForeignQuote(conflicting);
            var samePoint=View(owner:2);
            samePoint.Map.ExploredHexTiles.Add(new(){TileIndex=1,Column=0,Row=0,ResourceDepositIndex=88});
            NoForeignQuote(samePoint);
            var visible=View(owner:2);
            Assert(PowerInvestorRules.Scoped(visible) && Act(visible)!=null,"Single visible foreign quote unavailable.");
            var own=View();
            own.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";
            Assert(PowerInvestorRules.Scoped(own) && PowerInvestorRules.Deposit(own,0)!=null && Act(own)!=null,
                "Own independently known deposit disappeared with the hex.");
        });
        Run("T23 shows only the investor tooltip, including what the resource owner receives, and binds both amounts",()=>
        {
            var v=View(owner:2);var q=v.EraAndCulture.PowerInvestor.Deposits.Single();
            q.OwnerMoneyGain=26.125f;q.TradeRoads=0;q.MoneyGain=47.025f;
            var text=InvestmentPanel.Render(v);var cmd=Act(v)!;
            Assert(text.Contains("47.025") && text.Contains("owner Money +26.125") && text.Contains("trade roads 0"),"Incomplete tooltip.");
            q.OwnerMoneyGain=0;
            Assert(PowerInvestorRules.Match(v,cmd.Parameters)==null,"Ignored a different bilateral effect.");
            q.OwnerMoneyGain=null;q.MoneyGain=null;q.FailureFlags="ResourceNotDiscovered";q.Outcome="";
            Assert(Act(v)==null && InvestmentPanel.Unavailable(v,0).Contains("extraction is locked"),"Missing locked reason.");
        });
        Run("Investment requires own use counter and an unchanged, reviewed order on this deposit",()=>
        {
            var b=View();var a=View(true);var cmd=Act(b)!;
            a.Economy.InfluenceStock=0;a.Economy.MoneyStock+=26.1f;
            Assert(!Applied(b,a,cmd),"Treasury drift alone counted.");
            a.EraAndCulture.PowerInvestor.CompletedInvestments++;
            Assert(Applied(b,a,cmd),"Own activation was not credited.");
            cmd.Parameters["depositIndex"]="42";
            Assert(!Applied(b,a,cmd),"Another deposit was credited.");
            cmd.Parameters["depositIndex"]="43";b.EraAndCulture.PowerInvestor.Deposits[0].MoneyGain=25;
            Assert(!Applied(b,a,cmd),"Changed quote accepted.");
        });
        Run("Merchant buyout confirms construction on the selected tile",()=>
        {
            var b=View();var a=View(true);
            b.Map.ExploredTerritories[0].ExploredResourceDeposits[0].HasExtractor=false;
            b.EraAndCulture.PowerInvestor.Deposits[0].Outcome="BuildExtractorForMe";
            var cmd=Act(b)!;
            a.EraAndCulture.PowerInvestor.CompletedInvestments++;
            const string buy="OrderResourceDepositInvestmentBuyout";
            Assert(cmd.Parameters["buyout"]=="true" && Applied(b,a,cmd,buy) && !Applied(b,a,cmd),"Wrong order type.");
            a.Map.ExploredTerritories[0].ExploredResourceDeposits[0].HasExtractor=false;
            Assert(!Applied(b,a,cmd,buy),"Claimed an extractor never observed.");
        });
        Run("Compact investment rows use one appeared resource key with optional labels",()=>
        {
            var v=View();
            v.Map.HexTilesIncluded=false;
            v.Map.ExploredHexTiles.Clear();
            var rows=v.Economy.Resources;
            rows[0].Name="";
            rows.Add(new(){MapResourceName="Resource99",HasAppeared=true});
            Assert(Act(v)!=null && InvestmentPanel.Render(v).Contains("Resource47"),
                "A missing label hid a distinct resource ID.");
            rows[0].Name=" ";
            Assert(Act(v)==null,"A whitespace-only display label was trusted.");
            rows[0].Name="Tungsten";
            rows.Insert(0,new(){Name="Unrevealed",MapResourceName="Resource47",HasAppeared=false});
            Assert(!PowerInvestorRules.Scoped(v) && Act(v)==null && !InvestmentPanel.Render(v).Contains("Unrevealed"),
                "A hidden resource with the same key appeared on the compact panel.");
            rows.RemoveAt(0);
            rows[1].Name="Tungsten";
            Assert(Act(v)==null,"Another resource used the same display label.");
            rows[1].Name="Resource47";
            Assert(Act(v)==null,"A different display label shadowed the resource key.");
            rows.RemoveAt(1);
            Assert(Act(v)!=null && InvestmentPanel.Render(v).Contains("Tungsten"),
                "A fresh valid render used an earlier rejection.");
        });
        Run("Fogged deposit receipts distinguish own records from current tile visibility",()=>
        {
            var b=View();var a=View(true);
            b.Map.ExploredTerritories[0].ExploredResourceDeposits[0].HasExtractor=false;
            b.EraAndCulture.PowerInvestor.Deposits[0].Outcome="BuildExtractorForMe";
            var cmd=Act(b)!;
            a.EraAndCulture.PowerInvestor.CompletedInvestments++;
            var hex=a.Map.ExploredHexTiles[0];
            hex.TerritoryIndex=1;
            hex.VisibilityState="ExploredFogged";
            var t=new GameActionResultDto{OrderResponse="Valid",OrderType="OrderResourceDepositInvestmentBuyout",Succeeded=true};
            var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,t,b,a);
            Assert(result.Outcome==OrderOutcomeKind.Applied &&
                result.Feedback.Contains("Own deposit now reports an extractor") &&
                !result.Feedback.Contains("Extractor now visible"),"An owned ledger was described as direct sight.");
        });
        Run("Outpost purchase requires the exact camp, tile and extractor definition",()=>
        {
            var b=View();var a=View(true);
            var d=new DepositDevelopmentOptionDto{DepositIndex=43,TileIndex=0,TerritoryIndex=1,ResourceName="Resource47",
                CanDevelopNow=true,ExtractionUnlocked=true,IsInSettlementCatalog=true,IsAvailable=true,CanAffordInfluence=true,
                InfluenceTotalCost=10.625f,ExtractorDefinitionName="Extractor_A"};
            b.Settlements=[new(){SettlementGuid=217,Status="Camp",DepositDevelopmentOptions=[d]}];
            a.Settlements=[new(){SettlementGuid=217,Status="Camp",Districts=[new(){TileIndex=0,DefinitionName="Extractor_B"}]}];
            b.Map.ExploredTerritories[0].SettlementGuid=217;
            b.Map.ExploredHexTiles[0].TerritoryIndex=1;
            var cmd=new GameActionCommandDto{ActionId="extractor",ActionType="buyout_available_construction",Parameters=new() {
                {"settlementGuid","217"},{"constructibleName","Extractor_A"},{"tileIndex","0"},{"currency","Influence"},
                {"review",OutpostPurchase.Review(1,127,217,d,"Influence")}}};
            const string buy="OrderBuyoutAvailableConstruction";
            a.Economy.InfluenceStock=0;
            var proof=NativeBuyoutTicket17(b,cmd,841,"Extractor_A",0,buy);
            bool Confirmed()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,proof,b,a).Outcome==OrderOutcomeKind.Applied;
            Assert(!Confirmed(),"Different extractor counted.");
            a.Settlements[0].Districts[0].DefinitionName="Extractor_A";
            Assert(!Applied(b,a,cmd,buy),"Tile alone proved the purchase.");
            Assert(Confirmed(),"Exact tile not counted.");
            b.Settlements[0].Status="City";
            Assert(!Confirmed(),"City used as camp.");
        });
    }
}
