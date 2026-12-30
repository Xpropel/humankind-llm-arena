using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// Pure DTOs, no provider, server, game event, file or live order. Run(true) also checks 02.
public static class R278TreeQueueTests
{
    static readonly string[] Ids = ["Example_X", "Example_Y", "Example_Z"];
    static EmpireCompleteHumanView Input(bool ai = false)
    {
        var v = new EmpireCompleteHumanView {
            Meta = new() { GameId="game",LoadId="load",EmpireGuid=2,EmpireIndex=1,NumberOfMajorEmpires=4,
                IsAlive=true,BridgeVersion="0.6.20",Turn=56,SandboxFrame=70,SeatObservationSequence=3,
                CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMinutes(10) },
            Technology = new() { QueueObserved=false, AllTechnologies=Ids.Select(key=>new TechnologyNodeDto {
                DefinitionName=key,LocalizedName="Shared title",State="Available",PublicEffects=[],
                PrerequisiteSatisfied=true }).ToList() }
        };
        string source=ai?ResearchVisibility.Ai:ResearchVisibility.Department;
        var q=new TechnologyCompleteState { QueueSource=source, QueueViewerEmpireIndex=1,
            QueueConstraints=ai?null!:new List<ResearchQueueLink>(),
            ResearchStockSource=source+".CurrentResourceStock",ResearchNetExact=80m,ResearchNet=80,
            CurrentResearchStock=0 };
        for(int i=0;i<2;i++) q.Queue.Add(new() { QueueIndex=i,DefinitionName=Ids[i],EraIndex=i+4,
            Cost=100,CostExact=100m,InvestedScience=0,InvestedScienceExact=0 });
        if(!ResearchVisibility.TryPublish(v,q,ai?null!:Ids.ToDictionary(k=>k,k=>k!=Ids[2],StringComparer.Ordinal))
           || !ResearchVisibility.Scoped(v))throw new InvalidOperationException("Fixture");
        return v;
    }

    static AllTechnologiesSnapshotDto Tree()=>new(){
        GameId="game",LoadId="load",EmpireIndex=1,Turn=56,SandboxFrame=70,
        // Listing order differs from position. X and Y cost the same.
        Technologies=[new(){ DefinitionName=Ids[1],EraIndex=5,IndexInQueue=1,State="Available",ResearchCostExact=100m },
            new(){ DefinitionName=Ids[0],EraIndex=4,IndexInQueue=0,State="Available",ResearchCostExact=100m },
            new(){ DefinitionName=Ids[2],EraIndex=6,IndexInQueue=-1,State="Available" }]
    };

    public static int Run(bool checkAiSource = false)
    {
        int count=0;
        void Check(bool value,string name){
            if(!value)throw new InvalidOperationException("R278.tree."+name);
            count++;
        }
        var v=Input();
        bool Review(AllTechnologiesSnapshotDto? tree)=>InspectionAndMetaToolHandler.TreeQueueNeedsReview(v,tree);
        var t=Tree();
        string baseline=EditableQueueToolHandler.FormatLiveResearchQueueTimeline(v);
        string? binding=QueueIdentity.For(v,null);
        Check(binding!=null && !Review(t),"position-order");
        t.Technologies[0].IndexInQueue=0; t.Technologies[1].IndexInQueue=1;
        string body=EnginePanelInspector.FormatTechTreePanel(v,t);
        Check(body.Contains("[Q#0]") && body.Contains("[Q#1]") && Review(t),"same-frame-swap");
        Check(PanelPages.ReadTreeSelection(body,null,out var selected,Review(t)) &&
            selected.Contains("view_panel(tab=\"research\")") && selected.EndsWith(body,StringComparison.Ordinal),"keep-values");
        Check(binding==QueueIdentity.For(v,null) && baseline==EditableQueueToolHandler.FormatLiveResearchQueueTimeline(v),
            "selection-unchanged");
        t=Tree(); t.Technologies[0].IndexInQueue=-1; Check(Review(t),"prefix");
        t=Tree(); t.Technologies[1].IndexInQueue=1; Check(Review(t),"duplicate-slot");
        t=Tree(); t.Technologies[2].IndexInQueue=3; Check(Review(t),"slot-gap");
        t=Tree(); t.Technologies[0].EraIndex=4; Check(Review(t),"era");
        t=Tree(); t.Technologies[2].DefinitionName=Ids[1].ToLowerInvariant(); Check(Review(t),"alias");
        t=Tree(); t.SandboxFrame=71; Check(Review(t),"later-frame-same-positions");
        t=Tree(); t.SandboxFrame=69; Check(!Review(t),"stale-tree-falls-back");
        t=Tree(); t.EmpireIndex=2;
        Check(!Review(t) && !EnginePanelInspector.FormatTechTreePanel(v,t).Contains("[live /tech-tree]"),"other-seat");
        t=Tree(); t.GameId="other"; Check(!Review(t),"other-game");
        t=Tree(); t.LoadId="other"; Check(!Review(t),"other-load");
        t=Tree(); t.Turn++; Check(!Review(t) && !Review(null),"wrong-turn-absent");
        v.UnavailableSections.Add("Domain5.Technology"); Check(Review(Tree()),"incomplete-input");
        v=Input(); v.Technology.QueueObserved=false; Check(Review(Tree()),"no-authority");
        v=Input(true); Check(Review(Tree()),"ai");
        if(checkAiSource){
            string label=ResearchQueueTiming.Source(v.Technology);
            Check(label.Contains("AI snapshot") && label.Contains("Count, order and investment may lag after edits") &&
                  !label.Contains("Science department"),"fallback-label");
            Check(ResearchQueueTiming.Source(Input().Technology)==" | Science department","department-label");
        }
        string longText=new string('A',31900)+"\r\n"+new string('B',3000);
        Check(PanelPages.ReadSelection(longText,null,out var prior,false) &&
              PanelPages.ReadTreeSelection(longText,"1",out var normal,false) && normal==prior,"ordinary-unchanged");
        string rebuilt="";
        for(int n=1;n<=2;n++){
            Check(PanelPages.ReadTreeSelection(longText,n.ToString(System.Globalization.CultureInfo.InvariantCulture),
                out var slice,true),"page");
            int header=slice.IndexOf('\n')+1, end=slice.IndexOf('\n',header)+1;
            Check(header>0 && end>header && slice.Length-header<=32000 &&
                slice[header..end].Contains("view_panel(tab=\"research\")"),"page-budget");
            rebuilt+=slice[end..];
        }
        Check(rebuilt==longText,"all-content");
        Check(!PanelPages.ReadTreeSelection(longText,"3",out var err,true) &&
            err.StartsWith("ERROR [InvalidPage]",StringComparison.Ordinal) && !err.Contains("separate read"),"no-false-note");
        return count;
    }
}
