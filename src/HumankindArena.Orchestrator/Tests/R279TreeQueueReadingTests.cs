using System;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// Test-only. The same test logic builds before and after the optional display change.
public static class R279TreeQueueReadingTests
{
    public static int Run(bool patched)
    {
        int count=0;
        void Check(bool ok,string name)
        {
            if(!ok)throw new InvalidOperationException("R279.tree-value."+name);
            count++;
        }

        var v=new EmpireCompleteHumanView{
            Meta=new(){GameId="game",LoadId="test",Turn=60,EmpireIndex=2,EmpireGuid=400,IsAlive=true,
                BridgeVersion="0.6.20",NumberOfMajorEmpires=4,SandboxFrame=81,SeatObservationSequence=46,
                CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMinutes(5)},
            Economy=new(){FixedPointScale=1000},Technology=new(){QueueObserved=false}};
        var node=new TechnologyNodeDto{DefinitionName="Example_X",LocalizedName="Twin",State="Available",
            PublicEffects=[],PrerequisiteSatisfied=true};
        var next=new TechnologyNodeDto{DefinitionName="Example_Y",LocalizedName="Twin",State="Available",
            PublicEffects=[],PrerequisiteSatisfied=true};
        v.Technology.AllTechnologies=[node,next];
        var q=new TechnologyCompleteState{QueueSource=ResearchVisibility.Department,QueueViewerEmpireIndex=2,
            QueueConstraints=[],ResearchStockSource=ResearchVisibility.Department+".CurrentResourceStock",
            CurrentResearchStock=0,ResearchStockExact=0m,ResearchNet=8,ResearchNetExact=8m,
            Queue=[new(){QueueIndex=0,DefinitionName="Example_X",LocalizedName="Twin",EraIndex=4,
                Cost=100,CostExact=100m,InvestedScience=20,InvestedScienceExact=20m}]};
        Check(ResearchVisibility.TryPublish(v,q,new System.Collections.Generic.Dictionary<string,bool>{
            ["Example_X"]=true,["Example_Y"]=false}),"department");
        node.ResearchCostExact=node.CostExact;
        node.ResearchCost=node.Cost;
        var gauge=new TechnologyGaugeDto{ViewerEmpireIndex=2,Turn=60,SandboxFrame=81,IndexInQueue=0,
            TechnologyDefinitionName="Example_X",ResearchInvestedInPercentExact=.2m,ResearchGainInPercentExact=.08m};
        node.Gauge=gauge;
        var row=new TechnologyTreeNodeDto{DefinitionName="Example_X",IndexInQueue=0,EraIndex=4,State="Available",
            ResearchCostExact=100m,ResearchInvestedInPercentExact=.2m};
        var other=new TechnologyTreeNodeDto{DefinitionName="Example_Y",IndexInQueue=-1,EraIndex=4,State="Available",
            ResearchCostExact=888m,ResearchInvestedInPercentExact=.3m};
        var tree=new AllTechnologiesSnapshotDto{GameId="game",LoadId="test",Turn=60,EmpireIndex=2,
            SandboxFrame=81,Technologies=[other,row]};
        bool Review()=>InspectionAndMetaToolHandler.TreeQueueNeedsReview(v,tree);
        string Timeline()=>EditableQueueToolHandler.FormatLiveResearchQueueTimeline(v);
        string? proof=QueueIdentity.For(v,null);
        string timeline=Timeline();
        Check(proof!=null && timeline.Contains("20/100") && ResearchVisibility.Scoped(v) &&
            ResearchVisibility.GaugeMatches(v,node,gauge) && !Review(),"same-queue");
        row.ResearchCostExact=101m;
        string raw=EnginePanelInspector.FormatTechTreePanel(v,tree);
        Check(raw.Contains("[Q#0]") && raw.Contains("Cost=101") && Review()==patched,"cost-only");
        Check(PanelPages.ReadTreeSelection(raw,null,out string page,Review()) && page.EndsWith(raw,StringComparison.Ordinal)
            && page.Contains("separate read")==patched,"original-numbers-retained");
        Check(page.Contains("costs, ratios, IDs and zero-based slots")==patched && timeline==Timeline() &&
            proof==QueueIdentity.For(v,null),"unchanged-department");
        row.ResearchCostExact=0m;Check(Review()==patched,"observed-zero-cost");
        row.ResearchCostExact=100.001m;
        Check(Review()==patched,"one-tick");
        row.ResearchCostExact=100m;
        row.ResearchInvestedInPercentExact=0m;Check(Review()==patched,"observed-zero-ratio");
        row.ResearchInvestedInPercentExact=.201m;
        Check(Review()==patched,"one-tick-ratio");
        gauge.ViewerEmpireIndex=1;Check(!Review(),"foreign-gauge");gauge.ViewerEmpireIndex=2;
        gauge.SandboxFrame=80;Check(!Review(),"stale-gauge");gauge.SandboxFrame=81;
        gauge.IndexInQueue=1;Check(!Review(),"wrong-slot");gauge.IndexInQueue=0;
        node.Gauge=null!;Check(!Review(),"no-reverse-percentage");node.Gauge=gauge;
        node.State="Locked";Check(!Review(),"different-gauge-state");node.State="Available";
        gauge.ResearchInvestedInPercentExact=.201m;
        Check(!Review() && node.InvestedScienceExact==20m,"published-raw-ratios-only");
        gauge.ResearchInvestedInPercentExact=.2m;
        row.ResearchInvestedInPercentExact=null;
        Check(!Review(),"no-ratio");
        foreach(var n in new decimal?[]{null,-1m,.0001m,2147483.647m,decimal.MaxValue})
        {
            row.ResearchCostExact=n;
            Check(!Review(),"missing-signed-fractional-or-sentinel");
        }
        row.ResearchCostExact=101m;
        v.Economy.FixedPointScale=null;Check(!Review(),"missing-scale");v.Economy.FixedPointScale=1000;
        v.Meta.IsAlive=false;Check(!Review(),"inactive");v.Meta.IsAlive=true;
        v.Meta.EmpireGuid=0;Check(!Review(),"unbound-seat");v.Meta.EmpireGuid=400;
        v.Meta.SeatObservationSequence=null;Check(!Review(),"unbound-clock");v.Meta.SeatObservationSequence=46;
        v.Meta.LoadId=tree.LoadId="";Check(!Review(),"empty-load");v.Meta.LoadId=tree.LoadId="test";
        v.Meta.GameId=tree.GameId="";Check(!Review(),"empty-game");v.Meta.GameId=tree.GameId="game";
        tree.EmpireIndex=0;Check(!Review(),"wrong-seat");tree.EmpireIndex=2;
        tree.GameId="foreign";Check(!Review(),"wrong-game");tree.GameId="game";
        tree.LoadId="old";Check(!Review(),"old-load");tree.LoadId="test";
        tree.Turn=59;Check(!Review(),"other-turn");tree.Turn=60;
        tree.SandboxFrame=80;Check(!Review(),"old-tree");tree.SandboxFrame=82;
        Check(Review(),"later-still-warns");tree.SandboxFrame=81;
        row.ResearchCostExact=100m;
        other.IndexInQueue=0;Check(Review(),"duplicate-position");other.IndexInQueue=-1;
        row.EraIndex=3;Check(Review(),"wrong-era");row.EraIndex=4;
        row.IndexInQueue=-1;Check(Review(),"missing-position");row.IndexInQueue=0;
        Check(!Review() && proof==QueueIdentity.For(v,null) && timeline==Timeline(),"restored");
        string twoPages=new string('A',31900)+"\r\n"+new string('B',3000);
        string merged="";
        for(int i=1;i<=2;i++)
        {
            Check(PanelPages.ReadTreeSelection(twoPages,i.ToString(System.Globalization.CultureInfo.InvariantCulture),out var slice,true),"paged");
            int start=slice.IndexOf('\n')+1,end=slice.IndexOf('\n',start)+1;
            Check(start>0 && end-start==128 && slice.Length-start<=32000 &&
                slice[start..end].Contains("view_panel(tab=\"research\")"),"same-budget");
            merged+=slice[end..];
        }
        Check(merged==twoPages && !PanelPages.ReadTreeSelection(twoPages,"3",out var invalid,true) &&
            !invalid.Contains("separate read"),"no-partial-or-invalid-warning");
        return count;
    }
}
