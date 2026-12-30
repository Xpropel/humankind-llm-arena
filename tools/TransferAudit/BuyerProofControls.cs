using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    void BuyerControls(Action<bool,string> test,Func<J,Action<JsonNode>,J> edit)
    {
        var ids=new{ViewerEmpireIndex=2,PartnerEmpireIndex=3};
        var offers=new[]{"Resource16","Resource27"}.Select(id=>new{ResourceType=id,ResourceName="Luxury"+id.Substring(8),
            PurchasedCount=1,NativeDeliveredAccessCount=1m,IsSharedExchange=false,SharedCount=0}).ToArray();
        var external=new{CurrentUpkeepExact=15.933m,BaseUpkeepExact=20.8m,HasSharedResourcesDescriptor=false,Offers=offers};
        var visible=JsonSerializer.SerializeToElement(new{
            Meta=new{Turn=11,EmpireIndex=2,SandboxFrame=20,NumberOfMajorEmpires=4},
            Diplomacy=new{MajorRelations=new[]{new{OtherEmpireIndex=3,OtherIsAlive=true,IsFullyKnown=true,
                DiplomaticState="Peace",ViewerAccess=ids,Conflict=ids,ExternalTrade=external}}}});
        var items=offers.Select(x=>new{Code=x.ResourceType,Name=x.ResourceName,Licensed=1000,Delivered=1000});
        var sim=JsonSerializer.SerializeToElement(new{Seat=2,Frame=21,BuyerReadback=1,MaintenanceReadback=1,
            BuyerLedger=new[]{new{Buyer=2,Seller=3,Maintenance=20800,BaseMaintenance=20800,DiversifiedMaintenance=15933,Items=items}}});
        static JsonNode Link(JsonNode x)=>x["BuyerLedger"]![0]!;
        static JsonNode PeerRow(JsonNode x)=>x["Diplomacy"]!["MajorRelations"]![0]!;
        static JsonNode Terms(JsonNode x)=>PeerRow(x)["ExternalTrade"]!;
        void Run(J v,J s,bool repeat=false){checks.Clear();CompareBuyer(v,s,11,2,20,1000,!repeat);}
        int N(string verdict)=>checks.Count(x=>x.Status==verdict);
        Run(visible,sim);
        test(checks.Count==6 && N("Match")==6 && checks.Count(x=>x.Key=="Partner3.Current")==1,"63.buyer-link-once");
        Run(visible,sim,true);
        test(N("Match")==6 && checks.All(x=>x.Stage=="SimulationBuyerRepeat"),"63.repeat");
        Run(visible,edit(sim,x=>x.AsObject().Remove("MaintenanceReadback")));
        test(N("Match")==5 && N("NoDirectCurrent")==1,"63.earlier-reader");
        Run(visible,edit(sim,x=>x.AsObject().Remove("BuyerReadback")));
        test(checks.Count==0,"63.no-buyer");
        foreach(var (key,change) in new (string,Action<JsonNode>)[]{
            ("swapped",x=>Link(x)["DiversifiedMaintenance"]=20800),("storage",x=>Link(x)["BaseMaintenance"]=15933),
            ("missing-license",x=>Link(x)["Items"]![0]!["Licensed"]=0),
            ("short-delivery",x=>Link(x)["Items"]![1]!["Delivered"]=500)}){
            Run(visible,edit(sim,change));
            test(N("Mismatch")==1 && N("Match")==5,"63.native-"+key);
        }
        foreach(var (key,change) in new (string,Action<JsonNode>)[]{
            ("cost",x=>Terms(x)["CurrentUpkeepExact"]=15.93m),("basis",x=>Terms(x)["BaseUpkeepExact"]=15.933m),
            ("license",x=>Terms(x)["Offers"]![1]!["PurchasedCount"]=2),
            ("received",x=>Terms(x)["Offers"]![0]!["NativeDeliveredAccessCount"]=2)}){
            Run(edit(visible,change),sim);
            test(N("Mismatch")==1 && N("Match")==5,"63.player-"+key);
        }
        foreach(var (key,change) in new (string,Action<JsonNode>)[]{
            ("observer",x=>x["Seat"]=3),("prior",x=>x["Frame"]=20),("late",x=>x["Frame"]=22),
            ("buyer",x=>Link(x)["Buyer"]=1),("seller",x=>Link(x)["Seller"]=1),
            ("duplicate",x=>x["BuyerLedger"]!.AsArray().Add(Link(x).DeepClone())),
            ("missing",x=>Link(x)["DiversifiedMaintenance"]=null),("overflow",x=>Link(x)["Maintenance"]=int.MaxValue),
            ("unit",x=>Link(x)["Items"]![0]!["Licensed"]=0.5m),
            ("alias",x=>Link(x)["Items"]![0]!["Name"]="Luxury27"),
            ("duplicate-item",x=>Link(x)["Items"]!.AsArray().Add(Link(x)["Items"]![0]!.DeepClone()))}){
            Run(visible,edit(sim,change));
            test(N("Match")<6 && N("Unbound")+N("Unavailable")>0,"63.incomplete-"+key);
        }
        foreach(var (key,change) in new (string,Action<JsonNode>)[]{
            ("turn",x=>x["Meta"]!["Turn"]=12),("other",x=>PeerRow(x)["ViewerAccess"]!["PartnerEmpireIndex"]=1),
            ("owner",x=>PeerRow(x)["Conflict"]!["ViewerEmpireIndex"]=1),
            ("pooled",x=>Terms(x)["HasSharedResourcesDescriptor"]=true),
            ("hidden",x=>PeerRow(x)["IsFullyKnown"]=false),
            ("offer",x=>Terms(x)["Offers"]!.AsArray().RemoveAt(1)),
            ("missing-access",x=>Terms(x)["Offers"]![0]!["NativeDeliveredAccessCount"]=null)}){
            Run(edit(visible,change),sim);
            test(N("Match")<6 && (!checks.Any() || N("Unbound")+N("SharedOrUnknown")+N("MissingVisibleRow")+N("Unavailable")>0),
                "63.incomplete-page-"+key);
        }
        checks.Clear();
    }
}