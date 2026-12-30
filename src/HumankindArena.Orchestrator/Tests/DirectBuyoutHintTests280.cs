using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    // RC279 live turn 63: three independent requests treated the direct selector as a catalog read.
    // Exercise the same shape without reading any save, account or match data.
    public static int CheckDirectBuyoutHints280(bool updated)
    {
        int count=0;
        void Guard(bool value,string purpose)
        {
            if(!value) throw new InvalidOperationException("CatalogHint "+purpose+" "+count);
            ++count;
        }
        var view=ExplicitQueueView();
        var city=view.Settlements.Single();
        var id=city.SettlementGuid.ToString(CultureInfo.InvariantCulture);
        Dictionary<string,string> Direct(string currency="money") => new(){
            ["cityId"]=id,["mode"]=currency,["available"]="true"
        };
        string? Reject(Dictionary<string,string> a) => SettlementOrderSelection.Check("city_buyout",a,view);
        foreach(var currency in new[]{"money","pop","influence"})
        {
            var request=Direct(currency);
            var msg=Reject(request)??"";
            Guard(msg.StartsWith("ERROR [BuyoutSelectionRequired] ", StringComparison.Ordinal),"code");
            Guard(msg.Contains("No order sent.")==updated,"no order");
            Guard(msg.Contains($"view_panel(tab=\"cities\",targetId=\"{id}:buyout\")")==updated,"city menu");
            Guard(!msg.Contains(":queue")&&!msg.Contains("index=0"),"no silent fallback");
            Guard(msg.Contains("exact item")&&msg.Contains("no index")==updated,"selectors");
            Guard(msg.Contains("x,y")==updated && msg.Length<=282,"site rule");
            Guard(SimulationOrderToolHandler.TranslateToBridgeCommand("observe","city_buyout",request,view).Cmd==null,"reject");
            Guard(Reject(new(request){["available"]="TrUe"})==msg,"case");
            Guard(Reject(new(request){["x"]="1",["y"]="1"})==msg,"site alone");
            Guard(Reject(new(request){["index"]="0"})==msg,"index alone");
            Guard(Reject(new(request){["item"]="  "})?.Contains(id+":buyout")==updated,"blank");
            Guard(Reject(new(request){["item"]="Workshop"})==null,"direct shape");
            Guard(Reject(new(request){["item"]="Quarter",["x"]="1"})?.Contains("BuyoutCoordinates")==true,"pair");
            Guard(Reject(new(request){["cityId"]="902"})?.StartsWith("ERROR [InvalidCityId]")==true,"unlisted city");
        }
        var legacy=Direct();
        legacy.Remove("available");
        Guard(Reject(legacy)?.Contains(id+":queue")==true,"no selector");
        Guard(Reject(new(legacy){["available"]="false"})==Reject(legacy),"queue default");
        Guard(Reject(new(legacy){["index"]="0"})==null,"queue head");
        Guard(Reject(new(legacy){["index"]="0",["available"]="false"})==null,"queue false");
        Guard(Reject(new(legacy){["item"]=""})?.Contains(":buyout")==false,"bare blank");
        Guard(Reject(new(legacy){["available"]="1"})?.Contains("[BuyoutSelection]")==true,"boolean");
        Guard(Reject(new(legacy){["mode"]="faith"})?.Contains("[BuyoutMode]")==true,"currency");
        Guard(Reject(new(legacy){["readOnly"]="true"})?.Contains("UnexpectedSettlementParameter")==true,"unknown field");
        var spec=JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs["city_buyout"].OpenAiDefinition)!.AsObject();
        void Schema()
        {
            var fn=spec["function"]!;
            var p=fn["parameters"]!;
            var props=p["properties"]!;
            Guard(p["required"]!.AsArray().Select(n=>n!.GetValue<string>()).SequenceEqual(new[]{"cityId","mode"}),"shared paths");
            Guard(props["available"]!["type"]!.GetValue<string>()=="boolean","flag type");
            var flag=props["available"]!["description"]!.GetValue<string>();
            Guard(flag.Contains("true needs item")==updated,"flag specificity");
            Guard(flag.Contains("Omit for queue.")&&flag.Contains("unqueued site"),"retained constraints");
            Guard(fn["description"]!.GetValue<string>().Contains(":buyout")==updated,"read path");
            Guard(props["index"]!["description"]!.GetValue<string>().Contains("queue head"),"queue scope");
            Guard(props["item"]!["description"]!.GetValue<string>().Contains("Match [0] uniquely"),"queue name");
        }
        Schema();
        DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject>{spec},view);
        Schema();
        return count;
    }

    // An unqualified name searches today's queue. A miss must never issue a catalog order.
    public static int CheckQueueMissHints280(bool updated)
    {
        int count=0;
        void Guard(bool value,string purpose)
        {
            if(!value) throw new InvalidOperationException("QueueMiss "+purpose+" "+count);
            ++count;
        }
        var view=ExplicitQueueView();
        view.Meta.BridgeVersion="0.6.20";
        var city=view.Settlements.Single();
        city.Status="City";
        var id=city.SettlementGuid.ToString(CultureInfo.InvariantCulture);
        var request=new Dictionary<string,string>{{"cityId",id},{"mode","money"},{"item","CatalogOnly"}};
        string Denied(Dictionary<string,string> input)
        {
            var res=SimulationOrderToolHandler.TranslateToBridgeCommand("inspect","city_buyout",input,view);
            Guard(res.Cmd==null && !string.IsNullOrWhiteSpace(res.Error),"no command");
            return res.Error!;
        }
        void Miss(Dictionary<string,string> input, bool offer)
        {
            var text=Denied(input);
            Guard(text.StartsWith("ERROR [BuyoutItemNotInQueue]",StringComparison.Ordinal),"preserve code");
            Guard(text.Contains("Current queue") && text.Contains(input["item"]),"queue evidence");
            Guard(text.Contains($"view_panel(tab=\"cities\",targetId=\"{id}:buyout\")")==offer,"catalog scoped");
            Guard(text.Contains("available=true")==offer && text.Contains("no index")==offer,"direct shape");
            Guard(text.Contains("No order sent.")==offer && text.Contains("if listed")==offer,"conditional");
            Guard(!text.Contains("index=0") && !text.Contains("already purchased"),"no auto retry");
        }
        foreach(var mode in new[]{"money","pop","influence"})
            Miss(new(request){["mode"]=mode},updated);
        Miss(new(request){["available"]="false"},false);
        Miss(new(request){["index"]="0"},false);
        Miss(new(request){["x"]="1",["y"]="1"},false);
        Miss(new(request){["item"]="Workshop"},updated);
        Guard(!Denied(new(request){["cityId"]="999"}).Contains(":buyout"),"unknown city");
        Guard(!Denied(new(request){["x"]="1"}).Contains(":buyout"),"partial tile");
        Guard(!Denied(new(request){["index"]="-1"}).Contains(":buyout"),"bad index");
        Guard(!Denied(new(request){["available"]="yes"}).Contains(":buyout"),"bad selector");
        Guard(!Denied(new(request){["available"]="true"}).Contains("BuyoutItemNotInQueue"),"direct remains direct");
        var actual=new Dictionary<string,string>(request){["item"]=city.ConstructionQueue[0].DefinitionName};
        var valid=SimulationOrderToolHandler.TranslateToBridgeCommand("inspect","city_buyout",actual,view);
        Guard(valid.Error==null && valid.Cmd?.Parameters["constructionId"]=="30","existing queued item");
        city.Status="Outpost";
        Miss(request,false);
        city.Status="City";
        view.Meta.BridgeVersion="0.6.16";
        Miss(request,false);
        view.Meta.BridgeVersion="0.6.20";
        city.ConstructionQueue.Clear();
        Miss(request,updated);
        return count;
    }
}
