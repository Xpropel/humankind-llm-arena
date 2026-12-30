using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunScienceCensus20Tests(Action<string,Action> run)
    {
        RunScienceGauge20Tests(run);
        static EmpireCompleteHumanView Tree()
        {
            var v=TacticalView(1);
            v.Meta.NumberOfMajorEmpires=4;
            v.Meta.BridgeVersion="0.6.20";
            v.Technology=new()
            {
                QueueObserved=true,QueueViewerEmpireIndex=1,QueueSource=ResearchVisibility.Department,
                ResearchStockSource=ResearchVisibility.Department+".CurrentResourceStock",QueueConstraints=[],
                CompletedCount=1,AvailableCount=0,AllTechnologiesResearched=true,
                AllTechnologies=[new(){DefinitionName="Technology_Era6_A",EraIndex=6,State="Completed",IsInQueue=false}]
            };
            return v;
        }
        static string Summary(EmpireCompleteHumanView v) =>
            EnginePanelInspector.FormatResearchCompactSummary(v)+"\n"+
            EnginePanelInspector.FormatResearchSelectableMenu(v)+"\n"+
            EnginePanelInspector.InspectPanel(v,"research",null)+"\n"+
            EnginePanelInspector.InspectPanel(v,"research","era:6");

        run("Research55: native completion reaches player menus without inferring an economic rule",()=>
        {
            var v=JsonSerializer.Deserialize<EmpireCompleteHumanView>(JsonSerializer.Serialize(Tree()))!;
            string text=Summary(v);
            Assert(ResearchVisibility.Scoped(v) && text.Contains("Native tree completion=True") &&
                text.Contains("All technologies researched (1/1 listed)") &&
                text.Contains("All technologies researched (1/1 completed)") &&
                text.Contains("1/1 listed technologies completed in this era") &&
                !text.Contains("Science has no further tech sink"),text);
        });
        run("Research55: omitted, stale, partial or cross-seat readings never certify the whole tree",()=>
        {
            Action<EmpireCompleteHumanView>[] corrupt=[
                v=>v.Technology.AllTechnologiesResearched=null,
                v=>v.Technology.AllTechnologiesResearched=false,
                v=>v.Technology.QueueObserved=false,
                v=>v.Technology.AvailableCount=1,
                v=>v.Technology.QueueViewerEmpireIndex=0,
                v=>v.Technology.QueueSource=ResearchVisibility.Ai,
                v=>v.Technology.AllTechnologies[0].IsInQueue=null,
                v=>v.Technology.AllTechnologies.Add(v.Technology.AllTechnologies[0]),
                v=>v.UnavailableSections.Add("Domain5.Technology")
            ];
            foreach(var edit in corrupt)
            {
                var v=Tree();
                edit(v);
                var text=Summary(v);
                Assert(!text.Contains("All technologies researched") && !text.Contains("Native tree completion=True") &&
                    !text.Contains("no further tech sink") && text.Contains("completion=unknown"),text);
            }
        });
        run("Research55: a native false is preserved when available is really zero but a technology is locked",()=>
        {
            var v=Tree();
            v.Technology.AllTechnologiesResearched=false;
            v.Technology.AllTechnologies.Add(new(){DefinitionName="Technology_Era6_B",EraIndex=6,
                State="LockedByTechnology",IsInQueue=false});
            string text=Summary(v);
            Assert(ResearchVisibility.Scoped(v) && text.Contains("Native tree completion=False") &&
                text.Contains("EngineAvailable=`0`") &&
                !text.Contains("All technologies researched"),text);
            v.Technology.AllTechnologiesResearched=true;
            Assert(!ResearchVisibility.Scoped(v),"A contradicted native flag escaped validation.");
        });
        run("Research55: a complete subset in one era cannot certify another era or change old recordings",()=>
        {
            var v=Tree();
            v.Technology.AllTechnologiesResearched=null;
            v.Technology.AvailableCount=1;
            Assert(!Summary(v).Contains("All technologies researched"),"Unobserved row was treated as complete.");
            v.Meta.BridgeVersion="0.6.19";
            v.Technology.AvailableCount=0;
            Assert(Summary(v).Contains("All technologies researched (1/1 completed"),"Legacy recording lost its old label.");
        });
        run("Research55: CompletedCount counts visible completed technologies after Visibility filter and triple-binds with EmpireInfo",()=>
        {
            string extractor=V065Code("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs");
            string census=V065Source("src/HumankindLLMBridge/Extractors/ScienceCensusFacts.cs");
            Assert(!extractor.Contains("me.CompletedTechnologyCount",StringComparison.Ordinal) &&
                extractor.Contains("t.CompletedCount = 0;",StringComparison.Ordinal) &&
                extractor.Contains("int completedVisible = 0;",StringComparison.Ordinal) &&
                extractor.Contains("t.CompletedCount = completedVisible;",StringComparison.Ordinal),
                "SocietyWondersEventsExtractor.cs must count visible completed technologies instead of reading unfiltered me.CompletedTechnologyCount.");
            int visIdx=extractor.IndexOf("TechnologyDefinition.VisibilityFlags.TechnologyScreen",StringComparison.Ordinal);
            int incIdx=extractor.IndexOf("completedVisible++",StringComparison.Ordinal);
            int assignIdx=extractor.IndexOf("t.CompletedCount = completedVisible;",StringComparison.Ordinal);
            int availIdx=extractor.IndexOf("ReadAvailableTechnologyCount(view,me)",StringComparison.Ordinal);
            Assert(visIdx>0 && incIdx>visIdx && assignIdx>incIdx && availIdx>assignIdx,
                "completedVisible must be incremented strictly after the Visibility filter and assigned before ReadAvailableTechnologyCount.");
            Assert(census.Contains("ui.ResearchedTechnologiesCount!=t.CompletedCount",StringComparison.Ordinal) &&
                census.Contains("t.AllTechnologies.Count(n=>n.State==\"Completed\")!=ui.ResearchedTechnologiesCount",StringComparison.Ordinal),
                "ScienceCensusFacts.cs must triple-bind CompletedCount, AllTechnologies completed rows, and EmpireInfo.ResearchedTechnologiesCount.");
        });
    }
}
