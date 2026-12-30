using System.Text.Json;
using System.Globalization;

public static partial class FiveColumnEvidenceExporter
{
    private sealed partial class OpeningEvidence
    {
        // Validate the observation independently of the client. A read never proves a change of control.
        private static IEnumerable<Cue> Centers(JsonElement v,JsonElement meta,JsonElement map,int turn,int seat,int frame)
        {
            if(ReadOptInt(meta,"WorldWidth") is not int w || w<=0 || ReadOptInt(meta,"WorldHeight") is not int h || h<=0 ||
                ReadOptInt(meta,"NumberOfMajorEmpires") is not int seats || seats<=seat ||
                !v.TryGetProperty("Economy",out var eco) || eco.ValueKind!=JsonValueKind.Object ||
                !eco.TryGetProperty("CityCounts",out var counts) || counts.ValueKind!=JsonValueKind.Object ||
                ReadOptInt(counts,"ViewerEmpireIndex")!=seat || ReadOptInt(counts,"Turn")!=turn ||
                ReadOptInt(counts,"SandboxFrame")!=frame || ReadOptInt(counts,"ArmyCount")<0 ||
                ReadOptInt(counts,"OccupiedCityCount") is not int total || total<=0 ||
                !v.TryGetProperty("Settlements",out var cities) || cities.ValueKind!=JsonValueKind.Array ||
                cities.EnumerateArray().Any(x=>x.ValueKind!=JsonValueKind.Object) ||
                !map.TryGetProperty("VisibleOccupiedCities",out var rows) || rows.ValueKind!=JsonValueKind.Array ||
                rows.GetArrayLength()>total)return [];
            var distinct=new HashSet<string>();
            var tiles=new HashSet<int>();
            var output=new List<Cue>();
            foreach(var row in rows.EnumerateArray())
            {
                if(row.ValueKind!=JsonValueKind.Object)return [];
                string id=Id(row,"SettlementGuid");
                if(id.Length==0 || !distinct.Add(id) ||
                    ReadOptBool(row,"IsCaptured")!=true || ReadOptInt(row,"OriginalEmpireIndex")!=seat ||
                    ReadOptInt(row,"ControllerEmpireIndex") is not int other || other==seat || other<0 || other>=seats ||
                    !Rows(meta,"KnownFameStandings").Any(r=>ReadOptInt(r,"EmpireIndex")==other) ||
                    ReadOptInt(row,"CenterTileIndex") is not int tile || tile<0 || tile>=(long)w*h || !tiles.Add(tile) ||
                    ReadOptInt(row,"TerritoryIndex") is not int region || region<0 ||
                    cities.EnumerateArray().Any(x=>Id(x,"SettlementGuid")==id || ReadOptInt(x,"TileIndex")==tile) ||
                    Rows(map,"ExploredHexTiles").Where(x=>ReadOptInt(x,"TileIndex")==tile).Take(2).ToArray() is not [var cell] ||
                    ReadOptString(cell,"VisibilityState")!="LiveVisible" || ReadOptInt(cell,"TerritoryIndex")!=region ||
                    ReadOptInt(cell,"Column")!=tile%w || ReadOptInt(cell,"Row")!=tile/w ||
                    Rows(map,"ExploredTerritories").Where(x=>ReadOptInt(x,"TerritoryIndex")==region).Take(2).ToArray() is not [var area] ||
                    ReadOptBool(area,"Claimed")!=true || ReadOptBool(area,"IsOwnedByCity")!=true ||
                    ReadOptString(area,"SettlementStatus")!="City" || Id(area,"SettlementGuid")!=id ||
                    ReadOptInt(area,"OwnerEmpireIndex")!=other || ReadOptInt(area,"SettlementCenterTileIndex")!=tile)return [];
                output.Add(new("OccupiedCityObservationDto","IsCaptured",$"Your city at tile {tile} is occupied.",
                    "map_hex",id,false,tile,tile%w,tile/w));
            }
            return output;
        }

        public static void CheckCenterReads()
        {
            var snapshot=JsonSerializer.SerializeToElement(new{
                Meta=new{WorldWidth=10,WorldHeight=10,NumberOfMajorEmpires=4,KnownFameStandings=new[]{new{EmpireIndex=3}}},
                Economy=new{CityCounts=new{ViewerEmpireIndex=1,Turn=9,SandboxFrame=101,OccupiedCityCount=1}},
                Settlements=Array.Empty<object>(),
                Map=new{
                    VisibleOccupiedCities=new[]{new{OriginalEmpireIndex=1,ControllerEmpireIndex=3,IsCaptured=true,
                        CenterTileIndex=25,SettlementGuid=819,TerritoryIndex=7}},
                    ExploredHexTiles=new[]{new{TileIndex=25,Column=5,Row=2,VisibilityState="LiveVisible",TerritoryIndex=7}},
                    ExploredTerritories=new[]{new{Claimed=true,IsOwnedByCity=true,SettlementStatus="City",SettlementGuid=819,
                        SettlementCenterTileIndex=25,OwnerEmpireIndex=3,TerritoryIndex=7}}}});
            const string body="[Map E1 T9 frame 103 page 1/1]\nYour city at tile 25 is occupied.\nVisible city center (5,2). Observation only.\nMap.";
            const string args="""{"x":5,"y":2,"radius":0}""";
            var cue=Centers(snapshot,snapshot.GetProperty("Meta"),snapshot.GetProperty("Map"),9,1,101).Single();
            var read=ParseCenter(body,9,1,"r","p")!;
            if(!ReadMatches(cue,read,101,args) || ReadMatches(cue,read,104,args) ||
                ReadMatches(cue,read with{First="pass"},101,args) || ReadMatches(cue,read with{Second="incorrect"},101,args) ||
                ParseCenter(body,9,0,"r","p")!=null || ParseCenter(body,8,1,"r","p")!=null ||
                ParseCenter(body.Replace("1/1","2/2"),9,1,"r","p")!=null ||
                ParseCenter(body.Replace("1/1","1/2 | next page=2"),9,1,"r","p")==null ||
                ReadMatches(cue,read,101,args.Replace(":5",":6")) || ReadMatches(cue,read,101,args.Replace(":0",":1")) ||
                ReadMatches(cue,read,101,"""{"x":5,"y":2,"page":2}""") ||
                ReadMatches(cue,read,101,"""{"x":5,"x":5,"y":2}"""))
                throw new InvalidDataException("Map delivery scope drift");
            foreach(var change in new[]{("LiveVisible","Explored"),("IsCaptured\":true","IsCaptured\":false"),
                ("OwnerEmpireIndex\":3","OwnerEmpireIndex\":2"),("SandboxFrame\":101","SandboxFrame\":100"),
                ("SettlementCenterTileIndex\":25","SettlementCenterTileIndex\":4"),("ViewerEmpireIndex\":1","ViewerEmpireIndex\":2")})
            {
                using var altered=JsonDocument.Parse(snapshot.GetRawText().Replace(change.Item1,change.Item2));
                var x=altered.RootElement;
                if(Centers(x,x.GetProperty("Meta"),x.GetProperty("Map"),9,1,101).Any())
                    throw new InvalidDataException("Unverified city center");
            }
            foreach(string variant in new[]{"matched","arguments","no-return","pending","order","late","wrong-id","repeat-history"})
            {
                var evidence=new OpeningEvidence();
                var field=new FieldAccumulator("City",cue.Model,cue.Field,"");
                var fields=new Dictionary<(string,string),FieldAccumulator>{[(cue.Model,cue.Field)]=field};
                var index=new Dictionary<(int,int,string,string),ToolCallIndexEntry>();
                var tool=JsonSerializer.SerializeToElement(new{ArgumentsJson=args,Round=1,PendingVerification=variant=="pending",VerifiedActions=0});
                index[(9,1,"id","")]=evidence.Tool(tool,"map_hex",variant=="order"?1:0,true,7,"id");
                var digest=ToolDigest("id","map_hex",variant=="arguments"?"{}":args);
                evidence.wire[(9,1,7)]=(new(7,1,1,"Interactive","m",new(){digest}),new(){"map_hex"});
                evidence.openings[(9,1)]=(101,new(){cue});
                evidence.selectable[(9,1,7)]=new(){cue};
                foreach(int seq in variant=="repeat-history"?new[]{8,9}:new[]{8})
                {
                    evidence.wire[(9,1,seq)]=(new(seq,2,variant=="late"?2:1,"Interactive","m",new()),new());
                    var k=(9,1,(long)seq,variant=="wrong-id"?"other":"id");
                    evidence.deliveries.Add(k);
                    if(variant!="no-return")evidence.mapReplies[k]=read;
                }
                evidence.CountDeliveries(index,new(),new(),fields);
                if(field.ReceiptHits!=0 || field.ReadSources.Count!=(variant is "matched" or "repeat-history"?1:0))
                    throw new InvalidDataException("Read-only delivery miscount: "+variant);
            }
            Console.WriteLine("Occupied center read-only controls OK. No map order credit.");
        }
        // Keep only the verified header and two short observation lines, never map bodies or private text.
        private sealed record CenterRead(int Frame,string First,string Second,string Run,string Path);
        private readonly Dictionary<(int,int,long,string),CenterRead?> mapReplies=new();
        private static CenterRead? ParseCenter(string body,int turn,int seat,string run,string path)
        {
            if(!body.StartsWith("[Map E",StringComparison.Ordinal))return null;
            var lines=body[..Math.Min(320,body.Length)].Replace("\r\n","\n").Split('\n',4);
            if(lines.Length<4 || !lines[1].StartsWith("Your city at tile ",StringComparison.Ordinal))return null;
            var hdr=lines[0].Split(' ');
            if(hdr.Length<7 || !int.TryParse(hdr[4],NumberStyles.None,CultureInfo.InvariantCulture,out int frame) ||
                !hdr[6].StartsWith("1/",StringComparison.Ordinal) ||
                !int.TryParse(hdr[6].AsSpan(2).TrimEnd(']'),NumberStyles.None,CultureInfo.InvariantCulture,out int pages) || pages<1 ||
                lines[0]!=$"[Map E{seat} T{turn} frame {frame} page 1/{pages}{(pages>1?" | next page=2":"")}]") return null;
            return new(frame,lines[1],lines[2],run,path);
        }
        private static bool ReadMatches(Cue cue,CenterRead read,int openingFrame,string raw)
        {
            if(read.Frame<openingFrame || cue.X==null || cue.Y==null || read.First!=cue.Text ||
               read.Second!=$"Visible city center ({cue.X},{cue.Y}). Observation only.")return false;
            try
            {
                using var args=JsonDocument.Parse(raw);
                var a=args.RootElement;
                return a.ValueKind==JsonValueKind.Object && OneKeyEach(a) &&
                    a.EnumerateObject().All(p=>p.Name is "x" or "y" or "radius" or "page") &&
                    ReadOptInt(a,"x")==cue.X && ReadOptInt(a,"y")==cue.Y &&
                    (!a.TryGetProperty("radius",out _) || ReadOptInt(a,"radius")==0) &&
                    (!a.TryGetProperty("page",out _) || ReadOptInt(a,"page")==1);
            }
            catch(JsonException){return false;}
        }
        private void ReadOnlyResult(int turn,int seat,long seq,ToolCallIndexEntry tool,
            Dictionary<(string Model,string Field),FieldAccumulator> fields)
        {
            if(tool.ToolName!="map_hex" || !tool.CleanRead || tool.ProviderSequence is not long source ||
                !mapReplies.TryGetValue((turn,seat,seq,tool.Id),out var read) || read==null ||
                !openings.TryGetValue((turn,seat),out var opening) ||
                !selectable.TryGetValue((turn,seat,source),out var cues))return;
            foreach(var cue in cues)
            {
                if(cue.Tool!="map_hex" || !ReadMatches(cue,read,opening.Frame,tool.Args) ||
                    !fields.TryGetValue((cue.Model,cue.Field),out var field))continue;
                if(field.ReadSources.Add((read.Run,source,tool.Id)))
                    field.FirstReadWitness??=new(read.Run,turn,seat,read.Frame,seq,read.Path);
            }
        }
    }
}
