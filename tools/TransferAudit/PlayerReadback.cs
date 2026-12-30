using System.Text.RegularExpressions;
using System.Globalization;
using static Source;
using J=System.Text.Json.JsonElement;

internal sealed partial class Trial
{
    // A tool's input frame is the player's snapshot. Some native previews have a
    // separate menu clock or no clock at all. Never label the path solver as sampled.
    void CompareDynamicInput(J tool,string body,string? delivery,WakeRouteSlot? wake=null)
    {
        if(referenceToken==null || !tool.B("Succeeded") || delivery!=null || body.Length==0)return;
        string name=tool.S("ToolName");
        if(name is not ("view_panel" or "map_route"))return;
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round"),frame=tool.At("Delivery.InputFrame").D() is decimal input?(int)input:-1;
        var args=Parse(tool.S("ArgumentsJson"));
        string tab=args.S("tab"),target=args.P("targetId").Value();
        bool route=name=="map_route";
        // rc221 FramePlayerPanel labels "research" (the catalog name) and these additional read-only tabs.
        bool panelClock=!route && tab is ("research" or "economy" or "territories" or "resources" or "treasury" or
            "diplomacy" or "religion" or "trade" or "civics" or "notifications" or "wonders");
        if(!route && !panelClock && tab is not ("empire" or "military" or "cities" or "technology" or "events" or "cultures"))return;
        string stage=route?"RouteInput":"PanelInput";
        string subject=route?name:tab;
        void Fact(string key,string actual,string seen,string? verdict=null)=>
            CheckValue(stage,t,e,r,frame,subject+"."+key,actual,seen,verdict);
        if(frame<0 || !ReferenceFor(t,e,frame,Stamp(tool.P("Delivery"),"InputCapturedAtUtc"),name,out var snapshot)){
            Fact("InputFrame","available","","NoNativeFrame");return;
        }
        string signed=body;
        if(route && tool.At("Delivery.RouteAlert").ValueKind!=System.Text.Json.JsonValueKind.Undefined){
            if(RouteReadCore(tool,body) is not string answer){Fact("AlertBoundary","valid","invalid");return;}
            body=answer;
        }
        if(panelClock){
            // Only the clock line. The queue, message, numerical facts and strategy are outside this check.
            var d=tool.P("Delivery");
            string expected=$"T{t} E{e} F{frame}";
            if(!UniqueKeys(args) || !UniqueKeys(d) || d.I("Schema")!=1 || t<1 || e<0 || r<1 ||
                d.I("InputFrame")!=frame || d.I("ReturnedFrame")!=frame || d.I("InputObservation")<1 ||
                d.I("InputObservation")!=d.I("ReturnedObservation") ||
                Stamp(d,"InputCapturedAtUtc") is not DateTimeOffset at || Stamp(d,"ReturnedCapturedAtUtc")!=at ||
                d.I("BodyChars")!=body.Length || !Digest(body).Same(d.S("BodySha256")) ||
                snapshot.I("Turn")!=t || snapshot.I("Frame")!=frame || snapshot.S("Game")!=game ||
                snapshot.S("Load")!=load || snapshot.List("Seats").Count(s=>s.I("Seat")==e)!=1){
                Fact("Frame",expected,"","Unbound");return;
            }
            int end=body.IndexOf('\n');
            if(end<=0 || end==body.Length-1 || end>64 || body.IndexOf("[Panel input T",1,StringComparison.Ordinal)>=0 ||
                body.Contains("[Player view T",StringComparison.Ordinal) || body.Contains("[Superseded T",StringComparison.Ordinal)){
                Fact("Frame",expected,"","Ambiguous");return;
            }
            var header=body[..end];
            if(tab=="research")ReadResearchPanel(tool,args,body,snapshot);
            Fact("Frame",expected,Match(header,@"\A\[Panel input (T[0-9]+ E[0-9]+ F[0-9]+)\]\r?\z"));
            return;
        }
        var player=snapshot.List("Seats").Single(v=>v.I("Seat")==e);
        var armies=player.List("OwnArmies").ToArray();
        int w=m.I("WorldWidth"),h=m.I("WorldHeight");
        Require(w>0 && h>0 && (long)w*h==snapshot.I("Tiles"),"Roster dimensions missing.");
        var sight=Convert.FromBase64String(player.S("VisibleMask"));
        Require(sight.Length==(snapshot.I("Tiles")+7)/8,"Roster visibility missing.");
        bool Visible(int x,int y)=>x>=0 && y>=0 && x<w && y<h &&
            (sight[(y*w+x)/8]&(1<<((y*w+x)%8)))!=0;
        void Number(string key,string expected,string literal){
            decimal? amount=DecimalOf(literal);
            Fact(key,expected,amount.HasValue?SourceNumber(amount.Value):"");
        }
        string SourceNumber(decimal x)=>x.ToString("G29",CultureInfo.InvariantCulture);
        static int Digit(string digits)=>int.TryParse(digits,NumberStyles.None,CultureInfo.InvariantCulture,out int n)?n:-1;
        string Locate(J a)=>a.Known()&&a.I("TileIndex")>=0?$"{a.I("TileIndex")%w},{a.I("TileIndex")/w}":"";
        J Army(string id){
            var matches=armies.Where(a=>a.P("Id").Value()==id).ToArray();
            return id!="" && id!="0" && matches.Length==1 ? matches[0]:default;
        }
        string[] lines=body.Split('\n').Select(s=>s.TrimEnd('\r')).ToArray();
        if(route){
            string army=args.P("armyId").Value();var actual=Army(army);
            string x=args.P("x").Value(),y=args.P("y").Value();
            string withheld=lines.FirstOrDefault(l=>l.StartsWith("Route withheld outside live sight.",StringComparison.Ordinal))??"";
            if(withheld.Length!=0){
                Fact("DisclosesSteps","0",lines.Count(l=>Regex.IsMatch(l,@"^- T\d+ \(|Steps \d+|Player path status |Travel time \d+")).ToString());
                if(withheld=="Route withheld outside live sight. No current step cost, position or blocker is available.")return;
                int cx=Digit(x),cy=Digit(y);
                int tile=cx>=0 && cx<w && cy>=0 && cy<h?cy*w+cx:-1;
                var known=Convert.FromBase64String(player.S("ExploredMask"));
                bool explored=tile>=0 && tile/8<known.Length && (known[tile/8]&(1<<(tile%8)))!=0;
                Fact("ExploredFog","1",explored && !Visible(cx,cy)?"1":"0");
                Fact("Army",actual.P("Id").Value(),Match(withheld,@" with armyId=(\d+),"));
                Fact("RequestedTarget",x+","+y,Match(withheld,@" at \((\d+,\d+)\)\."));
                var native=player.List("Terrain").Where(v=>v.ValueKind==System.Text.Json.JsonValueKind.Array &&
                    v.GetArrayLength()==4 && v[0].D()==tile).ToArray();
                Fact("TerrainBinding","1",native.Length.ToString());
                if(explored && native.Length==1){
                    string terrain=native[0][3].Value();
                    Fact("Terrain",terrain,Match(withheld,@"^Route withheld outside live sight\. Your explored map shows ([A-Za-z0-9_]+) at "));
                    string exact=$"Route withheld outside live sight. Your explored map shows {terrain} at ({x},{y}). "+
                        "Travel time, path, costs and blockers are unknown. "+
                        $"For the whole army use move_army with armyId={army}, x={x}, y={y} and an explicit maxTurns. "+
                        "The game must return a complete path to that cell. No order sent.";
                    string clarified=exact.Replace("For the whole army use move_army with ",
                        "Check an existing GoTo in view_panel(tab=\"military\"). For a new whole-army order use move_army with ",
                        StringComparison.Ordinal);
                    bool scoped=wake!=null && actual.I("TileIndex")>=0 && actual.I("TileIndex")<snapshot.I("Tiles") &&
                        actual.I("TileIndex")!=tile && !Visible(cx,cy) && snapshot.S("Game")==game && snapshot.S("Load")==load &&
                        snapshot.I("Frame")==frame && snapshot.I("Turn")==t && WakeTerrainText(wake,tool,signed,terrain);
                    Fact("TerrainOnly","1",withheld==exact || withheld==clarified || scoped?"1":"0");
                }
                return;
            }
            var header=lines.FirstOrDefault(x=>x.StartsWith("## Army ",StringComparison.Ordinal) ||
                x.StartsWith("Army ",StringComparison.Ordinal) || x.StartsWith("No confirmable ",StringComparison.Ordinal))??"";
            if(header==""){Fact("ObservedRoute","identified","","NoRouteHeading");return;}
            Fact("Army",army,Match(header,@"Army (\d+)"));
            Fact("Origin",Locate(actual),Match(header,@"\((\d+,\d+)\)"));
            var coordinates=Regex.Matches(header,@"\((\d+,\d+)\)").Select(m=>m.Groups[1].Value).ToArray();
            Fact("RequestedTarget",x+","+y,coordinates.LastOrDefault()??"");
            if(header.Contains("already at",StringComparison.Ordinal)){
                Fact("Stationary",Locate(actual),x+","+y);return;
            }
            if(!body.Contains("Player path status Success.",StringComparison.Ordinal)){
                Fact("DisclosesSteps","0",lines.Count(l=>Regex.IsMatch(l,@"^- T\d+ \(")).ToString());
                return;
            }
            if(args.P("maxTurns").Known())
                Fact("Horizon",args.P("maxTurns").Value(),Match(body,@"Search horizon (\d+) turn"));
            var steps=lines.Select(l=>Regex.Match(l,@"^- T(\d+) \((\d+),(\d+)\)")).Where(m=>m.Success).ToArray();
            Number("StepCount",steps.Length.ToString(),Match(body,@"Steps (\d+)"));
            bool liveCells=true,ordered=true;int prior=-1;
            for(int i=0;i<steps.Length;i++){
                var s=steps[i];int turn=Digit(s.Groups[1].Value);
                if(turn<0||turn<prior)ordered=false;prior=turn;
                if(!Visible(Digit(s.Groups[2].Value),Digit(s.Groups[3].Value)))liveCells=false;
            }
            Fact("VisiblePath","1",liveCells?"1":"0");
            Fact("StepOrder","1",ordered?"1":"0");
            string endpoint=steps.Length>0?steps[^1].Groups[2].Value+","+steps[^1].Groups[3].Value:"";
            Fact("PathEnd",x+","+y,endpoint);
            return;
        }
        // Bind only our generated prefix at a line boundary. A later order title,
        // quoted notification or name cannot manufacture matching timestamps.
        var headerLine=lines.FirstOrDefault(l=>l.StartsWith("[Panel input T",StringComparison.Ordinal)||
            l.StartsWith("[Player view T",StringComparison.Ordinal))??"";
        Fact("Frame",$"T{t} E{e} F{frame}",Match(headerLine,@"^\[(?:Panel input|Player view) (T\d+ E\d+ F\d+)\]$"));
        if(tab=="empire"){
            var line=FirstLine(lines,"- ControlledSettlements=");
            if(line!=""){
                Fact("OwnArmies",armies.Length.ToString(),Match(line,@"OwnArmies=(\d+)"));
                Fact("Settlements",player.List("OwnSites").Count().ToString(),Match(line,@"ControlledSettlements=(\d+)"));
            }
        }
        if(tab!="military")return;
        foreach(var line in lines.Where(x=>x.StartsWith("- **Own Army ",StringComparison.Ordinal) ||
            x.StartsWith("## Own armyId=",StringComparison.Ordinal) || x.StartsWith("## Visible movement range",StringComparison.Ordinal)))
        {
            string army=Match(line,"armyId=\"?([0-9]+)");
            var a=Army(army);
            if(!a.Known()){Fact("KnownActor","own","unbound");continue;}
            Fact("Army"+army+".Origin",Locate(a),Match(line,@"\((\d+,\d+)\)"));
            string territory=Match(line,@"Terr#(\d+)");
            if(territory!="")Fact("Army"+army+".Territory",a.P("TerritoryIndex").Value(),territory);
            if(line.StartsWith("## Visible movement range",StringComparison.Ordinal)){
                string[] key=target.Split(':');
                if(key.Length>=3){
                    Fact("RangeArmy",key[1],army);
                    Fact("RangeTurns",key[2],Match(line,@"range · (\d+) turn"));
                }
            }
            if(line.StartsWith("## Own armyId=",StringComparison.Ordinal) && target.StartsWith("unit:",StringComparison.Ordinal)){
                string unit=Match(line,@"unitId=(\d+)");
                Fact("Unit",target.Split(':')[1],unit);
                var roster=a.List("Members").Where(u=>u.P("Id").Value()==unit).ToArray();
                Fact("Owner","1",roster.Length.ToString());
                if(roster.Length!=1)continue;
                string summary=FirstLine(lines,"- Unit type=");
                Fact("Definition",roster[0].S("Name"),Match(summary,@"type=([A-Za-z0-9_]+)"));
            }
        }
        if(target.StartsWith("range:",StringComparison.Ordinal)){
            var cells=lines.Where(l=>l.StartsWith("- y=",StringComparison.Ordinal)).SelectMany(l=>
                Regex.Matches(l,@"\((\d+),(\d+)\)").Select(m=>(Digit(m.Groups[1].Value),Digit(m.Groups[2].Value)))).ToArray();
            Fact("RangeVisible","1",cells.All(p=>Visible(p.Item1,p.Item2))?"1":"0");
            Fact("RangeDuplicate","0",(cells.Length-cells.Distinct().Count()).ToString());
            if(body.Contains("[Panel page 1/1]",StringComparison.Ordinal))
                Fact("RangeCount",cells.Length.ToString(),Match(body,@"Listed candidates (\d+)\."));
        }
        if(target.StartsWith("actions:army:",StringComparison.Ordinal)){
            string line=lines.FirstOrDefault(l=>l.StartsWith("## E",StringComparison.Ordinal) && l.Contains("Player action menu"))??"";
            if(line.Length>0){
                string army=target.Split(':')[2];
                Fact("MenuAgent",army,Match(line,@"Own army (\d+)"));
                Fact("MenuInput",frame.ToString(),Match(line,@"ViewFrame=F(\d+)"));
                int current=Digit(Match(line,@"MenuFrame=F(\d+)"));
                Fact("MenuChronology","current",current>=frame?"current":"stale");
                var site=FirstLine(lines,"Current site only");
                if(site!="")Fact("Site",Locate(Army(army)),Match(site,@"\((\d+,\d+)\)"));
            }
        }
    }
}
