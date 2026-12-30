using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void CatalogPanelControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        int i=0;
        void Verify(bool value)=>check(value,"250.catalog-reading."+(++i));
        const string stamp="2026-12-27T16:22:00Z",def="LandUnit_Fixture";
        const string target="catalog_effects:757:LandUnit_Fixture";
        const string body="[Panel input T19 E1 F77]\n[Panel page 1/1]\n"+
            "City catalog | T19 E1 F77 | cityId=757 | \x60LandUnit_Fixture\x60\n"+
            "Source=city catalog snapshot | Visible clauses=2 before pagination | Listed available=False\n"+
            "The catalog filters and deduplicates effect lines. Check current placement and costs separately.\n"+
            "- [1/2] +1 Food\n- [2/2] +2 Industry";
        J Tool(string text=body,string select=target,string tab="cities",int page=1)=>JsonSerializer.SerializeToElement(new{
            ToolName="view_panel",OrderRows=0,Turn=19,Round=7,EmpireIndex=1,ProviderCallSequence=39,Succeeded=true,
            ArgumentsJson=JsonSerializer.Serialize(new{tab,targetId=select,page}),
            Delivery=new{Schema=1,BodySha256=Digest(text),BodyChars=text.Length,InputFrame=77,ReturnedFrame=77,
                InputObservation=91,ReturnedObservation=91,InputCapturedAtUtc=stamp,ReturnedCapturedAtUtc=stamp}});
        bool Valid(J tool,string text)=>CatalogHeader(tool,text,out var item)=="Bound" && item is
            {City:"757",Item:def,Available:false} && item.Parts.SequenceEqual(["+1 Food","+2 Industry"]);
        var proof=Tool();
        Verify(Valid(proof,body));
        var cr=body.Replace("\n","\r\n");
        Verify(Valid(Tool(cr),cr));
        foreach(string field in new[]{"InputFrame","ReturnedFrame","InputObservation","ReturnedObservation",
            "InputCapturedAtUtc","ReturnedCapturedAtUtc","Schema","BodyChars","BodySha256"})
            Verify(!Valid(edit(proof,x=>x["Delivery"]!.AsObject().Remove(field)),body));
        foreach(string field in new[]{"Turn","EmpireIndex","Round","ProviderCallSequence","OrderRows","ToolName","Succeeded"})
            Verify(!Valid(edit(proof,x=>x.AsObject().Remove(field)),body));
        foreach(string other in new[]{target.ToUpperInvariant(),target.Replace("757","077"),target.Replace("757","0757"),
            target.Replace("757","755"),target.Replace("757","0"),target.Replace("757","18446744073709551616"),
            target.Replace("Fixture","XX"),target+":extra",target+@"\bad","757:catalog_effects:LandUnit_Fixture"})
            Verify(CatalogHeader(Tool(select:other),body,out _)=="WrongSelector" ||
                CatalogHeader(Tool(select:other),body,out _)=="WrongHeader");
        Verify(CatalogHeader(Tool(tab:"empire"),body,out _)=="WrongSelector");
        Verify(CatalogHeader(Tool(page:2),body,out _)=="SegmentOnly");
        Verify(CatalogHeader(proof,body+" tail",out _)=="Unbound");
        foreach(string wrong in new[]{body.Replace("E1","E2"),body.Replace("F77","F78"),body.Replace("757","750"),
            body.Replace("T19","T20"),body.Replace("Fixture","fixture"),body.Replace("clauses=2","clauses=3"),
            body.Replace("False","Unknown"),body.Replace("2/2","1/2"),body.Replace("1/2","1/3"),
            body.Replace("+2 Industry","+1 food"),body+"\n"+body,body+"\n[Superseded T19]",
            body.Replace("[Panel page 1/1]","[Panel page 1/2 | next page=2]"),body.Replace("+2 Industry","")}){
            Verify(CatalogHeader(Tool(wrong),wrong,out _)!="Bound");
        }
        var own=JsonSerializer.SerializeToElement(new{
            Meta=new{IsAlive=true,EmpireIndex=1,Turn=19,SandboxFrame=77,SeatObservationSequence=91,CapturedAtUtc=stamp},
            UnavailableSections=Array.Empty<string>(),
            Settlements=new[]{new{SettlementGuid=757,Status="City",IsAbleToProduce=true,AvailableConstructions=new[]{
                new{DefinitionName=def,IsAvailable=false,EffectLines=new[]{"flavor","+1 Food","other","+2 Industry"}}}}}});
        string State(J player){
            _=CatalogHeader(proof,body,out var item);
            return CatalogFromPlayer(player,item!,19,1,77,91,Stamp(own.P("Meta"),"CapturedAtUtc")!.Value);
        }
        Verify(State(own)=="OrderedLiteralSubset");
        J Controlled()=>edit(own,x=>{
            x["Economy"]=JsonNode.Parse(@"{""CityCounts"":{""ViewerEmpireIndex"":1,""Turn"":19,""SandboxFrame"":77,""ArmyCount"":0,""OccupiedCityCount"":0}}");
            x["Map"]=JsonNode.Parse(@"{""HexTilesIncluded"":true,""VisibleOccupiedCities"":[]}");
        });
        var bound=Controlled();
        Verify(State(bound)=="OrderedLiteralSubset");
        foreach(string k in new[]{"ViewerEmpireIndex","Turn","SandboxFrame","OccupiedCityCount"}){
            Verify(State(edit(bound,x=>x["Economy"]!["CityCounts"]!.AsObject().Remove(k)))=="UnboundCityControl");
            Verify(State(edit(bound,x=>x["Economy"]!["CityCounts"]![k]=-1))=="UnboundCityControl");
        }
        Verify(State(edit(bound,x=>x["Map"]!["VisibleOccupiedCities"]!.AsArray().Add(new JsonObject())))=="UnboundCityControl");
        Verify(State(edit(bound,x=>x["Map"]!["HexTilesIncluded"]=false))=="UnboundCityControl");
        Verify(State(edit(bound,x=>x["Economy"]!["CityCounts"]!["ArmyCount"]=-1))=="UnboundCityControl");
        Verify(State(edit(bound,x=>x.AsObject().Remove("Economy")))=="UnboundCityControl");
        foreach(string k in new[]{"IsAlive","Turn","EmpireIndex","SandboxFrame","SeatObservationSequence","CapturedAtUtc"})
            Verify(State(edit(own,x=>x["Meta"]!.AsObject().Remove(k)))=="UnboundPlayer");
        Verify(State(edit(own,x=>x["Meta"]!["WorldSeed"]=91))=="UnboundPlayer");
        Verify(State(edit(own,x=>x["UnavailableSections"]!.AsArray().Add("Settlements")))=="UnboundPlayer");
        Verify(State(edit(own,x=>x["Settlements"]!.AsArray().Add(x["Settlements"]![0]!.DeepClone())))=="CityMismatch");
        foreach(string key in new[]{"IsAbleToProduce","Status","SettlementGuid","AvailableConstructions"})
            Verify(State(edit(own,x=>x["Settlements"]![0]!.AsObject().Remove(key)))=="CityMismatch");
        J ChangeRow(Action<JsonNode> act)=>edit(own,x=>act(x["Settlements"]![0]!["AvailableConstructions"]![0]!));
        Verify(State(ChangeRow(x=>x["IsAvailable"]=true))=="ItemMismatch");
        Verify(State(ChangeRow(x=>x["DefinitionName"]=def.ToLowerInvariant()))=="ItemMismatch");
        Verify(State(ChangeRow(x=>x["EffectLines"]![3]="+5 Industry"))=="TransformedOrUnsupported");
        Verify(State(ChangeRow(x=>x["EffectLines"]!.AsArray().RemoveAt(1)))=="TransformedOrUnsupported");
        Verify(State(ChangeRow(x=>x.AsObject().Remove("EffectLines")))=="NoEffectLines");
    }
}
