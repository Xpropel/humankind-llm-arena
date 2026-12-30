using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // Never pass raw labels, ids, coordinates, masks, messages or timestamps to the report.
    sealed record CityPrint(string Id,string Form,int X,int Y,int? Region);
    sealed record CityComparison(int Ordinal,string Form,string Permission,string WireXY,string WireMainTerr,
        string ProjectionXY,string SimulationXY,string TerrainRegion);
    sealed record CityOpening(int Turn,int Seat,int Frame,int? Observation,int? Call,string Archive,
        string Transport,string Layout,string NativeClock,int? Revision,CityComparison[] Cities);

    object OpeningCityReport(Func<J,J> request,Func<string,int,int,int,string,bool,J> read,Func<bool> resumed)
    {
        var rows=new List<CityOpening>();
        string scope=preparation || live || m.S("Status")!="Completed"?"NotClosed":"Closed";
        if(scope=="Closed"){
            try{if(resumed())scope="Resumed";}
            catch(Exception ex) when(ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException){
                scope="UnknownContinuity";
            }
        }
        foreach(var (turn,seat) in expectedPlayers.Order()){
            if(!openings.TryGetValue((turn,seat),out int f))f=-1;
            var row=new CityOpening(turn,seat,f,null,null,"Unverified","Unverified","Unverified","Unverified",null,[]);
            if(scope=="Closed"){
                try{row=OpeningCityFields(row,request,read);}
                catch(Exception ex) when(ex is IOException or JsonException or InvalidDataException or
                    UnauthorizedAccessException or InvalidOperationException or FormatException or RegexMatchTimeoutException or ArgumentException){
                    row=row with{Archive="InvalidEvidence"};
                }
            }
            rows.Add(row);
        }
        return new{DiagnosticOnly=true,ScoreCredit=0,OrderCredit=0,ToolBodyCredit=0,Scope=scope,
            Meaning="Coordinates and main territory printed in the first XS user message compared with the archived opening. Ordinal is the zero-based settlement slot. The compact index has no main territory.",
            Limit="Frame and observation identify the archive only. NativeClock is the root cutoff. ProjectionXY and TerrainRegion use the as-of observer. SimulationXY also requires the independent department clock. Each compares with the archived view. No delivery of the full view, ownership, masks, attached regions or player comprehension is inferred.",
            Rows=rows};
    }

    CityOpening OpeningCityFields(CityOpening row,Func<J,J> request,Func<string,int,int,int,string,bool,J> read)
    {
        int t=row.Turn,e=row.Seat,f=row.Frame;
        if(t<1 || e is <0 or >3 || f<0 || game=="" || load=="" ||
           !signOpeningHashes.TryGetValue((t,e),out var hash) || !UpperDigest(hash) ||
           checks.Where(c=>c.Stage=="SeatCoverage" && c.Key=="Declared" && c.Turn==t && c.Frame==f)
               .ToArray() is not [{Status:"Match"}])return row;
        var v=read($"turns/turn_{t:D4}/empire_{e}/human_view.json.gz",t,e,f,hash,true);
        var meta=v.P("Meta");int obs=meta.I("SeatObservationSequence");
        int width=meta.I("WorldWidth"),height=meta.I("WorldHeight");
        if(!UniqueKeys(v) || Digest(v.GetRawText())!=hash || meta.S("GameId")!=game || meta.S("LoadId")!=load ||
           meta.I("Turn")!=t || meta.I("EmpireIndex")!=e || meta.I("SandboxFrame")!=f || obs<1 ||
           meta.S("BridgeVersion")!="0.6.20" || !meta.B("IsAlive") || meta.P("WorldSeed").Known() ||
           meta.I("NumberOfMajorEmpires")!=4 || !CityNumber(meta,"EmpireGuid") ||
           Stamp(meta,"CapturedAtUtc") is not {} at || width<=0 || height<=0 || (long)width*height>1000000 ||
           !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() || !HasRows(v,"Settlements"))return row;
        var towns=v.List("Settlements").ToArray();
        if(!CityRosterKeys(towns,"SettlementGuid",towns))return row;
        row=row with{Archive="Bound",Observation=obs};
        var all=calls.Where(c=>c.I("Turn")==t && c.I("EmpireIndex")==e).ToArray();
        if(all.Where(c=>c.I("Round")==1 && c.I("SubPhaseIndex")==1 && c.S("PhaseKind")=="Interactive")
              .ToArray() is not [var call])return row;
        int seq=call.I("CallSequence");
        if(seq<=0 || calls.Count(c=>c.I("CallSequence")==seq)!=1 || all.Any(c=>c.I("CallSequence")<seq) ||
           call.I("CallIndexWithinTurn")!=1 || call.I("Attempts")!=1 || !SignPassage(call) ||
           !transitProviders.Contains(seq) || !wireMeasures.TryGetValue(seq,out var wire) || wire.Binding!="Bound" ||
           !UpperDigest(call.S("RequestSha256")) || calls.Count(c=>c.S("RequestSha256").Same(call.S("RequestSha256")))!=1 ||
           call.S("RequestedModel")!=RelayModel ||
           !RetriesMatch(call,AuditProfile(m.P("RedactedConfig"),e)) || Stamp(call,"TimestampUtc") is not {} done ||
           done<=at || call.P("TotalElapsedMs").D() is not decimal elapsed || elapsed<=0 ||
           (done-at).Ticks/10000m-0.005m<elapsed || call.P("CompactionApplied").ValueKind!=K.False ||
           call.At("BudgetCheck.WireCompaction.Applied").ValueKind is not (K.Undefined or K.Null or K.False) ||
           !CorePromptFacts(checks,t,e,f))return row;
        var doc=request(call);
        if(!UniqueKeys(doc) || Digest(doc.GetRawText())!=call.S("RequestSha256") ||
           doc.S("model")!=RelayModel || doc.P("stream").ValueKind!=K.False ||
           doc.List("messages").ToArray() is not [var system,var user] ||
           !PlainWireMessage(system,"system") || !PlainWireMessage(user,"user") || system.S("content")=="" ||
           user.S("content").Length!=wire.FirstUserChars || wire.ContinuationChars!=0)return row;
        row=row with{Transport="BoundFirstXS",Call=seq};
        var printed=CityPrints(user.S("content"),towns,t,e);
        if(printed==null)return row;
        row=row with{Layout="Bound",NativeClock="NoScopedFrame"};
        J person=default;
        if(referenceToken!=null && revisions.TryGetValue((t,f),out var group)){
            // ReferenceAt writes checks and timing rows. This branch must not do that.
            int rev=RevisionFor(group,at);
            if(rev<0)row=row with{NativeClock=ClockBasis(group,at,rev)};
            else{
                var frame=group[rev];
                if(frame.I("DetailSchema")==3 && frame.I("Revision")==rev && frame.I("Turn")==t &&
                   frame.I("Frame")==f && frame.S("Game")==game && frame.S("Load")==load &&
                   frame.S("Token")==referenceToken && frame.I("Tiles")==width*height &&
                   Stamp(frame,"BeganUtc") is {} begin && Stamp(frame,"Utc") is {} end && begin<=end && end<=at &&
                   frame.List("Seats").Where(p=>p.I("Seat")==e).ToArray() is [var mine]){
                    person=mine;
                    row=row with{NativeClock="AsOf",Revision=rev};
                }
            }
        }
        var items=new List<CityComparison>();
        for(int i=0;i<towns.Length;i++)
            if(towns[i].S("Status")=="City")items.Add(CityFields(v,towns,printed[i],i,person));
        return row with{Cities=items.ToArray()};
    }

    static bool CityNumber(J row,string key)=>row.P(key).ValueKind==K.Number &&
        row.P(key).TryGetUInt64(out ulong id) && id>0;

    static bool CityRosterKeys(J[] rows,string key,J[] towns)=>
        rows.All(r=>CityNumber(r,key)) && rows.Select(r=>r.P(key).Value()).Distinct().Count()==rows.Length &&
        rows.Select(r=>r.P(key).Value()).Order().SequenceEqual(towns.Select(r=>r.P("SettlementGuid").Value()).Order());

    static CityComparison CityFields(J v,J[] towns,CityPrint line,int i,J owner)
    {
        const string none="Unverified";
        var result=new CityComparison(i,line.Form,none,none,line.Region.HasValue?none:"NotPrinted",none,none,none);
        var meta=v.P("Meta");var map=v.P("Map");var town=towns[i];
        int seat=meta.I("EmpireIndex"),f=meta.I("SandboxFrame"),w=meta.I("WorldWidth"),h=meta.I("WorldHeight");
        int x=town.I("Column"),y=town.I("Row"),tile=town.I("TileIndex"),main=town.I("MainTerritoryIndex");
        bool SameCell(J other)=>other.I("TileIndex")==tile || other.I("Column")==x && other.I("Row")==y;
        if(!ExactSite(town,town,w,h) || main<0 || !map.B("HexTilesIncluded") ||
           towns.Count(a=>SameCell(a) || a.I("MainTerritoryIndex")==main ||
               a.List("AttachedTerritoryIndices").Any(z=>z.D()==main))!=1 ||
           map.List("ExploredHexTiles").Where(SameCell).Take(2).ToArray() is not [var hex] ||
           !ExactSite(hex,town,w,h) || hex.I("TileIndex")!=tile || hex.I("TerritoryIndex")!=main ||
           hex.S("VisibilityState")!="LiveVisible" ||
           map.List("ExploredTerritories").Where(r=>r.I("TerritoryIndex")==main).Take(2).ToArray() is not [var land] ||
           !land.B("Claimed") || !land.B("IsOwnedByCity") || land.I("OwnerEmpireIndex")!=seat ||
           !CityNumber(land,"SettlementGuid") || land.P("SettlementGuid").Value()!=line.Id ||
           land.I("SettlementCenterTileIndex")!=tile || land.S("SettlementStatus")!="City")return result;
        string Equal(bool value)=>value?"Same":"Different";
        result=result with{Permission="OwnVisibleCenter",WireXY=Equal(line.X==x && line.Y==y),
            WireMainTerr=line.Region.HasValue?Equal(line.Region.Value==main):"NotPrinted"};
        if(owner.I("Seat")!=seat || !owner.B("IsAlive"))return result;
        foreach(var key in new[]{"ExploredMask","VisibleMask"}){
            var mask=owner.P(key);
            if(mask.ValueKind!=K.String || !mask.TryGetBytesFromBase64(out var bits) ||
               bits.Length!=(w*h+7)/8 || (bits[tile>>3]&(1<<(tile&7)))==0)return result;
        }
        string Center(J[] roster,bool projected){
            if(!CityRosterKeys(roster,"Id",towns) ||
               roster.Where(r=>r.P("Id").Value()==line.Id || SameCell(r)).Take(2).ToArray() is not [var site] ||
               site.S("Status")!="City" || site.I("Column")<0 || site.I("Column")>=w ||
               site.I("Row")<0 || site.I("Row")>=h || projected && !ExactSite(site,site,w,h))return none;
            return Equal(ExactSite(site,town,w,h));
        }
        var sim=owner.P("Simulation");
        bool valid=sim.I("Seat")==seat && PublishedAt(sim.I("Frame"),f) && sim.I("EconomicReadback")==1;
        string region=none;
        if(owner.List("Terrain").Where(a=>a.ValueKind==K.Array && a.GetArrayLength()>0 && a[0].D()==tile)
            .Take(2).ToArray() is [var entry] && entry.GetArrayLength()==4 && entry[0].ValueKind==K.Number && entry[1].ValueKind==K.Number &&
            entry[1].TryGetInt32(out int value) && value>=0)region=Equal(main==value);
        return result with{ProjectionXY=Center(owner.List("OwnSites").ToArray(),true),TerrainRegion=region,
            SimulationXY=valid?Center(sim.List("Settlements").ToArray(),false):none};
    }

    // Accept only the two renderer forms, in order. Names are untrusted, never used as identifiers.
    const string CityIndexStart="- **Omitted Settlements (";
    static CityPrint[]? CityPrints(string content,J[] towns,int t,int e)
    {
        var lines=content.Replace("\r\n","\n",StringComparison.Ordinal).Split('\n');
        if(lines.Any(s=>s.Contains('\r')))return null;
        int At(string prefix){
            var found=Enumerable.Range(0,lines.Length).Where(n=>lines[n].StartsWith(prefix,StringComparison.Ordinal)).Take(2).ToArray();
            return found is [var i]?i:-1;
        }
        int head=At("# [L2] "),a=At("## [L2.4]"),b=At("## [L2.5]");
        if(head<0 || a<=head || b<=a || !lines[head].StartsWith($"# [L2] Turn {t} ",StringComparison.Ordinal) ||
           lines[head].Split(" Empire Situational Overview — Empire #",StringSplitOptions.None) is not [_,var who] ||
           !who.StartsWith($"{e} `",StringComparison.Ordinal) ||
           lines[a]!="## [L2.4] Settlements: Yields, Built Assets, Active Queues & Build Options (`city_queue`, `city_buyout`, `city_workers`, `map_city`)" ||
           lines[b]!="## [L2.5] Technology Research Queue & Selectable Technologies (`research_queue`, `view_panel(tab=\"research\")`)" ||
           lines.Take(b).Any(s=>s.StartsWith("## [L4]",StringComparison.Ordinal) || s.StartsWith("## [L3]",StringComparison.Ordinal)))return null;
        const string place="""\(`cityId="(?<id>[1-9][0-9]*)"` @ `\((?<x>0|[1-9][0-9]*),(?<y>0|[1-9][0-9]*)\)`, """;
        const string title="""^### (?<cap>\[CAPITAL\] )?(?<type>[A-Za-z_]+): \*\*[^`*\r\n]+\*\* """+place+
            """MainTerr=`#(?<area>0|[1-9][0-9]*)`, AttachedTerrs=`\[(?:[0-9]+(?:,[0-9]+)*)?\]`\)(?: \| [^\r\n]+)?$""";
        const string item="""^[^`*\r\n]+"""+place+"""(?<type>Q=(?:IDLE|[1-9][0-9]*)|[A-Za-z_]+), (?:UNREST|Stab=[^`%()\r\n]+%)\)$""";
        var result=new List<CityPrint>();
        bool ParseEntry(string text,bool index){
            if(result.Count>=towns.Length || text.Split("(`cityId=\"",StringSplitOptions.None).Length!=2)return false;
            var found=Regex.Match(text,index?item:title,RegexOptions.CultureInvariant|RegexOptions.NonBacktracking,
                TimeSpan.FromMilliseconds(500));
            if(!found.Success || !int.TryParse(found.Groups["x"].Value,out int x) ||
               !int.TryParse(found.Groups["y"].Value,out int y))return false;
            string id=found.Groups["id"].Value,kind=found.Groups["type"].Value;
            bool capital=found.Groups["cap"].Success;
            int? area=null;
            if(!index){
                if(!int.TryParse(found.Groups["area"].Value,out int n))return false;
                area=n;
            }else if(kind.StartsWith("Q=",StringComparison.Ordinal))kind="City";
            var town=towns[result.Count];
            if(id!=town.P("SettlementGuid").Value() || kind!=town.S("Status") ||
               !index && town.P("IsCapital").ValueKind!=(capital?K.True:K.False))return false;
            result.Add(new(id,index?"Index":"Heading",x,y,area));
            return true;
        }
        bool indexSeen=false;
        foreach(var line in lines[(a+1)..b]){
            if(line.StartsWith(CityIndexStart,StringComparison.Ordinal)){
                int left=towns.Length-result.Count;
                string prefix=CityIndexStart+$"`{left}` more — inspect via `view_panel(tab=\"cities\", targetId=...)`)**: ";
                if(indexSeen || result.Count==0 || left<1 || !line.StartsWith(prefix,StringComparison.Ordinal))return null;
                var parts=line[prefix.Length..].Split("; ",StringSplitOptions.None);
                if(parts.Length!=left || !parts.All(p=>ParseEntry(p,true)))return null;
                indexSeen=true;
            }else if(line.Contains("(`cityId=\"",StringComparison.Ordinal) && line.Contains("` @ `(",StringComparison.Ordinal)){
                if(indexSeen || !ParseEntry(line,false))return null;
            }
        }
        return result.Count==towns.Length?result.ToArray():null;
    }
}
