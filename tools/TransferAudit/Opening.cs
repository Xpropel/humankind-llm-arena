using J=System.Text.Json.JsonElement;
using System.Text.RegularExpressions;
using System.Globalization;
using static Source;

internal sealed partial class Trial
{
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
        string stars=FirstLine(lines,"- **Culture & Era Status**");
        string fame=FirstLine(lines,"- **Fame & Standings**");
        string money=FirstLine(lines,"- **Macro Yields & Stocks**");
        string map=FirstLine(lines,"### Spatial Orientation Index");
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
        Quantity("Stars",v.At("EraAndCulture.EraStarsEarned").D(),stars,@"EraStars=`(\d+)/");
        Quantity("StarsRequired",v.At("EraAndCulture.EraStarsRequired").D(),stars,@"EraStars=`\d+/(\d+)");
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
