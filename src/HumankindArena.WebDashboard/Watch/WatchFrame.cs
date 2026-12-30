using System.Text.Json;
using System.Text.RegularExpressions;

namespace HumankindArena.WebDashboard;

// The observer only receives this display projection. No raw archive, chat,
// model text, order arguments, seed, session id or definition endpoints.
internal sealed record WatchSeat(int Id,string Name,string Culture,string Color,int? Era,double? Fame,int? Rank,
    bool? Alive,bool? Ready,bool Participant,double? Money,double? Net,double? Influence,double? Science,
    int? Cities,int? Population,int? Armies,int? Air,int? Stars,int? Needed,string[] Blockers,
    string? NextCulture=null,bool? Confirmed=null,WatchControl? Control=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    WatchBadge[]? Reputation=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    WatchExchange[]? Exchanges=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    int? WarCounter=null);
internal sealed record WatchBadge(string Name,int Level,int? Remaining);
internal sealed record WatchControl(int Managed,int Captured,int Occupied);
// Original mirrors Settlement.OriginalEmpireIndex ONLY when CityFlags contains Captured (Occupied=true here:
// captor counts it in CapturedCityCount, former owner Original counts it in OccupiedCityCount). Null/-1 = un-captured
// (required by OrderLiberateSettlement). Note: "Rebels from" minor factions shown in watch.js are ordinary minor factions,
// not a partisan/rebel spawn system (native engine has zero partisan/rebel spawners; only ProposeEndRebellionTreaty = 13).
internal sealed record WatchCity(int Seat,int At,string Name,bool? Capital,double? People,bool? Occupied,bool? Besieged,
    int? Original=null,bool? Production=null);
internal sealed record WatchForce(int Seat,int At,string Kind,int? Count,double? Strength,string Operation,int? Turns);
internal sealed record WatchWar(int A,int B,int? Since,double? SupportA,double? SupportB,string Type,double? MaximumA,double? MaximumB,
    double? ScoreA,double? ScoreB,double? SupportChange);
internal sealed record WatchContact(int Seat,int At,string Unit,double? Health,bool SightOnly=false,string? Group=null);
internal sealed record WatchWall(int Seat,int At,double Health);
internal sealed record WatchBattle(int? At,int A,int B,int Playing,string State,int? Round,int? Maximum,
    bool Siege,bool Participant,WatchContact[] Units,WatchWall[] Walls,
    WatchStake[] Points,int[] Arena,WatchSide[] Sides)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? VisibleEndpoint {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? BattleArenaConfigKind {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? VisibleStealthUnitCount {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? MaximumRoundCount {get;init;}
}
internal sealed record WatchReceipt(int Cities,int Outposts,int Foreign,int Spy,int Leech,int? Licenses,int? Delivered,int? Shared);
internal sealed record WatchResource(int Seat,string Name,string Label,string Deposit,double Count,bool Strategic,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    WatchReceipt? Receipt=null);
internal sealed record WatchActivity(int Seat,int? Round,string Name,string Outcome,int? At);
internal sealed record WatchFrame(string Scope,int Turn,int Frame,int Width,int Height,bool Wrap,string Coverage,string Phase,string End,
    string[] Terrain,string[] Labels,int?[][] Tiles,List<WatchSeat> Seats,List<WatchCity> Cities,List<WatchForce> Forces,
    List<WatchWar> Wars,List<WatchBattle> Battles,List<WatchResource> Resources,List<WatchActivity> Activity,
    List<WatchPeople> Peoples,List<WatchRelation> Relations,List<WatchEconomy> Accounts,List<WatchWork> Projects)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WatchRuntime? Runtime {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? NativeTurnLimit {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WatchPodium? Podium {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WatchLateGame? LateGame {get;init;}
    // null also covers recordings made before the switch was observed. The
    // operator's overview does not supply a missing player permission.
    public bool? FameLeaderboardEnabled {get;init;}
}

internal static class WatchJson
{
    public static JsonElement Get(this JsonElement o,string k) =>
        o.ValueKind==JsonValueKind.Object && o.TryGetProperty(k,out var v)?v:default;
    public static IEnumerable<JsonElement> Rows(this JsonElement o,string k) =>
        o.Get(k).ValueKind==JsonValueKind.Array?o.Get(k).EnumerateArray():Enumerable.Empty<JsonElement>();
    public static string Text(this JsonElement o,string k) => o.Get(k).ValueKind==JsonValueKind.String?o.Get(k).GetString()??"":"";
    public static int? Int(this JsonElement o,string k) =>
        o.Get(k) is { ValueKind:JsonValueKind.Number } v && v.TryGetInt32(out int n)?n:null;
    public static ulong GuidOf(this JsonElement o,string k) =>
        o.Get(k) is { ValueKind:JsonValueKind.Number } v && v.TryGetUInt64(out ulong n)?n:0;
    public static bool? Flag(this JsonElement o,string k) => o.Get(k).ValueKind switch
    {
        JsonValueKind.True=>true, JsonValueKind.False=>false, _=>null
    };
    public static double? Value(this JsonElement o,string k) =>
        o.Get(k) is {ValueKind:JsonValueKind.Number} v && v.TryGetDouble(out var d) && double.IsFinite(d)?d:null;
    public static string Label(this JsonElement o,string k,int max=72) => Clean(o.Text(k),max);
    public static string Clean(string s,int max=72)
    {
        if(s.Length>max || s.Any(char.IsControl) || s.Contains("://") || s.Contains("sk-",StringComparison.OrdinalIgnoreCase))return "";
        return s.Trim();
    }
    public static int? Count(this JsonElement o,string k) => o.Get(k).ValueKind==JsonValueKind.Array?o.Get(k).GetArrayLength():null;
    public static int? NonNegative(int? n)=>n>=0?n:null;
}

internal sealed partial class WatchProjection
{
    private readonly Dictionary<int,JsonElement> views=new();
    private readonly Dictionary<int,JsonElement> territories=new();
    private readonly Dictionary<int,JsonElement> cells=new();
    private readonly HashSet<int> visible=new();
    private readonly HashSet<int> known=new();
    private readonly Dictionary<string,int> terrain=new(), labels=new(){{"",0}};
    private readonly List<WatchSeat> seats=new();
    private readonly List<WatchCity> cities=new();
    private readonly List<WatchForce> forces=new();
    private readonly List<WatchWar> wars=new();
    private readonly List<WatchBattle> battles=new();
    private readonly List<WatchResource> resources=new();
    private readonly List<WatchActivity> events=new();
    private readonly List<int?[]> tiles=new();
    private readonly JsonElement root,meta;
    private readonly int seat,width,height,count,turn,frame;
    private bool God=>seat<0;
    private bool composite;
    // Only the participant's own version can establish the meaning of a legacy sentinel.
    private bool NullableReadings(int i)=>Version.TryParse(views.GetValueOrDefault(i).Get("Meta").Text("BridgeVersion"),
        out var n) && n>=new Version(0,6,17);
    public string Game => meta.Text("GameId");
    public string Load => meta.Text("LoadId");
    public WatchProjection(JsonElement raw,int viewer)
    {
        root=raw;
        seat=viewer;
        meta=root.Get(God?"Overview":"Meta");
        if (meta.Int("NumberOfMajorEmpires") is not int parsedCount ||
            meta.Int("WorldWidth") is not int parsedWidth ||
            meta.Int("WorldHeight") is not int parsedHeight ||
            meta.Int("Turn") is not int parsedTurn ||
            meta.Int("SandboxFrame") is not int parsedFrame)
            throw new InvalidDataException("A complete, matching view is unavailable.");
        count = parsedCount;
        width = parsedWidth;
        height = parsedHeight;
        turn = parsedTurn;
        frame = parsedFrame;
        Check(seat>=-1 && count is >=1 and <=10 && seat<count && width>0 && height>0 &&
              (long)width*height<=250000 && turn>=0 && frame>=0 && Game!="");
    }
    private static void Check(bool ok)
    {
        if(!ok)throw new InvalidDataException("A complete, matching view is unavailable.");
    }
    private bool Valid(int cell)=>cell>=0 && cell<width*height;
    private int Index(JsonElement row)=>row.Int("TileIndex") is int idx ? idx : -1;
    private bool Here(JsonElement row,int tile)=>Valid(tile) && row.Int("Column")==tile%width && row.Int("Row")==tile/width;
    private bool Same(JsonElement m,int i)=>m.Int("EmpireIndex")==i && m.Int("Turn")==turn &&
        m.Int("WorldWidth")==width && m.Int("WorldHeight")==height && m.Int("NumberOfMajorEmpires")==count &&
        m.Text("GameId")==Game && m.Text("LoadId")==Load && m.Int("SandboxFrame")==frame;
    private static int Key(Dictionary<string,int> lookup,string name)
    {
        if (!lookup.TryGetValue(name,out int id)) lookup[name]=id=lookup.Count;
        return id;
    }
    private int Owner(int? index)=>index is int i && known.Contains(i)?i:-1;
    public WatchFrame Build()
    {
        if(God)
        {
            foreach(int i in Enumerable.Range(0,count))known.Add(i);
            Check(meta.Flag("IsInGame")==true);
            foreach(var v in root.Rows("MajorEmpireViews"))
            {
                var m=v.Get("Meta");
                if(m.Int("EmpireIndex") is not int i || !known.Contains(i) || !Same(m,i))continue;
                Check(views.TryAdd(i,v));
            }
            ReadPeople();
            if(root.Count("AllGodHexTiles")==0)
                ReadComposite();
            else
                ReadMap(root.Rows("AllGodHexTiles"),root.Rows("AllTerritories"));
            foreach(var e in meta.Rows("MajorEmpires"))
            {
                if(e.Int("EmpireIndex") is not int i) throw new InvalidDataException("Missing EmpireIndex.");
                Check(i>=0 && i<count && seats.All(s=>s.Id!=i));
                AddSeat(i,views.GetValueOrDefault(i),e);
            }
            Check(seats.Count==count);
        }
        else
        {
            // This path accepts precisely one human view. It does not receive,
            // parse or mask a spectator frame, even for a missing replay.
            Check(Same(meta,seat) && root.Get("Overview").ValueKind==JsonValueKind.Undefined &&
                root.Get("Map").Flag("HexTilesIncluded")==true && !root.Rows("UnavailableSections").Any());
            // Explicit redaction only. A missing field, bool, string or nonzero
            // seed is never a valid player file, even with an absent version.
            var version=meta.Text("BridgeVersion");
            bool knownVersion=Version.TryParse(version,out var n);
            Check(meta.Get("WorldSeed").ValueKind==JsonValueKind.Null ||
                meta.Int("WorldSeed")==0 && (meta.Get("BridgeVersion").ValueKind==JsonValueKind.Undefined ||
                    knownVersion && n<new Version(0,6,17)));
            if(knownVersion && n>=new Version(0,6,16))Check(Load!="");
            known.Add(seat);views.Add(seat,root);
            var knownPlayers=meta.Rows("KnownFameStandings").ToList();
            var unique = new HashSet<int>();
            bool scores = meta.Flag("FameLeaderboardEnabled")==true;
            foreach(var k in knownPlayers)
            {
                if(k.Int("EmpireIndex") is not int i) throw new InvalidDataException("Missing EmpireIndex.");
                Check(i>=0 && i<count && unique.Add(i) &&
                    (k.Get("IsSelf").ValueKind==JsonValueKind.Undefined || k.Flag("IsSelf")== (i==seat)));
                known.Add(i);
            }
            ReadPeople();
            ReadMap(root.Get("Map").Rows("ExploredHexTiles"),root.Get("Map").Rows("ExploredTerritories"));
            AddSeat(seat,root,default);
            // Older files sometimes order this list by standing. Contact order
            // must not encode the hidden ranking of another seat.
            foreach(var k in knownPlayers.OrderBy(item=>item.Int("EmpireIndex")))
            {
                if(k.Int("EmpireIndex") is not int i || i>=count || !known.Contains(i) || seats.Any(x=>x.Id==i))continue;
                seats.Add(new(i,k.Label("EmpireName"),k.Label("CurrentFactionName"),"",WatchJson.NonNegative(k.Int("EraIndex")),
                    scores ? k.Value("FameExact")??k.Value("Fame") : null,
                    scores ? WatchJson.NonNegative(k.Int("Rank")) : null,k.Flag("IsAlive"),null,false,null,null,null,null,
                    null,null,null,null,null,null,Array.Empty<string>()));
            }
        }
        foreach(var (i,v) in views) {AddForces(i,v);ReadDevelopment(i,v);}
        ReadBattles();
        return new WatchFrame(God?"god":"e"+seat,turn,frame,width,height,meta.Flag("WorldWrap")==true,
            God?(composite?"combined":"world"):"player",
            meta.Label(God?"CurrentSandboxState":"SandboxStateName"),meta.Label(God?"EndGameStatus":"GlobalEndGameStatus"),
            terrain.OrderBy(a=>a.Value).Select(a=>a.Key).ToArray(),labels.OrderBy(a=>a.Value).Select(a=>a.Key).ToArray(),
            tiles.ToArray(),seats,cities,forces,wars,battles,resources,events,peoples,relations,accounts,projects)
        {
            FameLeaderboardEnabled=God ? null : meta.Flag("FameLeaderboardEnabled"),
            NativeTurnLimit=NativeLimit(),
            Podium=God ? WatchPodium.FromOverview(meta,count) : null,
            LateGame=ReadLateGame()
        };
    }
    private int? NativeLimit()
    {
        int? Read(JsonElement m)
        {
            var end=m.Get("EndGame");
            return end.Flag("IsEndless")==false && end.Int("TurnLimit") is >0 and <int.MaxValue
                ? end.Int("TurnLimit") : null;
        }
        if (!God)return Read(meta);
        var limits=views.Values.Select(v=>Read(v.Get("Meta"))).Distinct().Take(2).ToArray();
        return views.Count==count && limits.Length==1?limits[0]:null;
    }

    private void ReadComposite()
    {
        // Some old files named full_hexes contained no world cells. The operator
        // can replay their *same-frame* union. Never borrow a later map or pretend
        // that the recorded union was omniscient.
        Check(God && views.Count==count);
        composite=true;
        var tilesByIndex=new Dictionary<int,JsonElement>();
        var areas=new Dictionary<int,JsonElement>();
        foreach(var (i,v) in views)
        {
            var map=v.Get("Map");
            foreach(var h in map.Rows("ExploredHexTiles"))
            {
                int key=Index(h);
                string vis=h.Text("VisibilityState");
                if(vis is not ("LiveVisible" or "ExploredFogged" or "Detected"))continue;
                if(!tilesByIndex.TryGetValue(key,out var old) ||
                    old.Text("VisibilityState")!="LiveVisible" && vis=="LiveVisible")tilesByIndex[key]=h;
            }
            foreach(var t in map.Rows("ExploredTerritories"))
            {
                if(t.Int("TerritoryIndex") is not int zone || zone<0)continue;
                int? owner=t.Int("OwnerEmpireIndex");
                if(!areas.TryGetValue(zone,out var old) || owner==i ||
                    old.Int("OwnerEmpireIndex") is null or <0 && owner>=0)areas[zone]=t;
            }
        }
        Check(tilesByIndex.Count!=0);
        ReadMap(tilesByIndex.Values,areas.Values);
    }
    private void ReadMap(IEnumerable<JsonElement> hexes,IEnumerable<JsonElement> land)
    {
        foreach(var t in land)
            if(t.Int("TerritoryIndex") is int n && n>=0) Check(territories.TryAdd(n,t));
        foreach(var h in hexes)
        {
            var visibility=h.Text("VisibilityState");
            if (!God)
            {
                Check(visibility!="GodOmniscient");
                if(visibility is not ("LiveVisible" or "ExploredFogged" or "Detected")) continue;
            }
            int at=Index(h);Check(Here(h,at) && cells.TryAdd(at,h));
            bool live=God && !composite || visibility=="LiveVisible";
            if(live)visible.Add(at);
            int zone = h.Int("TerritoryIndex") is int zi ? zi : -1;
            var area = zone >= 0 ? territories.GetValueOrDefault(zone) : default;
            int owner=live?Owner(area.Int("OwnerEmpireIndex")):-1;
            int flags=(h.Flag("IsWater")==true?1:0) | (h.Flag("HasRiver")==true?2:0) | (live?0:4);
            string feature=live?h.Label("DistrictName",100):"";
            string resource=live?h.Label("ResourceDepositName",88):"";
            // Index, terrain, elevation, visible owner, terrain flags, territory,
            // district and deposit. Remembered terrain never carries a live owner.
            tiles.Add(new int?[]{at,Key(terrain,h.Label("TerrainType")),h.Int("Elevation"),owner,flags,zone,
                Key(labels,feature),Key(labels,resource)});
            if(!God && live && owner>=0 && owner!=seat && area.Int("SettlementCenterTileIndex")==at &&
                area.Text("SettlementStatus")=="City" && area.Label("SettlementName")!="" && feature!="")
                cities.Add(new(owner,at,area.Label("SettlementName"),null,null,null,null));
        }
        if(God && !composite)Check(cells.Count==width*height);
        else Check(cells.Count>0 || meta.Flag("IsAlive")==false);
    }

    private static WatchControl? Control(JsonElement e)
    {
        var counts=e.Get("CityCounts");
        int? Get(string k) => counts.Value(k) is double v && v>=0 && v<=int.MaxValue && (int)v==v?(int)v:null;
        if(Get("CityCount") is not int own || Get("OccupiedCityCount") is not int lost ||
            Get("CapturedCityCount") is not int gain || lost+gain==0)return null;
        return new WatchControl(own,gain,lost);
    }

    private void AddSeat(int i,JsonElement v,JsonElement summary)
    {
        var m=v.Get("Meta");var e=v.Get("Economy");var a=v.Get("EraAndCulture");var military=v.Get("Military");
        string color=m.Label("PrimaryColor",7).TrimStart('#');
        if(!Regex.IsMatch(color,"^[0-9A-Fa-f]{6}$"))color="";
        string culture=a.Label("CurrentFactionName");
        var ownCities=v.Rows("Settlements").Where(c=>c.Text("Status")=="City").ToArray();
        foreach(var city in ownCities)
        {
            int at=Index(city);
            if(!Here(city,at) || !visible.Contains(at))continue;
            string[] tags=city.Text("CityFlags").Split(',',StringSplitOptions.TrimEntries);
            bool? captured=city.Text("CityFlags")==""?null:tags.Contains("Captured");
            // OriginalEmpireIndex is set for captured-vs-occupied cities (former owner when CityFlags has Captured;
            // null/-1 for un-captured cities, the only ones eligible for OrderLiberateSettlement).
            int former=Owner(city.Int("OriginalEmpireIndex"));
            // Transition frames occasionally publish a city before all counters settle.
            // Never draw two locations on one tile or attribute a command to a former owner.
            int controller = cells[at].Int("TerritoryIndex") is int cellTerr && territories.TryGetValue(cellTerr, out var cellArea)
                ? Owner(cellArea.Int("OwnerEmpireIndex"))
                : -1;
            if(controller>=0 && controller!=i || cities.Any(c=>c.At==at))continue;
            cities.Add(new(i,at,city.Label("Name"),city.Flag("IsCapital"),city.Value("Population") is double p && p>=0?p:null,
                captured,captured.HasValue?tags.Contains("Besieged"):null,captured==true && former>=0 && former<count && former!=i?former:null,
                captured==true?city.Flag("IsAbleToProduce"):null));
        }
        // The overview has legacy non-nullable economy counters. An explicit unknown
        // on the actual seat must never become an apparent zero by consulting them.
        double? Balance(string key)=>e.Value(key+"Exact")??e.Value(key)??
            (e.Get(key).ValueKind==JsonValueKind.Undefined && e.Get(key+"Exact").ValueKind==JsonValueKind.Undefined
                ?summary.Value(key+"Exact")??summary.Value(key):null);
        seats.Add(new(i,m.Label("EmpireName")!=""?m.Label("EmpireName"):summary.Label("EmpireName"),
            culture!=""?culture:summary.Label("CurrentFactionName"),color,
            WatchJson.NonNegative(a.Int("CurrentEraIndex")??summary.Int("EraIndex")),
            m.Value("OwnFameExact")??m.Value("OwnFame")??
                (m.Get("OwnFame").ValueKind==JsonValueKind.Undefined && m.Get("OwnFameExact").ValueKind==JsonValueKind.Undefined
                    ?summary.Value("FameExact")??summary.Value("Fame"):null),
            God ? WatchJson.NonNegative(m.Int("OwnFameRank")??summary.Int("FameRank")) :
                m.Flag("FameLeaderboardEnabled")==true ? WatchJson.NonNegative(m.Int("OwnFameRank")) : null,
            m.Flag("IsAlive")??summary.Flag("IsAlive"),
            m.Flag("IsReady")??summary.Flag("IsReady"),true,
            Balance("MoneyStock"),Balance("MoneyNet"),Balance("InfluenceStock"),Balance("ResearchNet"),
            WatchJson.NonNegative(summary.Int("CityCount"))??(v.Count("Settlements").HasValue?ownCities.Length:null),
            WatchJson.NonNegative(e.Int("TotalCitiesPopulation")??m.Get("EmpireInfo").Int("PopulationTotal")),
            military.Count("OwnArmies")??WatchJson.NonNegative(summary.Int("ArmyCount")),
            military.Count("OwnSquadrons")??WatchJson.NonNegative(summary.Int("SquadronCount")),
            WatchJson.NonNegative(a.Int("EraStarsEarned")??summary.Int("EraStarsCount")),
            WatchJson.NonNegative(a.Int("EraStarsRequired")??summary.Int("EraStarsRequired")),
            m.Rows("MandatoryTurnBlockers").Select(z=>z.Label("Category")).Where(z=>z.Length>0).Take(32).ToArray(),
            a.Flag("HasChosenNextFaction")==true?a.Label("NextFactionName"):null,
            a.Flag("HasChosenNextFaction")==true?a.Flag("IsNextFactionConfirmed"):null,Control(e),Reputation(v,i),Exchanges(v,i),
            v.Get("Diplomacy").Int("NumberOfWars") is int warsNow && warsNow>=0 && warsNow<count ? warsNow : null));
        foreach(var item in e.Rows("Resources"))
        {
            if(item.Flag("IsDiscovered")!=true || item.Flag("HaveGodAccess")==true && !God ||
                item.Value("TotalAccessCount") is not double amount || amount<0)continue;
            resources.Add(new(i,item.Label("Name"),item.Label("LocalizedName"),item.Label("MapResourceName"),amount,
                item.Flag("IsStrategic")==true,Receipt(v,item,amount)));
        }
        foreach(var d in v.Get("Diplomacy").Rows("MajorRelations"))
        {
            int other=Owner(d.Int("OtherEmpireIndex"));
            if(d.Flag("IsAtWar")!=true || other<0 || other>=count || other==i ||
                wars.Any(x=>x.A==other && x.B==i || x.A==i && x.B==other))continue;
            static double? Limit(JsonElement row)=>row.Value("WarSupportMaximum") is double x && x>=0?x:null;
            JsonElement reverse=default;
            if (God && views.TryGetValue(other,out var peer))
                reverse=peer.Get("Diplomacy").Rows("MajorRelations").FirstOrDefault(p=>
                    p.Int("OtherEmpireIndex")==i && p.Flag("IsAtWar")==true);
            var since=WatchJson.NonNegative(d.Int("WarStartingTurn"));
            string status=d.Label("WarScoreStatus");
            // The old MyWarScore/TheirWarScore fields also contain zeros for linked wars.
            wars.Add(new(i,other,since<=turn?since:null,d.Value("MyWarSupport"),
                reverse.Value("MyWarSupport")??(d.Flag("TheirWarSupportKnown")==true?d.Value("TheirWarSupport"):null),
                status,Limit(d),Limit(reverse),status=="Direct"?d.Value("MyCurrentWarScoreExact"):null,
                status=="Direct"?d.Value("TheirCurrentWarScoreExact"):null,d.Value("CurrentInstantMoraleDelta")));
        }
        foreach(var q in v.Get("EventsAndNotifications").Rows("RecentNotifications").Where(x=>
            x.Int("FirstSeenTurn")==turn && x.Flag("IsNewThisTurn")==true &&
            (x.Int("ViewerEmpireIndex")==i && x.Int("ObservedAtTurn")==turn ||
             !NullableReadings(i) && x.Int("ObservedAtTurn")==null &&
             (x.Int("ViewerEmpireIndex")==null || x.Int("ViewerEmpireIndex")==i))).Reverse().Take(8))
        {
            if(!Regex.IsMatch(q.Label("Category"),"^[A-Za-z0-9_]{2,70}$"))continue;
            events.Add(new(i,null,q.Label("Category"),"notice",null));
        }
    }
    private WatchBadge[]? Reputation(JsonElement view,int viewer)
    {
        var info=view.Get("Diplomacy").Get("OwnReputation");
        if (info.Int("Viewer")!=viewer || info.Int("Owner")!=viewer || info.Int("Turn")!=turn ||
            info.Text("DisplayState")!="Self" || info.Count("Badges") is not >=0)return null;
        var badges=new List<WatchBadge>();
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var b in info.Rows("Badges"))
        {
            string name=b.Text("Name");
            if (!Regex.IsMatch(name,"^[A-Za-z][A-Za-z0-9_]*$") || !seen.Add(name) || b.Int("Level") is not int n || n<=0 || b.Int("RemainingTurns")<0)return null;
            badges.Add(new(name,n,b.Int("RemainingTurns")));
        }
        return badges.ToArray();
    }
    private static int? Received(JsonElement offer, int purchased)
    {
        var valid=offer.Get("ValidAccesses");
        var frozen=offer.Get("FrozenAccesses");
        if (valid.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null &&
            frozen.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) return offer.Int("ReceivedCount");
        if (valid.ValueKind!=JsonValueKind.Array || frozen.ValueKind!=JsonValueKind.Array ||
            (long)valid.GetArrayLength()+frozen.GetArrayLength()!=1 || offer.Int("SharedCount")!=0) return null;
        var row=valid.GetArrayLength()==1?valid[0]:frozen[0];
        if (row.Int("Value")!=purchased || row.Int("ShortSupply") is not int shortage ||
            row.Int("LeechedResources") is not int leech || shortage<0 || leech<0 || (long)shortage+leech>purchased)
            return null;
        return frozen.GetArrayLength()==1?0:purchased-shortage-leech;
    }

    private static WatchReceipt? Receipt(JsonElement view,JsonElement item,double amount)
    {
        if (item.Flag("HaveGodAccess")==true) return null;
        var r=item.Get("Receipt");
        if (r.Int("Cities") is not int cities || r.Int("Outposts") is not int outposts ||
            r.Int("Foreign") is not int foreign || r.Int("Spy") is not int spy || r.Int("Leech") is not int leech ||
            cities<0 || outposts<0 || foreign<0 || spy<0 || leech<0 || !double.IsFinite(amount) || amount<0 ||
            cities==int.MaxValue || outposts==int.MaxValue || foreign==int.MaxValue || spy==int.MaxValue || leech==int.MaxValue)
            return null;
        // Shared supply is a separate entitlement. A comparison of all foreign receipts
        // to just the purchased licenses would hide shortages on paid orders.
        int? licenses=WatchJson.NonNegative(item.Int("ObservedLicenses"));
        int? delivered=WatchJson.NonNegative(item.Int("ObservedDelivery"));
        int? shared=WatchJson.NonNegative(item.Int("ObservedShared"));
        long bought=0,got=0,grants=0;
        bool known=true;
        foreach (var d in view.Get("Diplomacy").Rows("MajorRelations"))
            foreach (var offer in d.Get("ExternalTrade").Rows("Offers"))
            {
                if (item.Text("Name").Length==0 || offer.Text("ResourceName")!=item.Text("Name")) continue;
                if (offer.Int("SharedCount") is int g && g>0) grants+=g;
                if (offer.Int("PurchasedCount") is not int n || n<=0) continue;
                bought+=n;
                if (Received(offer,n) is int k && k>=0 && k<=n) got+=k;
                else known=false;
            }
        if (grants>0 && grants<=int.MaxValue)shared=(int)grants;
        if (bought>0 && bought<=int.MaxValue)
        {
            licenses=(int)bought;
            delivered=known ? (int)got : null;
        }
        if (licenses==null || delivered>licenses || delivered>foreign)delivered=null;
        return new(cities,outposts,foreign,spy,leech,licenses,delivered,shared);
    }
    private void AddForces(int i,JsonElement v)
    {
        var m=v.Get("Military");
        void Read(string property,bool own,bool air)
        {
            foreach(var a in m.Rows(property))
            {
                int owner=Owner(a.Int("OwnerEmpireIndex")),at=Index(a);
                if(!Here(a,at) || !visible.Contains(at) || owner<0 || own!=(owner==i))continue;
                if(!own)
                {
                    var id=a.GuidOf(air?"SquadronGuid":"ArmyGuid");
                    if(id==0 || id!=cells[at].GuidOf(air?"VisibleSquadronGuid":"VisibleArmyGuid") ||
                       a.Flag("IsInvisible")==true)continue;
                }
                string operation=own && !air && a.Text("State") is
                    "Ransacking" or "CuttingForest" or "StealingTerritory" or "StealingTrade" or "Infiltrating" or "Infiltrated"
                    ? a.Text("State"):"";
                int? left=operation!=""?WatchJson.NonNegative(a.Int("OvertimeRemainingTurns")):null;
                if(left==0 && !NullableReadings(i))left=null;
                forces.Add(new(owner,at,air?"air":"army",WatchJson.NonNegative(a.Int(air?"UnitCount":"UnitsTotalCount"))??
                    (own && a.Get(air?"UnitCount":"UnitsTotalCount").ValueKind==JsonValueKind.Undefined?a.Count("Units"):null),
                    (a.Value("CombatStrengthExact")??a.Value("CombatStrength")) is double x && x>=0?x:null,operation,left));
            }
        }
        Read("OwnArmies",true,false);Read("OwnSquadrons",true,true);
        if(!God){Read("VisibleForeignArmies",false,false);Read("VisibleForeignSquadrons",false,true);}
    }
}
