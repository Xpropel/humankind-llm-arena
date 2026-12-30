using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Optional operator diagnostic only. Both original number tokens and the complete,
    // already authenticated native revision group are inputs. Never bind or re-score an order.
    internal string? VerifiedInfluenceMirror(J left,J right,int turn,int seat,int frame) =>
        left.P("Meta").S("GameId")==game && left.P("Meta").S("LoadId")==load &&
        revisions.TryGetValue((turn,frame),out var all)
            ? InfluenceMirrorLabel(left,right,turn,seat,frame,all):null;

    static string? InfluenceMirrorLabel(J left,J right,int turn,int seat,int frame,IReadOnlyList<J> group)
    {
        const int scale=1000;
        static bool Object(J x)=>x.ValueKind==JsonValueKind.Object &&
            x.EnumerateObject().Select(p=>p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()==x.EnumerateObject().Count();
        static bool Int(J x,out int n){
            n=0;return x.ValueKind==JsonValueKind.Number && x.TryGetInt32(out n);
        }
        if(turn<=0 || seat is <0 or >3 || frame<0 || group==null || group.Count==0)return null;
        var a=left.P("Meta");
        if(!Object(a) || string.IsNullOrWhiteSpace(a.S("GameId")) || string.IsNullOrWhiteSpace(a.S("LoadId")) ||
            Stamp(a,"CapturedAtUtc") is not {} seen || a.P("SeatObservationSequence").ValueKind!=JsonValueKind.Number ||
            !a.P("SeatObservationSequence").TryGetInt64(out long seq) || seq<1 ||
            a.P("EmpireGuid").ValueKind!=JsonValueKind.Number || !a.P("EmpireGuid").TryGetUInt64(out ulong owner) || owner==0 ||
            a.I("WorldWidth")<1 || a.I("WorldHeight")<1)return null;
        bool SameReading(J v){
            var m=v.P("Meta");
            return Object(v) && Object(m) && HasRows(v,"UnavailableSections") && !v.List("UnavailableSections").Any() &&
                m.S("BridgeVersion")=="0.6.20" && m.B("IsAlive") && !m.P("WorldSeed").Known() &&
                m.S("GameId")==a.S("GameId") && m.S("LoadId")==a.S("LoadId") && m.I("Turn")==turn &&
                m.I("NumberOfMajorEmpires")==4 && m.I("EmpireIndex")==seat && m.I("SandboxFrame")==frame &&
                m.I("WorldWidth")==a.I("WorldWidth") && m.I("WorldHeight")==a.I("WorldHeight") &&
                Stamp(m,"CapturedAtUtc")==seen && m.P("SeatObservationSequence").ValueKind==JsonValueKind.Number &&
                m.P("SeatObservationSequence").TryGetInt64(out long o) && o==seq &&
                m.P("EmpireGuid").ValueKind==JsonValueKind.Number && m.P("EmpireGuid").TryGetUInt64(out ulong id) && id==owner;
        }
        if(!SameReading(left) || !SameReading(right))return null;
        DateTimeOffset? prior=null;
        for(int i=0;i<group.Count;i++){
            var r=group[i];
            if(!Object(r) || r.I("Version")!=1 || r.I("DetailSchema")!=3 || r.I("Revision")!=i ||
                r.S("Game")!=a.S("GameId") || r.S("Load")!=a.S("LoadId") || r.I("Turn")!=turn ||
                r.I("Frame")!=frame || r.I("One")!=scale || r.I("Tiles")!=(long)a.I("WorldWidth")*a.I("WorldHeight") ||
                Stamp(r,"BeganUtc") is not {} began || Stamp(r,"Utc") is not {} ended || ended<began ||
                prior>=began || !r.List("Seats").All(Object) ||
                !r.List("Seats").Select(s=>s.I("Seat")).Order().SequenceEqual([0,1,2,3]))return null;
            prior=ended;
        }
        int rev=RevisionFor(group,seen);
        if(rev<0)return null;
        var root=group[rev];var own=root.List("Seats").Single(s=>s.I("Seat")==seat);
        var sim=own.P("Simulation");var balances=sim.P("Balances");
        if(!Object(own) || !Object(sim) || !Object(balances) ||
            !RequiredProjectionMeter(root,own,left,"EconomicReadback") ||
            !Int(own.P("InfluenceStock"),out int raw) || raw is int.MinValue or int.MaxValue ||
            !Int(balances.P("Influence"),out int native) || native!=raw)return null;
        decimal exact=raw/(decimal)scale;
        float expected=(float)exact;
        int bits=BitConverter.SingleToInt32Bits(expected);
        string? Display(J ledger){
            var amount=ledger.P("InfluenceStockExact");var mirror=ledger.P("InfluenceStock");
            if(!Object(ledger) || ledger.I("FixedPointScale")!=scale ||
                !Int(ledger.P("InfluenceStockRaw"),out int n) || n!=raw || amount.ValueKind!=JsonValueKind.Number ||
                amount.GetRawText().Length>24 || amount.GetRawText().Contains('e') || amount.GetRawText().Contains('E') || amount.D()!=exact ||
                mirror.ValueKind!=JsonValueKind.Number || !mirror.TryGetSingle(out float value) || !float.IsFinite(value) ||
                BitConverter.SingleToInt32Bits(value)!=bits)return null;
            return mirror.GetRawText();
        }
        var leftText=Display(left.P("Economy"));var rightText=Display(right.P("Economy"));
        string shortest=expected.ToString("R",CultureInfo.InvariantCulture);
        string nine=expected.ToString("G9",CultureInfo.InvariantCulture);
        return shortest!=nine && shortest==Number(exact) && (leftText==shortest && rightText==nine ||
            leftText==nine && rightText==shortest)
            ? "InfluenceStockSameFixedAndSingleDifferentSpelling":null;
    }
}
