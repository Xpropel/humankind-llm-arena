using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCatalogDirection277(Action<string,Action> run)
    {
        RunCitySelector291(run);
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

    private static void RunCitySelector291(Action<string,Action> run)
    {
        static AvailableConstructionDto Row(int n) => new()
        {
            DefinitionName=$"Repeatable_Festival{n:00}", LocalizedName=$"Festival {n}",
            Category="Repeatable", IsAvailable=true, IsPositionable=false, IsSharedParticipation=false,
            ProductionCostExact=40+n, ProductionCost=40+n, EffectLines=["+12 Food", "+3 Science"]
        };
        static EmpireCompleteHumanView View(int count=1) => new()
        {
            Meta=new(){BridgeVersion="0.6.20", Turn=12, EmpireIndex=1, EmpireGuid=7, IsAlive=true,
                GameId="game", LoadId="load", SandboxFrame=40, SeatObservationSequence=5,
                CapturedAtUtc=DateTimeOffset.UnixEpoch.AddHours(1), WorldWidth=10, WorldHeight=8, NumberOfMajorEmpires=4},
            Settlements=[new(){SettlementGuid=701, Name="Harbor", Status="City", IsAbleToProduce=true,
                ObservedConstructionQueueLength=0, AvailableConstructions=Enumerable.Range(1,count).Select(Row).ToList()}]
        };
        static ToolProcessOutcome Read(EmpireCompleteHumanView v,string? target=null,string? page=null,
            int seat=1,string tab="cities")
        {
            var ctx=new ToolSessionContext(12,seat,new(),null!,null!,null!);
            var args=new Dictionary<string,string>{{"tab",tab}};
            if(target!=null)args["targetId"]=target;
            if(page!=null)args["page"]=page;
            var result=new InspectionAndMetaToolHandler().ExecuteAsync(ctx,new(){Name="view_panel",Id="sample"},
                TurnToolCatalog.AllSpecs["view_panel"],args,v,default).GetAwaiter().GetResult();
            Assert(result.AuditedActions.Count==0 && ReferenceEquals(result.UpdatedView,v) &&
                args.GetValueOrDefault("targetId")==target,"Inspection altered the view or the selector.");
            return result;
        }
        static bool Once(string text,string value) => text.Split(value,StringSplitOptions.None).Length==2;

        run("R291.CitySelector. A single repeatable survives explicit project and catalog paging",()=>{
            var v=View();
            foreach(string category in new[]{"projects","catalog"})
            foreach(string mode in new[]{"",":compact"})
            {
                string id="701:"+category+mode;
                var unpaged=Read(v,id);
                var paged=Read(v,id+":p1");
                Assert(unpaged.Succeeded && paged.Succeeded && paged.Feedback.Contains("items `1..1` of `1`") &&
                    Once(paged.Feedback,"Repeatable_Festival01") && Once(paged.Feedback,"Public Ceremonies / Projects") &&
                    paged.Feedback.Contains("`41` Ind") && paged.Feedback.Contains("+12 Food") &&
                    paged.Feedback.Contains("+3 Science"),"Lost the only project, its price or its effects.");
                string row=paged.Feedback.Split('\n').Single(x=>x.Contains("Repeatable_Festival01")).TrimEnd('\r');
                Assert(row.StartsWith("  - ",StringComparison.Ordinal) && unpaged.Feedback.Contains(row[4..]) &&
                    (mode.Length>0 || unpaged.Feedback.Split('\n').Any(x=>x.StartsWith("- **Public Ceremonies") &&
                        x.Contains("Repeatable_Festival01"))),"Original project text changed.");
            }
        });
        run("R291.CitySelector. Legacy and high-capacity pages preserve order at the 15-item boundary",()=>{
            var v=View(16);
            foreach(string mode in new[]{"",":compact"})
            {
                string prefix="701:projects"+mode+":p";
                var a=Read(v,prefix+"1");var b=Read(v,prefix+"2");
                string wide=EnginePanelInspector.InspectPanel(v,"cities",prefix+"1",null,null,null,null,true);
                Assert(a.Succeeded && b.Succeeded && a.Feedback.Contains("items `1..15` of `16`") &&
                    a.Feedback.Contains("targetId=\""+prefix+"2\"") && b.Feedback.Contains("items `16..16` of `16`") &&
                    wide.Contains("items `1..16` of `16`"),"Incorrect catalog boundaries or next selector.");
                int previous=-1;
                string combined=a.Feedback+b.Feedback;
                foreach(var entry in v.Settlements[0].AvailableConstructions)
                {
                    string name=entry.DefinitionName;
                    int position=combined.IndexOf(name,StringComparison.Ordinal);
                    Assert(position>previous && Once(combined,name) && Once(wide,name) &&
                        b.Feedback.Contains(name)==(name=="Repeatable_Festival16"),"Repeated, reordered or missing item.");
                    previous=position;
                }
            }
        });
        run("R291.CitySelector. A locked section cannot displace selectable projects or cross city scope",()=>{
            var v=View(2);
            var locked=Row(3);locked.IsAvailable=false;locked.FailureFlags="TestLock";
            v.Settlements[0].AvailableConstructions.Add(locked);
            v.Settlements.Add(new(){SettlementGuid=702, Name="East", Status="City", IsAbleToProduce=true,
                AvailableConstructions=[Row(4)]});
            foreach(string mode in new[]{"",":compact"})
            {
                var result=Read(v,"701:projects"+mode+":p1");
                string text=result.Feedback;
                Assert(result.Succeeded && text.Contains("items `1..3` of `3`") && Once(text,"Repeatable_Festival01") &&
                    Once(text,"Repeatable_Festival02") && Once(text,"Repeatable_Festival03") &&
                    text.Contains("TestLock") && !text.Contains("Repeatable_Festival04") &&
                    text.IndexOf("Repeatable_Festival02",StringComparison.Ordinal)<text.IndexOf("Locked",StringComparison.Ordinal),
                    "Project, lock or city identity changed.");
            }
            Assert(Read(v,"702:projects:p1").Feedback.Contains("Repeatable_Festival04") &&
                Read(v,"703:projects:p1") is {Succeeded:false,ErrorCode:"InvalidCitySelection"} &&
                Read(v,"701:projects:p1","2") is {Succeeded:false,ErrorCode:"InvalidPage"},
                "An unknown city or outer page selected a different record.");
        });
        run("R291.CitySelector. The settlement index keeps the original page and visibility checks",()=>{
            var v=View();
            foreach(string tab in new[]{"cities","settlements"})
            foreach(string? target in new string?[]{null,"index","INDEX"})
            {
                var first=Read(v,target,tab:tab);
                string notice=target=="INDEX"?"":" Settlement index only. Open a cityId separately at page=1.";
                Assert(first.Succeeded && first.Feedback=="[Panel page 1/1]"+notice+"\n"+EnginePanelInspector.SettlementIndex(v) &&
                    !first.Feedback.Contains("Repeatable_Festival01") && first.Feedback==Read(v,target,"1",tab:tab).Feedback &&
                    Read(v,target,"2",tab:tab) is {Succeeded:false,ErrorCode:"InvalidPage"} &&
                    Read(v,target,seat:2,tab:tab) is {Succeeded:false,ErrorCode:"CityControlUnavailable"},
                    "The selector changed index text, pagination or seat isolation.");
            }
            v.Economy.CityCounts=new(){ViewerEmpireIndex=1,Turn=12,SandboxFrame=39};
            Assert(Read(v) is {Succeeded:false,ErrorCode:"CityControlUnavailable"} &&
                Read(v,"index") is {Succeeded:false,ErrorCode:"CityControlUnavailable"},"Stale city control was accepted.");
        });
        run("R291.CitySelector. Focused choices remain distinct from a bare city and the full view",()=>{
            var v=View();
            foreach(string target in new[]{"701","full"})
                Assert(Read(v,target).Feedback.Contains("Repeatable_Festival01"),"Full catalog lost a project.");
            foreach(string suffix in new[]{"queue","workforce","buyout"})
            {
                var r=Read(v,"701:"+suffix);
                Assert(r.Succeeded && !r.Feedback.Contains("Selectable Build Catalog"),"Focused read opened a catalog.");
            }
            v.Settlements.Clear();
            Assert(Read(v).Feedback=="[Panel page 1/1]\n"+EnginePanelInspector.SettlementIndex(v),"Empty index changed.");
        });
        run("R291.CitySelector. Function guidance fits the previous budget and retains battle selectors",()=>{
            var spec=TurnToolCatalog.AllSpecs["view_panel"];
            string text=JsonSerializer.SerializeToElement(spec.OpenAiDefinition).GetProperty("function")
                .GetProperty("description").GetString()!;
            Assert(text==spec.ShortDescription && text.Length<=243 && text.Contains("cities: queue heads") &&
                text.Contains("ID/name adds catalog") && text.Contains("ID:queue") && text.Contains("ID:buyout") &&
                text.Contains("ID:workforce") && text.Contains("[L4]") && text.Contains("actions:squadron:<id>") &&
                text.Contains("Visible battle:<id>") && text.Contains(":attacks:<x>,<y>") &&
                text.Contains(":unit:<buId>:<x>,<y>:approaches") && text.Contains("Quoted names are data."),
                "The tool description lost a selector or exceeded the previous budget.");
        });
    }
}
