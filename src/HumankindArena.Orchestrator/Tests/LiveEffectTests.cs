using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunLiveEffectTests(Action<string, Action> Run)
    {
        RunCultureCard20Tests(Run);
        RunSocietyTooltip20Tests(Run);
        RunCurrentLegacy20Tests(Run);
        Run("Engine effects are re-evaluated per menu read with choice, city, conditions, costs and no shared writes", () =>
        {
            var view = CivicComparisonView();
            view.Meta.SandboxFrame = 18;
            var city = view.Settlements.First();
            var item = new AvailableConstructionDto { DefinitionName = "Infrastructure_B" };
            city.AvailableConstructions.Add(item);
            view.Religion.Tenets.Add(new() { DefinitionName = "Tenet_B", TierIndex = 2 });
            view.WondersAndProjects.ArtificialWonders.Add(new() { DefinitionName = "Wonder_B" });
            int calls = 0;
            ToolProcessOutcome Inspect(string tab, string selector, string kind, string expectedContext = "")
                => LiveEffectPanel.ReadAsync(view, view.Meta.EmpireIndex, tab, "effects:" + selector, null, (viewer, request, _) =>
                {
                    Assert(viewer == view.Meta.EmpireIndex && request.DefinitionType == kind &&
                           request.ContextCityId == expectedContext && request.ContextArmyId == "",
                           "Incorrect live definition viewer or context.");
                    if (kind == "civic")
                        Assert(request.DefinitionName == "Civics_Justice01" && request.ChoiceName == selector, "Choice lost.");
                    return Task.FromResult<DefinitionInspectionDto?>(new()
                    {
                        ViewerEmpireIndex = viewer, Turn = view.Meta.Turn, GameId = view.Meta.GameId, LoadId = view.Meta.LoadId,
                        SandboxFrame = view.Meta.SandboxFrame, ContextCityId = request.ContextCityId,
                        DefinitionType = kind, DefinitionName = request.DefinitionName, ChoiceName = request.ChoiceName,
                        Succeeded = true, Source = "Engine", Warnings = { "FirstOwnerEffectsNotIncluded" },
                        Groups = { new() { ConditionIndex = 0, ConditionHeader = "<b>Coastal</b>",
                            EffectLines = { $"Yield#{++calls}" }, CostModifierLines = { "Discount" } } }
                    });
                }, CancellationToken.None).GetAwaiter().GetResult();

            var choice = Inspect("civics", "Civics_Justice01_Choice01", "civic");
            Assert(choice.Succeeded && choice.Feedback.Contains("Condition: Coastal | Yield#1") &&
                   choice.Feedback.Contains("Cost modifier: Condition: Coastal | Discount") &&
                   !choice.Feedback.Contains("<b>") && ReferenceEquals(choice.UpdatedView, view), "Effect condition or cost lost.");
            Assert(Inspect("religion", "Tenet_B", "tenet").Feedback.Contains("Tier 2"), "Tenet effects missing.");
            Assert(Inspect("wonders", "Wonder_B", "constructible").Feedback.Contains("FirstOwnerEffectsNotIncluded"),
                "An incomplete wonder preview lost its warning.");
            string id = city.SettlementGuid.ToString();
            var first = Inspect("cities", id + ":Infrastructure_B", "constructible", id);
            view.Meta.SandboxFrame++;
            var second = Inspect("cities", id + ":Infrastructure_B", "constructible", id);
            Assert(first.Feedback.Contains("Yield#4") && second.Feedback.Contains("Yield#5") &&
                   !second.Feedback.Contains("Yield#4") && item.EffectLines.Count == 0 &&
                   view.CultureAndCivics.Civics.Last().Choices[0].CostModifierLines.Count == 0,
                "Stale effects or mutations of the shared player frame.");
        });

        Run("Culture effects use only one listed candidate, refresh the engine card and leave the source intact", () =>
        {
            var v = CivicComparisonView();
            v.Meta.SandboxFrame = 9;
            var rows = v.EraAndCulture.NextEraCultureOptions;
            rows.Clear();
            rows.Add(new() { FactionName = "Civilization_choice" });
            int calls = 0;
            ToolProcessOutcome Card(string name) => LiveEffectPanel.ReadAsync(v, v.Meta.EmpireIndex,
                "cultures", "effects:" + name, null, (e, r, _) =>
                {
                    Assert(r.DefinitionType == "faction" && r.DefinitionName == rows[0].FactionName, "Wrong faction");
                    return Task.FromResult<DefinitionInspectionDto?>(new()
                    {
                        GameId = v.Meta.GameId, LoadId = v.Meta.LoadId, Turn = v.Meta.Turn, SandboxFrame = v.Meta.SandboxFrame,
                        ViewerEmpireIndex = e, DefinitionType = r.DefinitionType, DefinitionName = r.DefinitionName,
                        Succeeded = true, Source = "Engine", Groups = { new() { Label = "Legacy trait",
                            EffectLines = { $"Card{++calls}" } } }
                    });
                }, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!Card("not-listed").Succeeded && calls == 0, "Unlisted culture was inspected.");
            Assert(Card("Civilization_choice").Feedback.Contains("Card1"), "Missing culture detail.");
            v.Meta.SandboxFrame++;
            Assert(Card("Civilization_choice").Feedback.Contains("Card2") && rows[0].LegacyTraitEffects.Count == 0,
                "Stale culture card or modified frame.");
            rows.Add(new() { FactionName = "CIVILIZATION_CHOICE" });
            Assert(!Card("Civilization_choice").Succeeded && calls == 2, "Ambiguous candidate not refused.");
        });

        Run("P11 own current and past cultures have distinct cards even without a next-era catalog",()=>
        {
            var v=CivicComparisonView();
            v.Meta.SandboxFrame=21;
            var era=v.EraAndCulture;
            era.CurrentFactionName="Current_Faction";
            era.HistoricalFactionNames=["Earlier_Faction","Current_Faction","Earlier_Faction"];
            era.NextEraCultureOptions=[new(){FactionName="Current_Faction"}];
            int requests=0;
            ToolProcessOutcome Card(string id,int? seat=null,Action? mutate=null)=>LiveEffectPanel.ReadAsync(
                v,seat??v.Meta.EmpireIndex,"cultures","effects:"+id,null,(viewer,q,_)=>
                {
                    requests++;
                    Assert(q.DefinitionType=="faction" && q.DefinitionName is "Current_Faction" or "Earlier_Faction",
                        "The wrong definition or casing reached the engine.");
                    mutate?.Invoke();
                    return Task.FromResult<DefinitionInspectionDto?>(new(){
                        ViewerEmpireIndex=viewer,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,Turn=v.Meta.Turn,SandboxFrame=v.Meta.SandboxFrame,
                        Succeeded=true,Source="Engine",DefinitionType=q.DefinitionType,DefinitionName=q.DefinitionName,
                        Groups={new(){Label="Observed card",EffectLines={"Engine detail"}}}});
                },CancellationToken.None).GetAwaiter().GetResult();
            var first=Card("current_faction");
            Assert(first.Succeeded && first.Feedback.Contains("Current culture definition") &&
                first.Feedback.Contains("Engine detail"),"Transcendence shadowed the current card.");
            era.NextEraCultureOptions.Clear();
            var old=Card("Earlier_Faction");
            Assert(Card("Current_Faction").Succeeded && old.Succeeded && old.Feedback.Contains("Your culture history") &&
                !old.Feedback.Contains("Next-era gallery"),"Current and historical definitions require a next-era menu.");
            var panel=HumankindArena.CliHost.EnginePanelInspector.InspectPanel(v,"cultures",null);
            Assert(panel.Contains("effects:Current_Faction") && panel.Split("effects:Earlier_Faction").Length==2,
                "Current or unique historical effect links are missing.");
            string stars=HumankindArena.CliHost.EnginePanelInspector.InspectPanel(v,"cultures","stars");
            Assert(!stars.Contains("Current culture card") && !stars.Contains("Earlier culture card"),"Details entered compact stars.");
            era.HistoricalFactionNames.Add("EARLIER_FACTION");
            Assert(!Card("Earlier_Faction").Succeeded && !Card("Unknown").Succeeded &&
                !Card("Current_Faction",v.Meta.EmpireIndex+1).Succeeded && requests==3,
                "Ambiguous history, foreign viewer or guessed culture was queried.");
            Assert(!Card("Current_Faction",mutate:()=>era.CurrentFactionName="Changed").Succeeded &&
                requests==4,"A stale definition silently moved from current to history.");
        });

        Run("Engine effect selectors never resolve unlisted rows, other seats or stale and mismatched context", () =>
        {
            var view = CivicComparisonView();
            view.Meta.SandboxFrame = 9;
            var city = view.Settlements.First();
            city.AvailableConstructions.Add(new() { DefinitionName = "Infrastructure_B" });
            foreach (string id in new[] { "effects:0:Infrastructure_B", "effects:999999:Infrastructure_B",
                                           $"effects:{city.SettlementGuid}:Unlisted" })
            {
                var denied = LiveEffectPanel.ReadAsync(view, view.Meta.EmpireIndex, "cities", id, null,
                    (_, _, _) => throw new Exception("An unlisted row reached the bridge."), CancellationToken.None)
                    .GetAwaiter().GetResult();
                Assert(!denied.Succeeded && denied.ErrorCode == "EffectTargetUnavailable", "Selector not blocked.");
            }
            foreach (var change in new Action<DefinitionInspectionDto>[]
            {
                d => d.ViewerEmpireIndex++, d => d.GameId = "next-match", d => d.LoadId = "another-load", d => d.Turn++, d => d.SandboxFrame--,
                d => d.ContextCityId = "999999", d => d.DefinitionName = "wrong", d => d.Source = "Humanizer"
            })
            {
                var rejected = LiveEffectPanel.ReadAsync(view, view.Meta.EmpireIndex, "cities",
                    $"effects:{city.SettlementGuid}:Infrastructure_B", null, (viewer, q, _) =>
                    {
                        var dto = new DefinitionInspectionDto
                        {
                            Succeeded = true, Source = "Engine", ViewerEmpireIndex = viewer, Turn = view.Meta.Turn,
                            GameId = view.Meta.GameId, LoadId = view.Meta.LoadId, SandboxFrame = view.Meta.SandboxFrame,
                            DefinitionName = q.DefinitionName, DefinitionType = q.DefinitionType, ContextCityId = q.ContextCityId,
                            Groups = { new() { EffectLines = { "private value" } } }
                        };
                        change(dto);
                        return Task.FromResult<DefinitionInspectionDto?>(dto);
                    }, CancellationToken.None).GetAwaiter().GetResult();
                Assert(!rejected.Succeeded && !rejected.Feedback.Contains("private value"), "Rejected context leaked data.");
            }
        });
    }
}
