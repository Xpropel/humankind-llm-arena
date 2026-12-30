using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunExactInvestor17Tests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView View()
        {
            var v=FieldView();
            v.EraAndCulture.AffinityOrientation="Merchant";
            v.Economy.InfluenceStock=100000f;
            v.Economy.InfluenceStockExact=100000.002m;
            v.Economy.Resources=[new(){Name="Tungsten",MapResourceName="Resource47",HasAppeared=true}];
            v.Map.ExploredHexTiles[0].ResourceDepositIndex=43;
            v.Map.ExploredTerritories=[new(){TerritoryIndex=1,OwnerEmpireIndex=2,ExploredResourceDeposits=[
                new(){TerritoryIndex=1,OwnerEmpireIndex=2,DepositIndex=43,TileIndex=0,ResourceName="Resource47",
                    HasExtractor=true,ExtractorStateKnown=true,IsRansacked=false}]}];
            v.EraAndCulture.PowerInvestor=new()
            {
                ViewerEmpireIndex=1,Turn=v.Meta.Turn,CompletedInvestments=0,FailureFlags="None",
                Stock=10,StockExact=10m,Threshold=10,ThresholdExact=10m,InfluenceCost=100000f,InfluenceCostExact=100000.002m,
                Deposits=[new(){ViewerEmpireIndex=1,OwnerEmpireIndex=2,TileIndex=0,DepositIndex=43,Resource="Resource47",
                    Outcome="InvestInOtherMajorExtractor",FailureFlags="None",AffinityFlags="None",
                    InfluenceCost=100000f,InfluenceCostExact=100000.002m,MoneyGain=100000f,MoneyGainExact=100000.003m,
                    OwnerMoneyGain=0,OwnerMoneyGainExact=0m,TradeRoads=0,TradeRoadsExact=0m}]
            };
            return v;
        }
        static GameActionCommandDto? Order(EmpireCompleteHumanView v)=>
            SimulationOrderToolHandler.TranslateToBridgeCommand("review","develop_deposit",new(){{"op","invest"},{"x","0"},{"y","0"}},v).Cmd;

        Run("Merchant spending compares the native price with the exact balance even when both Singles are equal",()=>
        {
            var v=View();
            var x=v.EraAndCulture.PowerInvestor;
            var q=x.Deposits.Single();
            var cmd=Order(v)!;
            Assert(PowerInvestorRules.Match(v,cmd.Parameters)==q && InvestmentPanel.Render(v).Contains("cost 100000.002"),"Exact funds unavailable.");
            v.Economy.InfluenceStockExact=100000.001m;
            Assert(Order(v)==null && InvestmentPanel.Format(v,q).Contains("100000.001"),"Rounded balance authorized the purchase.");
            v.Economy.InfluenceStockExact=null;
            Assert(Order(v)==null,"A rounded mirror replaced the missing stock of an exact quote.");
            v.Economy.InfluenceStockExact=100001m;
            q.InfluenceCostExact=100000.003m;
            Assert(Order(v)==null,"Tile and meter disagree below Single precision.");
            x.InfluenceCostExact=q.InfluenceCostExact;
            Assert(Order(v)!=null && PowerInvestorRules.Match(v,cmd.Parameters)==null,"Stale review accepted a repriced investment.");
        });

        Run("Merchant native rewards and meter readings are bound to their individual quote",()=>
        {
            var v=View();
            var x=v.EraAndCulture.PowerInvestor;
            var q=x.Deposits.Single();
            var text=InvestmentPanel.Format(v,q);
            Assert(text.Contains("own Money +100000.003") && text.Contains("owner Money 0") && text.Contains("trade roads 0"),"Zero or precise gain lost.");
            var copy=JsonSerializer.Deserialize<PowerInvestorDto>(JsonSerializer.Serialize(x))!;
            string review=PowerInvestorRules.Review(x,q);
            Assert(review==PowerInvestorRules.Review(copy,copy.Deposits.Single()),"Portable quote changed in JSON.");
            foreach (var set in new Action[]
            {
                ()=>x.StockExact+=0.001m,()=>x.ThresholdExact+=0.001m,()=>q.MoneyGainExact-=0.001m,
                ()=>q.OwnerMoneyGainExact=null,()=>q.TradeRoadsExact=1,()=>q.LifetimeGainExact=0,()=>q.PatronageGainExact=1
            })
            {
                string old=PowerInvestorRules.Review(x,q);
                set();
                Assert(PowerInvestorRules.Review(x,q)!=old,"One exact value changed without invalidating the review.");
            }
            q.Outcome="BuildExtractorForOtherMajor";
            Assert(InvestmentPanel.Benefits(q)=="","Unwritten buyout rewards were displayed.");
            foreach (var outcome in new[]{"BuildExtractorForMinorFaction","InvestInMinorExtractor"})
            {
                q.Outcome=outcome;
                q.PatronageGainExact=0.125m;
                var benefits=InvestmentPanel.Benefits(q);
                Assert(benefits.Contains("Patronage +0.125") && benefits.Contains("Lifetime 0") &&
                    !benefits.Contains("Money") && !benefits.Contains("roads"),"A minor quote inherited cash or roads.");
            }
        });

        Run("An unobserved investment counter, price or failure state does not imply availability",()=>
        {
            var v=View();
            var x=v.EraAndCulture.PowerInvestor;
            var q=x.Deposits.Single();
            Assert(new PowerInvestorDto() is { CompletedInvestments:null, FailureFlags:null } &&
                new InvestmentQuoteDto() is { AffinityFlags:null, FailureFlags:null, Outcome:null },"A DTO manufactures readings.");
            x.CompletedInvestments=null;
            Assert(Order(v)==null && InvestmentPanel.Render(v).Contains("used unknown"),"Missing counter became zero.");
            x.CompletedInvestments=0;
            x.InfluenceCost=q.InfluenceCost=null;
            x.InfluenceCostExact=q.InfluenceCostExact=null;
            Assert(Order(v)==null && InvestmentPanel.Render(v).Contains("cost unknown"),"A missing price became free.");
            x.InfluenceCostExact=q.InfluenceCostExact=0;
            Assert(Order(v)!=null && InvestmentPanel.Render(v).Contains("cost 0 Influence"),"Engine zero not accepted.");
            q.FailureFlags=null!;
            Assert(Order(v)==null && InvestmentPanel.Benefits(q)=="" && InvestmentPanel.Format(v,q).Contains("unknown"),"Unknown failure status passed.");
            q.FailureFlags="None";
            q.AffinityFlags=null!;
            Assert(Order(v)==null,"An unknown affinity flag passed.");
        });

        Run("Merchant receipts require one observed activation and preserve fractional net change",()=>
        {
            var b=View();
            var a=View();
            a.Meta.SandboxFrame++;
            a.EraAndCulture.PowerInvestor.Deposits.Clear();
            a.EraAndCulture.PowerInvestor.FailureFlags="ActionNotReady";
            a.EraAndCulture.PowerInvestor.InfluenceCost=null;
            a.EraAndCulture.PowerInvestor.InfluenceCostExact=null;
            b.Economy.MoneyStock=a.Economy.MoneyStock=100000f;
            b.Economy.MoneyStockExact=100000.001m;
            a.Economy.MoneyStockExact=100000.002m;
            var cmd=Order(b)!;
            (OrderOutcomeKind Outcome,string Feedback) Check()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,
                new(){OrderResponse="Valid",OrderType="OrderResourceDepositInvestment",Succeeded=true},b,a);
            a.EraAndCulture.PowerInvestor.CompletedInvestments=null;
            Assert(Check().Outcome!=OrderOutcomeKind.Applied,"Unread activation counted.");
            a.EraAndCulture.PowerInvestor.CompletedInvestments=2;
            Assert(Check().Outcome!=OrderOutcomeKind.Applied,"Two activations credited as one.");
            a.EraAndCulture.PowerInvestor.CompletedInvestments=1;
            var result=Check();
            Assert(result.Outcome==OrderOutcomeKind.Applied && result.Feedback.Contains("net Money change 0.001") &&
                result.Feedback.Contains("quoted 100000.002"),"Rounded or inferred receipt.");
        });
    }
}
