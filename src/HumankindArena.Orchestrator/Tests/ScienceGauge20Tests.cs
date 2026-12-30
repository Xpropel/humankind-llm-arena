using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunScienceGauge20Tests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Frame()
        {
            var v=TacticalView(2);
            var m=v.Meta;
            m.BridgeVersion="0.6.20";
            m.IsAlive=true;
            m.NumberOfMajorEmpires=4;
            m.Turn=58;m.SandboxFrame=301;
            var t=v.Technology=new(){QueueObserved=true,QueueConstraints=[],ResearchNetExact=155.937m,
                QueueSource=ResearchVisibility.Department,QueueViewerEmpireIndex=2,ResearchStockSource=ResearchVisibility.Department+".CurrentResourceStock"};
            for(int i=0;i<3;i++)
            {
                string name="Technology_Era3_Test"+i;
                decimal invested=i==1?0:71;
                var node=new TechnologyNodeDto{DefinitionName=name,State="Available",EraIndex=3,CostExact=80m,
                    InvestedScienceExact=invested,IsInQueue=i!=2, Gauge=new(){
                        TechnologyDefinitionName=name,ViewerEmpireIndex=2,Turn=58,SandboxFrame=301,
                        IndexInQueue=i!=2?i:null,ResearchInvestedInPercentExact=i==1?0:.887m,ResearchGainInPercentExact=1.949m}};
                t.AllTechnologies.Add(node);
                if(i!=2)t.Queue.Add(new(){QueueIndex=i,DefinitionName=name,EraIndex=3,CostExact=80m,
                    InvestedScienceExact=invested});
            }
            return v;
        }

        run("SR36 research tree and current technology header agree on native gauge units", () =>
        {
            var view = Frame();
            view.Meta.GameId = "scope";
            view.Meta.LoadId = "load";
            var node = view.Technology.AllTechnologies[0];
            view.Meta.EmpireInfo = new();
            var header = new CurrentTechnologyInfoDto
            {
                TechnologyDefinitionName = node.DefinitionName, TechnologyEraIndex = node.EraIndex,
                TechnologyState = node.State, ResearchCostExact = node.CostExact,
                ResearchInvestedInPercentExact = node.Gauge.ResearchInvestedInPercentExact,
                ResearchGainInPercentExact = node.Gauge.ResearchGainInPercentExact
            };
            ResearchVisibility.PublishHead(view, view.Meta.EmpireIndex, header);
            var banner = string.Join("\n", V065FollowupRenderFacts.BuildEmpireInfoExtraLines(view.Meta.EmpireInfo, false, view));
            Assert(banner.Contains("Invested=88.7%") && banner.Contains("Gain=194.9%"), "Header control lost gauge ratios " + banner);
            var snapshot = new AllTechnologiesSnapshotDto
            {
                GameId = view.Meta.GameId, LoadId = view.Meta.LoadId, Turn = view.Meta.Turn,
                EmpireIndex = view.Meta.EmpireIndex, SandboxFrame = view.Meta.SandboxFrame,
                Technologies = [new()
                {
                    DefinitionName = node.DefinitionName, State = node.State, IndexInQueue = 0, EraIndex = node.EraIndex,
                    ResearchCostExact = node.CostExact, ResearchInvestedInPercentExact = node.Gauge.ResearchInvestedInPercentExact,
                    ResearchGainInPercentExact = node.Gauge.ResearchGainInPercentExact
                }]
            };
            var copy = JsonSerializer.Deserialize<AllTechnologiesSnapshotDto>(JsonSerializer.Serialize(snapshot))!;
            foreach (var source in new string?[] { null, EnginePanelInspector.TechTreeSidecarFileName })
            {
                string panel = EnginePanelInspector.FormatTechTreePanel(view, copy, source);
                Assert(panel.Contains("Invested=88.7% | Gain=194.9%") && panel.Contains("[Q#0]") &&
                    !panel.Contains("Invested=0.89%"), "Tree disagrees with current research banner " + panel);
            }
        });

        run("SR36 tree keeps signed and sub-percent gauges, nulls and unidentified scientists distinct", () =>
        {
            var v = Frame();
            v.Meta.KnownFameStandings = [new() { EmpireIndex = 2, IsSelf = true }, new() { EmpireIndex = 1 }];
            var source = new AllTechnologiesSnapshotDto
            {
                GameId = v.Meta.GameId, LoadId = v.Meta.LoadId, Turn = v.Meta.Turn,
                EmpireIndex = v.Meta.EmpireIndex, SandboxFrame = v.Meta.SandboxFrame,
                Technologies = [new()
                {
                    DefinitionName = "Technology_RatioControl", State = "Available", IndexInQueue = -1,
                    ResearchInvestedInPercentExact = .00001m, ResearchGainInPercentExact = -.12345m,
                    HasUnidentifiedContributor = true, KnownContributorEmpireIndices = [1, 3]
                }]
            };
            var row = source.Technologies[0];
            string panel = EnginePanelInspector.FormatTechTreePanel(v, source);
            Assert(panel.Contains("Invested=0.001% | Gain=-12.345%") && panel.Contains("Contributors: E1 + unidentified") &&
                !panel.Contains("E3"), "Lost gauge precision or exposed an unmet contributor " + panel);
            row.ResearchInvestedInPercentExact = null;
            row.ResearchGainInPercentExact = 0;
            panel = EnginePanelInspector.FormatTechTreePanel(v, source);
            Assert(panel.Contains("Invested=unknown | Gain=0%"), "Explicit zero and absent reading conflated");
            source.EmpireIndex = 3;
            Assert(!EnginePanelInspector.FormatTechTreePanel(v, source).Contains("Technology_RatioControl"),
                "Wrong-seat snapshot leaked into research tree");
        });

        run("Research55: queued tail and detached investment retain raw fixed-point technology screen ratios",()=>
        {
            var v=JsonSerializer.Deserialize<EmpireCompleteHumanView>(JsonSerializer.Serialize(Frame()))!;
            string overview=EnginePanelInspector.InspectPanel(v,"research",null);
            string tail=EnginePanelInspector.InspectPanel(v,"research","Technology_Era3_Test1");
            string detached=EnginePanelInspector.InspectPanel(v,"research","Technology_Era3_Test2");
            Assert(ResearchVisibility.Scoped(v) && overview.Contains("invested=0, gain input=1.949") &&
                tail.Contains("invested=0, gain input=1.949") && detached.Contains("invested=0.887, gain input=1.949") &&
                !tail.Contains("invested=0.887") && !detached.Contains("0.8875"),
                "Gauges lost, rounded, re-derived or attached to another item: "+overview+"\n"+tail+"\n"+detached);
        });
        run("Research55: an unqueued, completed, stale or foreign gauge cannot masquerade as the queued observation",()=>
        {
            Action<EmpireCompleteHumanView,TechnologyNodeDto,TechnologyGaugeDto>[] edits=[
                (v,n,g)=>g.ViewerEmpireIndex=1, (v,n,g)=>g.Turn--, (v,n,g)=>g.SandboxFrame++,
                (v,n,g)=>g.TechnologyDefinitionName="Technology_Era3_Test0", (v,n,g)=>g.IndexInQueue=0,
                (v,n,g)=>g.ResearchInvestedInPercentExact=null, (v,n,g)=>g.ResearchGainInPercentExact=null,
                (v,n,g)=>n.IsInQueue=false, (v,n,g)=>n.State="Completed", (v,n,g)=>v.Technology.Queue[1].CostExact++,
                (v,n,g)=>v.Technology.QueueViewerEmpireIndex=0, (v,n,g)=>v.Technology.QueueSource=ResearchVisibility.Ai,
                (v,n,g)=>v.Technology.ResearchNetExact=null, (v,n,g)=>v.Technology.AllTechnologies.Add(n)
            ];
            foreach(var edit in edits)
            {
                var v=Frame();
                var n=v.Technology.AllTechnologies[1];
                edit(v,n,n.Gauge);
                Assert(!ResearchVisibility.Scoped(v) && ResearchQueueTiming.Gauge(v,n)=="",
                    "Mismatched, stale or incomplete gauge accepted.");
            }
            var unqueued=Frame();
            var detached=unqueued.Technology.AllTechnologies[2];
            detached.Gauge.ResearchInvestedInPercentExact=0m;
            Assert(!ResearchVisibility.Scoped(unqueued),"An invisible detached investment was published.");
        });
        run("Research55: header conflicts cannot overwrite a newer gauge, unknown ratios are never computed",()=>
        {
            var v=Frame();
            var n=v.Technology.AllTechnologies[0];
            v.Meta.EmpireInfo=new();
            var header=new CurrentTechnologyInfoDto{TechnologyDefinitionName=n.DefinitionName,TechnologyEraIndex=3,
                TechnologyState=n.State,ResearchCostExact=80,ResearchInvestedInPercentExact=0m,ResearchGainInPercentExact=1.949m};
            ResearchVisibility.PublishHead(v,2,header);
            Assert(v.Meta.EmpireInfo.CurrentTechnologyInfo==null,"A stale banner survived a newer technology window.");
            header.ResearchInvestedInPercentExact=.887m;
            ResearchVisibility.PublishHead(v,2,header);
            Assert(v.Meta.EmpireInfo.CurrentTechnologyInfo==header,"Corroborated banner was discarded.");
            n.Gauge=null;
            Assert(ResearchQueueTiming.Gauge(v,n)=="","The client manufactured an unseen ratio.");
        });
        run("Research55: 0.6.20 Scoped enforces HeadNode and parent bindings for root techs and rejects forged empty prerequisite lists",()=>
        {
            static EmpireCompleteHumanView RootFrame()
            {
                var v=Frame();
                var n=v.Technology.AllTechnologies[0];
                n.Prerequisites=[];
                n.PrerequisiteSatisfied=true;
                v.Meta.EmpireInfo=new();
                var header=new CurrentTechnologyInfoDto{TechnologyDefinitionName=n.DefinitionName,TechnologyEraIndex=3,
                    TechnologyState=n.State,ResearchCostExact=80m,ResearchInvestedInPercentExact=.887m,
                    ResearchGainInPercentExact=1.949m};
                ResearchVisibility.PublishHead(v,2,header);
                return v;
            }
            var valid=RootFrame();
            var h0=valid.Meta.EmpireInfo.CurrentTechnologyInfo!;
            Assert(h0.PrerequisiteTechnologyNames is { Count:0 } && ResearchVisibility.Scoped(valid),
                "Valid 0.6.20 root technology with verified empty PrerequisiteTechnologyNames failed Scoped.");

            // Mutating era, state, cost, or gauge ratios on the 0.6.20 header must fail Scoped even for root techs ([] or null).
            Action<EmpireCompleteHumanView>[] headerEdits=[
                v=>v.Meta.EmpireInfo.CurrentTechnologyInfo.TechnologyEraIndex=4,
                v=>v.Meta.EmpireInfo.CurrentTechnologyInfo.TechnologyState="LockedByEra",
                v=>v.Meta.EmpireInfo.CurrentTechnologyInfo.ResearchCostExact=81m,
                v=>v.Meta.EmpireInfo.CurrentTechnologyInfo.ResearchInvestedInPercentExact=0m,
                v=>v.Meta.EmpireInfo.CurrentTechnologyInfo.ResearchGainInPercentExact=0m
            ];
            foreach(var edit in headerEdits)
            {
                var v=RootFrame();
                edit(v);
                Assert(!ResearchVisibility.Scoped(v),"Corrupted 0.6.20 root-tech header escaped HeadNode guard.");
                v.Meta.EmpireInfo.CurrentTechnologyInfo.PrerequisiteTechnologyNames=null;
                Assert(!ResearchVisibility.Scoped(v),"Corrupted 0.6.20 null-prereq header escaped HeadNode guard.");
            }

            // Forging [] when node.Prerequisites is non-empty must fail Scoped.
            var nonEmpty=RootFrame();
            nonEmpty.Technology.AllTechnologies[0].Prerequisites=["Technology_Era3_Test1"];
            nonEmpty.Meta.EmpireInfo.CurrentTechnologyInfo.PrerequisiteTechnologyNames=[];
            Assert(!ResearchVisibility.Scoped(nonEmpty),"Forged [] prerequisite list bypassed non-empty node prerequisites.");

            // Forging [] when node.PrerequisiteSatisfied == null must fail Scoped, while null remains valid.
            var unknownPrereq=RootFrame();
            unknownPrereq.Technology.AllTechnologies[0].PrerequisiteSatisfied=null;
            unknownPrereq.Meta.EmpireInfo.CurrentTechnologyInfo.PrerequisiteTechnologyNames=[];
            Assert(!ResearchVisibility.Scoped(unknownPrereq),"Forged [] prerequisite list accepted with PrerequisiteSatisfied==null.");
            unknownPrereq.Meta.EmpireInfo.CurrentTechnologyInfo.PrerequisiteTechnologyNames=null;
            Assert(ResearchVisibility.Scoped(unknownPrereq),"Valid 0.6.20 header with PrerequisiteTechnologyNames==null was rejected.");
        });
    }
}
