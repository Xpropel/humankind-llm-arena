using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunResearchInterfaceTests(Action<string, Action> Run)
    {
        Run("R279 distinguish a live research position from a tree slice", () =>
            Assert(R279TreeQueueReadingTests.Run(true) == 42, "Incomplete tree checks."));
        Run("R278 independently timed technology tree positions and paging", () =>
            Assert(R278TreeQueueTests.Run(true) == 27, "Tree position controls did not complete."));
        Run("R279 fallback preserves unavailable, unknown, empty and populated research queues per era", () =>
        {
            const string a="Technology_Era2_Test", b="Technology_Era3_Test";
            var v=new EmpireCompleteHumanView {
                Meta=new() { BridgeVersion="0.6.20",EmpireIndex=1,NumberOfMajorEmpires=4,IsAlive=true,
                    Turn=9,SandboxFrame=35,GameId="game",LoadId="load" },
                Technology=new() { QueueObserved=false,AllTechnologies=[
                    new() { DefinitionName=a,EraIndex=2,State="Available",PublicEffects=[] },
                    new() { DefinitionName=b,EraIndex=3,State="LockedByTechnology",PublicEffects=[] }] }
            };
            var t=v.Technology;
            string Fallback()=>EnginePanelInspector.FormatTechTreePanel(v,null);
            bool Counts(string text,string total,string first,string second)=>
                text.Split('\n').Count(s=>s.TrimEnd('\r').EndsWith("| Queued="+total,StringComparison.Ordinal))==1 &&
                text.Contains("- Era 2: Completed=0, Available=1, Queued="+first+", Locked=0", StringComparison.Ordinal) &&
                text.Contains("- Era 3: Completed=0, Available=0, Queued="+second+", Locked=1", StringComparison.Ordinal);

            foreach (bool? read in new bool?[] { false,null })
            {
                t.QueueObserved=read;
                string state=read==false ? "unavailable" : "unknown";
                string text=Fallback();
                Assert(HumankindArena.PlayerScope.ResearchVisibility.Scoped(v) &&
                    Counts(text,state,state,state) && !text.Contains("Queued=0") &&
                    text.Contains("Current research / Queue: "+state) && text.Contains("- Available now: "),
                    "A readable catalog cannot supply an unread queue count.");
            }

            t.QueueObserved=false;
            t.Queue.Add(new() { DefinitionName=a,EraIndex=2,QueueIndex=0 });
            string stale=Fallback();
            Assert(Counts(stale,"unavailable","unavailable","unavailable") && !stale.Contains("[Q#0]") &&
                t.Queue.Count==1 && t.AllTechnologies[0].IsInQueue==null,
                "Failed read advertised a leftover slot or changed the DTO.");
            t.Queue.Clear();

            const string source=HumankindArena.PlayerScope.ResearchVisibility.Department;
            var empty=new TechnologyCompleteState { QueueSource=source,QueueConstraints=[],
                QueueViewerEmpireIndex=1,ResearchStockSource=source+".CurrentResourceStock" };
            Assert(HumankindArena.PlayerScope.ResearchVisibility.TryPublish(v,empty,
                new Dictionary<string,bool>{{a,false},{b,false}}) &&
                HumankindArena.PlayerScope.ResearchVisibility.Scoped(v),"Empty fixture not published.");
            string clear=Fallback();
            Assert(Counts(clear,"0","0","0") && clear.Contains("Current research / Queue: empty"),
                "Observed empty queue lost its zeroes.");
            t.Queue.Add(new() { DefinitionName=a,EraIndex=2,QueueIndex=0 });
            t.AllTechnologies[0].IsInQueue=true;
            string listed=Fallback();
            Assert(HumankindArena.PlayerScope.ResearchVisibility.Scoped(v) &&
                Counts(listed,"1","1","0") && listed.Contains("[Q#0]") && listed.Contains("[#0]"),
                "A real position or an observed zero disappeared.");
        });
        Run("Technology pages cover the late tree, prerequisite chains and direct successors", () =>
        {
            var view = Batch2BaseView(1);
            var rows = view.Technology.AllTechnologies;
            rows.Clear();
            for (int i = 0; i < 28; i++)
                rows.Add(new()
                {
                    DefinitionName = $"Technology_Test{i:D2}", EraIndex = 6, State = "LockedByEra", Cost = 500,
                    Prerequisites = i > 0 ? new() { $"Technology_Test{i - 1:D2}" } : new()
                });
            string page = EnginePanelInspector.InspectPanel(view, "research", "era:6:p5");
            Assert(page.Contains("Technology_Test27") && !page.Contains("Technology_Test10") &&
                   page.Contains("page 5/5"), "All technologies should be reachable regardless of current era.");
            string detail = EnginePanelInspector.InspectPanel(view, "research", "Technology_Test26");
            Assert(detail.Contains("Technology_Test00") && detail.Contains("Direct successors: Technology_Test27"),
                "Expose indirect prerequisites and downstream research.");
            rows[0].Prerequisites.Add("Technology_Test26");
            Assert(EnginePanelInspector.InspectPanel(view, "research", "Technology_Test26").Length < 5000,
                "A malformed cycle must not recurse indefinitely.");
        });

        Run("Research reverse lookup exposes actions, slots, resources and prohibitions without inferring map positions", () =>
        {
            var view = Batch2BaseView(2);
            view.Technology.AllTechnologies = new()
            {
                new() { DefinitionName = "Technology_Done", EraIndex = 2, State = "Completed",
                    UnlockedArmySlots = { "Era2" }, UnlockedActions = { "TestAction" }, UnlockedBy = { "TestAction" },
                    DefinitionEffects = ["Prohibits action: LegacyAction"], ExactUnlocks = { "Resource: Iron (Resource_Iron)" } },
                new() { DefinitionName = "Technology_Unrelated", EraIndex = 1, State = "Available" }
            };
            foreach (string key in new[] { "TestAction", "army slot", "Iron", "LegacyAction" })
            {
                string page = EnginePanelInspector.InspectPanel(view, "research", $"unlock:{key}");
                Assert(page.Contains("Technology_Done") && page.Contains("Action: TestAction") &&
                       page.Contains("Army slot: Era2") && page.Contains("Prohibits action: LegacyAction") &&
                       !page.Contains("Technology_Unrelated"), "Every recorded unlock must resolve to the granting tech.");
            }
            view.Technology.AllTechnologies.Clear();
            Assert(!EnginePanelInspector.InspectPanel(view, "research", "unlock:Iron").Contains("Technology_Done"),
                "Lookup cannot reuse a global technology cache.");
        });

        Run("Science timing reads the matching current UI row and never invents a rate when Science stops", () =>
        {
            var view = Batch2BaseView(1);
            view.Technology.Queue = new() { new() { DefinitionName = "Technology_Test", Cost = 90, TurnsRemainingEstimate = 9000 } };
            view.Economy.ResearchNet = 0;
            view.Meta.EmpireInfo = new() { CurrentTechnologyInfo = new()
            {
                TechnologyDefinitionName = "Technology_Other", IndexInQueue = 0, NumberOfRemainingResearchTurn = 7
            } };
            string[] Surfaces() => new[] { Batch2Prompt(view), EnginePanelInspector.InspectPanel(view, "research", null),
                                           EditableQueueToolHandler.FormatLiveResearchQueueTimeline(view) };
            foreach (var text in Surfaces())
                Assert(text.Contains("ETA unavailable") && !text.Contains("9000"), "Ignore stale estimates and mismatched UI rows.");
            view.Meta.EmpireInfo.CurrentTechnologyInfo.TechnologyDefinitionName = "Technology_Test";
            foreach (var text in Surfaces())
                Assert(text.Contains("UI ETA 7t"), "The viewer's current technology ETA takes precedence.");
        });

        Run("Civic dependency panel separates required, forbidden and mutually exclusive laws and reports the viewer choice", () =>
        {
            var view = Batch2BaseView(2);
            view.CultureAndCivics.Civics = new()
            {
                new() { DefinitionName = "Civics_TestParent", ActiveChoiceName = "Civics_Test_Choice02" },
                new() { DefinitionName = "Civics_TestChild", RequiredCivic = "Civics_TestParent",
                    RequiredChoices = { "Civics_Test_Choice01" }, ForbiddenCivic = "Civics_TestBlock",
                    ForbiddenChoices = { "Civics_TestBlock_Choice01" }, MutuallyExclusiveCivic = "Civics_TestMutex" }
            };
            foreach (var key in new[] { "requirements", "Civics_TestChild" })
            {
                string panel = EnginePanelInspector.InspectPanel(view, "civics", key);
                Assert(panel.Contains("Requires Civics_TestParent") && panel.Contains("Civics_Test_Choice01") &&
                       panel.Contains("yours: Civics_Test_Choice02") && panel.Contains("Forbidden by Civics_TestBlock") &&
                       panel.Contains("Mutually exclusive with Civics_TestMutex"), "Show definition conditions and current state separately.");
            }
            view.CultureAndCivics.Civics.RemoveAt(1);
            Assert(EnginePanelInspector.InspectPanel(view, "civics", "requirements").Contains("No civic dependency links supplied"),
                "Old snapshots cannot assert the absence of prerequisites.");
        });
    }
}
