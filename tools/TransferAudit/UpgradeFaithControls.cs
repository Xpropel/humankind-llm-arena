using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Source;
internal sealed partial class Trial
{
    static void UpgradeFaithControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        int i=0;
        void Test(bool ok)=>check(ok,"240.upgrade-faith."+(++i));
        J Data(object value)=>JsonSerializer.SerializeToElement(value);
        var post=Data(new{Meta=new{EmpireIndex=1,Turn=3,SandboxFrame=32,WorldWidth=20,WorldHeight=5},Economy=new{FixedPointScale=1000}});
        var city=Data(new{SettlementGuid=97,Status="City",LiveMeasures=new{SumOfFaithInSettlementExact=0,SumOfFaithInSettlement=0,
            ExactYields=new{Faith=0}},Yields=new{Faith=0},Districts=new[]{
                new{DistrictGuid=18,Column=3,Row=2,TileIndex=43,Yields=new{Faith=7}},
                new{DistrictGuid=45,Column=4,Row=2,TileIndex=44,Yields=new{Faith=0}}}});
        const string full=" At F32 the city's district faith field is 0. The 2 shown district rows sum to 7. The separate city total is 0."+
            " The field and rows differ. Refresh the city before using this rate.";
        const string old=" This city's net faith from districts at F32 is 0.";
        var w=new ActionWitness(3,1,1,4,32,"evolve_outpost_to_city","OrderSettlementEvolveToCity",default,default,default,post,full,null);
        string TestBody(string text,J? row=null)=>UpgradeFaithFacts(w with{Body=text},row??city);
        Test(TestBody(full)=="Match");Test(TestBody(old)=="FieldOnly");Test(TestBody("")=="Missing");
        foreach(string field in new[]{"F32","field is 0","The 2","sum to 7","total is 0","Refresh the city"})
            Test(TestBody(full.Replace(field,"unexpected"))=="Mismatch");
        Test(TestBody(old+full)=="Mismatch");Test(TestBody(full+full)=="Mismatch");Test(TestBody(old+old)=="Mismatch");
        Test(TestBody(old.Replace("F32","F33"))=="Mismatch");
        J Row(Action<JsonNode> change)=>edit(city,change);
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            z=>z["Districts"]![0]!["TileIndex"]=41,z=>z["Districts"]![0]!["DistrictGuid"]=45,
            z=>z["Districts"]![0]!["Yields"]!["Faith"]=null,z=>z["Districts"]![0]!["Yields"]!["Faith"]=-1,
            z=>z["Districts"]![0]!["Yields"]!["Faith"]=2147483.647m,z=>z["Districts"]![0]!["Yields"]!["Faith"]=0.0001m,
            z=>z["LiveMeasures"]!["ExactYields"]!["Faith"]=1,z=>z["Yields"]!["Faith"]=null,z=>z["Status"]="Camp"}){
            Test(TestBody(full,Row(change))=="Mismatch");Test(TestBody(old,Row(change))=="Unavailable");
        }
        var noTotal=Row(z=>z["LiveMeasures"]!["SumOfFaithInSettlementExact"]=null);
        Test(TestBody(full,noTotal)=="Mismatch");
        Test(TestBody(full.Replace(" The separate city total is 0.",""),noTotal)=="Match");
        var now=Row(z=>z["Districts"]![0]!["Yields"]!["Faith"]=0);
        Test(TestBody(full,now)=="Mismatch");Test(TestBody(old,now)=="NoSplit");
    }
}
