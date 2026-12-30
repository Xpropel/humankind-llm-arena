using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCatalogDirection277(Action<string,Action> run)
    {
        const string hint="For Repeatable_* Industry costs, read view_panel(tab=\"cities\",targetId=\"<cityId>:catalog\")";
        const string repeat="Repeatable_Science";
        static string Panel(string key,string kind,bool legacy=false,bool two=false,string query="Technology_One")
        {
            var v=new EmpireCompleteHumanView();
            TechnologyNodeDto Node(string id)=>new()
            {
                DefinitionName=id, State="Completed", EraIndex=1,
                NativeUnlocks=legacy?null:[new(){UnlockType=kind,UnlockElementName=key}],
                UnlockedConstructibles=[repeat]
            };
            v.Technology.AllTechnologies.Add(Node("Technology_One"));
            if(two)v.Technology.AllTechnologies.Add(Node("Technology_Two"));
            return string.Join("\n",EnginePanelInspector.ResearchGroups(v,query,40,true));
        }

        run("CatalogDirection277. Selection menu distinguishes local prices before a lookup",()=>{
            var menu=JsonSerializer.SerializeToElement(TurnToolCatalog.AllSpecs["view_panel"].OpenAiDefinition)
                .GetProperty("function").GetProperty("parameters").GetProperty("properties");
            var help=menu.GetProperty("tab").GetProperty("description").GetString()!;
            Assert(help.Contains("project_cost:<d>") && help.Contains("wonders and shared or national projects") &&
                help.Contains("For Repeatable_* city prices use cities, <cityId>:catalog.") &&
                menu.GetProperty("targetId").GetProperty("description").GetString()!.Contains("cityId:catalog"),
                "Unclear division of local and empire-wide prices.");
        });
        run("CatalogDirection277. Technology price and local cost remain separate",()=>{
            var text=Panel(repeat,"Constructible");
            Assert(text.Contains(hint) && text.Contains(repeat) &&
                text.Contains("An unlock alone does not establish a city's price or availability.") &&
                !text.Contains("project_cost:Repeatable") && !text.Contains("cityId=746"),"Unbound city advice.");
        });
        run("CatalogDirection277. Multiple displayed unlocks show one guide",()=>{
            Assert(Panel("Repeatable_Food","Constructible",two:true,query:"era:1")
                .Split(hint,StringSplitOptions.None).Length==2,"Missing or repeated price direction.");
        });
        run("CatalogDirection277. No inferred grant from legacy keys, spelling or another category",()=>{
            foreach(var test in new[]{Panel(repeat,"Resource"),Panel(repeat,"Constructible",legacy:true),
                Panel("Repeatable_","Constructible"),Panel("repeatable_Science","Constructible"),
                Panel("Repeatable_A+B","Constructible"),Panel("Repeatable_"+new string('A',97),"Constructible"),
                Panel("Ordinary_Repeatable_A","Constructible"),Panel("Repeatable_A B","Constructible"),
                Panel("NationalProject_One","Constructible")})
                Assert(!test.Contains(hint),"Unrelated item was classified as repeatable.");
        });
    }
}
