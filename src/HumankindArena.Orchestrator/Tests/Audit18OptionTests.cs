using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using System.Text.Json;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void Audit18OptionTests(Action<string, Action> Run)
    {
        Run("Audit18.09: project visible UI rule groups and ignore old unchecked option payloads", () =>
        {
            bool Visible(string key,string def,bool shown=true,bool text=false,bool ui=true) =>
                SessionOptionVisibility.IsVisibleSetting(key,def,"DynamicSeed",ui,shown,text);
            Assert(SessionOptionVisibility.IsGameplayGroup("newPace","diff","newPace") &&
                !SessionOptionVisibility.IsGameplayGroup("world","diff","newPace") &&
                !SessionOptionVisibility.IsGameplayGroup("","diff",""), "native gameplay groups");
            Assert(Visible("newOption","newOption") && !Visible("newOption","other") &&
                !Visible("DynamicSeed","DynamicSeed") && !Visible("opt","opt",false) &&
                !Visible("opt","opt",text:true) && !Visible("opt","opt",ui:false), "visibility and key checks");
            var old = JsonSerializer.Deserialize<MatchRulesSnapshotDto>("""{"SessionOptions":{"GameOption_Seed":"sensitive","ModSecret":"hidden"}}""")!;
            Assert(old.VisibleSessionOptions.Count==0 && !JsonSerializer.Serialize(old).Contains("sensitive"),"legacy injection");
            old.VisibleSessionOptions["addedByGame"]="False";
            Assert(JsonSerializer.Deserialize<MatchRulesSnapshotDto>(JsonSerializer.Serialize(old))!.VisibleSessionOptions["addedByGame"]=="False","native false retained");
        });
    }
}
