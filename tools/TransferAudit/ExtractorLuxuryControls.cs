using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void LuxuryControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Row(object value)=>JsonSerializer.SerializeToElement(value);
        const string wonder="Extension_ArtificialWonder_Era1_HangingGardensOfBabylon";
        var extractor=new{Id=1385,Column=38,Row=21,Territory=42,Definition=wonder,Inactive="None",Resource="Resource16",
            Ledger="Luxury16",LocalProduced=1000,DepositAmount=1000,Produced=3000,Access=5000};
        var native=new{Id=949,Column=43,Row=18,Status="City",Extractors=new[]{extractor}};
        var source=Row(native);
        var card=new{DistrictGuid=1385,TileIndex=1634,Column=38,Row=21,DefinitionName=wonder,IsWondrous=true,ExtractResource=true,
            InactiveFlags="None",ExtractorPoiConstraint="AnyLuxuryDeposit",ExtractorResourceName="Any"};
        var menu=new{TileIndex=1634,Column=38,Row=21,TerritoryIndex=42,DepositIndex=56,AlreadyExtracted=true,IsStrategic=false,
            NormalizedResourceId="Luxury16",ResourceName="Resource16",ExtractorDefinitionName="Extension_Base_Luxury"};
        var site=new{SettlementGuid=949,TileIndex=1411,Column=43,Row=18,MainTerritoryIndex=42,Status="City",
            Districts=new[]{card},DepositDevelopmentOptions=new[]{menu}};
        var h=new{TileIndex=1634,Column=38,Row=21,VisibilityState="LiveVisible",TerritoryIndex=42,VisibleDistrictGuid=1385,
            DistrictName=wonder,ResourceDepositName="Resource16",ResourceDepositIndex=56};
        var v=Row(new{Meta=new{Turn=147,SandboxFrame=42,GameId="game",LoadId="load",EmpireIndex=1,IsAlive=true,
            SeatObservationSequence=9,WorldWidth=76,WorldHeight=43,BridgeVersion="0.6.20"},UnavailableSections=Array.Empty<string>(),
            Settlements=new[]{site},Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{h},
            ExploredTerritories=new[]{new{TerritoryIndex=42,OwnerEmpireIndex=1,SettlementGuid=949}}},
            Economy=new{Resources=new[]{new{Name="Luxury16",MapResourceName="Resource16",ProducedAccessCount=3,TotalAccessCountExact=5}}}});
        string Read(J view,J sample)=>AlignFacility(sample,view.List("Settlements").First(),view.P("Economy"),76,43,1000,view);
        check(Read(v,source)=="Match" && AlignFacility(source,Row(site),v.P("Economy"),76,43,1000)=="Mismatch","97.built-vs-menu");
        const string upgrade="Extension_Wondrous_Resource16";
        var other=edit(v,n=>{
            var d=n["Settlements"]![0]!["Districts"]![0]!;
            d["DefinitionName"]=upgrade;d["ExtractorPoiConstraint"]="Authorized";d["ExtractorResourceName"]="Luxury16";
            n["Map"]!["ExploredHexTiles"]![0]!["DistrictName"]=upgrade;
        });
        check(Read(other,Row(native with{Extractors=[extractor with{Definition=upgrade}]}))=="Match" && Read(other,source)=="Mismatch","97.named-source");
        foreach(var (key,change) in new (string,Action<JsonNode>)[]{
            ("owner",n=>n["Meta"]!["EmpireIndex"]=2),("seed",n=>n["Meta"]!["WorldSeed"]=9),
            ("capture",n=>n["Meta"]!["SeatObservationSequence"]=0),("scope",n=>n["Meta"]!["GameId"]=""),
            ("ownership",n=>n["Map"]!["ExploredTerritories"]![0]!["SettlementGuid"]=1000),
            ("map",n=>n["Map"]!["HexTilesIncluded"]=false),("fog",n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="Detected"),
            ("index",n=>n["Map"]!["ExploredHexTiles"]![0]!["ResourceDepositIndex"]=5),
            ("resource",n=>n["Map"]!["ExploredHexTiles"]![0]!["ResourceDepositName"]="Resource17"),
            ("cell",n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibleDistrictGuid"]=777),
            ("label",n=>n["Map"]!["ExploredHexTiles"]![0]!["DistrictName"]="Extension_Base_Luxury"),
            ("extra",n=>n["Map"]!["ExploredHexTiles"]!.AsArray().Add(JsonSerializer.SerializeToNode(h))),
            ("duplicate",n=>n["Settlements"]!.AsArray().Add(JsonSerializer.SerializeToNode(site))),
            ("territory",n=>n["Settlements"]![0]!["MainTerritoryIndex"]=8),
            ("ledger",n=>n["Economy"]!["Resources"]![0]!["TotalAccessCountExact"]=4),
            ("own",n=>n["Economy"]!["Resources"]![0]!["ProducedAccessCount"]=2),
            ("active",n=>n["Settlements"]![0]!["Districts"]![0]!["InactiveFlags"]="Disabled"),
            ("poison",n=>n["Settlements"]![0]!["Districts"]![0]!["ExtractorResourceName"]="Luxury10"),
            ("flag",n=>n["Settlements"]![0]!["Districts"]![0]!["IsWondrous"]=false),
            ("poi",n=>n["Settlements"]![0]!["Districts"]![0]!["ExtractorPoiConstraint"]="Authorized"),
            ("duplicate-site",n=>n["Settlements"]![0]!["Districts"]!.AsArray().Add(JsonSerializer.SerializeToNode(card))),
            ("buildable",n=>n["Settlements"]![0]!["DepositDevelopmentOptions"]![0]!["AlreadyExtracted"]=false),
            ("identity",n=>n["Settlements"]![0]!["DepositDevelopmentOptions"]![0]!["NormalizedResourceId"]="Luxury15"),
            ("unknown",n=>n["Settlements"]![0]!["DepositDevelopmentOptions"]![0]!["ExtractorDefinitionName"]="OTHER"),
            ("class",n=>n["Settlements"]![0]!["DepositDevelopmentOptions"]![0]!["IsStrategic"]=true)})
            check(Read(edit(v,change),source)!="Match","97.unsupported-"+key);
        foreach(var (key,change) in new (string,Action<JsonNode>)[]{
            ("id",n=>n["Id"]=1386),("name",n=>n["Definition"]="Other"),("ledger",n=>n["Ledger"]="Luxury17"),
            ("production",n=>n["Produced"]=2000),("access",n=>n["Access"]=6000),("territory",n=>n["Territory"]=17),
            ("resource",n=>n["Resource"]="Resource11"),("stock",n=>n["DepositAmount"]=int.MaxValue)})
            check(Read(v,edit(source,n=>change(n["Extractors"]![0]!)))!="Match","97.native-"+key);
    }
}