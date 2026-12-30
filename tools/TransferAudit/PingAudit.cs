using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Private to this check. Do not serialize a marker, source, tile, or per-marker hash.
    const string PingAckLine="SUCCESS: Your acknowledgement of the selected map message was verified.";
    sealed record ViewerPing(string Ref,string Content,int Source,int Tile);
    static bool ReceivedPingRemoved(ActionWitness w,J tool)
    {
        var t=w.Primary;var p=w.Parameters;var q=w.Args;string token=p.S("reference");
        bool Opaque(string s)=>s.Length==37 && s.StartsWith("ping:",StringComparison.Ordinal) &&
            s.Skip(5).All(c=>c is >= 'a' and <= 'f' or >= '0' and <= '9');
        if(w.Kind!="acknowledge_map_ping" || w.Order!="OrderAcknowledgePing" ||
            !WholeObject(p,1) || !WholeObject(q,2) || q.S("op")!="acknowledge" ||
            !Opaque(token) || q.S("reference")!=token || !UniqueKeys(t) || t.S("ActionType")!=w.Kind ||
            t.S("OrderType")!=w.Order || !SuccessfulOrder(t) || t.I("OutcomeKind")!=1 ||
            t.S("ObservedPingAcknowledgement")!=token)return false;
        var a=w.Before.P("Meta");var b=w.After.P("Meta");var o=tool.P("Observation");var d=tool.P("Delivery");
        int n=a.I("NumberOfMajorEmpires"),width=a.I("WorldWidth"),height=a.I("WorldHeight");
        if(w.T<=0 || w.Round<=0 || w.Seat<0 || w.Seat>=n || n>32 || width<1 || height<1 || (long)width*height>int.MaxValue ||
            a.I("SandboxFrame")<0 || b.I("SandboxFrame")!=w.Frame || w.Frame<=a.I("SandboxFrame") ||
            a.I("SeatObservationSequence")<1 || b.I("SeatObservationSequence")<=a.I("SeatObservationSequence") ||
            a.I("ObservationSequence")<1 || b.I("ObservationSequence")<=a.I("ObservationSequence") ||
            Stamp(a,"CapturedAtUtc") is not {} start || !(Stamp(b,"CapturedAtUtc")>start) ||
            new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>string.IsNullOrWhiteSpace(a.S(k)) || a.S(k)!=b.S(k)) ||
            !Version.TryParse(a.S("BridgeVersion"),out var ver) || ver<new Version(0,6,19) ||
            a.P("EmpireGuid").ValueKind!=JsonValueKind.Number || !PositiveId(a.P("EmpireGuid").Value()) ||
            !SameData(a.P("EmpireGuid"),b.P("EmpireGuid")))return false;
        bool Side(J m,string k)=>d.I(k+"Frame")==m.I("SandboxFrame") && o.I(k+"Frame")==m.I("SandboxFrame") &&
            d.I(k+"Observation")==m.I("SeatObservationSequence") && Stamp(d,k+"CapturedAtUtc")==Stamp(m,"CapturedAtUtc") &&
            HasRows(o.P(k),"UnavailableSections") && !o.P(k).List("UnavailableSections").Any() &&
            o.P(k).List("Selections").ToArray() is [var s] && s.ValueKind==JsonValueKind.Null;
        string key=t.S("ActionId");
        if(!UniqueKeys(tool) || tool.S("ToolName")!="map_ping" || tool.I("ProviderCallSequence")<1 ||
            string.IsNullOrWhiteSpace(key) || tool.S("ToolCallId")!=key || string.IsNullOrWhiteSpace(tool.S("ReceiptId")) ||
            tool.I("Turn")!=w.T || tool.I("Round")!=w.Round || tool.I("EmpireIndex")!=w.Seat ||
            tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=1 || !tool.B("Succeeded") ||
            tool.P("PendingVerification").ValueKind!=JsonValueKind.False || tool.S("ArgumentsJson").Trim()!=q.GetRawText() ||
            o.I("Turn")!=w.T || o.I("EmpireIndex")!=w.Seat || o.S("GameId")!=a.S("GameId") || o.S("LoadId")!=a.S("LoadId") ||
            !o.List("ActionIds").Select(x=>x.ValueKind==JsonValueKind.String?x.GetString():null).SequenceEqual(new[]{key}) ||
            d.I("Schema")!=1 || !Side(a,"Input") || !Side(b,"Returned"))return false;

        bool Label(string s)=>s.Length is >0 and <=128 && s!="Count" && s.All(c=>char.IsAsciiLetterOrDigit(c) || c=='_');
        bool Labels(J board,string k)=>board.List(k).Any() && board.List(k).All(x=>x.ValueKind==JsonValueKind.String && Label(x.Value())) &&
            board.List(k).Select(x=>x.Value()).Distinct(StringComparer.Ordinal).Count()==board.List(k).Count();
        bool Known(J v,int peer)=>peer>=0 && peer<n && peer!=w.Seat &&
            v.P("Meta").List("KnownFameStandings").Count(x=>x.I("EmpireIndex")==peer)==1 &&
            v.P("Diplomacy").List("MajorRelations").Count(x=>x.I("OtherEmpireIndex")==peer)==1;
        bool Explored(J v,int tile){
            if(tile<0 || tile>=width*height)return false;
            var cells=v.P("Map").List("ExploredHexTiles").Where(x=>x.I("TileIndex")==tile).Take(2).ToArray();
            return cells is [var c] && c.I("Column")==tile%width && c.I("Row")==tile/width &&
                c.S("VisibilityState") is "LiveVisible" or "Detected" or "ExploredFogged";
        }
        HashSet<ViewerPing>? Read(J v){
            var m=v.P("Meta");var map=v.P("Map");var board=map.P("MapPings");
            if(!m.B("IsAlive") || m.P("WorldSeed").Known() || m.I("Turn")!=w.T || m.I("EmpireIndex")!=w.Seat ||
                m.I("NumberOfMajorEmpires")!=n || m.I("WorldWidth")!=width || m.I("WorldHeight")!=height ||
                !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() || !map.B("HexTilesIncluded") ||
                !WholeObject(board,8) || board.S("GameId")!=m.S("GameId") || board.S("LoadId")!=m.S("LoadId") ||
                board.I("ViewerEmpireIndex")!=w.Seat || board.I("Turn")!=w.T || board.I("Frame")!=m.I("SandboxFrame") ||
                !Labels(board,"Contents") || !Labels(board,"TargetFilters") || !HasRows(board,"Items"))return null;
            var refs=new HashSet<string>(StringComparer.Ordinal);var keys=new HashSet<(int,string)>();var rows=new HashSet<ViewerPing>();
            foreach(var row in board.List("Items")){
                var x=new ViewerPing(row.S("Reference"),row.S("Content"),row.I("SourceEmpireIndex"),row.I("TileIndex"));
                if(!WholeObject(row,4) || !Opaque(x.Ref) || !refs.Add(x.Ref) || !keys.Add((x.Source,x.Content)) ||
                    !board.List("Contents").Any(k=>k.Value()==x.Content) || x.Source!=w.Seat && !Known(v,x.Source) ||
                    !Explored(v,x.Tile) || !rows.Add(x))return null;
            }
            return rows;
        }
        var first=Read(w.Before);var last=Read(w.After);
        if(first==null || last==null || first.SingleOrDefault(x=>x.Ref==token) is not {} selected || selected.Source==w.Seat ||
            !Known(w.After,selected.Source) || !Explored(w.After,selected.Tile) ||
            new[]{"Contents","TargetFilters"}.Any(k=>!SameData(w.Before.At("Map.MapPings").P(k),w.After.At("Map.MapPings").P(k))))return false;
        return first.Remove(selected) && first.SetEquals(last);
    }
    void CheckPingAcknowledgement(ActionWitness w,J tool){
        bool ok=ReceivedPingRemoved(w,tool);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,w.Kind+".ViewerOnlySelectedRemoved","bound",ok?"bound":"",ok?null:"Unverified");
        if(!ok)return;
        bool exact=w.Delivery==null && w.Body==PingAckLine && VerifiedBody(tool.P("Delivery"),w.Body)==PingAckLine;
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,w.Kind+".AcknowledgementLine","verified",exact?"verified":"different",w.Delivery);
    }
}
