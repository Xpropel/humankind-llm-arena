using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Supplemental source comparison only. No change to Check, AsOf selection,
    // direct targets, delivery, display or scoring. A later revision can explain
    // a difference but can never be the proof of the player's earlier reading.
    sealed record RosterRevision(int Revision,long AfterCaptureTicks,string Comparison);
    sealed record RosterAmounts(int ProjectedMembers,int ListedMembers,decimal ProjectedStrength,decimal ProjectedMemberSum,
        decimal ListedStrength,decimal ListedMemberSum,decimal ExtraMemberStrength,bool IndependentTotals=false);
    sealed record RosterClock(long Observation,int PublishedFrame,int InnerFrame,int Revision,long BeforeCaptureTicks,
        int ProjectedCount,int ListedCount,int SimulationCount,string Difference,RosterAmounts? Amounts,
        RosterRevision? Subsequent,bool DiagnosticOnly=true)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public RepeatedMembership? Repetition {get;init;}
    }
    sealed record RepeatedMembership(int ProjectedMemberRows,int DistinctMembers,int RepeatedMembers);
    sealed record ScopeRoster(int Seat,int Width,int Height,int Scale);
    sealed record RosterEntry(ulong Id,int Tile,string Status);
    sealed record SiteSet(RosterEntry[] Rows)
    {
        public string Count=>Rows.Length.ToString(CultureInfo.InvariantCulture);
        public string Signature=>Digest(string.Join(",",Rows.Select(r=>r.Id.ToString(CultureInfo.InvariantCulture)).Order(StringComparer.Ordinal)));
    }
    static ulong RosterNumber(J id)=>id.ValueKind==JsonValueKind.Number && id.TryGetUInt64(out ulong n) && n!=ulong.MaxValue?n:0;
    static bool RosterLocation(J row,ScopeRoster scope,bool direct,out int tile)
    {
        tile=-1;
        int x=row.I("Column"),y=row.I("Row");
        if(x<0 || y<0 || x>=scope.Width || y>=scope.Height)return false;
        tile=checked(y*scope.Width+x);
        return (direct && row.P("TileIndex").ValueKind==JsonValueKind.Undefined || row.I("TileIndex")==tile) &&
            new[]{"OwnerEmpireIndex","EmpireIndex"}.All(k=>row.P(k).ValueKind==JsonValueKind.Undefined || row.I(k)==scope.Seat);
    }

    static SiteSet? ReadSiteSet(J source,ScopeRoster scope,int channel)
    {
        string name=channel==0?"OwnSites":"Settlements";
        if(!HasRows(source,name) || channel is <0 or >2)return null;
        var ids=new HashSet<ulong>();var tiles=new HashSet<int>();var rows=new List<RosterEntry>();
        foreach(var x in source.List(name)){
            ulong id=RosterNumber(x.P(channel==1?"SettlementGuid":"Id"));
            if(id==0 || !ids.Add(id) || !RosterLocation(x,scope,channel==2,out int tile) || !tiles.Add(tile) ||
               x.S("Status") is not ("City" or "Camp" or "BeingSettled"))return null;
            rows.Add(new(id,tile,x.S("Status")));
        }
        return rows.Count==0?null:new(rows.OrderBy(x=>x.Id).ToArray());
    }

    // Compare the full identity, tile and state of every common site. A single
    // extra outpost is diagnostic only. It does not identify a founding order.
    static string? SiteProjectionGap(SiteSet projected,SiteSet player,SiteSet native)
    {
        if(!player.Rows.SequenceEqual(native.Rows))return null;
        var a=projected.Rows;var b=player.Rows;
        if(a.Length==b.Length+1 && b.All(x=>x.Status=="City") &&
           a.Except(b).ToArray() is [{Status:"Camp"}])return "ExtraProjectedCamp";
        if(b.Length!=a.Length+1 || !a.Any(x=>x.Status=="City") ||
           b.Except(a).ToArray() is not [var extra])return null;
        return extra.Status switch{
            "Camp"=>"MissingProjectedCamp",
            "BeingSettled"=>"MissingProjectedBeingSettled",
            _=>null
        };
    }

    sealed record Formation(ulong Id,int Tile,ulong[] Members);
    sealed record ArmyList(Formation[] Rows,Dictionary<ulong,decimal> Strengths);
    static bool SameFormation(Formation a,Formation b)=>a.Id==b.Id && a.Tile==b.Tile && a.Members.SequenceEqual(b.Members);
    static bool SameFormations(ArmyList a,ArmyList b)=>a.Rows.Length==b.Rows.Length && a.Rows.Zip(b.Rows,SameFormation).All(x=>x);
    static ArmyList? ReadArmyList(J source,ScopeRoster scope,int channel)
    {
        string name=channel==2?"Armies":"OwnArmies";
        if(!HasRows(source,name) || channel is <0 or >2)return null;
        var rows=new List<Formation>();var amounts=new Dictionary<ulong,decimal>();
        var armies=new HashSet<ulong>();var units=new HashSet<ulong>();
        foreach(var x in source.List(name)){
            ulong id=RosterNumber(x.P(channel==1?"ArmyGuid":"Id"));int tile=x.I("TileIndex");
            if(id==0 || !armies.Add(id) || channel==0 && (tile<0 || tile>=(long)scope.Width*scope.Height) ||
               channel!=0 && !RosterLocation(x,scope,channel==2,out tile))return null;
            string key=channel==0?"Members":"Units";
            if(!HasRows(x,key))return null;
            var members=new List<ulong>();decimal sum=0;
            foreach(var u in x.List(key)){
                ulong uid=RosterNumber(channel==2?u:u.P(channel==0?"Id":"UnitGuid"));
                if(uid==0 || !units.Add(uid))return null;
                members.Add(uid);
                if(channel==2)continue;
                decimal? amount=channel==0?NativeDecimal(u.P("StrengthRaw"),scope.Scale):
                    Price39(u,"CombatStrength",out decimal displayed)?displayed:null;
                if(amount is not (>=0 and <int.MaxValue))return null;
                amounts.Add(uid,amount.Value);sum+=amount.Value;
            }
            if(members.Count==0 || channel==1 && (x.I("OwnerEmpireIndex")!=scope.Seat ||
               x.At("OwnCondition.OwnRosterVerified").ValueKind!=JsonValueKind.True || x.I("UnitsTotalCount")!=members.Count ||
               !Price39(x,"CombatStrength",out decimal total) || total!=sum))return null;
            rows.Add(new(id,tile,members.Order().ToArray()));
        }
        return rows.Count==0?null:new(rows.OrderBy(x=>x.Id).ToArray(),amounts);
    }

    // Keep the strict, globally unique ReadArmyList for evidence. Only this
    // diagnostic examines one extra projected row. No identity is exported.
    static RepeatedMembership? ExtraProjectedMembers(J actor,J mil,ScopeRoster key,ArmyList shown,ArmyList direct)
    {
        if(!SameFormations(shown,direct) || !TravelRosterAgrees(actor.P("Simulation"),key,shown) ||
           !HasRows(mil,"OwnSquadrons") || mil.List("OwnSquadrons").Any() ||
           mil.I("OwnArmyCount")!=shown.Rows.Length || mil.I("OwnArmiesTotalCount")!=shown.Rows.Length ||
           actor.P("Simulation").List("Armies").Any(a=>a.I("OwnerEmpireIndex")!=key.Seat) ||
           !HasRows(actor,"OwnArmies"))return null;
        var ids=new HashSet<ulong>();var tiles=new HashSet<int>();
        var current=shown.Rows.ToDictionary(x=>x.Id);
        ulong[]? repeated=null;
        foreach(var item in actor.List("OwnArmies")){
            ulong id=RosterNumber(item.P("Id"));int tile=item.I("TileIndex");
            if(id==0 || !ids.Add(id) || tile<0 || tile>=(long)key.Width*key.Height || !tiles.Add(tile) ||
               new[]{"OwnerEmpireIndex","EmpireIndex"}.Any(k=>item.P(k).ValueKind!=JsonValueKind.Undefined && item.I(k)!=key.Seat) ||
               !HasRows(item,"Members"))return null;
            var units=item.List("Members").Select(u=>RosterNumber(u.P("Id"))).Order().ToArray();
            if(units.Length==0 || units[0]==0 || units.Distinct().Count()!=units.Length)return null;
            if(current.TryGetValue(id,out var exact)){
                if(tile!=exact.Tile || !units.SequenceEqual(exact.Members))return null;
            }else{
                if(repeated!=null || shown.Rows.Count(a=>a.Members.Length>units.Length && !units.Except(a.Members).Any())!=1)
                    return null;
                repeated=units;
            }
        }
        if(repeated==null || ids.Count!=shown.Rows.Length+1)return null;
        int n=shown.Rows.Sum(x=>x.Members.Length);
        return new(n+repeated.Length,n,repeated.Length);
    }

    static bool TravelRosterAgrees(J sim,ScopeRoster scope,ArmyList shown)
    {
        if(sim.I("TravelReadback")!=1 || !HasRows(sim,"Travel"))return false;
        var rows=sim.List("Travel").ToArray();
        if(rows.Length!=shown.Rows.Length)return false;
        foreach(var army in shown.Rows){
            if(rows.Where(x=>RosterNumber(x.P("Id"))==army.Id).ToArray() is not [var row] ||
               row.I("Viewer")!=scope.Seat || !RosterLocation(row,scope,true,out int tile) || tile!=army.Tile ||
               !HasRows(row,"Units") || !army.Members.SequenceEqual(row.List("Units").Select(x=>RosterNumber(x.P("Id"))).Order()))
                return false;
        }
        return true;
    }

    // The simulation has membership but no same-meter empire combat or
    // population aggregate. A roster sum never certifies either of these totals.
    static RosterAmounts? ArmyAggregateEvidence(J actor,J view,ArmyList projected,ArmyList shown,ArmyList direct)
    {
        var mil=view.P("Military");var econ=view.P("Economy");
        if(!SameFormations(shown,direct) || !HasRows(mil,"OwnSquadrons") || mil.List("OwnSquadrons").Any() ||
           mil.I("OwnArmyCount")!=shown.Rows.Length || mil.I("OwnArmiesTotalCount")!=shown.Rows.Length ||
           mil.P("AerialCombatStrength").D()!=0 || mil.P("NavalCombatStrength").D() is not decimal naval || naval<0 ||
           mil.P("GroundCombatStrength").D() is not decimal ground || ground<0 ||
           mil.P("TotalCombatStrength").D() is not decimal displayed || displayed!=ground+naval ||
           actor.P("CombatStrength").D() is not decimal total || total is <0 or >=int.MaxValue ||
           projected.Rows.Length+1!=shown.Rows.Length || projected.Rows.Any(a=>!shown.Rows.Any(b=>SameFormation(a,b))) ||
           projected.Strengths.Any(item=>!shown.Strengths.TryGetValue(item.Key,out var value) || item.Value!=value) ||
           shown.Rows.Where(x=>projected.Rows.All(y=>y.Id!=x.Id)).ToArray() is not [{Members:[var extra]}] ||
           shown.Strengths.Count!=projected.Strengths.Count+1 || shown.Strengths.Values.Sum()!=displayed ||
           econ.P("TotalUnitsCountExact").D()!=shown.Strengths.Count || econ.I("TotalArmiesPopulation")!=shown.Strengths.Count ||
           econ.I("TotalCitiesPopulation")<0 ||
           econ.P("TotalPopulationAndUnitsExact").D()!=(long)econ.I("TotalCitiesPopulation")+shown.Strengths.Count ||
           actor.I("TotalArmiesPopulation")!=projected.Strengths.Count || total==displayed)return null;
        return new(projected.Strengths.Count,shown.Strengths.Count,total,projected.Strengths.Values.Sum(),
            displayed,shown.Strengths.Values.Sum(),shown.Strengths[extra]);
    }

    void RecordRosterVersions(J sample,J actor,J v,string basis,string hash,int begin)
    {
        if(basis!="AsOf" || begin==discrepancies.Count)return;
        var m=v.P("Meta");int seat=m.I("EmpireIndex"),turn=m.I("Turn"),f=m.I("SandboxFrame");
        int width=m.I("WorldWidth"),height=m.I("WorldHeight"),scale=sample.I("One"),rev=sample.I("Revision");
        var obs=m.P("SeatObservationSequence");
        if(turn<=0 || seat is <0 or >=4 || f<0 || width<=0 || height<=0 || (long)width*height>1000000 ||
           obs.ValueKind!=JsonValueKind.Number || !obs.TryGetInt64(out long sequence) || sequence<=0 ||
           !m.B("IsAlive") || m.I("NumberOfMajorEmpires")!=4 || m.P("WorldSeed").Known() ||
           m.S("BridgeVersion")!="0.6.20" || string.IsNullOrWhiteSpace(m.S("GameId")) || string.IsNullOrWhiteSpace(m.S("LoadId")) ||
           !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() || scale<=0 ||
           v.P("Economy").I("FixedPointScale")!=scale || hash.Length!=64 || !hash.All(char.IsAsciiHexDigit) ||
           Stamp(m,"CapturedAtUtc") is not {} at || !revisions.TryGetValue((turn,f),out var group) ||
           rev<0 || rev>=group.Count || !sample.Equals(group[rev]) || RevisionFor(group,at)!=rev ||
           Stamp(sample,"Utc") is not {} end || end>at)return;
        int Row(string family,string name,string status){
            int index=-1;
            for(int k=begin;k<discrepancies.Count;k++){
                var d=discrepancies[k];
                if(d.Stage!=family || d.Field!=name)continue;
                if(index>=0 || d.Turn!=turn || d.Seat!=seat || d.Frame!=f || d.Revision!=rev ||
                   d.Clock!=basis || d.PlayerViewSha256!=hash || d.Result!=status)return -1;
                index=k;
            }
            return index;
        }
        int count=Row("NativeRoster","SiteCount","NoDirectRule"),ids=Row("NativeRoster","SiteIDs","NoDirectRule");
        int strength=Row("NativeFacts","CombatStrength","NoDirectRule");
        int people=Row("NativeCulture","TotalArmiesPopulation","NoDirectRule");
        int forces=Row("NativeRoster","ArmyCount","SimulationAgreesWithPlayer");
        bool paired=forces>=0 && Row("NativeRoster","ArmyIDs","SimulationAgreesWithPlayer")>=0;
        bool army=paired && strength>=0 && people>=0;
        if(!paired && (count<0 || ids<0))return;
        J SeatOf(J snapshot,int revision){
            if(snapshot.I("Version")!=1 || snapshot.I("DetailSchema")!=3 || snapshot.I("Revision")!=revision ||
               snapshot.I("Turn")!=turn || snapshot.I("Frame")!=f || snapshot.I("Tiles")!=(long)width*height ||
               snapshot.I("One")!=scale || snapshot.S("Game")!=m.S("GameId") || snapshot.S("Load")!=m.S("LoadId") ||
               snapshot.I("EconomicReadback")!=1 || Stamp(snapshot,"BeganUtc") is not {} began ||
               Stamp(snapshot,"Utc") is not {} done || began>done ||
               snapshot.List("Seats").Where(s=>s.I("Seat")==seat).ToArray() is not [var candidate])return default;
            var simulation=candidate.P("Simulation");
            return simulation.I("Seat")==seat && PublishedAt(simulation.I("Frame"),f) &&
                simulation.I("EconomicReadback")==1?candidate:default;
        }
        if(!SeatOf(sample,rev).Equals(actor) || actor.I("Seat")!=seat)return;
        var direct=actor.P("Simulation");
        var key=new ScopeRoster(seat,width,height,scale);
        RosterRevision? Later(string groupName,Func<J,bool?> same){
            if(rev+1>=group.Count)return null;
            var next=group[rev+1];
            if(Stamp(next,"BeganUtc") is not {} began || began<=at ||
               next.I("Process")<=0 || next.I("Process")!=sample.I("Process") ||
               next.S("Token")=="" || next.S("Token")!=sample.S("Token"))return null;
            var item=SeatOf(next,rev+1);
            if(!item.Known() || !SameData(direct.P(groupName),item.At("Simulation."+groupName)) ||
               same(item) is not bool matches)return null;
            return new(rev+1,(began-at).Ticks,matches?"LaterMatchesPlayer":"LaterStillDiffers");
        }
        if(count>=0 && ids>=0 && ReadSiteSet(actor,key,0) is {} a && ReadSiteSet(v,key,1) is {} b &&
           ReadSiteSet(direct,key,2) is {} c && SiteProjectionGap(a,b,c) is {} gap){
            // These two rows describe a single roster difference. Keep their
            // original NativeRoster mismatch entries and append the clock once.
            var trail=Later("Settlements",later=>ReadSiteSet(later,key,0)?.Rows.SequenceEqual(b.Rows));
            var fields=new RosterClock(sequence,f,f+1,rev,(at-end).Ticks,a.Rows.Length,b.Rows.Length,c.Rows.Length,
                gap,null,trail);
            discrepancies[count]=discrepancies[count] with {Result="SimulationAgreesWithPlayer",Projection=a.Count,
                Shown=b.Count,Simulation=c.Count,RosterVersions=fields};
            discrepancies[ids]=discrepancies[ids] with {Result="SimulationAgreesWithPlayer",Projection=a.Signature,
                Shown=b.Signature,Simulation=c.Signature};
        }
        if(paired && sample.I("TravelReadback")==1 && actor.List("OwnArmies").Count()==v.P("Military").List("OwnArmies").Count()+1 &&
           ReadArmyList(v.P("Military"),key,1) is {} listed && ReadArmyList(direct,key,2) is {} forcesNow &&
           ExtraProjectedMembers(actor,v.P("Military"),key,listed,forcesNow) is {} repeated){
            var trace=Later("Armies",later=>group[rev+1].I("TravelReadback")!=1 ||
                !TravelRosterAgrees(later.P("Simulation"),key,listed) || ReadArmyList(later,key,0) is not {} rows?
                null:SameFormations(listed,rows));
            discrepancies[forces]=discrepancies[forces] with {RosterVersions=new(sequence,f,f+1,rev,(at-end).Ticks,
                listed.Rows.Length+1,listed.Rows.Length,forcesNow.Rows.Length,"ExtraProjectedFormationDuplicatesMembers",
                null,trace){Repetition=repeated}};
        }
        if(!army || ReadArmyList(actor,key,0) is not {} early || ReadArmyList(v.P("Military"),key,1) is not {} shown ||
           ReadArmyList(direct,key,2) is not {} current || ArmyAggregateEvidence(actor,v,early,shown,current) is not {} totals)return;
        var nextArmy=Later("Armies",later=>ReadArmyList(later,key,0) is not {} units?null:
            SameFormations(shown,units) && units.Strengths.All(k=>shown.Strengths.GetValueOrDefault(k.Key)==k.Value) &&
            later.P("CombatStrength").D()==totals.ListedStrength && later.I("TotalArmiesPopulation")==totals.ListedMembers);
        // Both aggregate mismatches remain NoDirectRule. Neither the new unit
        // nor agreement with a subsequent projection proves the missing total.
        discrepancies[strength]=discrepancies[strength] with{RosterVersions=new(sequence,f,f+1,rev,(at-end).Ticks,
            early.Rows.Length,shown.Rows.Length,current.Rows.Length,"OneMoreListedFormationAndMember",totals,nextArmy)};
    }
}
