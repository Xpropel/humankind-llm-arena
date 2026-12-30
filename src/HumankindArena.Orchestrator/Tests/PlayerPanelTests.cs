using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPlayerPanelTests(Action<string, Action> Run)
    {
        Run("Offline views retain v0.6.10 compatibility while the live host checks new action support", () =>
        {
            Assert(PlayerViewBoundary.SupportsProtocol("0.6.10") &&
                   !PlayerViewBoundary.SupportsCurrentInputs("0.6.10") &&
                   !PlayerViewBoundary.SupportsCurrentInputs("0.6.11") &&
                   PlayerViewBoundary.SupportsCurrentInputs("0.6.12") &&
                   !PlayerViewBoundary.SupportsLiveOrders("0.6.12") &&
                   !PlayerViewBoundary.SupportsLiveOrders("0.6.13") && !PlayerViewBoundary.SupportsLiveOrders("0.6.14") &&
                   !PlayerViewBoundary.SupportsLiveOrders("0.6.15") && PlayerViewBoundary.SupportsLiveOrders("0.6.17"), "Live bridge action version gate.");
        });

        Run("Panels11 generic, city and selected live action pages preserve one pagination policy per selection",()=>
        {
            foreach(bool city in new[]{false,true})
            {
                int size=city?14000:32000;
                string full=new string('m',size-1)+"🌐"+new string('x',size)+"\r\nlast";
                var body=new System.Text.StringBuilder();
                Assert(PanelPages.ReadSelection(full,null,out string start,city) &&
                    PanelPages.ReadSelection(full,"1",out string first,city) && start==first &&
                    start.StartsWith("[Panel page 1/") && start.Contains("next page=2"),"First page moved.");
                int page=1;
                for(;page<=8;page++)
                {
                    Assert(PanelPages.ReadSelection(full,page.ToString(),out string part,city),"A listed page failed.");
                    int newline=part.IndexOf('\n');
                    Assert(newline>=0 && part.Length-newline-1<=size && !char.IsHighSurrogate(part[^1]),"Split boundary failed.");
                    body.Append(part[(newline+1)..]);
                    if(!part[..newline].Contains("next page="))break;
                }
                Assert(body.ToString()==full && !PanelPages.ReadSelection(full,(page+1).ToString(),out _,city),
                    "A validated display row was omitted, repeated, or added from outside its selection.");
            }
            string compact=ContinuationPromptBudget.BuildToolSummary("[Panel page 1/1]\\n"+new string('c',3200),900,"view_panel");
            Assert(!compact.Contains("page=1,2") && compact.Contains("only a listed next page"),
                "The compact hint advertised an unobserved page.");
        });
        Run("Panels11 formation menu default and page one match without extra native calls or visibility bypass",()=>
        {
            var v=FieldView();
            var q=FormationRoster.Select(v,false,33)!;
            var menu=new FormationMenu{Selection=q,Frame=q.FromFrame,
                Buttons=Enumerable.Range(0,70).Select(i=>new FormationButton{Name="Observed"+i,Ready=true,
                    MoneyExact=1,UnitCostExact=0,InfluenceExact=0}).ToList()};
            int calls=0;
            ToolProcessOutcome Read(string? page,int seat)=>LiveFormationPanel.ReadAsync(v,seat,v.Meta.Turn,"actions:army:33",page,
                (_,_)=>{calls++;return Task.FromResult<FormationMenu?>(menu);},CancellationToken.None).GetAwaiter().GetResult();
            var initial=Read(null,v.Meta.EmpireIndex);
            var first=Read("1",v.Meta.EmpireIndex);
            Assert(initial.Succeeded && first.Feedback==initial.Feedback && first.Feedback.StartsWith("[Panel page 1/1]") &&
                first.Feedback.Contains("Observed69") && first.Feedback.Length>900 && first.AuditedActions.Count==0 &&
                calls==2,"Live selection omitted rows, duplicated queries or changed text.");
            Assert(Read("2",v.Meta.EmpireIndex).ErrorCode=="InvalidPage" && calls==3 &&
                !Read("2",v.Meta.EmpireIndex+1).Succeeded && calls==3,"A stale or wrong owner inspected a page.");
            menu.Buttons[0].Targets=[new(){Tile=v.Meta.WorldWidth*v.Meta.WorldHeight}];
            var blocked=Read("1",v.Meta.EmpireIndex);
            Assert(!blocked.Succeeded && !blocked.Feedback.Contains("Observed") && !blocked.Feedback.Contains("page 1/"),
                "A hidden target affected even the number of available pages.");
        });
        Run("Panels11 range horizon and page number are independent, no silent page retry",()=>
        {
            var v=FieldView();
            var a=FieldOperationRules.Army(v,33);
            a.Units.ForEach(x=>x.MovementRatio=1);
            int dispatched=0;
            ToolProcessOutcome Read(string? page)=>LiveMovementPanel.ReadAsync(v,v.Meta.EmpireIndex,v.Meta.Turn,"range:33:1",page,
                (q,_)=>{dispatched++;Assert(q.MaxTurns==1,"Page changed search horizon.");
                    return Task.FromResult<MovementRange?>(new(){Selection=q,SandboxFrame=v.Meta.SandboxFrame,
                        RequestStatus="Completed",PathResultStatus="Success",VisibleStops=[1]});},CancellationToken.None).GetAwaiter().GetResult();
            var second=Read("2");
            Assert(!second.Succeeded && second.ErrorCode=="InvalidPage" && second.Feedback.Contains("Omit page") &&
                second.Feedback.Contains("movement horizon") && dispatched==1,"The invalid request was silently redirected.");
            var initial=Read(null);
            Assert(initial.Feedback.StartsWith("[Panel page 1/1]") && initial.Feedback==Read("1").Feedback &&
                dispatched==3 && !EnginePanelInspector.IsRecognizedStaticMilitarySelector("army:33"),
                "Paging changed the selected army or created a new alias.");
        });
        Run("Panel paging preserves text, newlines and surrogate pairs, with no fallback on invalid pages", () =>
        {
            var content = new string('x', PanelPages.PageChars - 1) + "🌐" + new string('y', 700) +
                "\r\n" + new string('z', PanelPages.PageChars*2);
            var recovered = new System.Text.StringBuilder();
            for (int n = 1; n <= 8; n++)
            {
                Assert(PanelPages.TryRead(content, n.ToString(), out string result), "Missing requested page.");
                int headerEnd = result.IndexOf('\n');
                Assert(result.Length <= 900 && headerEnd > 0 && !char.IsHighSurrogate(result[^1]),
                    "Explicit selection must fit the compact budget and preserve Unicode.");
                recovered.Append(result[(headerEnd + 1)..]);
                if (!result[..headerEnd].Contains("next page=")) break;
            }
            Assert(recovered.ToString() == content, "Every character must be retrievable exactly once.");
            foreach (var bad in new[] { "0", "-1", "1234567890123", "2.5", "NaN", "99" })
                Assert(!PanelPages.TryRead(content, bad, out string error) && error.StartsWith("ERROR [InvalidPage]"),
                    "Bad pages must never fall back to the full text.");
        });

        Run("An ordinary page argument reaches another era-tree group without repeating page one",()=>
        {
            var v=FieldView();
            v.Technology.AllTechnologies=Enumerable.Range(0,13).Select(i=>new TechnologyNodeDto{
                DefinitionName=$"Technology_Test_{i:D2}",EraIndex=5,ResearchCost=12}).ToList();
            var ctx=new ToolSessionContext(v.Meta.Turn,v.Meta.EmpireIndex,new(),null!,new ManualRepository(),null!);
            ToolProcessOutcome Read(int page)
            {
                string json=JsonSerializer.Serialize(new{tab="research",targetId="era:5",page});
                return new InspectionAndMetaToolHandler().ExecuteAsync(ctx,new(){Id="read",Name="view_panel",ArgumentsJson=json},
                    TurnToolCatalog.AllSpecs["view_panel"],TurnToolCatalog.ParseArgumentsToStringMap("view_panel",json),
                    v,CancellationToken.None).GetAwaiter().GetResult();
            }
            Assert(Read(1).Feedback.StartsWith("[Panel page 1/3 | next page=2]") &&
                Read(2).Feedback.Contains("Technology_Test_06") && !Read(2).Feedback.Contains("Technology_Test_05") &&
                Read(3).Feedback.Contains("Technology_Test_12") && !Read(4).Succeeded,"T356 research navigation broken.");
            Assert(EnginePanelInspector.InspectPanel(v,"research","era:5:p2").Contains("Technology_Test_06"),
                "Archived selector stopped working.");
            Assert(PanelPages.TryGroup([new string('a',32000)+"b","c"],"2",out string b) && b.EndsWith("\nb") &&
                PanelPages.TryGroup([new string('a',32000)+"b","c"],"3",out string c) && c.EndsWith("\nc"),"Large page lost.");
        });
        Run("Empire standings use global rank even when the player has not met the leader", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.NumberOfMajorEmpires = 4;
            v.Meta.OwnFameRank = 1;
            v.Meta.KnownFameStandings = new() { new() { IsSelf=true, EmpireIndex=0, Rank=1, EmpireName="Self" },
                new() { EmpireIndex=2, Rank=2, EmpireName="Rival" } };
            var info = v.Meta.EmpireInfo;
            info.FameTrend="Positive";
            info.BaselineRank=2;
            info.BaselineTurn=8;
            info.PopulationTotal=33;
            info.ArmyReinforcementCap=5;
            v.Meta.BlockedEmpireActions.Add(new() { ActionTypeName="ExampleLock", FailureFlags="Prohibited" });
            string panel = EnginePanelInspector.InspectPanel(v, "empire", null);
            var (prompt, _) = TurnPromptAssembler.Assemble(v, new ManualRepository());
            Assert(panel.Contains("rank #2") && panel.Contains("baseline #3 at T8") && !panel.Contains("E1 ") &&
                panel.Contains("ExampleLock | Prohibited") && panel.Contains("Population 33") &&
                panel.Contains("reinforcement cap 5") && prompt.Contains("#2 YOU(E0)"),
                "The rank origin cannot depend on whether #1 is among the player's known contacts.");
            info.BaselineTurn = 20;
            Assert(!EnginePanelInspector.InspectPanel(v, "empire", null).Contains("baseline #"), "Ignore a future baseline.");
        });

        Run("Retained notifications use first observation, newest first, even after a frame refresh", () =>
        {
            var v=BuildBaseEra1View();
            v.EventsAndNotifications.RecentNotifications=new()
            {
                new() { Turn=12, FirstSeenTurn=6, Category="Prior", Summary="Older" },
                new() { Turn=12, FirstSeenTurn=12, Category="Local", Priority="High", Status="Read", Summary="Newest" },
                new() { Turn=13, FirstSeenTurn=13, Category="Future", Summary="Undisclosed" }
            };
            string panel=EnginePanelInspector.InspectPanel(v, "notifications", null);
            Assert(panel.IndexOf("T12 |", StringComparison.Ordinal) >= 0 &&
                panel.IndexOf("T6 |", StringComparison.Ordinal) > panel.IndexOf("T12 |", StringComparison.Ordinal) &&
                panel.Contains("High | Read") && !panel.Contains("Undisclosed"), "Unexpected history order or contents.");
            string older=EnginePanelInspector.InspectPanel(v,"notifications","T6");
            Assert(older.Contains("Prior") && !older.Contains("Local"), "Turn filter should use FirstSeenTurn.");
            var (prompt,_) = TurnPromptAssembler.Assemble(v, new ManualRepository());
            Assert(prompt.Contains("Newest") && !prompt.Contains("Undisclosed") && !prompt.Contains("T6 | Prior"),
                "A refreshed notification is not a new event.");
        });

        Run("Own territory panel respects sovereignty, contact, territory zero and conversion timers", () =>
        {
            var v=BuildBaseEra1View();
            v.Meta.NumberOfMajorEmpires=4;
            v.Meta.KnownFameStandings=new() { new() { EmpireIndex=2 } };
            v.Settlements[0].MainTerritoryIndex=0;
            v.Map.ExploredTerritories=new()
            {
                new() { TerritoryIndex=0,OwnerEmpireIndex=0,Name="Home",HasHarbour=true,DominantCultureEmpireIndex=0 },
                new() { TerritoryIndex=3,OwnerEmpireIndex=3,Name="Foreign",HasAirport=true }
            };
            v.CultureAndCivics.TerritoryCulturalSpheres.Add(new()
                { TerritoryIndex=0,TurnsBeforeConversion=2,ConversionDurationTurns=8,ContestantCultureEmpireIndex=2,CanBeInfluenced=true });
            string panel=EnginePanelInspector.InspectPanel(v,"territories","0");
            Assert(panel.Contains("Contender=E2") && panel.Contains("Remaining=2t") && panel.Contains("Duration=8t") &&
                panel.Contains("harbour") && !panel.Contains("Foreign"), "Bad interface for controlled land.");
            v.Meta.KnownFameStandings.Clear();
            Assert(!EnginePanelInspector.InspectPanel(v,"territories",null).Contains("E2") &&
                !EnginePanelInspector.InspectPanel(v,"territories","3").Contains("airport"), "Third-party observation leaked.");
        });

        Run("A selected spawn position is independent of whether a unit of this type can be trained", () =>
        {
            var view=BuildBaseEra1View();
            var city=view.Settlements[0];
            city.Status="City";
            city.UnitSpawnSlots=new() { new() { UnitSpawnType="Land", CanSelectNow=true, IsSelected=true } };
            string Read()=>EnginePanelInspector.InspectPanel(view,"cities",city.SettlementGuid.ToString());
            Assert(!Read().Contains("BuildableUnit="), "Missing availability should not be reported as false.");
            city.UnitSpawnSlots[0].BuildAvailabilityKnown=true;
            Assert(Read().Contains("BuildableUnit=False"),"A selectable pin is not proof of a trainable unit.");
            city.UnitSpawnSlots[0].HasAvailableUnitToBuild=true;
            Assert(Read().Contains("BuildableUnit=True"),"Available units must be shown.");
        });

        Run("City buyout | fractional shortfalls, suspended construction and exact row filters", () =>
        {
            var v=BuildBaseEra1View();
            v.Settlements=v.Settlements.Take(1).ToList();
            var city=v.Settlements[0];
            city.Status="City";
            city.SettlementGuid=928;
            city.AvailableConstructions.Clear();
            city.ConstructionQueue=new() { new() { DefinitionName="Extension_Test", BuyoutMoneyCost=175f, QueueIndex=0 } };
            v.Economy.MoneyStock=174.75f;
            string Query()=>EnginePanelInspector.InspectPanel(v,"cities","928:buyout");
            Assert(Query().Contains("short 0.25") && !ActionAvailabilityEvaluator.EvaluateToolAvailability("city_buyout",v).IsAvailable,
                "An affordable display must not round the missing quarter away.");
            v.Economy.MoneyStock=175;
            Assert(Query().Contains("balance after 0") && ActionAvailabilityEvaluator.EvaluateToolAvailability("city_buyout",v).IsAvailable,
                "Exact balance covers the quote.");
            city.ConstructionQueue[0].FailureFlags="SettlementBesieged";
            Assert(Query().Contains("PAUSED") && !ActionAvailabilityEvaluator.EvaluateToolAvailability("city_buyout",v).IsAvailable,
                "A paused row must not by itself enable a buyout.");
            Assert(!EnginePanelInspector.InspectPanel(v,"cities","999:buyout").Contains("Extension_Test"),"Unmatched city must not fall back to all.");
        });

        Run("The actual model schema and read handler expose each new tab and allow page retrieval", () =>
        {
            var spec=TurnToolCatalog.AllSpecs["view_panel"];
            var v=BuildBaseEra1View();
            var ctx=new ToolSessionContext(12,0,new ArenaMatchConfig(),null!,new ManualRepository(),null!);
            string schema=JsonSerializer.Serialize(spec.OpenAiDefinition);
            foreach (var tab in new[] { "empire","events","trade","notifications","territories" })
            {
                Assert(schema.Contains($"\"{tab}\"") && spec.ParameterNames.Contains("page"), "Missing selector from schema.");
                var json=JsonSerializer.Serialize(new {tab,page=1});
                var call=new LlmToolCall {Id="read",Name="view_panel",ArgumentsJson=json};
                var result=new InspectionAndMetaToolHandler().ExecuteAsync(ctx,call,spec,
                    TurnToolCatalog.ParseArgumentsToStringMap("view_panel",json),v,CancellationToken.None).GetAwaiter().GetResult();
                Assert(result.Succeeded && result.Feedback.StartsWith("[Panel page 1/") &&
                    !result.Feedback.Contains("Unknown tab") && result.AuditedActions.Count==0,"Panel call did not reach its data.");
            }
        });
    }
}
