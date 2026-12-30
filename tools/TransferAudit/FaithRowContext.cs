using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Evidence is limited to a pair already independently confirmed for queue
    // and payment. The native faith collection publishes coordinates, not GUIDs.
    readonly List<FaithPair> faithRowChanges=[];
    sealed record FaithChange(int Tile,ulong PlayerDistrict,string Role,decimal? Before,decimal After);
    sealed record FaithSide(int Frame,int Observation,int AsOfRevision,int SimulationFrame,FaithReading Meters);
    sealed record FaithPair(int Turn,int Seat,int Round,int Call,int PreSeq,int PostSeq,string City,
        FaithSide Before,FaithSide After,int Retained,int Unchanged,FaithChange[] Changes,
        string LaterContext,int? LaterRevision,decimal? LaterField,string SupplementalLine,
        bool CausalAttribution=false,int ScoreCredit=0)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string? StableRoster {get;init;}
    }

    static bool FaithIndex(J row,ActionWitness w,J view,string stage)
    {
        string hash=row.S("Sha256");
        return row.I("Seq")>0 && row.S("Stage")==stage && row.I("Turn")==w.T && row.I("Seat")==w.Seat &&
            row.S("ActionType")==w.Kind && row.S("ToolName")=="city_buyout" &&
            row.S("ActionId")==w.Primary.S("ActionId") && row.I("SandboxFrame")==view.P("Meta").I("SandboxFrame") &&
            hash.Length==64 && (hash.All(char.IsAsciiHexDigitUpper) || hash.All(char.IsAsciiHexDigitLower));
    }

    FaithSide? FaithEndpoint(J v,SimulationWitness s,string city,int turn,int seat,out J later)
    {
        later=default;
        var m=v.P("Meta");int f=m.I("SandboxFrame");var source=s.Snapshot;
        if(!revisions.TryGetValue((turn,f),out var all) || !UniqueKeys(v))return null;
        int index=RevisionFor(all,Stamp(m,"CapturedAtUtc"));
        if(index<0 ||
            index!=source.I("Revision") || all[index].GetRawText()!=source.GetRawText() ||
            s.Width!=m.I("WorldWidth") || s.Height!=m.I("WorldHeight") || s.Scale!=1000 ||
            m.S("BridgeVersion")!="0.6.20" || m.P("EmpireGuid").ValueKind!=JsonValueKind.Number ||
            !PositiveId(m.P("EmpireGuid").Value()) || s.Actual.I("EconomicReadback")!=1 ||
            source.List("Seats").Where(o=>o.I("Seat")==seat).Take(2).ToArray() is not [var own] ||
            !own.B("IsAlive") || !UniqueKeys(own) || !UniqueKeys(s.Actual) ||
            own.P("Simulation").ValueKind!=JsonValueKind.Object || Digest(own.P("Simulation").GetRawText())!=s.NativeSha256 ||
            Digest(s.Actual.GetRawText())!=s.NativeSha256 ||
            ThreeFaithMeters(source,v,turn,seat,f,s.Scale,city) is not {} meters)return null;
        if(index+1<all.Count)later=all[index+1];
        return new(f,m.I("SeatObservationSequence"),index,s.Actual.I("Frame"),meters);
    }

    sealed record FaithCell(ulong Id,string Kind,decimal Amount);
    static Dictionary<int,FaithCell>? OwnFaithTiles(J v,J city,SimulationWitness s,string id)
    {
        var raw=Identified(s.Actual,"Settlements",id).P("Belief");
        var entries=raw.List("Rows").ToArray();
        if(entries.Length is <1 or >4096 || entries.Length!=city.List("Districts").Count() ||
           v.List("Settlements").Any(t=>!HasRows(t,"Districts")))return null;
        var byTile=new Dictionary<int,decimal>();
        foreach(var row in entries){
            if(row.ValueKind!=JsonValueKind.Array || row.GetArrayLength()!=3 ||
               row[0].ValueKind!=JsonValueKind.Number || !row[0].TryGetInt32(out int x) ||
               row[1].ValueKind!=JsonValueKind.Number || !row[1].TryGetInt32(out int y) ||
               x<0 || y<0 || x>=s.Width || y>=s.Height ||
               NativeDecimal(row[2],s.Scale) is not decimal amount || !byTile.TryAdd(y*s.Width+x,amount))return null;
        }
        var result=new Dictionary<int,FaithCell>();
        var ids=new HashSet<ulong>();
        foreach(var row in city.List("Districts")){
            int tile=row.I("TileIndex");string key=row.S("DefinitionName");
            if(row.P("DistrictGuid").ValueKind!=JsonValueKind.Number || !row.P("DistrictGuid").TryGetUInt64(out var guid) ||
               guid==0 || !ids.Add(guid) || !MemoryName(key) || !ExactSite(row,row,s.Width,s.Height) ||
               !byTile.TryGetValue(tile,out decimal amount) || row.At("Yields.Faith").D()!=amount ||
               !result.TryAdd(tile,new(guid,key,amount)))return null;
        }
        if(v.List("Settlements").Where(t=>t.P("SettlementGuid").Value()!=id)
            .SelectMany(t=>t.List("Districts")).Any(d=>result.ContainsKey(d.I("TileIndex")) ||
                d.P("DistrictGuid").ValueKind==JsonValueKind.Number && d.P("DistrictGuid").TryGetUInt64(out var guid) && ids.Contains(guid)))
            return null;
        return result;
    }

    void NoteFaithChange(ActionWitness w,J pre,J post,J order,J tool)
    {
        if(w.Phase!=1 || w.Kind!="buyout_construction" || w.Order!="OrderBuyoutConstructionAt" ||
           !SuccessfulOrder(w.Primary) || w.Primary.I("OutcomeKind")!=1 || w.Primary.S("ActionId")!=tool.S("ToolCallId") ||
           !OwnSingleActionBound(w,order,tool,0,1,"city_buyout") || !DraftCancellationClock(tool,w.Before,w.After) ||
           !QueueReceiptKey(tool.S("ReceiptId")) || tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False ||
           tool.I("ProviderCallSequence")<=0 || tool.S("ErrorCode")!="" ||
           !FaithIndex(pre,w,w.Before,"pre_action") || !FaithIndex(post,w,w.After,"post_settle") ||
           post.I("Seq")<=pre.I("Seq") || post.S("Sha256").Same(pre.S("Sha256")) ||
           !directByView.TryGetValue(pre.S("Sha256"),out var a) || !directByView.TryGetValue(post.S("Sha256"),out var b) ||
           !WitnessPair(a,b,w.T,w.Seat,pre.I("SandboxFrame"),w.Frame) ||
           string.IsNullOrWhiteSpace(a.Snapshot.S("Token")) || a.Snapshot.S("Token")!=b.Snapshot.S("Token") ||
           a.Snapshot.I("Process")<=0 || a.Snapshot.I("Process")!=b.Snapshot.I("Process") ||
           a.Snapshot.I("EconomicReadback")!=1 || b.Snapshot.I("EconomicReadback")!=1 ||
           a.Snapshot.I("DetailSchema")!=3 || b.Snapshot.I("DetailSchema")!=3 ||
           w.Before.At("Meta.GameId").Value()!=game || w.Before.At("Meta.LoadId").Value()!=load ||
           !SameData(w.Before.At("Meta.EmpireGuid"),w.After.At("Meta.EmpireGuid")) ||
           !SameData(w.Before.At("Meta.WorldWrap"),w.After.At("Meta.WorldWrap")) ||
           !(Stamp(w.Before.P("Meta"),"CapturedAtUtc")<Stamp(b.Snapshot,"BeganUtc")) ||
           CashEvidence(w,w.Primary) is not {Queued:true,Tile:int site} target || !ConvertedPurchase(target,w.Before,w.After))return;
        string city=target.City;
        var before=FaithEndpoint(w.Before,a,city,w.T,w.Seat,out _);
        var after=FaithEndpoint(w.After,b,city,w.T,w.Seat,out var later);
        if(before==null || after==null || before.Meters.Field!=before.Meters.Districts ||
           after.Meters.Field!=before.Meters.Field || after.Meters.Field==after.Meters.Districts ||
           OwnFaithTiles(w.Before,target.First,a,city) is not {} prior ||
           OwnFaithTiles(w.After,target.Last,b,city) is not {} now ||
           !prior.ContainsKey(site) || !now.ContainsKey(site))return;
        bool retained=now.Count==prior.Count;
        if(retained){
            int seats=w.Before.P("Meta").I("NumberOfMajorEmpires");
            if(w.After.P("Meta").I("NumberOfMajorEmpires")!=seats ||
               !FaithSeatWindow(views,pre,post,w.T,w.Seat,seats) ||
               !RetainedFaithWindow(before,after,site,target.Item,prior,now))return;
        }else if(post.I("Seq")!=(long)pre.I("Seq")+1 || now.Count-prior.Count is <1 or >16)return;
        var list=new List<FaithChange>();
        foreach(var (tile,was) in prior){
            if(!now.TryGetValue(tile,out var next) || next.Id!=was.Id || tile!=site && next.Kind!=was.Kind)return;
            if(tile==site || next.Amount!=was.Amount)
                list.Add(new(tile,next.Id,tile==site?"ConvertedSite":next.Kind.StartsWith("Extension_ArtificialWonder_",StringComparison.Ordinal)
                    ?"OtherWonderRow":"OtherRetainedRow",was.Amount,next.Amount));
        }
        foreach(var (tile,item) in now.Where(pair=>!prior.ContainsKey(pair.Key)))
            list.Add(new(tile,item.Id,"NewlyListedRow",null,item.Amount));
        if(list.Count>32 || list.Sum(c=>c.After-(c.Before??0))!=after.Meters.Districts-before.Meters.Districts)return;
        // Never rewrite the earlier observation or reconstruct a missing result
        // from either the following release or a later player request.
        var follow=later.Known()?LaterFaithMeter(b.Snapshot,later,w.After,w.T,w.Seat,w.Frame,b.Scale,city):null;
        string label=follow==null?"Unconfirmed":follow.Field==after.Meters.Districts?"LaterProjectionEqualsRows":"StillDistinct";
        string presence=FaithNoticeBody(w,order,tool,target,after.Meters);
        faithRowChanges.Add(new(w.T,w.Seat,w.Round,tool.I("ProviderCallSequence"),pre.I("Seq"),post.I("Seq"),city,before,after,
            prior.Count,prior.Count-list.Count(c=>c.Before.HasValue),list.OrderBy(x=>x.Tile).ToArray(),label,
            follow==null?null:later.I("Revision"),follow?.Field,presence)
            {StableRoster=retained?"SameTilesAndDistrictIds_OneOtherRowChanged":null});
    }
}
