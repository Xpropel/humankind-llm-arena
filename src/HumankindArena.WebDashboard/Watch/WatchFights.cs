using System.Text.Json;

namespace HumankindArena.WebDashboard;

internal sealed partial class WatchProjection
{
    private static string? Group(string role)=>role is "Attacker" or "Defender"?role:null;

    private static string? ArenaConfigKind(JsonElement row)=>row.Text("BattleArenaConfigKind") switch
    {
        "Ambush"=>"Ambush",
        "NavalHighRange"=>"NavalHighRange",
        "NavalLowRange"=>"NavalLowRange",
        "Ground"=>"Ground",
        _=>null
    };

    private int? CountVisibleStealthUnits(JsonElement b,bool fighting,string state,HashSet<int> sightOnlyTiles)
    {
        if(!fighting || b.Get("BattleUnits").ValueKind!=JsonValueKind.Array)return null;
        int eligible=0,stealth=0;
        bool foreignPhase=state is "ContenderRound" or "ContenderRoundAcknowledge";
        foreach(var u in b.Rows("BattleUnits"))
        {
            int tile=Index(u);
            if(!Here(u,tile) || u.Flag("IsDead")!=false)continue;
            string unitState=u.Text("State");
            if(unitState is not ("Deployed" or "Deploying"))continue;
            int owner=u.Int("EmpireIndex") is int parsedOwner?parsedOwner:-1;
            if(God)
            {
                if(Owner(owner)<0 || !visible.Contains(tile))continue;
            }
            else
            {
                if(u.Flag("IsVisibleToViewer")!=true)continue;
                if(owner!=seat)
                {
                    bool battleSightOnly=u.Flag("BattleSightOnly")==true;
                    bool tileVisible=battleSightOnly?sightOnlyTiles.Contains(tile):visible.Contains(tile);
                    if(Owner(owner)<0 || !foreignPhase || unitState!="Deployed" || !tileVisible)continue;
                }
            }
            // Fail closed to null if any eligible visible unit lacks a known stealth flag.
            if(u.Flag("IsStealthUnit") is not bool isStealth)return null;
            eligible++;
            if(isStealth)stealth++;
        }
        return eligible>0?stealth:null;
    }

    private static int? LocalSlot(JsonElement row)=>WatchJson.NonNegative(
        row.Get("ViewerBattleSlot").ValueKind==JsonValueKind.Undefined ? row.Int("BattleIndex") : row.Int("ViewerBattleSlot"));

    private static bool Participant(JsonElement b,int i,string state)
    {
        var own=b.Get("ViewerTurn");
        if(own.Int("EmpireIndex")!=i || state=="" || own.Text("BattleState")!=state ||
            b.Text("BattleState")!=state || b.Flag("IsFinished")==true)return false;
        string role=own.Text("ViewerRole");
        bool attack=b.Int("AttackerEmpireIndex")==i,defend=b.Int("DefenderEmpireIndex")==i;
        if(attack || defend)return attack!=defend && (role=="" || role==(attack?"Attacker":"Defender"));
        return role=="Reinforcement" && (own.Flag("OwnContenderVerified")==true ||
            b.Get("Report").Rows("Units").Any(u=>u.Int("EmpireIndex")==i && u.Flag("IsVisibleToViewer")==true));
    }

    private void ReadBattles()
    {
        var source=(God?root.Rows("AllActiveBattles"):root.Get("Military").Rows("ActiveBattles")).ToArray();
        var seen=new HashSet<ulong>();
        // A non-party may see the siege marker on a city even when the bridge withholds
        // the battle ID. Keep it geographical. Never join another player's report by tile.
        var observed=new Dictionary<int,(int Besieger,int Defender,int? Slot)>();
        if(!God)
        {
            foreach(var row in root.Get("Military").Rows("ActiveSieges"))
            {
                int pos=Index(row);
                if(row.Text("ViewerRole")!="ThirdPartyVisible" || row.Flag("IsVisibleToViewer")!=true ||
                    !visible.Contains(pos) || !Here(row,pos))continue;
                int attacking=Owner(row.Int("BesiegerEmpireIndex"));
                int defending=Owner(row.Int("DefenderEmpireIndex"));
                if(attacking==seat || defending==seat)continue;
                observed.TryAdd(pos,(attacking,defending,LocalSlot(row)));
                int idx=cities.FindIndex(c=>c.At==pos);
                if(idx>=0)cities[idx]=cities[idx] with {Besieged=true};
            }
        }
        foreach(var b in source)
        {
            ulong id=b.GuidOf("BattleGuid");
            if(id==0 || !seen.Add(id) || b.Flag("IsFinished")==true)continue;
            int at = b.Int("BattleTileIndex") is int bti ? bti : -1;
            if(!visible.Contains(at) || b.Int("BattleColumn") is int col && col!=at%width ||
                b.Int("BattleRow") is int row && row!=at/width)at=-1;
            string state=b.Label("BattleState");
            int a=Owner(b.Int("AttackerEmpireIndex")),d=Owner(b.Int("DefenderEmpireIndex"));
            bool fighting=God || Participant(b,seat,state) ||
                (a==seat || d==seat) && b.Get("ViewerTurn").ValueKind is JsonValueKind.Null or JsonValueKind.Undefined;
            var units=new List<WatchContact>();
            var walls=new Dictionary<int,WatchWall>();
            if(!fighting)
            {
                // A battle location alone is not evidence of a current contact. In particular
                // a stale viewer turn must never activate a private battle overlay.
                var contact=b.Rows("BattleUnits").FirstOrDefault(u=>u.Flag("IsVisibleToViewer")==true &&
                    u.Flag("IsDead")==false && u.Flag("BattleSightOnly")!=true && visible.Contains(Index(u)) &&
                    Here(u,Index(u)) && u.Text("State") is "Deployed" or "Deploying");
                if(contact.ValueKind!=JsonValueKind.Object)continue;
                at=Index(contact);
            }
            if(!fighting && a>=0 && d>=0 && LocalSlot(b) is int slot &&
                b.Text("BattleType").Contains("Siege",StringComparison.OrdinalIgnoreCase))
            {
                // A third-party tactical observation may be anchored at a visible unit
                // rather than the city. Join only within the same viewer's local list.
                var sites=observed.Where(site=>site.Value.Slot==slot && site.Value.Besieger==a && site.Value.Defender==d)
                    .Select(row=>row.Key).Take(2).ToArray();
                if(sites.Length==1)at=sites[0];
            }
            bool siege=!fighting && observed.ContainsKey(at);
            var areas=new HashSet<int>();
            var points=new Dictionary<int,WatchStake>();
            var conflicts=new HashSet<int>();
            var sightOnlyTiles=new HashSet<int>();
            var sides=new List<WatchSide>();
            foreach(var (i,v) in views)
            {
                var m=v.Get("Military");
                var local=God?m.Rows("ActiveBattles").FirstOrDefault(x=>x.GuidOf("BattleGuid")==id):b;
                if(!Participant(local,i,state))continue;
                var own=local.Get("ViewerTurn");
                var sites=m.Rows("ActiveSieges").Where(s=>s.GuidOf("BattleGuid")==id &&
                    s.Flag("IsVisibleToViewer")==true && Here(s,Index(s)) && visible.Contains(Index(s)) &&
                    (s.Text("ViewerRole")=="Besieger" && s.Int("BesiegerEmpireIndex")==i ||
                     s.Text("ViewerRole")=="Defender" && s.Int("DefenderEmpireIndex")==i) &&
                    (s.Int("BesiegerEmpireIndex")==a && s.Int("DefenderEmpireIndex")==d ||
                     s.Int("BesiegerEmpireIndex")==d && s.Int("DefenderEmpireIndex")==a)).Take(2).ToArray();
                var city=sites.Length==1?sites[0]:default;
                if(city.ValueKind==JsonValueKind.Object)
                {
                    siege=true;
                    at=Index(city);
                    int idx=cities.FindIndex(c=>c.At==at);
                    if(idx>=0)cities[idx]=cities[idx] with {Besieged=true};
                }
                foreach(var area in own.Rows("VisibleArenaTiles"))
                    if (area.ValueKind==JsonValueKind.Number && area.TryGetInt32(out int pos) && visible.Contains(pos))
                        areas.Add(pos);
                foreach(var cp in own.Rows("VisibleCapturePoints"))
                {
                    int pos=Index(cp);
                    if (!Here(cp,pos) || !visible.Contains(pos) || cp.Flag("IsVisibleToViewer")!=true)continue;
                    int holder=Owner(cp.Int("OwnerEmpireIndex"));
                    bool neutral=holder<0 && cp.Text("OwnerGroup")=="Neutral";
                    if (holder<0 && !neutral)continue;
                    if (points.TryGetValue(pos,out var old) && old.Holder!=holder)conflicts.Add(pos);
                    points.TryAdd(pos,new(pos,holder));
                }
                sides.Add(SideProgress(i,own,city,a,d,state));
                foreach(var h in own.Rows("VisibleFortifications"))
                {
                    int tile=Index(h),owner=Owner(h.Int("EmpireIndex"));
                    if(visible.Contains(tile) && owner>=0 && h.Value("HealthRatio") is double ratio && ratio is >=0 and <=1)
                        walls.TryAdd(tile,new(owner,tile,ratio));
                }
                // Each party's own deployed roster is usable in the world view.
                // A player sees only positive contacts already in that seat's report.
                var report=local.Get("Report");
                if(report.Flag("Available")==false || report.Text("SimulationBattleState") is {Length:>0} phase && phase!=state)continue;
                var extra=own.Rows("BattleSightOnly").Where(p=>p.ValueKind==JsonValueKind.Number && p.TryGetInt32(out _))
                    .Select(p=>p.GetInt32()).Where(Valid).ToHashSet();
                if(!God && i==seat)sightOnlyTiles.UnionWith(extra);
                // Match each row at most once. Several staging units can legitimately
                // share the same seat, cell and definition without sharing health.
                bool modern=NullableReadings(i);
                var contacts=local.Rows("BattleUnits").Where(x=>x.Flag("IsVisibleToViewer")==true &&
                    x.Flag("IsDead")==false && Here(x,Index(x)) && x.Text("State")=="Deployed").ToList();
                foreach(var u in report.Rows("Units"))
                {
                    int tile=Index(u),owner=Owner(u.Int("EmpireIndex"));
                    if(u.Flag("IsVisibleToViewer")!=true || u.Flag("IsDead")!=false || u.Flag("IsUndeployed")!=false ||
                        u.Text("BattleUnitState") is not ("Deployed" or "Deploying") || !Here(u,tile) || owner<0)continue;
                    bool sightOnly=!visible.Contains(tile);
                    if(owner!=i && (God || u.GuidOf("UnitGuid")!=0 || u.GuidOf("BattleUnitGuid")!=0 ||
                        u.GuidOf("ArmyGuid")!=0))continue;
                    if(owner!=i || sightOnly)
                    {
                        if(state is not ("ContenderRound" or "ContenderRoundAcknowledge") ||
                            u.Text("BattleUnitState")!="Deployed" || sightOnly && !extra.Contains(tile) ||
                            modern && (report.Flag("Available")!=true || local.Int("CurrentRound") is not >=0))continue;
                        int match=contacts.FindIndex(x=>Index(x)==tile && x.Int("EmpireIndex")==owner &&
                            (x.Text("DefinitionName")==u.Text("DefinitionName") || !modern && x.Text("DefinitionName")=="") &&
                            (x.Flag("BattleSightOnly")==sightOnly || !modern && x.Flag("BattleSightOnly")==null) &&
                            (x.Value("CombatHealthRatio") is not (>=0 and <=1) || u.Value("HealthRatio") is not (>=0 and <=1) ||
                                x.Value("CombatHealthRatio")==u.Value("HealthRatio")));
                        if(match<0)continue;
                        contacts.RemoveAt(match);
                    }
                    string? group=Group(owner==i?own.Text("OwnGroupRole"):u.Text("VisibleGroupRole"));
                    units.Add(new(owner,tile,u.Label("DefinitionName",120),
                        u.Value("HealthRatio") is double value && value is >=0 and <=1?value:null,sightOnly,group));
                }
            }
            if(God)
            {
                var fallback=b.Rows("BattleUnits").Where(u=>visible.Contains(Index(u)) &&
                    Owner(u.Int("EmpireIndex"))>=0 && u.Flag("IsDead")!=true && u.Text("State")=="Deployed");
                foreach(var group in fallback.GroupBy(u=>(Tile:Index(u),Owner:Owner(u.Int("EmpireIndex")))))
                {
                    // Use one source for the whole cell/seat. Never count a second copy from
                    // the world roster or fuse health from two ambiguous unit rows.
                    if(units.Count(u=>u.At==group.Key.Tile && u.Seat==group.Key.Owner)>=group.Count())continue;
                    units.RemoveAll(u=>u.At==group.Key.Tile && u.Seat==group.Key.Owner);
                    foreach(var u in group)
                        units.Add(new(group.Key.Owner,group.Key.Tile,u.Label("DefinitionName",120),
                            u.Value("CombatHealthRatio") is double ratio && ratio is >=0 and <=1?ratio:null));
                }
            }
            if(at<0 && units.Count!=0)at=units[0].At;
            // An empty defender or a result may have no visible arena or units.
            // Keep the participant's phase without inventing a map location.
            if(at<0 && !fighting)continue;
            int? maximumRoundCount=fighting?WatchJson.NonNegative(b.Int("MaximumRoundCount")):null;
            string? battleArenaConfigKind=fighting?ArenaConfigKind(b):null;
            int? visibleStealthUnitCount=CountVisibleStealthUnits(b,fighting,state,sightOnlyTiles);
            battles.Add(new(at>=0?at:null,a,d,fighting?Owner(b.Int("EmpirePlayingIndex")):-1,
                fighting?state:"Observed",fighting?WatchJson.NonNegative(b.Int("CurrentRound")):null,
                maximumRoundCount,siege,fighting,
                units.ToArray(),walls.Values.ToArray(),
                points.Values.Where(x=>!conflicts.Contains(x.At)).OrderBy(x=>x.At).ToArray(),
                areas.Order().ToArray(),sides.OrderBy(x=>x.Seat).ToArray())
            {
                BattleArenaConfigKind=battleArenaConfigKind,
                VisibleStealthUnitCount=visibleStealthUnitCount,
                MaximumRoundCount=maximumRoundCount
            });
        }
        // A modern public pin has no persistent battle handle. Its slot is
        // meaningful only in this seat's current array. Do not join a report
        // from another frame, a participant, or the omniscient collection.
        if (!God)
        {
            for(int index=0;index<source.Length;index++)
            {
                var b=source[index];
                if (b.Int("BattleGuid")!=0 || b.Int("ViewerBattleSlot")!=index ||
                    b.Flag("IsFinished")!=false || b.Text("BattleState") is not
                        ("Siege" or "Confirmation" or "Unstack" or "UnstackAcknowledge" or "Deployment" or
                         "DeploymentAcknowledge" or "ContenderRound" or "ContenderRoundAcknowledge" or
                         "WaitingSandboxTurnBegin" or "WaitingStrike") ||
                    b.Int("CurrentRound").HasValue || b.Int("MaximumRoundCount").HasValue ||
                    b.Int("AttackerEmpireIndex")!=-1 || b.Int("DefenderEmpireIndex")!=-1 ||
                    b.Int("EmpirePlayingIndex")!=-1 || b.Count("BattleUnits")!=0 ||
                    b.Get("ViewerTurn").ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) ||
                    b.Get("Report").ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) ||
                    b.Int("BattleTileIndex") is not int pos || !visible.Contains(pos) ||
                    b.Int("BattleColumn")!=pos%width || b.Int("BattleRow")!=pos/width ||
                    source.Count(x=>x.Int("ViewerBattleSlot")==index)!=1 ||
                    observed.ContainsKey(pos) || observed.Values.Any(x=>x.Slot==index) ||
                    battles.Any(x=>x.At==pos))continue;
                battles.Add(new(pos,-1,-1,-1,"Observed",null,null,b.Text("BattleType")=="Siege",false,
                    [],[],[],[],[]){VisibleEndpoint=true});
            }
        }
        foreach(var (pos,party) in observed)
        {
            if (battles.Any(x=>x.At==pos))continue;
            battles.Add(new(pos,party.Besieger,party.Defender,-1,"Observed",null,null,true,false,
                [],[],[],[],[]));
        }
    }
}
