using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void PeopleExtensionControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit,
        ActionWitness source,SimulationWitness before,SimulationWitness after)
    {
        int n=0;
        void Test(bool x)=>check(x,"238.extension."+(++n));
        const string item="Extension_Trial";
        JsonNode Town(JsonNode x)=>x["Settlements"]![0]!;
        JsonNode Head(JsonNode x)=>Town(x)["ConstructionQueue"]![0]!;
        JsonNode Hex(JsonNode x)=>x["Map"]!["ExploredHexTiles"]![0]!;
        JsonNode Site(JsonNode x)=>Town(x)["Districts"]![0]!;
        var primary=edit(source.Primary,x=>{
            var tag=x["ObservedBuyout"]!;
            tag["Project"]=null;tag["DefinitionName"]=item;tag["TileIndex"]=12;
            tag["HasBeenBuyWith"]="Population";tag["Completed"]=true;tag["HasBeenBoughtOut"]=true;tag["FailureFlags"]="None";
        });
        J Frame(J value,bool initial)=>edit(value,x=>{
            x["Meta"]!["BridgeVersion"]="0.6.20";x["Meta"]!["WorldWrap"]=false;
            x["WondersAndProjects"]!["EmpireWideConstructions"]=new JsonArray();
            var y=Town(x)["LiveMeasures"]!["ExactYields"]!;
            y["Industry"]=initial?8:6;y["StabilityTarget"]=initial?87:95;
            if(!initial)return;
            var q=Head(x);q["DefinitionName"]=item;q["Category"]="ExtensionDistrict";
            q["TargetColumn"]=2;q["TargetRow"]=1;q["TargetTileIndex"]=12;
        });
        var left=Frame(source.Before,true);var right=Frame(source.After,false);
        var pre=before with{Actual=edit(before.Actual,x=>{
            x["Projects"]=new JsonArray();
            var q=Town(x)["Construction"]!["Items"]![0]!;
            q["Definition"]=item;q["Shared"]=false;q["Placed"]=true;q["Column"]=2;q["Row"]=1;
        })};
        const string head="SUCCESS: Native completion confirmed for Extension_Trial in settlement 45 using Population. "+
            "Native payment 2 Population. Later cityId=45 F43 | Jobs assigned/slots Food 5/10, Industry 0/10, Money 0/10, Science 0/10 | "+
            "Head [0] Extension_B Flags=None Frozen=False PopulationPrice=1 PopulationAffordable=True.";
        const string extra="Own cityId=45 F40 -> F43 | Converted exploitation (2,1) Extension_Trial districtId=30 | "+
            "Completed constructionId=67 | Queue 2 -> 1 next=70 | Observed population 7 -> 5.";
        const string rates="City rates cityId=45 F40 -> F43 | Food net/t 1 -> 2 | Industry/t 8 -> 6 | Stability target (%) 87 -> 95.";
        string body=string.Join("\n",head,extra,rates);
        var w=source with{Before=left,After=right,Primary=primary,Body=body};
        var p=ReadPeopleExtension(w);
        Test(p is {Converted:true});
        if(p==null)return;
        Test(!IsPopulationProject(w) && ReadPopulationProject(w)==null);
        Test(PeopleReceipt(w,p)==true && NativePeopleOrder(w,p,pre,after));
        Test(PeopleReceipt(w with{Body=body.Replace("\n","\r\n")},p)==true);
        Test(PeopleReceipt(w with{Body=head},p)==null);
        Test(PeopleReceipt(w with{Body=head+"\n"+extra},p)==null);
        var vacant=w with{Before=edit(left,x=>Town(x)["Districts"]=new JsonArray()),Body=body.Replace("Converted exploitation","New district")};
        Test(ReadPeopleExtension(vacant) is {Converted:false} a && PeopleReceipt(vacant,a)==true &&
            NativePeopleOrder(vacant,a,pre,after));
        Test(PeopleReceipt(vacant,p)==false);
        foreach(string value in new[]{"Native payment 2","Extension_Trial","Jobs assigned/slots","Industry 0/10","Price=1",
            "settlement 45","F43","F40","(2,1)","districtId=30","constructionId=67","2 -> 1","next=70","7 -> 5",
            "1 -> 2","8 -> 6","87 -> 95","City rates","Stability target"})
            Test(PeopleReceipt(w with{Body=body.Replace(value,"altered")},p)==false);
        foreach(string more in new[]{head,extra,rates,"Food net/t 1 -> 4","Observed population 1 -> 0.","Native payment 2 Population."})
            Test(PeopleReceipt(w with{Body=body+"\n"+more},p)==false);
        foreach(string key in new[]{"SettlementGuid","DefinitionName","TileIndex","Turn","ConstructionId","OrderType",
            "PopulationInvested","HasBeenBuyWith","HasBeenBoughtOut","Completed","FailureFlags","LoadId","ViewerEmpireIndex"})
            Test(ReadPeopleExtension(w with{Primary=edit(primary,x=>x["ObservedBuyout"]![key]=null)})==null);
        foreach(string key in new[]{"Project","CompletionPopulationInvestedExact","MoneyPaidExact","InfluencePaidExact","CompletionMoneyPaidExact"})
            Test(ReadPeopleExtension(w with{Primary=edit(primary,x=>x["ObservedBuyout"]![key]=0)})==null);
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>Town(x)["Population"]=null,x=>Town(x)["LiveMeasures"]!["ExactYields"]!["Population"]=null,
            x=>Town(x)["QueuedPopulation"]=1,x=>Town(x)["LiveMeasures"]!["InvestedPopulation"]=1,
            x=>Site(x)["DistrictGuid"]=102,x=>Site(x)["InactiveFlags"]="Unavailable",x=>Hex(x)["VisibilityState"]="ExploredFogged",
            x=>x["Meta"]!["WorldSeed"]=8,x=>x["Meta"]!["EmpireIndex"]=3,x=>x["Meta"]!["SandboxFrame"]=55,
            x=>x["Meta"]!["LoadId"]="Other",x=>x["Meta"]!["CapturedAtUtc"]=null,x=>x["Economy"]!["MoneyStockExact"]=5}){
            Test(ReadPeopleExtension(w with{Before=edit(left,change)})==null);
            Test(ReadPeopleExtension(w with{After=edit(right,change)})==null);
        }
        Test(ReadPeopleExtension(w with{Before=edit(left,x=>Head(x)["BuyoutPopulationExact"]=4)})==null);
        Test(ReadPeopleExtension(w with{After=edit(right,x=>Head(x)["ConstructionId"]=67)})==null);
        Test(ReadPeopleExtension(w with{Args=edit(w.Args,x=>x["index"]=1)})==null);
        Test(!NativePeopleOrder(w,p,before,after));
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>Town(x)["PopulationLedger"]!["Population"]=0,x=>Town(x)["PopulationLedger"]!["Invested"]=1000,
            x=>Town(x)["Construction"]!["Count"]=0,x=>Town(x)["Construction"]!["Items"]![0]!["Id"]=11,
            x=>x["Balances"]!["Money"]=9,x=>x["Balances"]!["Influence"]=0,x=>x["Frame"]=300,x=>x["Seat"]=9}){
            Test(!NativePeopleOrder(w,p,pre with{Actual=edit(pre.Actual,change)},after));
            Test(!NativePeopleOrder(w,p,pre,after with{Actual=edit(after.Actual,change)}));
        }
        // Explicit numeric zero must not collapse into a missing count.
        J ZeroCase(J view,int now)=>edit(view,x=>{
            Town(x)["Population"]=now;Town(x)["LiveMeasures"]!["ExactYields"]!["Population"]=now;
            Town(x)["Workplaces"]![0]!["AssignedPopulation"]=now;Town(x)["UiInputs"]!["AssignedPopulation"]=now;
        });
        var zero=w with{Before=ZeroCase(left,2),After=ZeroCase(right,0),
            Body=body.Replace("Food 5/10","Food 0/10").Replace("7 -> 5","2 -> 0")};
        Test(ReadPeopleExtension(zero) is {After:0} emptied && PeopleReceipt(zero,emptied)==true);
        Test(ReadPeopleExtension(zero with{After=edit(zero.After,x=>Town(x)["Population"]=null)})==null);
    }
}
