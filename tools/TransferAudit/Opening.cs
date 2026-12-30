using J=System.Text.Json.JsonElement;
using System.Text.RegularExpressions;
using System.Globalization;
using static Source;

internal sealed partial class Trial
{
    const string OpeningBarTitle="## [L2.3] Empire Top-Bar: Fame, Era Stars, Active Traits & Macro Economy";

    // A player may quote old readings, including complete headings, in their notebook.
    static string[] OpeningBar(string[] lines)
    {
        int start=-1,end=lines.Length;
        for(int i=0;i<lines.Length;i++){
            string line=lines[i];
            if(line.StartsWith("## [L4]",StringComparison.Ordinal) ||
               line.StartsWith("## [L3",StringComparison.Ordinal) ||
               line.StartsWith("# [L3",StringComparison.Ordinal)){
                end=Math.Min(end,i);
                break;
            }
            if(line.StartsWith("## [L2.3]",StringComparison.Ordinal)){
                if(start>=0 || line!=OpeningBarTitle)return [];
                start=i+1;
            }else if(start>=0 && (line.StartsWith("## [L",StringComparison.Ordinal) ||
                                   line.StartsWith("# [L",StringComparison.Ordinal)))
                end=Math.Min(end,i);
        }
        return start<0 || end<=start ? [] : lines[start..end];
    }

    static string UniqueOpeningLine(string[] block,string prefix) =>
        block.Where(s=>s.StartsWith(prefix,StringComparison.Ordinal)).Take(2).ToArray() is [var only]?only:"";

    // The current index can be clipped by the military budget. A player can
    // paste an old index (even its headings) into mail or the notebook.
    static string OpeningMapLine(string[] lines)
    {
        const string title="## [L2.9] Spatial Orientation, Full Military Rosters & Comprehensive Diplomacy";
        const string prefix="### Spatial Orientation Index";
        bool hud=false,military=false;
        string row="";
        foreach(string line in lines){
            bool Starts(string key)=>line.StartsWith(key,StringComparison.Ordinal);
            if(Starts("<!-- LAYER 3:") || Starts("<!-- LAYER 4:") ||
               Starts("# [L3") || Starts("## [L3") || Starts("### [L3") ||
               Starts("# [L4") || Starts("## [L4") || Starts("### [L4"))break;
            if(Starts("# [L2] Turn ")){
                if(hud)return "";
                hud=true;
                continue;
            }
            if(!hud)continue;
            if(line=="---")break;
            if(Starts("## [L2.9]")){
                if(military || line!=title)return "";
                military=true;
                continue;
            }
            if(!military)continue;
            if(Starts("# [L") || Starts("## [L") || Starts("### Diplomacy, Trade,"))break;
            if(!Starts(prefix))continue;
            if(row.Length!=0 || !Starts(prefix+" (Map `"))return "";
            row=line;
        }
        return row;
    }

    // Parse the published counters, never fill a missing number from the player DTO.
    // Reaching a custom last era does not by itself prove a zero requirement.
    static (string Earned,string Required) OpeningStarValues(string[] lines)
    {
        const string title="- **Culture & Era Status**: ";
        const string key="EraStars=";
        const string limit="EraStarsRequired=";
        var rows=lines.Where(s=>s.StartsWith(title,StringComparison.Ordinal)).Take(2).ToArray();
        if(rows is not [var row] || row.IndexOf(key,StringComparison.Ordinal)<0 ||
           row.IndexOf(key,StringComparison.Ordinal)!=row.LastIndexOf(key,StringComparison.Ordinal) ||
           row.IndexOf(limit,StringComparison.Ordinal)!=row.LastIndexOf(limit,StringComparison.Ordinal))
            return ("","");
        const string count=@"(0|[1-9][0-9]{0,9})";
        const string final=@" earned \(final era — no further era evolution\)";
        const string unlisted=@" earned \(no threshold listed\)";
        const string boundary=@"(?= |$)";
        const string start=@"(?:^|[ |])EraStars=`";
        static string Canonical(string n)=>int.TryParse(n,NumberStyles.None,CultureInfo.InvariantCulture,out _)?n:"";
        if(!row.Contains(limit,StringComparison.Ordinal)){
            const string ratio=start+count+@"/([1-9][0-9]{0,9})`"+boundary;
            string numerator=Match(row,ratio);
            if(numerator!="")return (Canonical(numerator),Canonical(Match(row,ratio,2)));
            string only=Match(row,start+count+"(?:"+final+"|"+unlisted+")`"+boundary);
            return (Canonical(only),"");
        }
        const string exact=start+count+final+@"` \| EraStarsRequired=`"+count+"`"+boundary;
        return (Canonical(Match(row,exact)),Canonical(Match(row,exact,2)));
    }

    static readonly (string,string)[] SummaryFields=[
        ("IsAlive","Meta.IsAlive"),("IsReady","Meta.IsReady"),("EraIndex","EraAndCulture.CurrentEraIndex"),
        ("CurrentFactionName","EraAndCulture.CurrentFactionName"),("AffinityOrientation","EraAndCulture.AffinityOrientation"),
        ("FameExact","Meta.OwnFameExact"),("FameRank","Meta.OwnFameRank"),("EraStarsCount","EraAndCulture.EraStarsEarned"),
        ("EraStarsRequired","EraAndCulture.EraStarsRequired"),("CityCount","Economy.CityCounts.CityCount"),
        ("CityCap","Economy.CityCap"),("ArmyCount","Economy.CityCounts.ArmyCount"),("CombatStrength","Military.TotalCombatStrength"),
        ("MoneyStockExact","Economy.MoneyStockExact"),("MoneyNetExact","Economy.MoneyNetExact"),
        ("InfluenceStockExact","Economy.InfluenceStockExact"),("InfluenceNetExact","Economy.InfluenceNetExact"),
        ("ResearchNetExact","Economy.ResearchNetExact"),("Stability","Economy.Stability"),
        ("ExploredTileCount","Map.ExploredTileCount"),("VisibleTileCount","Map.VisibleTileCount")];

    void CompareOverview(J overview,J view,int turn,int seat,int frame)
    {
        var owners=overview.List("Empires").Where(x=>x.I("EmpireIndex")==seat).ToArray();
        Require(owners.Length==1 && seat>=0,"Missing or duplicate player in engine overview");
        var native=owners[0];
        var comparable=overview.I("Turn")==turn && overview.I("Frame")==frame;
        foreach(var (left,right) in SummaryFields)
            CheckValue("OverviewToSeat",turn,seat,1,frame,left,native.At(left).Value(),left=="CityCount"?CityRoster(view):view.At(right).Value(),comparable?null:"FrameDrift");
    }
    void CompareOpening()
    {
        if(!Directory.Exists(Child("operator_control")))return;
        foreach(var p in Directory.GetFiles(Child("operator_control"),"turn_*.json").Order())
        {
            var root=Parse(ReadPublishedBytes(Child("operator_control/"+Path.GetFileName(p))));
            int turn=root.I("Turn"),frame=root.I("SandboxFrame");
            var overview=root.P("MetricOpening");
            Require(root.S("GameId")==game && root.S("LoadId")==load && root.S("RunId")==id &&
                turn>=1 && frame>=0 && root.B("BarrierEnabled") && UniqueKeys(root),"Invalid opening");
            var rows=root.List("ArchiveSeatSha256").ToArray();
            RegisterControllers(root,rows,turn,frame);
            Require(rows.Length>0 && rows.Select(x=>x.I("Seat")).Distinct().Count()==rows.Length,"Invalid seat proof");
            foreach(var row in rows)
            {
                int seat=row.I("Seat");
                var file=$"turns/turn_{turn:D4}/empire_{seat}/human_view.json.gz";
                if(live && !File.Exists(Child(file)))continue;
                var view=ReadView(file,turn,seat,frame,row.S("Sha256"),true);
                openings.Add((turn,seat),frame);
                signOpeningHashes.Add((turn,seat),row.S("Sha256"));
                RememberReleaseOpening(view,turn,seat,frame,row.S("Sha256"));
                NoteArmyOpening(view,turn,seat,frame,row.S("Sha256"));
                NoteOutpostStart(view,turn,seat,frame,row.S("Sha256"));
                if(ObservedResearch(view) is {} research)firstResearch.Add((turn,seat),research);
                archivedMaps[(turn,seat,frame)]=ReadMap(view);
                CompareOverview(overview,view,turn,seat,frame);
                CompareCityScope(overview,view,turn,seat,frame);
                CompareWire(view,turn,seat,frame,row.S("Sha256"));
            }
        }
    }
    static decimal? DecimalOf(string s)=>decimal.TryParse(s,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,out var d)?d:null;
    static string FirstLine(string[] lines,string key)=>lines.FirstOrDefault(l=>l.StartsWith(key,StringComparison.Ordinal))??"";
    void CompareWire(J v,int turn,int seat,int frame,string viewDigest)
    {
        var entries=calls.Where(c=>c.I("Turn")==turn && c.I("EmpireIndex")==seat && c.I("Round")==1 &&
            c.I("SubPhaseIndex")==1 && c.S("PhaseKind")=="Interactive").ToArray();
        if(entries.Length!=1 || !Valid(entries[0])){
            CheckValue("OpeningDelivery",turn,seat,1,frame,"opening","1","",entries.Length==0&&live?"Pending":"Unverified");
            return;
        }
        var doc=Request(entries[0]);
        string user=doc.List("messages").FirstOrDefault(x=>x.S("role")=="user").S("content");
        var lines=user.Split('\n').Select(s=>s.TrimEnd('\r')).ToArray();
        CityDisplay(v,lines,turn,seat,frame);
        if(ContinuationDisplay(v,doc,lines,turn,seat,frame) is {} flags)
            CheckValue("MilitaryRouteFlags",turn,seat,1,frame,"CurrentGroup","Match",flags,
                flags is "Match" or "Mismatch" ? null : flags);
        NoteOutpostStart(v,turn,seat,frame,viewDigest,entries[0],lines);
        ComparePromptQueues(v,lines,turn,seat,frame);
        DepositOpening(v,lines,doc,turn,seat,frame,entries[0],viewDigest);
        CompareProjectOpening(lines,turn,seat,frame,viewDigest,entries[0],v);
        CheckArmyReadings(ProjectForces(v),lines.TakeWhile(x=>!x.StartsWith("## [L4]")).ToArray(),turn,seat,1,frame,"MilitaryToPrompt");
        string header=FirstLine(lines,"# [L2] Turn ");
        var bar=OpeningBar(lines);
        var stars=OpeningStarValues(bar);
        string fame=UniqueOpeningLine(bar,"- **Fame & Standings**: ");
        string money=UniqueOpeningLine(bar,"- **Macro Yields & Stocks**: ");
        string map=OpeningMapLine(lines);
        const string num=@"([+-]?[0-9]+(?:\.[0-9]+)?)";
        void Fact(string key,string expected,string actual)=>CheckValue("SeatToPrompt",turn,seat,1,frame,key,expected,actual);
        void Quantity(string key,decimal? value,string text,string re,int n=1){
            var observed=DecimalOf(Match(text,re,n));
            Fact(key,value.HasValue?Number(value.Value):"",observed.HasValue?Number(observed.Value):"");
        }
        Quantity("Turn",turn,header,@"Turn (\d+)");
        Quantity("Seat",seat,header,@"Empire #(\d+)");
        Quantity("Era",v.At("EraAndCulture.CurrentEraIndex").D(),header,@"Era (\d+)");
        Fact("Faction",v.At("EraAndCulture.CurrentFactionName").Value(),Match(header,@"`(Civilization_[A-Za-z0-9_]+)`"));
        Quantity("Fame",v.At("Meta.OwnFameExact").D(),fame,"OwnFame=`"+num);
        Fact("Stars",v.At("EraAndCulture.EraStarsEarned").D() is {} earned?Number(earned):"",stars.Earned);
        Fact("StarsRequired",v.At("EraAndCulture.EraStarsRequired").D() is {} required?Number(required):"",stars.Required);
        var eco=v.P("Economy");
        foreach(string k in new[]{"Money","Influence"}){
            Quantity(k+"StockExact",eco.P(k+"StockExact").D(),money,k+"=`"+num);
            Quantity(k+"NetExact",eco.P(k+"NetExact").D(),money,k+@"=`[^|]+?\(`"+num+"/t");
        }
        Quantity("Stability",eco.P("Stability").D(),money,"EmpireStability=`"+num+"%");
        Quantity("ResearchNetExact",eco.P("ResearchNetExact").D(),money,"Science=`"+num+"/t");
        Quantity("WorldWidth",v.At("Meta.WorldWidth").D(),map,@"Map `(\d+)x");
        Quantity("WorldHeight",v.At("Meta.WorldHeight").D(),map,@"Map `\d+x(\d+)");
        Quantity("Explored",v.At("Map.ExploredTileCount").D(),map,@"Explored `(\d+)/");
        Quantity("Visible",v.At("Map.VisibleTileCount").D(),map,@"LiveVisible `(\d+)");
        foreach(var a in v.P("Military").List("OwnArmies")){
            string id=a.P("ArmyGuid").Value();
            var line=FirstLine(lines,$"- **Own Army `armyId=\"{id}\"`**");
            if(line.Length==0)line=FirstLine(lines,$"- **Own Army `armyId={id}`**");
            Quantity("Army"+id+".X",a.P("Column").D(),line,@"\((\d+),");
            Quantity("Army"+id+".Y",a.P("Row").D(),line,@"\(\d+,(\d+)\)");
            Quantity("Army"+id+".Territory",a.P("TerritoryIndex").D(),line,@"Terr#(\d+)");
            Quantity("Army"+id+".Strength",a.P("CombatStrengthExact").D(),line,"Str=`"+num);
            if(a.B("IsNomadic")){
                Quantity("Army"+id+".Food",a.P("NomadicGrowthStock").D(),line,"TribeFood=`"+num);
                Quantity("Army"+id+".FoodLimit",a.P("NomadicGrowthLimit").D(),line,"TribeFood=`"+num+"/"+num,2);
            }
        }
    }
}
