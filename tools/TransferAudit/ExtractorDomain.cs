using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The original comparison against ResourceExtractors is kept unchanged.
    // Only a new independent observation can account for a built district that
    // was absent from that roster. Neither its yield nor its access is inferred.
    static bool BoundOutsideExtractor(J view,J shown,J d,int viewer,int width,int height)
    {
        int col=d.I("Column"),row=d.I("Row"),region=d.I("Territory");
        if(width<=0 || height<=0 || col<0 || col>=width || row<0 || row>=height ||
           (long)width*height>int.MaxValue || region<0 || viewer<0 || d.P("Listed").ValueKind!=JsonValueKind.False ||
           d.P("Id").ValueKind!=JsonValueKind.Number || !PositiveId(d.P("Id").Value()) || !UniqueKeys(d))return false;
        int tile=col+row*width;
        if(view.At("Meta.EmpireIndex").D()!=viewer || view.At("Meta.WorldSeed").Known() ||
           view.At("Meta.IsAlive").ValueKind!=JsonValueKind.True || view.P("UnavailableSections").ValueKind!=JsonValueKind.Array ||
           view.List("UnavailableSections").Any() || !view.P("Map").B("HexTilesIncluded") ||
           view.P("Map").List("ExploredHexTiles").Where(c=>c.I("TileIndex")==tile ||
              c.P("VisibleDistrictGuid").Value()==d.P("Id").Value()).Take(2).ToArray() is not [var hex] ||
           hex.S("VisibilityState")!="LiveVisible" || !ExactSite(d,hex,width,height) || hex.I("TerritoryIndex")!=region ||
           hex.P("VisibleDistrictGuid").Value()!=d.P("Id").Value() || hex.S("DistrictName")!=d.S("Definition") ||
           !MemoryName(d.S("Resource")) || !MemoryName(d.S("Ledger")) || hex.S("ResourceDepositName")!=d.S("Resource") ||
           hex.I("ResourceDepositIndex")<0 ||
           view.P("Map").List("ExploredTerritories").Where(t=>t.I("TerritoryIndex")==region).Take(2).ToArray() is not [var land] ||
           land.I("OwnerEmpireIndex")!=viewer || land.P("SettlementGuid").Value()!=shown.P("SettlementGuid").Value() ||
           land.List("ExploredResourceDeposits").Where(z=>z.I("TileIndex")==tile ||
                z.I("DepositIndex")==hex.I("ResourceDepositIndex")).Take(2).ToArray() is not [var deposit] ||
           !ExactSite(d,deposit,width,height) || deposit.I("DepositIndex")!=hex.I("ResourceDepositIndex") ||
           deposit.I("TerritoryIndex")!=region || deposit.I("OwnerEmpireIndex")!=viewer ||
           !deposit.B("ExtractorStateKnown") || !deposit.B("HasExtractor") || deposit.S("ResourceName")!=d.S("Resource") ||
           shown.List("Districts").Where(z=>z.I("TileIndex")==tile || z.P("DistrictGuid").Value()==d.P("Id").Value())
             .Take(2).ToArray() is not [var card] || card.P("DistrictGuid").Value()!=d.P("Id").Value() ||
           !card.B("ExtractResource") || card.S("InactiveFlags")!=d.S("Inactive") || card.S("DefinitionName")!=d.S("Definition") ||
           !ExactSite(d,card,width,height) || d.S("Inactive")=="CityBesieged" && card.S("Status")!="Inactive")return false;
        return view.P("Economy").List("Resources").Where(b=>b.S("Name")==d.S("Ledger") || b.S("MapResourceName")==d.S("Resource"))
            .Take(2).ToArray() is [var balance] && balance.S("Name")==d.S("Ledger") && balance.S("MapResourceName")==d.S("Resource") &&
            balance.B("HasAppeared") && balance.B("IsDiscovered");
    }

    static string FacilityDomain(J raw,J shown,J view,int viewer,int width,int height,int scale)
    {
        if(!HasRows(raw,"UnlistedExtractors") || !DistinctFacilities(raw,width,height) || !UniqueKeys(raw) ||
           !HasRows(shown,"Districts") || scale<=0)return "Unavailable";
        var extra=raw.List("UnlistedExtractors").ToArray();
        var installed=raw.List("Extractors").ToArray();
        if(extra.Length==0)return "NoUnlisted";
        if(extra.Length>10000 || installed.Any(a=>a.P("Listed").ValueKind!=JsonValueKind.Undefined) ||
            extra.Any(x=>!BoundOutsideExtractor(view,shown,x,viewer,width,height)))return "Mismatch";
        // Mirror the observer's nonnegative local-amount contract for the supplement only.
        if(extra.Any(x=>NativeDecimal(x.P("LocalProduced"),scale) is not >=0 ||
                       NativeDecimal(x.P("DepositAmount"),scale) is not >=0))return "Unavailable";
        // Explicit union of two disjoint native arrays, preserving all field values.
        // Existing comparisons enforce exact type, territory, owner, tile and ledger.
        var all=installed.Concat(extra).ToArray();
        if(all.Length!=all.Select(x=>x.P("Id").Value()).Distinct().Count() ||
           all.Length!=all.Select(x=>(x.I("Column"),x.I("Row"))).Distinct().Count())return "Mismatch";
        var union=JsonSerializer.SerializeToElement(new{Id=raw.P("Id"),Status=raw.S("Status"),
            Column=raw.I("Column"),Row=raw.I("Row"),Extractors=all});
        return AlignFacility(union,shown,view.P("Economy"),width,height,scale,view);
    }

    static void OutsideControls(Action<bool,string> check)
    {
        J Jx(object x)=>JsonSerializer.SerializeToElement(x);
        var row=new{Id=501,Column=1,Row=1,Territory=13,Definition="Extension_Base_Luxury",Ledger="Luxury21",Resource="Resource21",
            Inactive="CityBesieged",Listed=false,Access=0,Produced=0,DepositAmount=2000,LocalProduced=6000};
        var town=new{Id=100,Status="City",Column=2,Row=1,Extractors=Array.Empty<object>(),UnlistedExtractors=new[]{row}};
        var district=new{TileIndex=5,Column=1,Row=1,DistrictGuid=501,ExtractResource=true,DefinitionName=row.Definition,InactiveFlags=row.Inactive,Status="Inactive"};
        var option=new{TileIndex=5,Column=1,Row=1,TerritoryIndex=13,ResourceName=row.Resource,NormalizedResourceId=row.Ledger,
            ExtractorDefinitionName=row.Definition,AlreadyExtracted=true};
        var site=new{SettlementGuid=100,Column=2,Row=1,TileIndex=6,Status="City",Districts=new[]{district},DepositDevelopmentOptions=new[]{option}};
        var hex=new{TileIndex=5,Column=1,Row=1,TerritoryIndex=13,ResourceDepositIndex=3,ResourceDepositName=row.Resource,
            VisibleDistrictGuid=501,VisibilityState="LiveVisible",DistrictName=row.Definition};
        var deposit=new{TileIndex=5,Column=1,Row=1,TerritoryIndex=13,OwnerEmpireIndex=1,DepositIndex=3,ResourceName=row.Resource,
            HasExtractor=true,ExtractorStateKnown=true,ProvidedAccessCount=2};
        var region=new{TerritoryIndex=13,OwnerEmpireIndex=1,SettlementGuid=100,ExploredResourceDeposits=new[]{deposit}};
        var balance=new{Name=row.Ledger,MapResourceName=row.Resource,ProducedAccessCount=0m,TotalAccessCountExact=0m,IsDiscovered=true,HasAppeared=true};
        var map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{hex},ExploredTerritories=new[]{region}};
        var v=new{Meta=new{EmpireIndex=1,IsAlive=true},Economy=new{Resources=new[]{balance}},Map=map,UnavailableSections=Array.Empty<int>()};
        string State(object t,object? s=null,object? snapshot=null)=>FacilityDomain(Jx(t),Jx(s??site),Jx(snapshot??v),1,4,4,1000);
        check(State(town)=="Match","outside extractor ledger");
        var idOnly=new{row.Id,row.Column,row.Row,row.Territory,row.Definition,row.Inactive,row.Resource,row.Ledger,row.Listed};
        var scoped=new{town.Id,town.Status,town.Column,town.Row,town.Extractors,UnlistedExtractors=(object?)null,
            Updated=9,UnlistedExtractorGuard="ResourceClock",ResourceClockKind="Unset",SuspendedExtractorIdentity=new[]{idOnly}};
        var now=new{Meta=new{EmpireIndex=1,IsAlive=true,WorldHeight=4,WorldWidth=4,SandboxFrame=21,SeatObservationSequence=50},
            v.Economy,v.Map,v.UnavailableSections};
        string DistrictOnly(object x,object? c=null,object? reading=null,int seat=1,int observed=22)=>
            SuspendedObservation(Jx(x),Jx(c??site),Jx(reading??now),seat,4,4,21,observed);
        check(DistrictOnly(scoped)=="Match","223.typed-identity");
        check(State(scoped)=="Unavailable","223.no-amounts");
        check(DistrictOnly(scoped with {ResourceClockKind="Bound"})!="Match","223.no-clock");
        check(DistrictOnly(scoped with {UnlistedExtractors=Array.Empty<object>()})!="Match","223.ambiguous");
        check(DistrictOnly(scoped with {Status="Camp"})!="Match","223.camp");
        check(DistrictOnly(scoped with {Updated=23})!="Match" && DistrictOnly(scoped with {Updated=-1})!="Match","223.city-stamp");
        check(DistrictOnly(scoped,seat:0)!="Match" && DistrictOnly(scoped,observed:23)!="Match","223.viewer-frame");
        check(DistrictOnly(scoped,reading:new{Meta=now.Meta with {SeatObservationSequence=0},v.Map,v.Economy,v.UnavailableSections})!="Match","223.no-obs");
        check(DistrictOnly(scoped with {SuspendedExtractorIdentity=[idOnly,idOnly]})!="Match","223.duplicate");
        check(DistrictOnly(scoped with {SuspendedExtractorIdentity=[]})!="Match","223.empty");
        check(DistrictOnly(scoped with {SuspendedExtractorIdentity=[idOnly with {Listed=true}]})!="Match","223.listed");
        check(DistrictOnly(scoped with {SuspendedExtractorIdentity=[idOnly with {Inactive="None"}]})!="Match","223.not-inactive");
        check(DistrictOnly(scoped,site with {Districts=[district with {Status="Active"}]})!="Match","223.player-active");
        check(DistrictOnly(scoped,reading:new{now.Meta,Map=map with {ExploredHexTiles=[hex with {VisibilityState="ExploredFogged"}]},v.Economy,v.UnavailableSections})!="Match","223.hidden");
        check(DistrictOnly(scoped,reading:new{now.Meta,Map=map with {ExploredTerritories=[region with {OwnerEmpireIndex=0}]},v.Economy,v.UnavailableSections})!="Match","223.not-owned");
        check(DistrictOnly(new{town.Id,town.Column,town.Row,town.Status,town.Extractors,scoped.Updated,scoped.ResourceClockKind,
            scoped.UnlistedExtractors,scoped.UnlistedExtractorGuard,SuspendedExtractorIdentity=new[]{row}})!="Match","223.quantities-rejected");
        check(AlignFacility(Jx(town),Jx(site),Jx(v.Economy),4,4,1000)=="Mismatch","preserve raw roster disagreement");
        check(State(town with {UnlistedExtractors=[]})=="NoUnlisted","outside array empty");
        check(State(new{town.Id,town.Extractors})=="Unavailable","old sample cannot prove unlisted presence");
        check(State(town with {Extractors=[new {row.Id,row.Column,row.Row,row.Territory,row.Definition,row.Inactive,row.Ledger,row.Resource}]})!="Match","disjoint arrays");
        foreach(var bad in new[]{row with{Id=502},row with{Column=0},row with{Row=0},row with{Listed=true},row with{Ledger="Luxury22"},
            row with{Resource="Resource22"},row with{Inactive="None"},row with{Produced=1},row with{Access=1},row with{Territory=14}})
            check(State(town with {UnlistedExtractors=[bad]})!="Match","incorrect native extractor");
        check(State(town,site with {Districts=[district,district]})!="Match","duplicate district");
        check(State(town,site with {Districts=[district with{Status="Active"}]})!="Match","district active");
        check(State(town,snapshot:v with {Map=map with {ExploredHexTiles=[hex with{VisibilityState="Hidden"}]}})!="Match","fog");
        check(State(town,snapshot:v with {Map=map with {ExploredTerritories=[region with{OwnerEmpireIndex=0}]}})!="Match","other owner");
        check(State(town,snapshot:v with {Economy=new{Resources=new[]{balance with{HasAppeared=false}}}})!="Match","unavailable slot");
    }
}
