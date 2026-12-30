using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void CheckRegionLinks(Action<bool,string> verify)
    {
        J Change(J x,Action<JsonNode> edit){
            var n=JsonNode.Parse(x.GetRawText())!;edit(n);return JsonSerializer.SerializeToElement(n);
        }
        J View(bool after){
            object Region(int i)=>new{TerritoryIndex=i,OwnerEmpireIndex=2,SettlementGuid=i==42 && !after?882:736,
                SettlementStatus=i==42 && !after?"Camp":"City",SettlementCenterTileIndex=i==42 && !after?2:0,
                IsOwnedByCity=i==41 || after,AdminCenterTileIndex=i==41?0:2};
            object Cell(int i)=>new{TileIndex=i,Column=i,Row=0,TerritoryIndex=i==0?41:42,VisibilityState="LiveVisible"};
            var city=new{SettlementGuid=736,Status="City",TileIndex=0,Column=0,Row=0,MainTerritoryIndex=41,
                AttachedTerritoryIndices=after?new[]{41,42}:new[]{41},StabilityTarget=100,
                AttachableTerritories=new[]{new{CampSettlementGuid=882,TerritoryIndex=42,AttachCurrency="Influence",
                    CanAttachNow=true,FailureFlags="None",AttachCost=8,AttachCostExact=8}}};
            var camp=new{SettlementGuid=882,Status="Camp",TileIndex=2,Column=2,Row=0,MainTerritoryIndex=42,
                AttachedTerritoryIndices=new[]{42}};
            return JsonSerializer.SerializeToElement(new{
                Meta=new{GameId="g",LoadId="l",Turn=5,EmpireIndex=2,SandboxFrame=after?782:779,WorldWidth=4,WorldHeight=1},
                Economy=new{InfluenceStockExact=after?3:11,MoneyStockExact=12.75m},UnavailableSections=Array.Empty<string>(),
                Settlements=after?new object[]{city}:new object[]{city,camp},
                Map=new{HexTilesIncluded=true,ExploredTerritories=new[]{Region(41),Region(42)},ExploredHexTiles=new[]{Cell(0),Cell(2)}}
            });
        }
        SimulationWitness Witness(bool after){
            object Site(bool camp)=>new{Id=camp?882:736,Status=camp?"Camp":"City",Column=camp?2:0,Row=0,
                Land=new{Territories=camp?new[]{42}:after?new[]{41,42}:new[]{41},ReverseLinks=true}};
            var sim=JsonSerializer.SerializeToElement(new{Seat=2,Frame=after?783:780,EconomicReadback=1,RegionReadback=1,
                Settlements=after?new[]{Site(false)}:new[]{Site(false),Site(true)},
                Balances=new{Money=12750,Influence=after?3000:11000}});
            return new(5,2,after?782:779,4,1,1000,sim,Digest(sim.GetRawText()));
        }
        var args=JsonSerializer.SerializeToElement(new{cityId="736",outpostId="882"});
        var cmd=JsonSerializer.SerializeToElement(new{citySettlementGuid="736",campSettlementGuid="882",
            territoryIndex="42",currency="Influence",cost="8"});
        const string old="SUCCESS: Outpost 882 in territory 42 joined city 736. Stability target 100 -> 100. "+
            "Influence 11.0 -> 3.0, Money 12.75 -> 12.75 (all balance changes).";
        const string now=old+" Attachment quote F779 was 8 Influence. At F782 the administrative center is (2,0), city center (0,0).";
        var w=new ActionWitness(5,2,1,4,782,"attach_territory_to_city","OrderAttachTerritoryToCity",cmd,args,View(false),View(true),now,null);
        var a=Witness(false);var b=Witness(true);
        var link=ReadAttachment(w)!;
        int n=0;
        void Test(bool success)=>verify(success,"27.region."+(++n));
        Test(link!=null);
        Test(AttachmentFeedback(w,link!));
        Test(AttachmentFeedback(w with {Body=old},link!));
        Test(AttachedRegion(w,a,b).State=="Match");
        var missing=b with {Actual=Change(b.Actual,x=>x.AsObject().Remove("RegionReadback"))};
        Test(AttachedRegion(w,a,missing).State=="ContextOnly");
        foreach(var bad in new[]{now.Replace("F779","F781"),now.Replace("(2,0)","(3,0)"),
            now.Replace("city 736","city 999"),now.Replace("8 Influence","1 Influence"),
            now.Replace("11.0","10.0"),now.Replace("territory 42","territory 41"),
            old+old,old+" Attachment quote changed."})
            Test(!AttachmentFeedback(w with {Body=bad},link!));
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["Meta"]!["EmpireIndex"]=1,x=>x["Meta"]!["SandboxFrame"]=779,
            x=>x["Meta"]!["LoadId"]="old",x=>x["Meta"]!["WorldWidth"]=5,
            x=>x["Map"]!["ExploredTerritories"]![1]!["SettlementGuid"]=882,
            x=>x["Map"]!["ExploredTerritories"]![1]!["AdminCenterTileIndex"]=0,
            x=>x["Map"]!["ExploredTerritories"]![1]!["OwnerEmpireIndex"]=1,
            x=>x["Map"]!["ExploredTerritories"]![1]!["IsOwnedByCity"]=false,
            x=>x["Map"]!["ExploredHexTiles"]![1]!["VisibilityState"]="Detected",
            x=>x["Settlements"]![0]!["AttachedTerritoryIndices"]![1]=45,
            x=>x["Settlements"]![0]!["AttachedTerritoryIndices"]!.AsArray().Add(42),
            x=>x["Settlements"]![0]!["MainTerritoryIndex"]=42,
            x=>x["Settlements"]!.AsArray().Add(JsonNode.Parse(w.Before.GetProperty("Settlements")[1].GetRawText())),
            x=>x["Settlements"]![0]!["Column"]=2})
            Test(ReadAttachment(w with {After=Change(w.After,change)})==null);
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["Territories"]![0]=42,x=>x["Territories"]![1]=50,x=>x["ReverseLinks"]=false})
            Test(AttachedRegion(w,a,b with {Actual=Change(b.Actual,x=>change(x["Settlements"]![0]!["Land"]!))}).State!="Match");
        foreach(Action<JsonNode> edit in new Action<JsonNode>[]{
            x=>x["currency"]="Money",x=>x["cost"]="9",x=>x["territoryIndex"]="41",
            x=>x["campSettlementGuid"]="888",x=>x["citySettlementGuid"]="735"})
            Test(ReadAttachment(w with {Parameters=Change(cmd,edit)})==null);
        Test(ReadAttachment(w with {Args=Change(args,x=>x["outpostId"]="883")})==null);
        Test(AttachedRegion(w,a,b with {Actual=Change(b.Actual,x=>x["Balances"]!["Influence"]=4500)}).State=="Mismatch");
        Test(AttachedRegion(w,a,b with {Frame=783}).State!="Match");
        Test(AttachedRegion(w,a,b with {Actual=Change(b.Actual,x=>x["Settlements"]![0]!["Id"]=884)}).State!="Match");
    }
}
