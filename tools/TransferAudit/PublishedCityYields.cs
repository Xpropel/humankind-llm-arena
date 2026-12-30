using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Source;
internal sealed partial class Trial
{
    // On this game build Settlement.Synchronizer writes two raw before-
    // affinity values, queue input from ComputeProductionIncome and final
    // Science from ScienceNetAfterAffinityBonuses. Preserve all readings.
    sealed record CityYieldProof(decimal BaseIndustry,decimal BaseScience,decimal ModifierIndustry,decimal ModifierScience,
        decimal Queue,decimal Research,bool IndustryMode,bool ScienceMode);

    static CityYieldProof? PublishedYield(J src,int scale)
    {
        if(src.S("Status")!="City")return null;
        var mode=src.P("Modes");var flags=mode.P("Flags");var output=src.P("Output");
        if(mode.ValueKind!=JsonValueKind.Object || flags.P("Industry").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            flags.P("Science").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            flags.B("Industry") && flags.B("Science") ||
            NativeDecimal(output.P("Industry"),scale) is not decimal industry ||
            NativeDecimal(output.P("Science"),scale) is not decimal science ||
            NativeDecimal(mode.P("Industry"),scale) is not decimal adjusted ||
            NativeDecimal(mode.P("Science"),scale) is not decimal research)return null;
        return new(industry,science,adjusted,research,flags.B("Science")?0:adjusted,research,flags.B("Industry"),flags.B("Science"));
    }
    static void YieldControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Town(bool i,bool s)=>JsonSerializer.SerializeToElement(new{Status="City",Output=new{Industry=33123,Science=36000},
            Modes=new{Flags=new{Industry=i,Science=s},Industry=i?80000:33123,Science=s?80123:36000}});
        J active=Town(false,true);
        check(PublishedYield(active,1000) is {BaseIndustry:33.123m,BaseScience:36,ModifierIndustry:33.123m,
            ModifierScience:80.123m,Queue:0,Research:80.123m,IndustryMode:false,ScienceMode:true},"61.science");
        check(PublishedYield(Town(true,false),1000) is {BaseIndustry:33.123m,ModifierIndustry:80,Queue:80,Research:36,IndustryMode:true} &&
            PublishedYield(Town(false,false),1000) is {Queue:33.123m,Research:36,IndustryMode:false,ScienceMode:false},"61.other");
        check(PublishedYield(Town(true,true),1000)==null && PublishedYield(active,0)==null,"61.conflict");
        foreach(var (key,change) in new (string,Action<JsonNode>)[]{
            ("slot",n=>n["Status"]="Camp"),("missing",n=>n.AsObject().Remove("Modes")),("flag",n=>n["Modes"]!["Flags"]!["Industry"]=null),
            ("type",n=>n["Modes"]!["Flags"]!["Science"]=1),("industry",n=>n["Modes"]!["Industry"]=int.MaxValue),
            ("science",n=>n["Modes"]!["Science"]=null),("base",n=>n["Output"]!["Science"]="36000"),
            ("base2",n=>n["Output"]!["Industry"]=int.MinValue)})
            check(PublishedYield(edit(active,change),1000)==null,"61.no-"+key);
    }
}