using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // This report is downstream of all checks. Never call ReferenceFor or ReadView
    // here: both record additional checks. Neither a different observation nor
    // membership in the AI list establishes what the player's panel contained.
    sealed record EmpireRosterCount(long Observation,int Armies,int Squadrons,int Members);
    sealed record EmpireRosterBracket(EmpireRosterCount Opening,EmpireRosterCount PreAction);
    sealed record EmpirePanelDifference(int Turn,int Seat,int Round,int Frame,string State,
        int? Source=null,int? Receiver=null,long? PanelObservation=null,int? ObserverFormations=null,
        int? PanelArmies=null,EmpireRosterCount? ExactRoster=null,EmpireRosterBracket? SameFrameBracket=null)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public EmpireArmyContext? SimulationContext {get;init;}
    }
    sealed record EmpireCountInput(int Source,int Receiver,RetiredStamp Clock,int Armies,int Cities,int Settlements);
    sealed record EmpireFormation(int Tile,int Territory,HashSet<ulong> Members);
    sealed record EmpireRosterSource(ScopeRoster Map,Dictionary<ulong,EmpireFormation> Rows,J Simulation);

    object EmpireSquadronReport(Func<J,J> request,Func<string,int,int,int,string,bool,J> read)
    {
        var rows=new List<EmpirePanelDifference>();
        foreach(var gap in checks.Where(x=>x.Stage=="PanelInput" && x.Key=="empire.OwnArmies" && x.Status=="Mismatch")){
            var result=new EmpirePanelDifference(gap.Turn,gap.Seat,gap.Round,gap.Frame,"Unverified");
            try{
                if(!live && !preparation && EmpirePanelInput(gap,request) is {} panel &&
                   EmpireNativeRoster(gap,panel) is {} native){
                    result=result with{State="UnverifiedPlayerScope",Source=panel.Source,Receiver=panel.Receiver,
                        PanelObservation=panel.Clock.Observation,ObserverFormations=native.Rows.Count,PanelArmies=panel.Armies};
                    result=EmpirePanelPages(result,panel,native,read);
                    if(result.State=="ExactPlayerPageMissing" && EmpireArmyPartition(panel,native) is {} other){
                        var counts=new EmpireArmyContext(native.Simulation.I("Frame"),panel.Armies,other.Count);
                        result=result with{SimulationContext=counts};
                        // Keep the independent comparison even if an optional page cannot be decoded.
                        var pair=EmpireCrossFrameRosters(result,panel,native,other,read);
                        if(pair!=null)result=result with{SimulationContext=counts with{CrossFrameRosters=pair}};
                    }
                }
            }catch(Exception ex) when(ex is InvalidDataException or IOException or JsonException or InvalidOperationException
                or FormatException or ArgumentException or OverflowException or UnauthorizedAccessException){
                // A failed optional reread supplies no additional evidence.
            }
            rows.Add(result);
        }
        return new{Schema=1,DiagnosticOnly=true,ScoreCredit=0,DeliveryCredit=0,
            Scope="PanelInput mismatches retained. The observer AI list is checked against the player's separate army and squadron rosters by formation ID, tile, territory and member IDs. "+
                (rows.Any(x=>x.SimulationContext!=null)
                    ?"Only rows with SimulationContext include a separate simulation roster comparison. Adjacent observations are context only. "
                    :"The simulation frame is a clock check only. Same-frame adjacent observations are context only. ")+
                "They cannot establish the roster at the missing observation.",
            RawMismatches=rows.Count,ExactRosterMatches=rows.Count(x=>x.ExactRoster!=null),
            BracketOnly=rows.Count(x=>x.SameFrameBracket!=null),Rows=rows};
    }

    // A Check has no tool ID or subphase. Refuse ambiguous joins, even when
    // two panels report the same number or one is from a different frame.
    EmpireCountInput? EmpirePanelInput(Check gap,Func<J,J> request)
    {
        int t=gap.Turn,e=gap.Seat,r=gap.Round,f=gap.Frame;
        if(t<1 || e is <0 or >3 || r<1 || f<0 || !expectedPlayers.Contains((t,e)) ||
           string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load))return null;
        var facts=checks.Where(x=>x.Stage=="PanelInput" && x.Turn==t && x.Seat==e && x.Round==r).ToArray();
        if(facts.Where(x=>x.Key=="empire.OwnArmies").ToArray() is not [var one] || one!=gap ||
           facts.Where(x=>x.Key=="empire.Frame").ToArray() is not [{Status:"Match"} stamp] ||
           stamp.Frame!=f || stamp.Expected!=$"T{t} E{e} F{f}" || stamp.Seen!=stamp.Expected)return null;
        var local=tools.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==e).ToArray();
        var panels=local.Where(x=>x.S("ToolName")=="view_panel" &&
            (x.I("Round")==r || x.At("Delivery.InputFrame").D()==f) &&
            (x.S("TargetKey").Same("empire") || Parse(x.S("ArgumentsJson")).S("tab").Same("empire"))).ToArray();
        if(panels is not [var tool] || tool.S("TargetKey")!="empire" || tool.I("Round")!=r ||
           !DecisionKeys(tool) || !UniqueKeys(tool))return null;
        var args=Parse(tool.S("ArgumentsJson"));var d=tool.P("Delivery");
        if(!WholeObject(args,1) || args.S("tab")!="empire" || !DecisionKeys(d) || d.P("PanelAlert").Known() ||
           CivicPanelClock(d,"Input") is not {} clock || clock.Frame!=f || !ResearchToolBound(tool,clock,clock,0))return null;
        int seq=tool.I("ProviderCallSequence");string key=tool.S("ToolCallId");
        var stream=calls.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==e).OrderBy(x=>x.I("CallSequence")).ToArray();
        int slot=Array.FindIndex(stream,x=>x.I("CallSequence")==seq);
        if(slot<0 || slot+1>=stream.Length || local.Count(x=>x.S("ToolCallId")==key)!=1)return null;
        var first=stream[slot];var next=stream[slot+1];int receiver=next.I("CallSequence");
        bool ValidCall(J call,int round){
            int n=call.I("CallSequence");string hash=call.S("RequestSha256");
            return ProjectionKey(call,t,e,round) && DecisionRequest(call,n,t,e) && UpperDigest(hash) &&
                calls.Count(x=>x.S("RequestSha256").Same(hash))==1;
        }
        bool Ordered(J call,bool prior){
            if(!call.EnumerateObject().Any(DecisionName))return true;
            var h=call.P("DecisionView");
            return call.EnumerateObject().Count(DecisionName)==1 && h.I("Turn")==t && h.I("Seat")==e &&
                DecisionPoint(h) is {} point && DecisionUtc(call,"TimestampUtc") is {} done && point.Time<done &&
                (prior?DecisionOrdered(point,clock):DecisionOrdered(clock,point));
        }
        if(receiver<=seq || !ValidCall(first,r) || !ValidCall(next,r+1) || !Ordered(first,true) || !Ordered(next,false) ||
           DecisionUtc(first,"TimestampUtc") is not {} from || DecisionUtc(next,"TimestampUtc") is not {} to ||
           from>=to || clock.Time>=to)return null;
        var sent=request(first);var received=request(next);
        bool Envelope(J call,J doc)=>doc.ValueKind==K.Object && UniqueKeys(doc) && doc.P("stream").ValueKind==K.False &&
            doc.S("model")==call.S("ServedModel") && Digest(doc.GetRawText())==call.S("RequestSha256");
        var issued=tools.Where(x=>x.I("ProviderCallSequence")==seq).ToArray();
        if(!Envelope(first,sent) || !Envelope(next,received) || !CivicPanelMenu(first,sent,out var menu) ||
           !Binds(tool,t,e,r,first.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray(),menu) ||
           !ContiguousToolResults(received,issued,1))return null;
        var schemas=sent.List("tools").Where(x=>x.At("function.name").Value()=="view_panel").ToArray();
        if(schemas is not [var schema] || ContractStatus(schema.At("function.parameters"),args)!="Match")return null;
        var messages=received.List("messages").ToArray();
        if(messages.Where(x=>x.S("role")=="assistant").SelectMany(x=>x.List("tool_calls"))
              .Where(x=>x.S("id")==key).ToArray() is not [var echo] || !TypedEcho(echo,tool) ||
           messages.Where(x=>x.S("role")=="tool" && x.S("tool_call_id")==key).ToArray() is not [var msg] ||
           msg.P("name").Known() && msg.S("name")!="view_panel" ||
           VerifiedBody(d,msg.S("content")) is not {} body || PanelAnswer(tool,body,out _)!="AsRecorded")return null;
        // Only the signed prefix counts. No text search in a note, alert, later
        // tool, appended control footer or another page can supply the number.
        var lines=body.Replace("\r\n","\n",StringComparison.Ordinal).Split('\n');
        if(lines.Length<5 || lines.Any(x=>x.Contains('\r')) || lines[0]!=$"[Panel input T{t} E{e} F{f}]" ||
           lines[1]!="[Panel page 1/1]" || !lines[2].StartsWith($"## E{e} | Turn {t} | ",StringComparison.Ordinal) ||
           !lines[3].StartsWith("- IsAlive=True | EliminationCountdown = ",StringComparison.Ordinal) ||
           lines.Count(x=>x.StartsWith("- ControlledSettlements=",StringComparison.Ordinal))!=1 ||
           lines.Count(x=>x.Contains("OwnArmies=",StringComparison.Ordinal))!=1 ||
           lines.Skip(1).Any(x=>x.StartsWith("[Panel input ",StringComparison.Ordinal) ||
               x.StartsWith("[Player view ",StringComparison.Ordinal) || x.StartsWith("[Superseded ",StringComparison.Ordinal)))return null;
        static int Number(string s)=>int.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out int n)?n:-1;
        int settlements=Number(Match(lines[4],@"ControlledSettlements=(\d+)"));
        int cities=Number(Match(lines[4],@"ControlledCities=(\d+)"));
        int armies=Number(gap.Seen);
        if(armies<=0 || cities<0 || settlements<cities || gap.Seen!=armies.ToString(CultureInfo.InvariantCulture) ||
           lines[4]!=$"- ControlledSettlements={settlements} | ControlledCities={cities} (excludes captured cities) | OwnArmies={armies}")return null;
        return new(seq,receiver,clock,armies,cities,settlements);
    }

    static bool EmpireOwnedRow(J item,int seat)=>DecisionKeys(item) &&
        new[]{"OwnerEmpireIndex","EmpireIndex"}.All(k=>item.P(k).ValueKind==K.Undefined || item.I(k)==seat);

    EmpireRosterSource? EmpireNativeRoster(Check gap,EmpireCountInput panel)
    {
        int t=gap.Turn,e=gap.Seat,f=gap.Frame,w=m.I("WorldWidth"),h=m.I("WorldHeight");
        if(string.IsNullOrWhiteSpace(referenceToken) || !samples.TryGetValue((t,f),out var s) ||
           !revisions.TryGetValue((t,f),out var group) || group.Count!=1 || !group[0].Equals(s) ||
           RevisionFor(group,panel.Clock.Time)!=0 || s.I("Revision")!=0 || s.I("DetailSchema")!=3 ||
           DecisionUtc(s,"BeganUtc") is not {} began || DecisionUtc(s,"Utc") is not {} ended || began>ended ||
           !DecisionKeys(s) || s.S("Token")!=referenceToken || s.S("Game")!=game || s.S("Load")!=load ||
           s.I("Turn")!=t || s.I("Frame")!=f || w<=0 || h<=0 || s.I("Tiles")!=(long)w*h || s.I("One")<=0 ||
           !s.List("Seats").Select(x=>x.I("Seat")).Order().SequenceEqual([0,1,2,3]) ||
           s.List("Seats").Where(x=>x.I("Seat")==e).ToArray() is not [var seat] ||
           !DecisionKeys(seat) || !seat.B("IsAlive") || !DecisionKeys(seat.P("Simulation")) ||
           seat.P("Simulation").I("Seat")!=e || !PublishedAt(seat.P("Simulation").I("Frame"),f) ||
           !HasRows(seat,"OwnArmies"))return null;
        var scope=new ScopeRoster(e,w,h,s.I("One"));
        var rows=new Dictionary<ulong,EmpireFormation>();
        var all=new HashSet<ulong>();
        foreach(var x in seat.List("OwnArmies")){
            ulong id=RosterNumber(x.P("Id"));int tile=x.I("TileIndex"),territory=x.I("TerritoryIndex");
            if(!EmpireOwnedRow(x,e) || id==0 || !all.Add(id) || tile<0 || tile>=s.I("Tiles") || territory<0 ||
               (x.P("Column").ValueKind!=K.Undefined || x.P("Row").ValueKind!=K.Undefined) &&
               !RosterLocation(x,scope,false,out _) || !HasRows(x,"Members"))return null;
            var members=new HashSet<ulong>();
            foreach(var u in x.List("Members")){
                ulong unit=RosterNumber(u.P("Id"));
                if(!EmpireOwnedRow(u,e) || unit==0 || !all.Add(unit))return null;
                members.Add(unit);
            }
            if(members.Count==0)return null;
            rows.Add(id,new(tile,territory,members));
        }
        return rows.Count>panel.Armies && gap.Expected==rows.Count.ToString(CultureInfo.InvariantCulture)
            ?new(scope,rows,seat.P("Simulation")):null;
    }

    static EmpireRosterCount? EmpirePlayerRoster(J doc,EmpireRosterSource source,EmpireCountInput panel,RetiredStamp point,
        out HashSet<ulong> squadrons)
    {
        squadrons=[];
        var mil=doc.P("Military");var counts=doc.At("Economy.CityCounts");var meta=doc.P("Meta");int e=source.Map.Seat;
        if(!DecisionKeys(mil) || !DecisionKeys(doc.P("Economy")) || !DecisionKeys(counts) ||
           counts.I("Turn")!=meta.I("Turn") || counts.I("SandboxFrame")!=point.Frame || counts.I("ViewerEmpireIndex")!=e ||
           counts.I("ArmyCount")!=panel.Armies || counts.P("SettlementCount").D()!=panel.Settlements ||
           counts.P("CityCount").D()!=panel.Cities || !HasRows(mil,"OwnArmies") || !HasRows(mil,"OwnSquadrons") ||
           mil.I("OwnArmyCount")!=panel.Armies || mil.I("OwnArmiesTotalCount")!=panel.Armies ||
           mil.P("OwnArmies").GetArrayLength()!=panel.Armies ||
           mil.P("OwnSquadrons").GetArrayLength()!=source.Rows.Count-panel.Armies)return null;
        var seen=new HashSet<ulong>();int total=0;
        foreach(bool air in new[]{false,true}){
            foreach(var x in mil.List(air?"OwnSquadrons":"OwnArmies")){
                ulong id=RosterNumber(x.P(air?"SquadronGuid":"ArmyGuid"));
                var proof=air?x:x.P("OwnCondition");
                if(!DecisionKeys(x) || !DecisionKeys(proof) || !proof.B("OwnRosterVerified") ||
                   x.P(air?"ArmyGuid":"SquadronGuid").ValueKind!=K.Undefined ||
                   !seen.Add(id) || !source.Rows.TryGetValue(id,out var native) || x.I("OwnerEmpireIndex")!=e ||
                   !RosterLocation(x,source.Map,false,out int tile) || native.Tile!=tile ||
                   x.I("TerritoryIndex")!=native.Territory || !HasRows(x,"Units") ||
                   x.I(air?"UnitCount":"UnitsTotalCount")!=native.Members.Count)return null;
                if(air)squadrons.Add(id);
                var members=new HashSet<ulong>();
                foreach(var u in x.List("Units")){
                    ulong member=RosterNumber(u.P("UnitGuid"));
                    if(!EmpireOwnedRow(u,e) || !members.Add(member) || !native.Members.Contains(member))return null;
                }
                if(members.Count!=native.Members.Count)return null;
                total+=members.Count;
            }
        }
        return seen.Count==source.Rows.Count?new(point.Observation,panel.Armies,seen.Count-panel.Armies,total):null;
    }

    EmpirePanelDifference EmpirePanelPages(EmpirePanelDifference row,EmpireCountInput panel,EmpireRosterSource native,
        Func<string,int,int,int,string,bool,J> read)
    {
        int t=row.Turn,e=row.Seat,f=row.Frame;
        if(!openings.TryGetValue((t,e),out int first) || first<0 || first>f ||
           !signOpeningHashes.TryGetValue((t,e),out var origin) || !UpperDigest(origin.ToUpperInvariant()))return row;
        var clock=panel.Clock;
        var already=new Dictionary<long,(RetiredStamp Point,string Hash)>();
        bool Observe(RetiredStamp a,string hash){
            if(!DecisionOrdered(a,clock) && !DecisionOrdered(clock,a))return false;
            if(already.TryGetValue(a.Observation,out var other))return a==other.Point && hash.Same(other.Hash);
            already.Add(a.Observation,(a,hash));return true;
        }
        var opening=read($"turns/turn_{t:D4}/empire_{e}/human_view.json.gz",t,e,first,origin,true);
        ulong owner=RosterNumber(opening.At("Meta.EmpireGuid"));
        if(owner==0)return row;
        bool sawExact=false;
        EmpireRosterCount? exact=null,before=null,after=null;
        HashSet<ulong> firstAir=[],lastAir=[];
        bool Visit(J page,int frame,string hash,J index,bool start){
            var meta=page.P("Meta");
            if(!DecisionKeys(page) || !DecisionKeys(meta) || meta.S("GameId")!=game || meta.S("LoadId")!=load ||
               meta.I("Turn")!=t || meta.I("EmpireIndex")!=e || meta.I("SandboxFrame")!=frame ||
               RosterNumber(meta.P("EmpireGuid"))!=owner || meta.S("BridgeVersion")!="0.6.20" ||
               meta.I("WorldWidth")!=native.Map.Width || meta.I("WorldHeight")!=native.Map.Height ||
               !meta.B("IsAlive") || meta.P("WorldSeed").Known() || !HasRows(page,"UnavailableSections") ||
               page.List("UnavailableSections").Any() || CivicPanelClock(meta,"") is not {} a ||
               DecisionUtc(meta,"CapturedAtUtc")!=a.Time || !Observe(a,hash))return false;
            if(start){
                if(!DecisionOrdered(a,clock))return false;
            }else if(!EchoedProjectClock(index,a.Observation,a.Time) ||
                index.P("CapturedAtUtc").Known() && DecisionUtc(index,"CapturedAtUtc")!=a.Time)return false;
            if(a==clock){
                sawExact=true;
                exact=EmpirePlayerRoster(page,native,panel,a,out _);
            }else if(start && a.Frame==f && a.Observation==clock.Observation-1 && a.Time<clock.Time){
                before=EmpirePlayerRoster(page,native,panel,a,out firstAir);
            }else if(!start && a.Frame==f && a.Observation-1==clock.Observation &&
                index.S("Stage")=="pre_action" && a.Time>clock.Time){
                after=EmpirePlayerRoster(page,native,panel,a,out lastAir);
            }
            return true;
        }
        if(!Visit(opening,first,origin,default,true))return row;
        foreach(var image in decisionImages.Where(x=>x.Turn==t && x.Seat==e)){
            if(image.Clock is not {} a){
                if(image.Frame==f || image.Opening)return row;
                continue;
            }
            if(image.Owner!=owner || a.Frame!=image.Frame || !Observe(a,image.Digest))return row;
        }
        var bySeq=views.ToLookup(x=>x.I("Seq"));
        foreach(var index in views.Where(x=>x.I("Turn")==t && x.I("Seat")==e)){
            int frame=index.I("SandboxFrame");
            if(frame!=f){
                if(index.P("SeatObservationSequence").D()==clock.Observation ||
                   DecisionUtc(index,"CapturedAtUtc")==clock.Time)return row;
                continue;
            }
            int seq=index.I("Seq");string hash=index.S("Sha256");string rel=index.S("RelativePath");
            if(seq<=0 || bySeq[seq].Count()!=1 || !DecisionKeys(index) || string.IsNullOrWhiteSpace(rel) ||
               !UpperDigest(hash.ToUpperInvariant()) || !Visit(read(rel,t,e,f,hash,false),f,hash,index,false))return row;
        }
        var ordered=already.Values.OrderBy(x=>x.Point.Observation).ToArray();
        for(int i=1;i<ordered.Length;i++)if(!DecisionOrdered(ordered[i-1].Point,ordered[i].Point))return row;
        if(sawExact)return exact==null?row with{State="ExactRosterUnverified"}:
            row with{State="SeparateSquadronScope",ExactRoster=exact};
        if(already.ContainsKey(clock.Observation))return row;
        return row with{State="ExactPlayerPageMissing",SameFrameBracket=
            before!=null && after!=null && firstAir.SetEquals(lastAir)?new(before,after):null};
    }
}
