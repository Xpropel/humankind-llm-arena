using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    public static void RunTerritorySelectorRecoveryTests(Action<string,Action> run)
    {
        run("Territory syntax on missing city remains read-only",()=>
        {
            var v=FieldView();
            v.Meta.GameId="fixture";
            v.Meta.LoadId="isolated";
            string Hint(string target,string? reason=null)=>InspectionAndMetaToolHandler.CitySelectorRecovery(
                v,v.Meta.EmpireIndex,v.Meta.Turn,target,reason??MapIdentity.Missing);
            var text=Hint("Terr#28451");
            Assert(text.StartsWith(MapIdentity.Missing,StringComparison.Ordinal) && text.Contains("map_atlas(scope=\"all\")") &&
                text.Contains("map_city(cityId=\"Terr#N\")") && text.Contains("map_hex(territoryId=\"Terr#N\")") &&
                !text.Contains("28451") && text==Hint("Terr#8:synthetic_label"),"A territory failure needs syntax only.");
            Assert(Hint("Terr#8",MapIdentity.Ambiguous)==MapIdentity.Ambiguous &&
                Hint("Terr#08")==MapIdentity.Missing && Hint("Terr#2147483648")==MapIdentity.Missing &&
                Hint("\"Terr#8\"")==MapIdentity.Missing && Hint("Terr#8:x:y")==MapIdentity.Missing,
                "Ambiguity and other selector forms keep their original failure.");
            Assert(InspectionAndMetaToolHandler.CitySelectorRecovery(v,v.Meta.EmpireIndex+1,v.Meta.Turn,
                "Terr#8",MapIdentity.Missing)==MapIdentity.Missing,"Viewer mismatch must not add guidance.");
        });
        run("Owned city identity takes precedence before failure recovery",()=>
        {
            var v=FieldView();
            v.Settlements.Clear();
            var first=new SettlementCompleteState{SettlementGuid=60001,Name="Terr#28451"};
            v.Settlements.Add(first);
            var query=EnginePanelInspector.ParseCitiesPanelTargetFilter("Terr#28451:synthetic_label").CityQuery;
            Assert(ReferenceEquals(MapIdentity.OwnCity(v,query,out bool ambiguous),first) && !ambiguous,
                "The original city resolver must keep the owned namesake.");
            v.Settlements.Add(new SettlementCompleteState{SettlementGuid=60002,Name=first.Name});
            Assert(MapIdentity.OwnCity(v,query,out ambiguous)==null && ambiguous,
                "Two namesakes must remain ambiguous.");
        });
    }
}
