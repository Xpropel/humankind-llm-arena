using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSocietyTooltip20Tests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView Own()
        {
            var v=CivicComparisonView();
            v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.EmpireGuid=321;
            v.Meta.IsAlive=true;
            v.CultureAndCivics=new CultureAndCivicsState();
            return v;
        }
        static string Prompt(EmpireCompleteHumanView v) => TurnPromptAssembler.Assemble(v,new ManualRepository()).Item1;
        static string Panel(EmpireCompleteHumanView v) => EnginePanelInspector.InspectPanel(v,"civics",null);

        Run("SocietyTooltip20 an unavailable culture total never becomes zero",()=>
        {
            var v=Own();
            var stored=JsonSerializer.SerializeToElement(v.CultureAndCivics);
            Assert(stored.GetProperty("CulturallyControlledTerritoryCount").ValueKind==JsonValueKind.Null &&
                Panel(v).Contains("Territories under your cultural influence** `unavailable`") &&
                Prompt(v).Contains("CulturalTerritories=`unavailable`"),
                "Missing society count became a measurement.");
        });
        Run("SocietyTooltip20 the native cultural total can be zero and can change independently of known regions",()=>
        {
            var v=Own();
            v.Map.ExploredTerritories.Clear();
            v.Religion.InfluencedTerritoryCount=91;
            foreach (var actual in new[]{0,17,2,0})
            {
                v.CultureAndCivics.CulturallyControlledTerritoryCount=actual;
                Assert(Panel(v).Contains($"Territories under your cultural influence** `{actual}`") &&
                    Prompt(v).Contains($"CulturalTerritories=`{actual}`"),
                    "Society count was reused, derived from local map rows or confused with faith.");
            }
        });
        Run("SocietyTooltip20 a negative count cannot cross the player boundary",()=>
        {
            var v=Own();
            Assert(SocietyVisibility.Matches(v),"Fixture failed society scope.");
            v.CultureAndCivics.CulturallyControlledTerritoryCount=-1;
            Assert(!SocietyVisibility.Matches(v) && !Panel(v).Contains("territories** `-1`",StringComparison.OrdinalIgnoreCase)
                && !Prompt(v).Contains("CulturalTerritories=`-1`"),"An invalid culture count was published.");
            v.CultureAndCivics.CulturallyControlledTerritoryCount=0;
            Assert(SocietyVisibility.Matches(v),"An observed zero should remain valid.");
        });
        Run("SocietyTooltip20 the legacy integer remains readable without inventing an omitted value",()=>
        {
            var legacy=JsonSerializer.Deserialize<CultureAndCivicsState>("{\"CulturallyControlledTerritoryCount\":14}")!;
            var missing=JsonSerializer.Deserialize<CultureAndCivicsState>("{}")!;
            Assert(legacy.CulturallyControlledTerritoryCount==14 &&
                JsonSerializer.SerializeToElement(missing).GetProperty("CulturallyControlledTerritoryCount").ValueKind==JsonValueKind.Null,
                "Historical and missing readings were not kept distinct.");
        });
    }
}
