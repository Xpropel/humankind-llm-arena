using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // One bound continuation, two independent facts from its own player pages:
    // the selected army's listed target, and a seat-wide difference in ID sets.
    // A surveillance row carries neither status nor location. Do not link the two.
    sealed record SiteSetGap(int Turn,int Seat,int Round,int Call,int InputFrame,int Frame,
        int InputObservation,int ReturnedObservation,int RosterCount,int SurveillanceBefore,
        int SurveillanceAfter,string ReferenceSimulation,string ReferenceProjection);
    readonly Dictionary<J,SiteSetGap?> continuationSiteGaps=[];

    object ContinuationSiteReport()
    {
        var rows=new List<SiteSetGap>();
        foreach(var (order,note) in continuationSiteGaps){
            if(note==null || !attemptLinks.TryGetValue(order,out var links) ||
               links is not [{Slot:0,Count:1} link] || link.Call!=note.Call ||
               link.Digest!=Digest(order.S("ReceiptId")))continue;
            rows.Add(note);
        }
        return new{DiagnosticOnly=true,DirectCredit=false,FeedbackCredit=false,HistoricalChanges=0,
            Scope="Each row requires an own roster position at the selected destination with GoTo cleared and an unclaimed territory on both player maps.",
            Evidence="One ID appears in own surveillance only. The listed settlement IDs are unchanged. Reference columns compare ID sets at both AsOf clocks.",
            Limits="The surveillance ID has no location here. No settlement status, success, failure, cost, order attribution or model delivery is inferred.",
            Count=rows.Count,Rows=rows};
    }

    // The authenticated view reader rejects duplicate keys and checks the raw
    // view hashes, game, load, seat, turn and frame before this path runs.
    void ObserveContinuationRosters(J row,J tool,ActionWitness w,TargetAssessment proof)
    {
        if(proof.State=="Unbound" || proof.Pre is not {Length:64} pre || proof.Post is not {Length:64} post ||
           pre.Same(post) || !pre.All(char.IsAsciiHexDigit) || !post.All(char.IsAsciiHexDigit) ||
           !SuccessfulOrder(row) || w.Primary.I("OutcomeKind")!=1 || w.Args.ValueKind!=JsonValueKind.Object ||
           !OwnSingleActionBound(w,row,tool,0,1,"army_upkeep") || row.S("ActionId")!=row.S("ToolCallId") ||
           !DraftCancellationClock(tool,w.Before,w.After) ||
           Continuations(w) is not [{AtSite:true,Active:false} leg] ||
           leg.Previous.I("GoToDestinationTurn")<0 || leg.Current.P("GoToDestinationTileIndex").ValueKind!=JsonValueKind.Null ||
           leg.Current.P("GoToDestinationTurn").ValueKind!=JsonValueKind.Null)return;

        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        if(a.S("BridgeVersion")!="0.6.20" || a.I("NumberOfMajorEmpires")<=w.Seat ||
           b.I("NumberOfMajorEmpires")!=a.I("NumberOfMajorEmpires") ||
           !IsReadyFlag(a,"WorldWrap") || b.P("WorldWrap").ValueKind!=a.P("WorldWrap").ValueKind ||
           RosterNumber(a.P("EmpireGuid"))==0 || RosterNumber(a.P("EmpireGuid"))!=RosterNumber(b.P("EmpireGuid")) ||
           RosterNumber(leg.Previous.P("ArmyGuid"))==0 ||
           RosterNumber(leg.Previous.P("ArmyGuid"))!=RosterNumber(leg.Current.P("ArmyGuid")) ||
           Stamp(a,"CapturedAtUtc") is not {} start || !(Stamp(b,"CapturedAtUtc")>start) ||
           (long)a.I("WorldWidth")*a.I("WorldHeight")>int.MaxValue)return;

        int target=leg.Previous.I("GoToDestinationTileIndex");
        if(!VisibleRoster(w.Before,target,out int region,out var listed,out var seen) ||
           !VisibleRoster(w.After,target,out int endRegion,out var last,out var currentSeen) ||
           region!=endRegion || leg.Current.I("TerritoryIndex")!=region ||
           !listed.SetEquals(seen) || !listed.SetEquals(last) ||
           currentSeen.Count!=seen.Count+1 || !currentSeen.IsSupersetOf(seen))return;
        ulong extra=currentSeen.First(id=>!seen.Contains(id));
        if(new[]{w.Before,w.After}.Any(v=>v.P("Map").List("ExploredTerritories")
           .Any(t=>t.P("SettlementGuid").D()==extra)))return;
        if(orders.Count(o=>o.I("Turn")==w.T && o.I("EmpireIndex")==w.Seat &&
           (o.S("ActionId")==row.S("ActionId") || o.S("ReceiptId")==row.S("ReceiptId")))!=1)return;

        var (simulation,projection)=CompareSiteChannels(w,proof,pre,post,listed,currentSeen);
        var note=new SiteSetGap(w.T,w.Seat,w.Round,tool.I("ProviderCallSequence"),a.I("SandboxFrame"),w.Frame,
            a.I("SeatObservationSequence"),b.I("SeatObservationSequence"),listed.Count,seen.Count,currentSeen.Count,
            simulation,projection);
        if(!continuationSiteGaps.TryAdd(row,note))continuationSiteGaps[row]=null;
    }

    static bool SiteRosterKeys(J source,ScopeRoster scope,int channel,out HashSet<ulong> ids)
    {
        ids=[];
        string key=channel==0?"OwnSites":"Settlements";
        if(HasRows(source,key) && !source.List(key).Any())return true;
        if(ReadSiteSet(source,scope,channel) is not {} set)return false;
        foreach(var site in set.Rows)ids.Add(site.Id);
        return true;
    }

    static bool VisibleRoster(J v,int target,out int region,out HashSet<ulong> listed,out HashSet<ulong> signals)
    {
        region=-1;listed=[];signals=[];
        var meta=v.P("Meta");var late=v.P("LateWarTelemetry");var map=v.P("Map");
        int width=meta.I("WorldWidth"),height=meta.I("WorldHeight");
        if(meta.P("WorldSeed").Known() || late.I("ViewerEmpireIndex")!=meta.I("EmpireIndex") ||
           late.I("Turn")!=meta.I("Turn") || late.I("SandboxFrame")!=meta.I("SandboxFrame") ||
           !SiteRosterKeys(v,new(meta.I("EmpireIndex"),width,height,0),1,out listed) ||
           !HasRows(late,"OwnSettlementSurveillance") ||
           v.List("Settlements").Any(c=>c.I("TileIndex")==target) ||
           !map.B("HexTilesIncluded") || map.List("ExploredHexTiles").Where(h=>h.I("TileIndex")==target)
               .Take(2).ToArray() is not [var here] ||
           !ExactSite(here,here,width,height) || here.S("VisibilityState")!="LiveVisible" ||
           here.I("TerritoryIndex")<0)return false;
        foreach(var s in late.List("OwnSettlementSurveillance")){
            ulong id=RosterNumber(s.P("SettlementGuid"));
            if(id==0 || !signals.Add(id))return false;
        }
        int index=here.I("TerritoryIndex");
        if(map.List("ExploredTerritories").Where(t=>t.I("TerritoryIndex")==index)
               .Take(2).ToArray() is not [var land] ||
           land.P("Claimed").ValueKind!=JsonValueKind.False || land.P("OwnerEmpireIndex").D()!=-1 ||
           land.P("SettlementGuid").D()!=0 || land.P("SettlementCenterTileIndex").D()!=-1 ||
           land.B("IsOwnedByCity") || land.S("SettlementStatus")!="")return false;
        region=index;
        return true;
    }

    // Use only the already-selected AsOf pair. Never consult a later revision,
    // a sibling observation on the same frame, or the next map tool.
    (string Simulation,string Projection) CompareSiteChannels(ActionWitness w,TargetAssessment proof,
        string pre,string post,HashSet<ulong> listed,HashSet<ulong> signals)
    {
        if(!directByView.TryGetValue(pre,out var a) || !directByView.TryGetValue(post,out var b))
            return ("NoAsOfPair","NoAsOfPair");
        var first=w.Before.P("Meta");var last=w.After.P("Meta");
        if(!WitnessPair(a,b,w.T,w.Seat,first.I("SandboxFrame"),w.Frame) ||
           a.Width!=first.I("WorldWidth") || a.Height!=first.I("WorldHeight") ||
           a.NativeSha256!=proof.NativeBefore || b.NativeSha256!=proof.NativeAfter ||
           !(Stamp(b.Snapshot,"BeganUtc")>Stamp(first,"CapturedAtUtc")) ||
           !Endpoint(a,first,out var oldSide) || !Endpoint(b,last,out var newSide))
            return ("Unverified","Unverified");

        var scope=new ScopeRoster(w.Seat,a.Width,a.Height,a.Scale);
        bool Endpoint(SimulationWitness s,J meta,out J side)
        {
            side=default;
            var raw=s.Snapshot;
            if(raw.I("Version")!=1 || raw.I("DetailSchema")!=3 || raw.I("Revision")<0 ||
               !revisions.TryGetValue((w.T,s.Frame),out var group) ||
               raw.I("Revision")>=group.Count || !group[raw.I("Revision")].Equals(raw) ||
               RevisionFor(group,Stamp(meta,"CapturedAtUtc"))!=raw.I("Revision") ||
               raw.S("Game")!=meta.S("GameId") || raw.S("Load")!=meta.S("LoadId") ||
               raw.I("Turn")!=w.T || raw.I("Frame")!=s.Frame || raw.I("Tiles")!=(long)s.Width*s.Height ||
               raw.I("One")!=s.Scale || !(Stamp(raw,"BeganUtc")<=Stamp(raw,"Utc")) ||
               !(Stamp(raw,"Utc")<=Stamp(meta,"CapturedAtUtc")) ||
               raw.List("Seats").Where(x=>x.I("Seat")==w.Seat).Take(2).ToArray() is not [var seat] ||
               !seat.B("IsAlive") || !seat.P("Simulation").Known() || !s.Actual.Known() ||
               Digest(seat.P("Simulation").GetRawText())!=s.NativeSha256 ||
               Digest(s.Actual.GetRawText())!=s.NativeSha256)return false;
            side=seat;return true;
        }
        string Compare(J old,J next,int channel)
        {
            if(!SiteRosterKeys(old,scope,channel,out var x) || !SiteRosterKeys(next,scope,channel,out var y))
                return "Unverified";
            if(!x.SetEquals(listed))return "DifferentBaseline";
            return y.SetEquals(listed)?"PairMatchesPlayerRoster":y.SetEquals(signals)?"PairMatchesSurveillance":"DifferentSets";
        }
        string simulation=EconomyVersion(a.Snapshot)==1 && EconomyVersion(b.Snapshot)==1 &&
            a.Actual.I("EconomicReadback")==1 && b.Actual.I("EconomicReadback")==1
            ?Compare(a.Actual,b.Actual,2):"Unverified";
        return (simulation,Compare(oldSide,newSide,0));
    }
}
