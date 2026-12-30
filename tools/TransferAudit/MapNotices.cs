using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static string FirstAlertLine(string body)
    {
        string line=body.Split('\n',2)[0].Trim();
        return line.Length<=220?line:line[..217]+"...";
    }

    static bool NoticeWithoutMap(string prefix)=>prefix.StartsWith("- ",StringComparison.Ordinal) &&
        !prefix.Contains("[Map E",StringComparison.Ordinal) && !prefix.Contains("- **(",StringComparison.Ordinal) &&
        !prefix.Contains("## Hex Cell Inspection",StringComparison.Ordinal) && !prefix.Contains("**Coverage**",StringComparison.Ordinal);

    // Interpret only the fixed part of the renderer. An extra row or a second
    // value cannot be discarded just because the first regex found a match.
    static bool CanonicalHexFields(string line)
    {
        bool Single(string marker){
            int at=line.IndexOf(marker,StringComparison.Ordinal);
            return at>=0 && line.IndexOf(marker,at+marker.Length,StringComparison.Ordinal)<0;
        }
        return line.StartsWith("- **(",StringComparison.Ordinal) && Single("- **(") && Single("Terr#") &&
            Single(", Move=") && Single("Elev=") && Regex.IsMatch(line,
                @"^- \*\*\([0-9]{1,7},[0-9]{1,7}\)\*\* \[Terr#-?[0-9]+(?: |\]).*?\x60(?:LiveVisible|ExploredFogged)\x60, Move=[^\]\r\n]+\] \[[^,\]\r\n]+,Elev=-?[0-9]+(?:,|\])",
                RegexOptions.CultureInvariant|RegexOptions.NonBacktracking,TimeSpan.FromSeconds(1));
    }

    // An attested alert can contain several event lines. The caller still
    // checks page ordinal and full identity after detaching its exact bytes.
    static bool MapNotice(J tool,int t,int seat,string input,out string page)
    {
        page="";
        var d=tool.P("Delivery");var tag=d.At("MapPage.Alert");int n=tag.I("Chars");
        var map=d.P("MapPage");
        if(!WholeObject(tag,2) || n<5 || n>=input.Length || d.I("Schema")!=1 || d.I("BodyChars")!=input.Length ||
            !Digest(input).Same(d.S("BodySha256")) || !Digest(input[..n]).Same(tag.S("Sha256")) ||
            map.I("Viewer")!=seat || map.I("Turn")!=t || map.I("Frame")<0 || d.I("InputFrame")!=map.I("Frame") ||
            d.I("ReturnedFrame")!=map.I("Frame") || d.I("InputObservation")<=0 || d.I("ReturnedObservation")!=d.I("InputObservation") ||
            Stamp(d,"InputCapturedAtUtc")==null || Stamp(d,"InputCapturedAtUtc")!=Stamp(d,"ReturnedCapturedAtUtc") ||
            FirstAlertLine(input)!=tool.S("StateDiffSummary") || !input[..n].EndsWith("\n\n",StringComparison.Ordinal) ||
            !NoticeWithoutMap(input[..n]) ||
            !input[n..].StartsWith($"[Map E{seat} T{t} frame {map.I("Frame")} page ",StringComparison.Ordinal) ||
            input[n..].Contains("\n[Map E",StringComparison.Ordinal))return false;
        page=input[n..];return true;
    }

    // An old client recorded the full body and an alert as its first-line
    // summary. Authenticate this exact legacy form against an independent
    // seat reading before treating its next line as the map.
    static bool HistoricalMapNotice(J tool,int t,int seat,string text,J sample,out string page)
    {
        page="";
        var d=tool.P("Delivery");int frame=d.I("InputFrame");
        if(tool.S("ToolName")!="map_hex" || seat<0 || t<=0 || frame<0 || d.P("MapPage").Known() ||
            d.I("Schema")!=1 || d.I("BodyChars")!=text.Length || !Digest(text).Same(d.S("BodySha256")) ||
            d.I("ReturnedFrame")!=frame || d.I("InputObservation")<=0 || d.I("ReturnedObservation")!=d.I("InputObservation") ||
            Stamp(d,"InputCapturedAtUtc") is not {} captured || captured!=Stamp(d,"ReturnedCapturedAtUtc") ||
            Stamp(sample,"Utc") is not {} read || read>captured || sample.I("Turn")!=t || sample.I("Frame")!=frame ||
            sample.List("Seats").Where(s=>s.I("Seat")==seat).ToArray() is not [var side] ||
            !PublishedAt(side.P("Simulation").I("Frame"),frame) || NativeDecimal(side.P("Fame"),sample.I("One")) is not decimal fame)return false;
        string header="- **Updated this turn** Fame="+Number(fame);
        if(tool.S("StateDiffSummary")!=header || !text.StartsWith(header+$"\n\n[Map E{seat} T{t} frame {frame} page ",StringComparison.Ordinal))return false;
        page=text[(header.Length+2)..];
        return !page.Contains("\n[Map E",StringComparison.Ordinal);
    }

    // Only CompareMessages supplies this short-lived scope. Reuse the same
    // menu, echo and delivery lookups that the primary delivery check uses.
    sealed class MapPeerBatch(int turn,int viewer,int round,int sequence,J[] issued,string[] digests,
        HashSet<string> menu,HashSet<string> repeated,ILookup<string,J> delivered,ILookup<string,J> echoed)
    {
        bool Bound(J row)=>row.I("ProviderCallSequence")==sequence && !repeated.Contains(row.S("ToolCallId")) &&
            Binds(row,turn,viewer,round,digests,menu) && row.S("ToolName")=="map_hex" && row.B("Succeeded") &&
            !row.B("PendingVerification") && !row.B("IsEndTurnGate") && row.I("OrderRows")<=0 && row.I("VerifiedActions")<=0;

        bool Delivered(J row,int frame)
        {
            string id=row.S("ToolCallId");
            if(delivered[id].Take(2).ToArray() is not [var message] || echoed[id].Take(2).ToArray() is not [var call] ||
                message.S("role")!="tool" || message.S("tool_call_id")!=id ||
                message.P("name").Known() && message.S("name")!="map_hex" ||
                !TypedEcho(call,row) ||
                VerifiedBody(row.P("Delivery"),message.S("content")) is not {} full ||
                FirstAlertLine(full)!=row.S("StateDiffSummary"))return false;

            var map=row.At("Delivery.MapPage");
            if(map.I("Viewer")!=viewer || map.I("Turn")!=turn || map.I("Frame")!=frame ||
                map.I("Width")<=0 || map.I("Height")<=0 || map.I("Ambiguous")!=0 ||
                map.I("Requested")<0 || !HasRows(map,"Cells") || map.P("Cells").GetArrayLength()!=map.I("Requested"))return false;
            string page=full;
            if(map.P("Alert").Known()){
                if(!MapNotice(row,turn,viewer,full,out page))return false;
            }else if(full.StartsWith("- **[LIVE SIMULTANEOUS-TURN ",StringComparison.Ordinal)){
                int boundary=full.IndexOf("\n\n[Map E",StringComparison.Ordinal);
                if(boundary<0 || !NoticeWithoutMap(full[..boundary]))return false;
                page=full[(boundary+2)..];
            }
            int end=page.IndexOf('\n');
            if(end<=0 || end>=page.Length-1 || page.IndexOf("[Map E",1,StringComparison.Ordinal)>=0)return false;
            string heading=page[..end].TrimEnd('\r');
            J args;
            try{args=Parse(row.S("ArgumentsJson"));}catch(JsonException){return false;}
            if(args.ValueKind!=JsonValueKind.Object || !UniqueKeys(args))return false;
            int ordinal=!args.P("page").Known()?1:int.TryParse(args.P("page").Value(),out int q)?q:-1;
            string marker=$"[Map E{viewer} T{turn} frame {frame} page {ordinal}/";
            string total=Match(heading,@" page [1-9][0-9]*/([1-9][0-9]*)");
            if(ordinal<1 || !int.TryParse(total,out int count) || count<ordinal ||
                heading!=marker+count+(ordinal==count?"]":$" | next page={ordinal+1}]"))return false;

            // A claimed map width should also identify each actually shown cell.
            int width=map.I("Width"),height=map.I("Height");
            var cells=map.List("Cells").ToLookup(c=>c.I("Index"));
            var seen=new HashSet<int>();
            foreach(string line in page.Split('\n').Where(l=>l.Contains("- **(",StringComparison.Ordinal))){
                if(!CanonicalHexFields(line))return false;
                var xy=Regex.Match(line,@"^- \*\*\(([0-9]{1,7}),([0-9]{1,7})\)\*\*",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
                if(!xy.Success || !int.TryParse(xy.Groups[1].Value,out int x) || !int.TryParse(xy.Groups[2].Value,out int y) ||
                    x>=width || y>=height || (long)y*width+x>int.MaxValue)return false;
                int index=y*width+x;
                if(!seen.Add(index) || cells[index].Take(2).ToArray() is not [var cell] || cell.I("Column")!=x || cell.I("Row")!=y ||
                    cell.S("Sight") is not ("LiveVisible" or "Detected" or "ExploredFogged"))return false;
                string raw=cell.S("Terrain");
                if(Match(line,@"\bTerr#(-?[0-9]+)")!=cell.P("Territory").Value() ||
                    Match(line,@"\bElev=(-?[0-9]+)")!=cell.P("Elevation").Value() ||
                    Match(line,@"\] \[([^,\]\r\n]+),Elev=")!=(raw.StartsWith("TerrainType_",StringComparison.Ordinal)?raw[12..]:raw) ||
                    Match(line,@"\x60(LiveVisible|ExploredFogged)\x60, Move=")!=(cell.S("Sight")=="LiveVisible"?"LiveVisible":"ExploredFogged"))return false;
            }
            return seen.Count==map.I("Requested");
        }

        internal (string Reason,int Cells) Verify(J tool,string page,J sample,int t,int e,int r)
        {
            var unavailable=(Reason:"Unavailable",Cells:0);
            if(t!=turn || e!=viewer || r!=round || sequence<=0 || !OneToOne(issued,digests) || !Bound(tool) ||
                !issued.Any(z=>z.Equals(tool)))return unavailable;
            var source=tool.P("Delivery");
            int frame=source.I("InputFrame"),observation=source.I("InputObservation");
            if(frame<0 || observation<=0 || Stamp(source,"InputCapturedAtUtc") is not {} captured)return unavailable;
            var peers=new List<J>();
            foreach(var row in issued){
                if(row.S("ToolCallId")==tool.S("ToolCallId") || row.S("ToolName")!="map_hex" || !row.B("Succeeded"))continue;
                if(!Bound(row))return unavailable;
                var d=row.P("Delivery");
                int f=d.I("InputFrame"),n=d.I("InputObservation");
                if(d.I("Schema")!=1 || f<0 || n<=0 || Stamp(d,"InputCapturedAtUtc") is not {} when ||
                    d.I("ReturnedFrame")!=f || d.I("ReturnedObservation")!=n ||
                    Stamp(d,"ReturnedCapturedAtUtc")!=when)return unavailable;
                // A separate read within this batch contributes no geometry. It
                // must be independently ordered to avoid masking a clock conflict.
                if(n<observation && when<captured && f<=frame || n>observation && when>captured && f>=frame)continue;
                if(n!=observation || when!=captured || f!=frame || !Delivered(row,frame))return unavailable;
                peers.Add(row);
            }
            return peers.Count==0?unavailable:VerifyLegacyHexes(peers.ToArray(),tool,page,sample,t,e);
        }
    }

    // Arithmetic only. Evidence reporting must enter through MapPeerBatch.Verify.
    static (string Reason,int Cells) VerifyLegacyHexes(J[] neighbors,J tool,string body,J sample,int t,int seat)
    {
        var d=tool.P("Delivery");int frame=d.I("InputFrame");
        var siblings=neighbors.Where(z=>z.I("ProviderCallSequence")==tool.I("ProviderCallSequence") &&
            z.S("ToolCallId")!="" && z.S("ToolCallId")!=tool.S("ToolCallId") && z.I("Turn")==t && z.I("EmpireIndex")==seat &&
            z.I("Round")==tool.I("Round") && z.S("ToolName")=="map_hex" && z.B("Succeeded") &&
            z.At("Delivery.MapPage").Known() && z.P("Delivery").I("Schema")==1 && z.P("Delivery").I("InputFrame")==frame &&
            z.P("Delivery").I("ReturnedFrame")==frame && z.P("Delivery").I("InputObservation")==d.I("InputObservation") &&
            z.P("Delivery").I("ReturnedObservation")==d.I("InputObservation") &&
            Stamp(z.P("Delivery"),"InputCapturedAtUtc")==Stamp(d,"InputCapturedAtUtc") &&
            Stamp(z.P("Delivery"),"ReturnedCapturedAtUtc")==Stamp(d,"InputCapturedAtUtc")).ToArray();
        if(siblings.Length==0 || siblings.Select(z=>z.S("ToolCallId")).Distinct().Count()!=siblings.Length ||
            sample.List("Seats").Where(z=>z.I("Seat")==seat).ToArray() is not [var native])return ("Unavailable",0);
        var maps=siblings.Select(z=>z.At("Delivery.MapPage")).ToArray();
        int width=maps[0].I("Width"),height=maps[0].I("Height"),n=sample.I("Tiles");
        if(width<1 || height<1 || n<=0 || n>1000000 || (long)width*height!=n ||
            maps.Any(u=>u.I("Width")!=width || u.I("Height")!=height || u.I("Frame")!=frame || u.I("Turn")!=t ||
                u.I("Viewer")!=seat || u.I("Known")!=native.I("Explored") || u.I("Visible")!=native.I("Visible") ||
                u.P("Ambiguous").Known() && u.I("Ambiguous")!=0) ||
            !HasRows(native,"Terrain"))return ("Unavailable",0);
        byte[] seen,fog;
        try{seen=Convert.FromBase64String(native.S("VisibleMask"));fog=Convert.FromBase64String(native.S("ExploredMask"));}
        catch(FormatException){return ("Unavailable",0);}
        if(seen.Length!=(n+7)/8 || fog.Length!=seen.Length)return ("Unavailable",0);
        bool Set(byte[] bits,int i)=>(bits[i/8]&(1<<(i%8)))!=0;
        int known=0,visible=0;
        for(int i=0;i<seen.Length;i++){
            if((seen[i]&~fog[i])!=0)return ("Unavailable",0);
            known+=System.Numerics.BitOperations.PopCount((uint)fog[i]);
            visible+=System.Numerics.BitOperations.PopCount((uint)seen[i]);
        }
        if(known!=native.I("Explored") || visible!=native.I("Visible") ||
            Enumerable.Range(n,fog.Length*8-n).Any(i=>Set(fog,i)))return ("Unavailable",0);
        var terrain=new Dictionary<int,J>();
        static bool Integer(J j)=>j.ValueKind==JsonValueKind.Number && j.TryGetInt32(out _);
        foreach(var row in native.List("Terrain")){
            if(row.ValueKind!=JsonValueKind.Array || row.GetArrayLength()!=4 || !Integer(row[0]) ||
                !Integer(row[1]) || !Integer(row[2]) || row[3].ValueKind!=JsonValueKind.String ||
                string.IsNullOrWhiteSpace(row[3].GetString()))return ("Unavailable",0);
            int id=row[0].GetInt32();
            if(id<0 || id>=n || !Set(fog,id) || !terrain.TryAdd(id,row))return ("Unavailable",0);
        }
        if(terrain.Count!=known)return ("Unavailable",0);
        var inspected=new HashSet<int>();
        foreach(string line in body.Split('\n').Where(l=>l.Contains("- **(",StringComparison.Ordinal))){
            if(!CanonicalHexFields(line))return ("Mismatch",inspected.Count);
            var m=Regex.Match(line,@"^- \*\*\(([0-9]{1,7}),([0-9]{1,7})\)\*\*",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
            if(!m.Success || !int.TryParse(m.Groups[1].Value,out int x) || !int.TryParse(m.Groups[2].Value,out int y) ||
                x>=width || y>=height)return ("Mismatch",inspected.Count);
            int k=x+y*width;
            if(inspected.Contains(k) || !Set(fog,k) || !terrain.TryGetValue(k,out var raw) ||
                Match(line,@"\bTerr#(-?[0-9]+)")!=raw[1].Value() || Match(line,@"\bElev=(-?\d+)")!=raw[2].Value() ||
                Match(line,@"\] \[([^,\]\r\n]+),Elev=")!=(raw[3].Value().StartsWith("TerrainType_",StringComparison.Ordinal)?raw[3].Value()[12..]:raw[3].Value()) ||
                Match(line,@"\x60(LiveVisible|ExploredFogged)\x60, Move=")!=(Set(seen,k)?"LiveVisible":"ExploredFogged"))return ("Mismatch",inspected.Count);
            inspected.Add(k);
        }
        return inspected.Count>0?("Match",inspected.Count):("Unavailable",0);
    }
}
