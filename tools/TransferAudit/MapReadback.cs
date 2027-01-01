using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    readonly record struct CellAt(int Index,int X,int Y,int Region,string Sight,string Terrain,int Height,string Biome);
    sealed record PageSource(int Width,int Height,int Known,int Visible,int Detected,CellAt[] Cells,
        int Observation=-1,DateTimeOffset? Captured=null);
    readonly Dictionary<(int,int,int),PageSource> archivedMaps=[];
    void StoreOpeningMap(J v,int turn,int seat,int frame)
    {
        var key=(turn,seat,frame,v.P("Meta").I("SeatObservationSequence"));
        if(ReadMap(v,PanelBounds.Maps.Contains(key)) is {} page)archivedMaps[(turn,seat,frame)]=page;
    }

    // Read the same fields, in order, even if no tool can use this opening.
    // Do not allocate an array of cells or retain their strings in that case.
    static PageSource? ReadMap(J v,bool retain)
    {
        var meta=v.P("Meta");var m=v.P("Map");
        int width=meta.I("WorldWidth"),height=meta.I("WorldHeight"),known=m.I("ExploredTileCount");
        int visible=m.I("VisibleTileCount"),detected=m.I("DetectedTileCount");
        var tiles=m.P("ExploredHexTiles");
        CellAt[]? rows=retain?new CellAt[tiles.ValueKind==JsonValueKind.Array?tiles.GetArrayLength():0]:null;
        int i=0;
        foreach(var h in m.List("ExploredHexTiles")){
            var cell=new CellAt(h.I("TileIndex"),h.I("Column"),h.I("Row"),h.I("TerritoryIndex"),
                h.S("VisibilityState"),h.S("TerrainType"),h.I("Elevation"),h.S("Biome"));
            if(rows!=null)rows[i++]=cell;
        }
        int observation=meta.I("SeatObservationSequence");
        var captured=Stamp(meta,"CapturedAtUtc");
        return rows==null?null:new(width,height,known,visible,detected,rows,observation,captured);
    }

    PageSource? FromPlayer(J tool,int t,int e,int frame)
    {
        var p=tool.At("Delivery.MapPage");
        if(p.Known())
        {
            Require(p.I("Viewer")==e && p.I("Turn")==t && p.I("Frame")==frame &&
                tool.P("Delivery").I("InputFrame")==frame && tool.P("Delivery").I("ReturnedFrame")==frame,
                "Wrong map page identity");
            return new(p.I("Width"),p.I("Height"),p.I("Known"),p.I("Visible"),p.I("Detected"),
                p.List("Cells").Select(h=>new CellAt(h.I("Index"),h.I("Column"),h.I("Row"),h.I("Territory"),
                    h.S("Sight"),h.S("Terrain"),h.I("Elevation"),h.S("Biome"))).ToArray());
        }
        // A turn-opening map or action view is usable only for this exact seat read.
        // The opening cache does not resolve conflicting same-observation views.
        var d=tool.P("Delivery");
        int observation=d.I("InputObservation");
        if(d.I("InputFrame")!=frame || d.I("ReturnedFrame")!=frame || observation<=0 ||
            observation!=d.I("ReturnedObservation") || Stamp(d,"InputCapturedAtUtc") is not {} captured ||
            captured!=Stamp(d,"ReturnedCapturedAtUtc"))return null;
        bool SameRead(PageSource page)=>page.Observation==observation && page.Captured==captured;
        PageSource? first=archivedMaps.TryGetValue((t,e,frame),out var page) && SameRead(page)?page:null;
        var rows=views.Where(i=>i.I("Turn")==t && i.I("Seat")==e && i.I("SandboxFrame")==frame)
            .DistinctBy(i=>i.S("Sha256")).ToArray();
        foreach(var src in rows)
        {
            var view=ReadView(src.S("RelativePath"),t,e,frame,src.S("Sha256"),false);
            var from=ReadMap(view,true)!;
            if(!SameRead(from))continue;
            if(first==null)first=from;
            else if(first.Width!=from.Width || first.Height!=from.Height || first.Known!=from.Known ||
                first.Visible!=from.Visible || first.Detected!=from.Detected || !first.Cells.SequenceEqual(from.Cells))return null;
        }
        return first;
    }

    void MapReply(int t,int e,int r,J tool,string body,string? delivery,MapPeerBatch? mapPeers=null)
    {
        string name=tool.S("ToolName");
        if(name is not ("map_hex" or "map_atlas" or "map_pins") || !tool.B("Succeeded"))return;
        bool prefixed=false,oldNotice=false;
        if(delivery==null && tool.At("Delivery.MapPage.Alert").Known()){
            if(!MapNotice(tool,t,e,body,out string selected)){
                CheckValue("MapDelivery",t,e,r,-1,name,"attested","invalid");return;
            }
            body=selected;prefixed=true;
        }else if(delivery==null && body.StartsWith("- **Updated this turn** Fame=",StringComparison.Ordinal) &&
            ReferenceFor(t,e,tool.P("Delivery").I("InputFrame"),Stamp(tool.P("Delivery"),"InputCapturedAtUtc"),
                "MapAlert",out var witness) && HistoricalMapNotice(tool,t,e,body,witness,out string oldPage)){
            body=oldPage;prefixed=true;oldNotice=true;
        }
        string actualFirst=body.Split('\n',2)[0].TrimEnd('\r');
        bool banner=actualFirst.StartsWith("- **[LIVE SIMULTANEOUS-TURN ",StringComparison.Ordinal);
        int start=banner?body.IndexOf("\n\n[Map E",StringComparison.Ordinal):-1;
        if(start>=0 && !NoticeWithoutMap(body[..start]))start=-1;
        if(start>=0)body=body[(start+2)..];
        string first=body.Split('\n',2)[0].TrimEnd('\r');
        var match=Regex.Match(first,@"^\[Map E(\d+) T(\d+) frame (\d+) page (\d+)/(\d+)",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
        int Index(int n)=>match.Success && int.TryParse(match.Groups[n].Value,out var value)?value:-1;
        int frame=Index(3);
        if(delivery!=null || first.StartsWith("[Superseded",StringComparison.Ordinal)){
            CheckValue("MapDelivery",t,e,r,-1,name,"page","",delivery??"RetiredView");return;
        }
        var args=Parse(tool.S("ArgumentsJson"));
        int page=!args.P("page").Known()?1:int.TryParse(args.P("page").Value(),out int q)?q:-1;
        int total=Index(5);
        string next=page<total?$" | next page={page+1}":"";
        bool identity=Index(1)==e && Index(2)==t && frame>=0 && Index(4)==page && page>0 && total>=page &&
            first==$"[Map E{e} T{t} frame {frame} page {page}/{total}{next}]" &&
            body.Length>first.Length+1 && body.IndexOf("[Map E",1,StringComparison.Ordinal)<0 &&
            (prefixed || (banner?start>=0 && FirstAlertLine(actualFirst)==tool.S("StateDiffSummary"):
                tool.S("StateDiffSummary").Trim()==first));
        CheckValue("MapDelivery",t,e,r,frame,name,"bound",identity?"bound":"unverified");
        if(!identity)return;
        var src=FromPlayer(tool,t,e,frame);
        bool gameFrame=ReferenceAt(t,e,frame,Stamp(tool.P("Delivery"),"InputCapturedAtUtc"),name,out var raw,out string timing);
        var seat=gameFrame?raw.List("Seats").Single(s=>s.I("Seat")==e):default;
        CheckValue("MapEvidence",t,e,r,frame,name,"paired",src!=null?"paired":"",src==null?"NoArchivedPlayerFrame":null);
        if(referenceToken!=null)CheckValue("MapEngineFrame",t,e,r,frame,name,"AsOf",timing,timing=="AsOf"?"Match":timing);
        if(oldNotice && src==null && gameFrame && timing=="AsOf"){
            var evidence=mapPeers?.Verify(tool,body,raw,t,e,r)??(Reason:"Unavailable",Cells:0);
            CheckValue("NativeLegacyMap",t,e,r,frame,"FameAndShownCells","matched",
                evidence.Reason=="Match"?"matched":"",evidence.Reason);
            CheckValue("LegacyMapCoverage",t,e,r,frame,"ReadCells",evidence.Cells.ToString(),evidence.Cells.ToString(),"CountOnly");
        }
        if(src==null && !gameFrame)return;
        void Report(string k,string left,string right,string? stage=null)=>CheckValue(
            stage=="NativeReadback" && timing!="AsOf"?"FrameOnlyReadback":stage??"MapReadback",t,e,r,frame,name+"."+k,left,right);
        if(tool.At("Delivery.MapPage").Known())Report("Ambiguous","0",tool.At("Delivery.MapPage.Ambiguous").Value());
        if(src!=null && src.Width>0 && src.Height>0)
        {
            if(gameFrame){
                if(VerifiedDetection(seat,frame,raw.I("Tiles"))!=null && src.Detected>=0)
                    Report("Detected",seat.At("Detection.Count").Value(),src.Detected.ToString(),"NativeReadback");
                Report("Known",seat.P("Explored").Value(),src.Known.ToString(),"NativeReadback");
                Report("Visible",seat.P("Visible").Value(),src.Visible.ToString(),"NativeReadback");
                Report("Tiles",raw.P("Tiles").Value(),((long)src.Width*src.Height).ToString(),"NativeReadback");
            }
            if(name=="map_atlas" && page==1 && body.Contains("**Coverage**")){
                Report("Known",src.Known.ToString(),Match(body,@"Explored `(\d+)/"));
                Report("Visible",src.Visible.ToString(),Match(body,@"Live Visible `(\d+)`"));
                Report("Unknown",((long)src.Width*src.Height-src.Known).ToString(),Match(body,@"Unexplored Cloud `(\d+)`"));
                Report("Fogged",(src.Known-src.Visible).ToString(),Match(body,@"Grey Fog `(\d+)`"));
            }
        }
        if(name=="map_atlas")return;
        var cells=src?.Cells.ToLookup(h=>(h.X,h.Y));
        int width=src?.Width??0;
        if(width<=0)return;
        var rawTiles=seat.List("Terrain").Where(x=>x.ValueKind==JsonValueKind.Array && x.GetArrayLength()==4)
            .ToLookup(x=>x[0].GetInt32());
        var visible=gameFrame?Convert.FromBase64String(seat.S("VisibleMask")):[];
        var explored=gameFrame?Convert.FromBase64String(seat.S("ExploredMask")):[];
        var ids=new HashSet<int>();
        foreach(var line in body.Split('\n').Where(l=>l.Contains("- **(",StringComparison.Ordinal))){
            var h=Regex.Match(line,@"^- \*\*\(([0-9]{1,7}),([0-9]{1,7})\)\*\*",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
            if(!h.Success || name=="map_hex" && !CanonicalHexFields(line)){
                Report("RowSyntax","1","0");continue;
            }
            int x=int.Parse(h.Groups[1].Value),y=int.Parse(h.Groups[2].Value);
            if(x>=width || y>=src!.Height || (long)y*width+x>int.MaxValue){Report("RowBounds","1","0");continue;}
            int index=y*width+x;
            string at=index.ToString()+".";
            var matches=cells?[(x,y)].ToArray()??[];
            if(src==null)continue;
            if(!ids.Add(index) && name=="map_hex")Report(at+"Duplicate","0","1");
            Report(at+"ExploredOnce","1",matches.Length.ToString());
            if(matches.Length!=1)continue;
            var cell=matches[0];
            if(cell.Sight is not ("LiveVisible" or "ExploredFogged" or "Detected")){
                Report(at+"SightMode","valid","invalid");continue;
            }
            string sight=cell.Sight=="LiveVisible"?"LiveVisible":"ExploredFogged";
            Report(at+"Index",index.ToString(),cell.Index.ToString());
            string terr=Match(line,@"\bTerr#(-?[0-9]+)");
            if(terr!="" || name=="map_hex")Report(at+"Territory",cell.Region.ToString(),terr);
            if(name=="map_hex"){
                Report(at+"Sight",sight,Match(line,@"`(LiveVisible|ExploredFogged)`, Move="));
                string terrain=cell.Terrain.StartsWith("TerrainType_",StringComparison.Ordinal)?cell.Terrain[12..]:cell.Terrain;
                Report(at+"Terrain",terrain,Match(line,@"\] \[([^,\]\r\n]+),Elev="));
                Report(at+"Height",cell.Height.ToString(),Match(line,@"\bElev=(-?\d+)"));
                if(cell.Biome.Length>0 && line.Contains("Biome:"))
                    Report(at+"Biome",cell.Biome,Match(line,@"Biome:[^`\n]*`([^`]+)`"));
            }
            if(!gameFrame)continue;
            bool Test(byte[] mask)=>index>=0 && index<raw.I("Tiles") && mask.Length>index/8 && (mask[index/8]&(1<<(index%8)))!=0;
            if(name=="map_hex")CheckSiteReading(tool,line,t,e,r,frame,index,seat,Test(explored),timing);
            Report(at+"Exploration",Test(explored)?"1":"0","1","NativeReadback");
            Report(at+"Sight",Test(visible)?"LiveVisible":"ExploredFogged",sight,"NativeReadback");
            var terrainRows=rawTiles[index].ToArray();
            Report(at+"NativeRow","1",terrainRows.Length.ToString(),"NativeReadback");
            if(terrainRows.Length==1){
                var sample=terrainRows[0];
                Report(at+"Region",sample[1].Value(),cell.Region.ToString(),"NativeReadback");
                Report(at+"Height",sample[2].Value(),cell.Height.ToString(),"NativeReadback");
                Report(at+"Terrain",sample[3].Value(),cell.Terrain,"NativeReadback");
            }
        }
        if(tool.At("Delivery.MapPage").Known())Report("UniqueCells",ids.Count.ToString(),tool.At("Delivery.MapPage.Requested").Value());
    }
}
