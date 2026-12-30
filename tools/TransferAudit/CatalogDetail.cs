using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    sealed record CatalogReading(string City,string Item,bool Available,string[] Parts);
    readonly List<object> catalogReadings=[];
    static string CatalogHeader(J tool,string body,out CatalogReading? card)
    {
        card=null;
        if(tool.S("ToolName")!="view_panel" || !tool.B("Succeeded"))return "Skip";
        var raw=tool.S("ArgumentsJson");
        if(!raw.Contains("catalog_effects",StringComparison.OrdinalIgnoreCase) &&
           !body.Contains("Source=city catalog snapshot",StringComparison.Ordinal))return "Skip";
        var args=Parse(raw);
        string target=args.S("targetId");
        if(!target.Trim().StartsWith("catalog_effects:",StringComparison.OrdinalIgnoreCase) &&
           !body.Contains("Source=city catalog snapshot",StringComparison.Ordinal))return "Skip";
        var d=tool.P("Delivery");int t=tool.I("Turn"),e=tool.I("EmpireIndex"),f=d.I("InputFrame");
        if(!UniqueKeys(tool) || !UniqueKeys(args) || t<1 || e<0 || f<0 || tool.I("Round")<1 ||
            tool.I("OrderRows")!=0 || tool.I("ProviderCallSequence")<1 || d.I("ReturnedFrame")!=f ||
            d.I("InputObservation")<1 || d.I("ReturnedObservation")!=d.I("InputObservation") ||
            Stamp(d,"InputCapturedAtUtc") is not {} clock || Stamp(d,"ReturnedCapturedAtUtc")!=clock ||
            VerifiedBody(d,body)!=body)return "Unbound";
        if(!args.S("tab").Equals("cities",StringComparison.OrdinalIgnoreCase) ||
            target.Split(':') is not ["catalog_effects",var city,var item] ||
            !ulong.TryParse(city,NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) || id==0 ||
            id.ToString(CultureInfo.InvariantCulture)!=city || item.Length is 0 or >160 ||
            !item.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_'))return "WrongSelector";
        string status=PanelAnswer(tool,body,out string reply);
        if(status is "InvalidPanelProof" or "UnseparatedNotice")return status;
        string text=reply.Replace("\r\n","\n");
        var lines=text.Split('\n');
        if(text.Contains('\r') || lines.Length<3 || lines[0]!=FormattableString.Invariant($"[Panel input T{t} E{e} F{f}]") ||
            lines.Count(s=>s.StartsWith("[Panel ",StringComparison.Ordinal))!=2 ||
            text.Contains("[Player view",StringComparison.Ordinal) || text.Contains("[Superseded",StringComparison.Ordinal))
            return "WrongHeader";
        if(args.P("page").Known() && args.P("page").D()!=1 || lines[1]!="[Panel page 1/1]")
            return "SegmentOnly";
        if(lines.Length<6 || lines[2]!=FormattableString.Invariant($"City catalog | T{t} E{e} F{f} | cityId={city} | \x60{item}\x60"))
            return "WrongHeader";
        if(lines[4]!="The catalog filters and deduplicates effect lines. Check current placement and costs separately.")
            return "UnrecognizedFormat";
        int n=lines.Length-5;
        string prefix=FormattableString.Invariant($"Source=city catalog snapshot | Visible clauses={n} before pagination | Listed available=");
        if(lines[3]!=prefix+"False" && lines[3]!=prefix+"True")return "WrongCountOrFlag";
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var shown=new string[n];
        for(int i=0;i<n;i++){
            string mark=FormattableString.Invariant($"- [{i+1}/{n}] ");
            string line=lines[5+i];
            if(!line.StartsWith(mark,StringComparison.Ordinal) || string.IsNullOrWhiteSpace(line[mark.Length..]) ||
                !seen.Add(line[mark.Length..]))return "ClauseStructure";
            shown[i]=line[mark.Length..];
        }
        card=new(city,item,lines[3]==prefix+"True",shown);
        return "Bound";
    }

    // Conservative subset of CityControlVisibility.Safe. Non-empty occupation
    // rows need the full renderer's visibility checks. Leave them unverified.
    static bool CatalogControlBound(J v,int t,int e,int f)
    {
        if(v.P("Economy").Known() && v.P("Economy").ValueKind!=JsonValueKind.Object ||
            v.P("Map").Known() && v.P("Map").ValueKind!=JsonValueKind.Object)return false;
        var counts=v.At("Economy.CityCounts");
        var occupied=v.At("Map.VisibleOccupiedCities");
        if(!counts.Known())return !occupied.Known();
        if(counts.ValueKind!=JsonValueKind.Object)return false;
        if(!counts.P("ViewerEmpireIndex").Known() && !counts.P("Turn").Known() && !counts.P("SandboxFrame").Known())
            return !counts.P("ArmyCount").Known() && !occupied.Known();
        if(counts.I("ViewerEmpireIndex")!=e || counts.I("Turn")!=t || counts.I("SandboxFrame")!=f ||
            counts.P("ArmyCount").Known() && counts.I("ArmyCount")<0)return false;
        return !occupied.Known() || occupied.ValueKind==JsonValueKind.Array && occupied.GetArrayLength()==0 &&
            v.P("Map").B("HexTilesIncluded") && counts.P("OccupiedCityCount").D()>=0;
    }

    static string CatalogFromPlayer(J v,CatalogReading read,int t,int e,int f,int observation,DateTimeOffset captured)
    {
        var m=v.P("Meta");
        if(read.Parts.Length==0 || !m.B("IsAlive") || m.P("WorldSeed").Known() || m.I("Turn")!=t || m.I("EmpireIndex")!=e ||
           m.I("SandboxFrame")!=f || observation<1 || m.I("SeatObservationSequence")!=observation ||
           Stamp(m,"CapturedAtUtc")!=captured || !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
           !HasRows(v,"Settlements"))return "UnboundPlayer";
        if(!CatalogControlBound(v,t,e,f))return "UnboundCityControl";
        var cities=v.List("Settlements").Where(c=>c.P("SettlementGuid").Value()==read.City).Take(2).ToArray();
        if(cities is not [var city] || city.S("Status")!="City" || !city.B("IsAbleToProduce") ||
            !HasRows(city,"AvailableConstructions"))return "CityMismatch";
        var items=city.List("AvailableConstructions").Where(c=>
            c.S("DefinitionName").Equals(read.Item,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if(items is not [var q] || q.S("DefinitionName")!=read.Item || !IsReadyFlag(q,"IsAvailable") ||
            q.B("IsAvailable")!=read.Available)return "ItemMismatch";
        if(!HasRows(q,"EffectLines"))return "NoEffectLines";
        // The renderer strips lore, internal formulas and disabled effects. Verify
        // only literal retained clauses, in order, without evaluating game text.
        int at=0;
        foreach(var raw in q.List("EffectLines")){
            if(raw.ValueKind!=JsonValueKind.String || raw.GetString()!=read.Parts[at])continue;
            if(++at==read.Parts.Length)return "OrderedLiteralSubset";
        }
        return "TransformedOrUnsupported";
    }

    (J View,string? Sha,string Status) CatalogView(int t,int e,int f,int observation,DateTimeOffset clock)
    {
        var hits=new Dictionary<string,J>(StringComparer.OrdinalIgnoreCase);
        void Add(string rel,string hash,bool compressed){
            if(hits.ContainsKey(hash))return;
            var v=DecodeVerifiedView(rel,t,e,f,hash,compressed);
            var m=v.P("Meta");
            if(m.I("SeatObservationSequence")==observation && Stamp(m,"CapturedAtUtc")==clock)
                hits[hash]=v;
        }
        if(armyOpenings.TryGetValue((t,e),out var start) && start.Frame==f)
            Add($"turns/turn_{t:D4}/empire_{e}/human_view.json.gz",start.ViewHash,true);
        foreach(var entry in views.Where(x=>x.I("Turn")==t && x.I("Seat")==e && x.I("SandboxFrame")==f))
            Add(entry.S("RelativePath"),entry.S("Sha256"),false);
        return hits.Count==1?(hits.First().Value,hits.First().Key,"ExactView"):
            (default,null,hits.Count==0?"NoExactView":"AmbiguousView");
    }

    void CheckCatalog(J tool,string body,string? delivery)
    {
        if(delivery!=null)return;
        string bound=CatalogHeader(tool,body,out var item);
        if(bound=="Skip")return;
        var d=tool.P("Delivery");
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round"),f=d.I("InputFrame"),seq=tool.I("ProviderCallSequence");
        void Fact(string key,string expected,string actual,string? status=null)=>
            CheckValue("CatalogDetail",t,e,r,f,key,expected,actual,status);
        Fact("Page","Bound",bound,bound is "SegmentOnly" or "Unbound" or "UnrecognizedFormat" or "UnseparatedNotice"?bound:null);
        if(item==null || Stamp(d,"InputCapturedAtUtc") is not {} at)return;
        int ob=d.I("InputObservation");
        var player=CatalogView(t,e,f,ob,at);
        string reading=player.View.Known()?CatalogFromPlayer(player.View,item,t,e,f,ob,at):player.Status;
        Fact("PlayerClauses","OrderedLiteralSubset",reading,reading switch{
            "CityMismatch" or "ItemMismatch" or "OrderedLiteralSubset"=>null,_=>reading});
        bool asOf=ReferenceAt(t,e,f,at,"CatalogDetail",out var sample,out string basis) && basis=="AsOf";
        var source=asOf?sample.List("Seats").SingleOrDefault(s=>s.I("Seat")==e):default;
        var sim=source.P("Simulation");
        string native=basis;
        if(reading!="OrderedLiteralSubset")native=player.Status=="ExactView"?"NoBoundCatalog":player.Status;
        else if(asOf){
            // The two native tables must agree with the exact player's city center.
            // No position from another observation and no claim about placement or effects.
            var v=player.View;var m=v.P("Meta");
            var city=v.List("Settlements").Single(c=>c.P("SettlementGuid").Value()==item.City);
            int x=city.I("Column"),y=city.I("Row"),w=m.I("WorldWidth"),h=m.I("WorldHeight");
            bool measured=sim.I("EconomicReadback")==1 && PublishedAt(sim.I("Frame"),f) &&
                HasRows(source,"OwnSites") && HasRows(sim,"Settlements");
            bool oneCenter(J rows,string field)=>rows.List(field).Count(c=>c.I("Column")==x && c.I("Row")==y)==1;
            bool position=w>0 && h>0 && (long)w*h==sample.I("Tiles") && x>=0 && x<w && y>=0 && y<h &&
                (long)y*w+x==city.I("TileIndex") && oneCenter(v,"Settlements") && oneCenter(source,"OwnSites") &&
                oneCenter(sim,"Settlements");
            native=!measured?"MissingScope":
                m.S("GameId")!=game || m.S("LoadId")!=load || sample.S("Game")!=game || sample.S("Load")!=load ||
                sample.I("Turn")!=t || sample.I("Frame")!=f?"UnboundIdentity":
                position && BindSite(new(item.City,"City",x,y,0),sim,source,e,f)?"OwnCity":"UnconfirmedPosition";
        }
        Fact("IndependentCity","OwnCity",native,native=="OwnCity"?null:native);
        catalogReadings.Add(new{Turn=t,Seat=e,Round=r,Call=seq,Frame=f,Observation=ob,SourceSha=player.Sha,
            BodySha=d.S("BodySha256"),ItemSha=Digest(item.Item),ClauseCount=item.Parts.Length,
            Player=reading,IndependentCity=native,NativeEffectVerified=false});
    }
}
