using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.RegularExpressions;
using static Source;

internal sealed partial class Trial
{
    readonly List<object> depositPrompts=[];
    sealed record DepositLineProof(string City,int Tile,string Status,string[] Currencies,string RowHash,bool Roster);
    static readonly string[] PurchaseCurrencies=["Money","Influence","Population"];
    static bool? DirectMark(J j,string key)=>j.P(key).ValueKind switch{
        JsonValueKind.True=>true,JsonValueKind.False=>false,_=>null};
    static string EffectiveMark(bool? x)=>x switch{true=>"yes",false=>"no",_=>"?"};
    static bool? SiteButton(J city,J d,string currency)
    {
        var q=d.P("PurchaseChecks");
        if(q.ValueKind!=JsonValueKind.Object || q.S("SettlementStatus")!=city.S("Status") ||
            !PurchaseCurrencies.Contains(currency))return null;
        bool? channel=DirectMark(q,currency+"Channel");
        if(currency is "Money" or "Population" && (q.B("Captured") ||
            city.S("Status") is "Camp" or "BeingSettled" or "Evolving"))channel=false;
        return DirectMark(q,currency+"Order") & channel;
    }
    static bool ClosedDepositRow(J d)=>d.P("ExtractionUnlocked").ValueKind==JsonValueKind.False &&
        d.P("CatalogMatchCount").D()==0 && d.P("SimulationCatalogMatchCount").D()==0 &&
        PurchaseCurrencies.All(x=>DirectMark(d,"CanBuyWith"+x)==false) &&
        new[]{"InfluenceTotalExact","MoneyTotalExact","MoneyTotalCost","InfluenceTotalCost","PopulationCost"}.All(k=>d.P(k).ValueKind==JsonValueKind.Null);
    static DepositLineProof? ProveDepositLine(J city,J d,string[] lines)
    {
        string cityId=city.P("SettlementGuid").Value(),name=d.S("ExtractorDefinitionName"),res=d.S("ResourceName");
        int tile=d.I("TileIndex");var q=d.P("PurchaseChecks");
        if(!PositiveId(cityId) || !MemoryName(name) || !MemoryName(res) || tile<0 ||
            d.P("AlreadyExtracted").ValueKind!=JsonValueKind.False || !q.Known() || !UniqueKeys(q) ||
            city.S("Status")!=q.S("SettlementStatus") || !ClosedDepositRow(d) && (d.I("CatalogMatchCount")!=1 || d.I("SimulationCatalogMatchCount")!=1) ||
            PurchaseCurrencies.Any(c=>d.P("CanBuyWith"+c).ValueKind is not (JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null) ||
                q.P(c+"Order").ValueKind is not (JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null) ||
                q.P(c+"Channel").ValueKind is not (JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null) ||
                SiteButton(city,d,c)!=DirectMark(d,"CanBuyWith"+c)))return null;
        string key=$"({d.I("Column")},{d.I("Row")}) {res} {name} ";
        var candidates=lines.Where(l=>l.StartsWith("- **Deposit Development** ",StringComparison.Ordinal) &&
            l.Contains(key,StringComparison.Ordinal)).ToArray();
        if(candidates is not [var line] || line.IndexOf(key,StringComparison.Ordinal)!=line.LastIndexOf(key,StringComparison.Ordinal))return null;
        bool named=line.StartsWith("- **Deposit Development** cityId=",StringComparison.Ordinal);
        if(!named && !line.StartsWith("- **Deposit Development** (develop_deposit op=buyout or invest) ",StringComparison.Ordinal))return null;
        if(named && !line.StartsWith($"- **Deposit Development** cityId={cityId} ({city.S("Status")}) | ",StringComparison.Ordinal))return null;
        string row=line[(line.IndexOf(key,StringComparison.Ordinal)+key.Length)..];
        int next=row.IndexOf(" | (",StringComparison.Ordinal);
        if(next>=0)row=row[..next];
        var codes=new List<string>();
        foreach(string c in PurchaseCurrencies){
            if(SiteButton(city,d,c)==true && DirectMark(d,"CanAfford"+c)!=false && DirectMark(d,"IsPlacementValid")!=false &&
                DirectMark(d,"ExtractionUnlocked")!=false && (c!="Influence" || DirectMark(d,"CanAffordMoneyInstant")!=false))
                codes.Add(c);
        }
        string Flag(string name)=>EffectiveMark(SiteButton(city,d,name));
        if(ClosedDepositRow(d)){
            const string disabled=" | buyout Money=no total=n/a Influence=no total=n/a Population=no buyout=n/a";
            bool camp=city.S("Status")=="Camp" && q.S("SettlementStatus")=="Camp" &&
                DirectMark(q,"Captured")==false && DirectMark(q,"MoneyChannel")==false &&
                DirectMark(q,"PopulationChannel")==false &&
                PurchaseCurrencies.All(c=>DirectMark(q,c+"Order")==false) &&
                row=="LOCKED[Status=Camp]"+disabled+" | Camp has no city production queue. Money and Population buyouts are unavailable.";
            if(!camp && row!="LOCKED"+disabled)return null;
            return new(cityId,tile,"Match",[],Digest(row),named);
        }
        if(q.B("Captured"))return new(cityId,tile,"CapturedReadSeparately",codes.ToArray(),Digest(row),named);
        if(d.P("MoneyTotalExact").D() is not decimal cash || cash<0 ||
            d.P("InfluenceTotalExact").D() is not decimal influence || influence<0)
            return new(cityId,tile,"Unpriced",codes.ToArray(),Digest(row),named);
        string expected=$" | buyout Money={Flag("Money")} total={Number(cash)} Influence={Flag("Influence")} total={Number(influence)} Population={Flag("Population")} buyout=";
        if(row.IndexOf(expected,StringComparison.Ordinal)<0 || row.IndexOf(" | buyout ",StringComparison.Ordinal)!=row.LastIndexOf(" | buyout ",StringComparison.Ordinal) ||
            row.StartsWith("READY | ",StringComparison.Ordinal)!=(codes.Count>0))return null;
        string tail=row[(row.IndexOf(expected,StringComparison.Ordinal)+expected.Length)..];
        if(d.P("PopulationCost").D() is decimal pop && pop>=0 && tail.Split(' ')[0]!=Number(pop))return null;
        return new(cityId,tile,"Match",codes.ToArray(),Digest(row),named);
    }

    void DepositOpening(J v,string[] lines,J document,int t,int seat,int frame,J entry,string viewSha)
    {
        var sites=v.List("Settlements").SelectMany(c=>c.List("DepositDevelopmentOptions").Select(d=>(City:c,Site:d))).ToArray();
        if(!sites.Any(x=>x.Site.P("PurchaseChecks").Known()))return;
        var options=new HashSet<string>();bool complete=true;
        foreach(var (city,d) in sites)
        {
            if(d.B("AlreadyExtracted"))continue;
            int tile=d.I("TileIndex"),x=d.I("Column"),y=d.I("Row");
            int w=v.At("Meta.WorldWidth").GetInt32(),h=v.At("Meta.WorldHeight").GetInt32();
            var map=v.P("Map");var id=city.P("SettlementGuid").Value();
            bool unique=tile>=0 && w>0 && h>0 && x>=0 && y>=0 && x<w && y<h && x+(long)w*y==tile &&
                v.List("Settlements").Count(c=>c.P("SettlementGuid").Value()==id)==1 && sites.Count(p=>p.Site.I("TileIndex")==tile)==1;
            if(!unique || !map.B("HexTilesIncluded") || !d.P("PurchaseChecks").Known() ||
                !ClosedDepositRow(d) && (d.I("CatalogMatchCount")!=1 || d.I("SimulationCatalogMatchCount")!=1) ||
                map.List("ExploredHexTiles").Where(c=>c.I("TileIndex")==tile).ToArray() is not [var hex] ||
                hex.I("Row")!=y || hex.I("Column")!=x || hex.I("TerritoryIndex")!=d.I("TerritoryIndex") ||
                hex.S("VisibilityState") is not ("LiveVisible" or "ExploredFogged" or "Detected") ||
                map.List("ExploredTerritories").Where(z=>z.I("TerritoryIndex")==d.I("TerritoryIndex")).ToArray() is not [var land] ||
                land.I("OwnerEmpireIndex")!=seat || land.P("SettlementGuid").Value()!=id){
                complete=false;
                CheckValue("DepositToPrompt",t,seat,1,frame,"Site","bound","","Unbound");continue;
            }
            var c=ProveDepositLine(city,d,lines);
            CheckValue("DepositToPrompt",t,seat,1,frame,"Site"+tile,"bound",c==null?"":"bound",
                c!=null && c.Status!="Match"?c.Status:null);
            if(c==null){complete=false;continue;}
            options.UnionWith(c.Currencies);
            depositPrompts.Add(new{Turn=t,Seat=seat,Frame=frame,Sequence=entry.I("CallSequence"),RequestSha=entry.S("RequestSha256"),
                ViewSha=viewSha,Site=c});
        }
        if(!complete || v.At("EraAndCulture.AffinityOrientation").Value() is "Merchant" or "")return;
        var menus=document.List("tools").Select(x=>x.P("function")).Where(f=>f.S("name")=="develop_deposit").ToArray();
        var fields=menus.Length==1?menus[0].At("parameters.properties"):default;
        string[] actual=fields.P("currency").List("enum").Select(s=>s.Value()).ToArray();
        var actions=fields.P("op").List("enum").Select(s=>s.Value()).ToArray();
        bool inactive=options.Count==0 && menus.Length==1 && actual.Length==0 && actions.Length==0 &&
            fields.At("op.description").Value().Contains("unavailable",StringComparison.Ordinal);
        bool same=options.Count==0 ? menus.Length==0 : menus.Length==1 && actions is ["buyout"] &&
            actual.Length==options.Count && options.SetEquals(actual);
        CheckValue("DepositToPrompt",t,seat,1,frame,"ActiveCurrencies",options.Count==0?"none":string.Join(",",options.Order()),
            same?(options.Count==0?"none":string.Join(",",options.Order())):"other",inactive?"InactiveToolExposed":null);
    }
}
