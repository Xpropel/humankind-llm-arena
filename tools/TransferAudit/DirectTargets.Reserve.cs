using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Confirm the state of one selected, already positioned reserve. The order has no destination.
    // This does not attest to a tactical move, a dedicated deployment event, or delivered text.
    TargetAssessment ReserveAtEntry(ActionWitness w,SimulationWitness a,SimulationWitness b,J pre,J post,Check[] action)
    {
        const string cmd="battle_tactical",name="battle_command",order="OrderBattleUnitConfirmDeployment";
        const string phase="ContenderRound",op="deploy_reserve";
        var p=w.Parameters;var args=w.Args;var ticket=w.Primary;
        string battle=p.S("battleGuid"),actor=p.S("battleUnitGuid"),actionId=ticket.S("ActionId");
        var head=w.Before.P("Meta");var tail=w.After.P("Meta");
        static bool Id(J v)=>v.ValueKind==JsonValueKind.Number && v.TryGetUInt64(out var n) && n>0;
        static bool Is(J row,string key,bool flag)=>row.P(key).ValueKind==(flag?JsonValueKind.True:JsonValueKind.False);
        bool At(J i,string stage,int frame)=>i.S("Stage")==stage && i.I("SandboxFrame")==frame &&
            i.S("ActionId")==actionId && i.I("Turn")==w.T && i.I("Seat")==w.Seat &&
            i.S("ToolName")==name && i.S("ActionType")==cmd;
        bool grouped=p.S("target")!="reserve:"+actor;
        var initial=OneBattle(w.Before,battle).P("ViewerTurn").List("OwnReserves").ToArray();
        bool paired=initial.Length==2 && initial.Any(z=>z.List("Units").Skip(1).Any());
        var selected=paired?initial.Where(q=>q.List("Units").Any(u=>JoinedNumber(u)==actor)).ToArray():initial;
        string[] line=grouped && selected is [var source]
            ?source.List("Units").Select(JoinedNumber).ToArray():[];
        if(w.Kind!=cmd || w.Order!=order || p.S("operation")!=op || p.S("phase")!=phase ||
            !PositiveId(battle) || !PositiveId(actor) || args.S("battleId")!=battle || args.S("battleUnitId")!=actor ||
            args.S("action")!=op || args.EnumerateObject().Count()!=3 || p.EnumerateObject().Count()!=9 ||
            !UniqueKeys(p) || !UniqueKeys(args) || !UniqueKeys(ticket) ||
            grouped && (line.Length<2 || line[0]!=actor || !UniquePositive(line) || p.S("target")!="reserve:"+string.Join(",",line)) ||
            p.S("tileIndex")!="-1" || actionId=="" || ticket.S("ActionType")!=cmd || ticket.S("OrderType")!=order ||
            ticket.I("OutcomeKind")!=1 || !SuccessfulOrder(ticket) || ticket.P("ObservedBattleMove").Known() ||
            !At(pre,"pre_action",a.Frame) || !At(post,"post_settle",b.Frame) || pre.I("Seq")<0 || post.I("Seq")<=pre.I("Seq") ||
            paired && !PairedReserveOrder(w))
            return Unread("UnboundReserveOrder");

        bool Pass(IEnumerable<Check> list,string stage,string key,int frame)=>
            list.Where(z=>z.Stage==stage && z.Key==key && z.Turn==w.T && z.Seat==w.Seat && z.Round==w.Round)
                .Take(2).ToArray() is [var check] && check.Status=="Match" && check.Frame==frame &&
                (stage!="OrderBinding" || check.Expected=="1" && check.Seen=="1");
        if(!Pass(checks,"ChosenTool",name,-1) || !Pass(checks,"ArgumentSchema",name,a.Frame) ||
            !Pass(checks,"OrderBinding",name,-1) || !Pass(action,"ExecutionPair",cmd,w.Frame) ||
            !Pass(action,"ActionFrames",cmd,w.Frame) || !Pass(action,"OrderReceipt",cmd,-1) ||
            !Pass(action,"OrderReceipt",cmd+".Execution",w.Frame) ||
            !new[]{"Intent","OwnSide","Manual","PhaseBound","Unit","SameActor","Queue","Deployment"}
                .All(k=>Pass(action,"GameEffect",op+"."+k,w.Frame)))
            return Unread("UnboundReserveSelection");
        if(!WitnessPair(a,b,w.T,w.Seat,head.I("SandboxFrame"),w.Frame) || head.S("GameId")=="" ||
            head.S("LoadId")=="" || head.S("GameId")!=tail.S("GameId") || head.S("LoadId")!=tail.S("LoadId") ||
            !Id(head.P("EmpireGuid")) || !SameData(head.P("EmpireGuid"),tail.P("EmpireGuid")) ||
            head.S("BridgeVersion")=="" || head.S("BridgeVersion")!=tail.S("BridgeVersion") ||
            !IsReadyFlag(head,"WorldWrap") || !SameData(head.P("WorldWrap"),tail.P("WorldWrap")) ||
            head.I("SeatObservationSequence")<=0 || tail.I("SeatObservationSequence")<=head.I("SeatObservationSequence") ||
            Stamp(head,"CapturedAtUtc") is not {} before || Stamp(tail,"CapturedAtUtc") is not {} after || before>=after ||
            Stamp(b.Snapshot,"BeganUtc") is not {} start || start<=before || (long)a.Width*a.Height>int.MaxValue)
            return Unread("UnboundReserveClock");

        bool Endpoint(SimulationWitness sample,J view,bool deployed,out J row,out J shown,out J native,out string[] other)
        {
            row=shown=native=default;other=[];
            var m=view.P("Meta");var raw=sample.Actual;var snap=sample.Snapshot;
            int frame=sample.Frame,revision=snap.I("Revision"),seat=w.Seat;
            if(m.I("EmpireIndex")!=seat || m.I("Turn")!=w.T || m.I("SandboxFrame")!=frame ||
                !m.B("IsAlive") || m.P("WorldSeed").Known() || !HasRows(view,"UnavailableSections") ||
                view.List("UnavailableSections").Any() || m.I("WorldWidth")!=sample.Width || m.I("WorldHeight")!=sample.Height ||
                view.At("Economy.FixedPointScale").D()!=sample.Scale || !view.P("Map").B("HexTilesIncluded") ||
                snap.S("Game")!=m.S("GameId") || snap.S("Load")!=m.S("LoadId") || snap.I("Frame")!=frame ||
                snap.I("Turn")!=w.T || snap.I("One")!=sample.Scale || snap.I("Tiles")!=sample.Width*sample.Height ||
                CommandVersion(snap)!=1 || snap.I("BattleActionReadback")!=1 || raw.I("CommandReadback")!=1 ||
                raw.I("BattleActionReadback")!=1 || revision<0 || Stamp(snap,"BeganUtc") is not {} began ||
                Stamp(snap,"Utc") is not {} finished || finished<began || !revisions.TryGetValue((w.T,frame),out var group) ||
                revision>=group.Count || RevisionFor(group,Stamp(m,"CapturedAtUtc"))!=revision ||
                !group[revision].Equals(snap) && group[revision].GetRawText()!=snap.GetRawText() ||
                snap.List("Seats").Where(v=>v.I("Seat")==seat).Take(2).ToArray() is not [var published] ||
                !published.P("Simulation").Known() || published.P("Simulation").GetRawText()!=raw.GetRawText() ||
                !Digest(raw.GetRawText()).Same(sample.NativeSha256))return false;
            var actual=Identified(raw,"Battles",battle);var ctl=actual.P("Controls");
            var visible=view.P("Military").List("ActiveBattles").ToArray();
            if(visible.Where(x=>x.P("BattleGuid").Value()==battle).Take(2).ToArray() is not [var fight] ||
                raw.List("Battles").SelectMany(x=>x.List("Units")).Count(x=>x.P("Id").Value()==actor)!=1 ||
                visible.SelectMany(x=>x.P("Report").List("Units")).Count(x=>x.I("EmpireIndex")==seat &&
                    x.P("BattleUnitGuid").Value()==actor)!=1)return false;
            var own=fight.P("ViewerTurn");var report=fight.P("Report");
            string role=actual.S("Role");int round=actual.I("Round"),turn=ctl.I("Turn");
            if(!Id(actual.P("Id")) || !Id(fight.P("BattleGuid")) || !OwnCommandState(actual,ctl,seat) ||
                !Is(ctl,"Automatic",false) || !ctl.B("Acting") || !ctl.B("Confirmation") || !ctl.B("Deployment") ||
                ctl.I("EndRoundCount")<0 || ctl.I("EndRoundCount")!=report.I("OwnEndRoundCount") ||
                actual.S("State")!=phase || fight.S("BattleState")!=phase || own.S("BattleState")!=phase ||
                report.S("SimulationBattleState")!=phase || !report.B("Available") || !Is(fight,"IsFinished",false) ||
                fight.I("EmpirePlayingIndex")!=seat || fight.I("ArenaSize")<1 || fight.I("AttackerEmpireIndex")<0 ||
                fight.I("DefenderEmpireIndex")<0 || fight.I("AttackerEmpireIndex")==fight.I("DefenderEmpireIndex") ||
                fight.I(role+"EmpireIndex")!=seat || own.S("OwnGroupRole")!=role || own.S("ViewerRole")!=role ||
                own.I("EmpireIndex")!=seat || !own.B("OwnContenderVerified") || !own.B("PlayerControlEnabled") ||
                !Is(own,"ForceAIControl",false) || !Is(own,"AutoDeploy",false) || !own.B("DeploymentReady") ||
                !own.B("OwnConfirmationReady") || turn!=own.I("CurrentTurn") || ctl.P("Turn").Value()!=p.S("battleTurn") ||
                round<0 || actual.P("Round").Value()!=p.S("round") || fight.I("CurrentRound")!=round ||
                report.I("RoundCount")!=round || actual.I("MaxRound")<=round || actual.I("MaxRound")!=fight.I("MaximumRoundCount"))
                return false;
            var participant=Identified(actual,"Units",actor);
            if(report.List("Units").Where(u=>u.P("BattleUnitGuid").Value()==actor).Take(2).ToArray() is not [var u] ||
                !Id(participant.P("Id")) || !Id(u.P("BattleUnitGuid")) || !Id(u.P("UnitGuid")) || !Id(u.P("ArmyGuid")) ||
                u.I("EmpireIndex")!=seat || !u.B("IsVisibleToViewer") || !Is(u,"IsDead",false) || !Is(u,"IsUndeployed",!deployed) ||
                !u.P("ViewerTurn").Known() || u.S("DefinitionName")=="" ||
                participant.S("State")!=(deployed?"Deployed":"Deploying") || u.S("BattleUnitState")!=participant.S("State") ||
                participant.I("UnitHealth")<=0 || participant.I("UnitHealth")>sample.Scale ||
                u.P("HealthRatio").D()!=participant.I("UnitHealth")/(decimal)sample.Scale)return false;
            string baseUnit=u.P("UnitGuid").Value(),army=u.P("ArmyGuid").Value();
            var roster=Identified(raw,"Armies",army);
            if(!Id(roster.P("Id")) || roster.List("Units").Count(z=>Id(z) && z.Value()==baseUnit)!=1 ||
                raw.List("Armies").SelectMany(z=>z.List("Units")).Count(z=>z.Value()==baseUnit)!=1 ||
                report.List("Units").Count(z=>z.I("EmpireIndex")==seat && z.P("UnitGuid").Value()==baseUnit)!=1)return false;

            int tile=TileOf(participant,sample);
            if(tile<0 || u.I("TileIndex")!=tile || u.P("TileIndex").Value()!=p.S("from") ||
                u.I("Column")!=tile%sample.Width || u.I("Row")!=tile/sample.Width ||
                own.List("VisibleArenaTiles").Count(i=>i.D()==tile)!=1 || !HasRows(own,"BattleSightOnly") ||
                own.List("BattleSightOnly").Any(i=>i.D()==tile) ||
                view.P("Map").List("ExploredHexTiles").Where(x=>x.I("TileIndex")==tile).Take(2).ToArray() is not [var cell] ||
                cell.I("Column")!=u.I("Column") || cell.I("Row")!=u.I("Row") || cell.S("VisibilityState")!="LiveVisible" ||
                !HasRows(fight,"BattleUnits") || fight.List("BattleUnits").Count(v=>v.B("IsVisibleToViewer") &&
                    !v.B("IsDead") && v.I("TileIndex")==tile)!=(deployed?1:0) ||
                !own.B("OwnReserveQueuesComplete") || !HasRows(own,"OwnReserves"))return false;

            var queues=new HashSet<string>();
            if(paired){
                if(!PairedReserveEntry(sample,view,published,fight,actual,initial,actor,p.S("target"),
                        deployed,queues,out other))return false;
            }
            else if(grouped){
                if(!ObservedReserveHead(sample,fight,actual,roster,line,deployed,tile,out other))return false;
                foreach(string id in line.Skip(deployed?1:0))queues.Add(id);
            }
            else foreach(var q in own.List("OwnReserves")){
                if(q.List("Units").ToArray() is not [var unique] || !Id(unique) || !queues.Add(unique.Value()) ||
                    !q.B("EntryAvailable") || q.List("Reorderable").ToArray() is not [var move] ||
                    !Id(move) || move.Value()!=unique.Value())return false;
            }
            var undeployed=report.List("Units").Where(v=>v.I("EmpireIndex")==seat && !v.B("IsDead") &&
                v.S("BattleUnitState") is "Reserve" or "Deploying").Select(v=>v.P("BattleUnitGuid").Value()).Order();
            if(!queues.Order().SequenceEqual(undeployed) || queues.Contains(actor)==deployed)return false;
            if(!grouped && !paired){queues.Remove(actor);other=queues.Order().ToArray();}
            if(deployed){
                if(BattleActionPair(view,raw,actual,participant,w.T,seat,frame) is not {R:0,B:0,SeenR:0,SeenB:0})return false;
            }else if(participant.P("Actions").ValueKind!=JsonValueKind.Null ||
                fight.List("BattleUnits").Any(v=>v.P("OwnBattleUnitGuid").Value()==actor))return false;
            row=u;shown=fight;native=actual;return true;
        }
        if(!Endpoint(a,w.Before,false,out var left,out var old,out var first,out var qa) ||
            !Endpoint(b,w.After,true,out var right,out var now,out var last,out var qb) || !qa.SequenceEqual(qb) ||
            !SameData(left.P("UnitGuid"),right.P("UnitGuid")) || !SameData(left.P("ArmyGuid"),right.P("ArmyGuid")) ||
            left.S("DefinitionName")!=right.S("DefinitionName") || left.P("HealthRatio").D()!=right.P("HealthRatio").D() ||
            old.I("AttackerEmpireIndex")!=now.I("AttackerEmpireIndex") || old.I("DefenderEmpireIndex")!=now.I("DefenderEmpireIndex") ||
            old.I("ArenaSize")!=now.I("ArenaSize") || first.I("MaxRound")!=last.I("MaxRound") ||
            !SameData(first.P("Controls"),last.P("Controls")))return Unread("NoSingleReserveEntry");
        var previous=first.List("Units").ToArray();var current=last.List("Units").ToArray();
        if(previous.Length!=current.Length || !UniquePositive(previous.Select(v=>v.P("Id").Value())) ||
            !UniquePositive(current.Select(v=>v.P("Id").Value())) ||
            previous.Any(v=>v.P("Id").Value()!=actor && !SameData(v,Identified(last,"Units",v.P("Id").Value()))))
            return Unread("OtherReserveChanges");
        if(paired)return Observed(true,grouped?"OwnReserveHeadDeployedWithOtherQueue":"OwnReserveSingleDeployedWithOtherQueue");
        return Observed(true,grouped?"OwnReserveHeadDeployedAtSharedEntry":"OwnReserveDeployedAtEntry");
    }
}
