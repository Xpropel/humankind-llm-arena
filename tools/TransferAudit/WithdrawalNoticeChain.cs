using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Internal comparison key only. Do not serialize the report handle, scope or notice.
    sealed record ExitScope(int Turn,int Seat,string Game,string Load,string Empire,string Token,int Process,
        int W,int H,int Scale,bool Wrap,int Phase=1);
    sealed record ExitPin(ExitScope Scope,string Battle,int Notice,int Loss,int Members,string Handle,string State,
        WakeReportSeal? Seal=null);
    sealed record ExitPoint(int Frame,int Obs,DateTimeOffset Captured,DateTimeOffset Began,DateTimeOffset End,
        int Revision,string Simulation,string View);
    sealed record ExitLeg(ExitPin Key,int Source,int Round,int SignedReceiver,string Action,string Receipt,
        ExitPoint Start,ExitPoint End,bool Dismiss);
    readonly List<ExitLeg> exitLegs=[];

    static ExitPoint? ExitReading(J view,SimulationWitness read,string hash,ExitScope scope,
        IReadOnlyDictionary<(int,int),List<J>> revisions)
    {
        var m=view.P("Meta");var root=read.Snapshot;var sim=read.Actual;int rev=root.I("Revision");
        if(hash.Length!=64 || !hash.All(char.IsAsciiHexDigit) ||
           read.Turn!=scope.Turn || read.Viewer!=scope.Seat || read.Width!=scope.W || read.Height!=scope.H ||
           read.Scale!=scope.Scale || scope.Scale!=1000 || scope.W<=0 || scope.H<=0 ||
           m.I("Turn")!=scope.Turn || m.I("EmpireIndex")!=scope.Seat || !m.B("IsAlive") ||
           !WakeId(m.P("EmpireGuid")) || m.P("EmpireGuid").Value()!=scope.Empire ||
           m.S("GameId")!=scope.Game || m.S("LoadId")!=scope.Load || m.S("BridgeVersion")!="0.6.20" ||
           m.I("WorldWidth")!=scope.W || m.I("WorldHeight")!=scope.H ||
           !WakeFlag(m,"WorldWrap",scope.Wrap) || m.P("WorldSeed").Known() ||
           !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
           !HasRows(view.P("Military"),"ReportAcknowledgements") || !AllNotes(view) ||
           m.I("SandboxFrame")!=read.Frame || m.I("SeatObservationSequence")<=0 ||
           root.S("Token")!=scope.Token || root.I("Process")!=scope.Process ||
           root.S("Game")!=scope.Game || root.S("Load")!=scope.Load ||
           root.I("Turn")!=scope.Turn || root.I("Frame")!=read.Frame || root.I("DetailSchema")!=3 ||
           root.I("Tiles")!=(long)scope.W*scope.H || root.I("One")!=scope.Scale ||
           root.I("PersonalReadback")!=1 || sim.I("PersonalReadback")!=1 ||
           sim.I("Seat")!=scope.Seat || !PublishedAt(sim.I("Frame"),read.Frame) ||
           !HasRows(sim,"Aftermath") || !UniqueKeys(sim) ||
           root.List("Seats").Where(x=>x.I("Seat")==scope.Seat).ToArray() is not [var actor] ||
           !actor.B("IsAlive") || actor.P("Simulation").ValueKind!=JsonValueKind.Object ||
           !Digest(actor.P("Simulation").GetRawText()).Same(read.NativeSha256) ||
           !Digest(sim.GetRawText()).Same(read.NativeSha256) ||
           Stamp(m,"CapturedAtUtc") is not {} seen || Stamp(root,"BeganUtc") is not {} began ||
           Stamp(root,"Utc") is not {} ended || began>ended || ended>seen ||
           !revisions.TryGetValue((scope.Turn,read.Frame),out var group) ||
           rev<0 || rev>=group.Count || RevisionFor(group,seen)!=rev ||
           group[rev].GetRawText()!=root.GetRawText())return null;
        return new(read.Frame,m.I("SeatObservationSequence"),seen,began,ended,rev,read.NativeSha256,hash);
    }

    // All readings are from this participant. The simulation channel supplies
    // the notification identity, state and rounds. The outcome is player-reported.
    static bool ExitNotice(J view,J sim,ExitPin key,bool dismissed)
    {
        int seat=key.Scope.Seat,t=key.Scope.Turn,number=key.Notice;
        string status=dismissed?"Dismissed":key.State;
        if(!AllNotes(view) || !HasRows(view.P("Military"),"ReportAcknowledgements") ||
           view.P("EventsAndNotifications").List("RecentNotifications").Where(x=>x.I("NotificationId")==number ||
              x.At("Fields.BattleGUID").Value()==key.Battle || x.At("Payload.BattleGUID").Value()==key.Battle)
                .Take(2).ToArray() is not [var note] ||
           !UniqueKeys(note) || note.S("DataType")!="BattleAftermathNotificationData" ||
           note.S("Category")!="BattleAftermath" || note.S("Channel")!="Warfare" ||
           note.S("Status")!=status || note.I("ViewerEmpireIndex")!=seat || note.I("NotificationId")!=number ||
           note.I("FirstSeenTurn")!=t || note.I("ObservedAtTurn")!=t || !note.B("IsNewThisTurn") ||
           note.I("ParticipantVerdictNotificationId")!=key.Loss || key.Loss<0 || number<=key.Loss ||
           string.IsNullOrWhiteSpace(note.S("Flags")) || note.S("Flags").Contains("Obsolete",StringComparison.Ordinal) ||
           !WakeId(note.At("Payload.BattleGUID")) || note.At("Payload.BattleGUID").Value()!=key.Battle ||
           note.P("Fields").S("BattleGUID")!=key.Battle || key.Members<=0)return false;
        var fields=note.P("Fields");var payload=note.P("Payload");
        bool Count(string k,int n)=>fields.S(k)==n.ToString(System.Globalization.CultureInfo.InvariantCulture) && payload.I(k)==n;
        bool Label(string k,string name)=>fields.S(k)==name && payload.S(k)==name;
        if(!Label("OwnGroupRole","Defender") || !Label("VictoryType","Retreat") || !Label("DefenderResult","Defeat") ||
           !Count("DefenderEmpireIndex",seat) || !Count("NumberOfRounds",0) || !Count("DefenderUnits",key.Members) ||
           !Count("DefenderDeadUnits",0) || fields.P("AttackerResult").Known() || payload.P("AttackerResult").Known() ||
           new[]{"WasSiege","WasAmbush"}.Any(k=>fields.S(k)!="False" || !WakeFlag(payload,k,false)))return false;
        var notices=view.P("EventsAndNotifications").List("RecentNotifications").ToArray();
        if(notices.Count(n=>n.I("ParticipantVerdictNotificationId")==key.Loss)!=1 ||
           notices.Where(n=>n.I("NotificationId")==key.Loss).Take(2).ToArray() is not [var lost] ||
           !UniqueKeys(lost) || lost.S("Category")!="BattleLost" || lost.S("DataType")!="BattleLostNotificationData" ||
           lost.I("ViewerEmpireIndex")!=seat || lost.I("FirstSeenTurn")!=t || lost.I("ObservedAtTurn")!=t ||
           lost.P("Fields").S("IsRetreat")!="True" || !lost.P("Payload").B("IsRetreat") ||
           lost.At("Fields.BattleGUID").Known() || lost.At("Payload.BattleGUID").Known())return false;
        var offered=view.P("Military").List("ReportAcknowledgements").ToArray();
        // Keep the original participant pair unique across both later captures.
        // BattlePin.Current and Dismissed do not accept mixed pins or an active deletion lock.
        if(key.Scope.Phase>1 && (!lost.B("IsNewThisTurn") || lost.P("ParticipantVerdictNotificationId").Known() ||
            lost.P("Turn").Known() && lost.I("Turn")!=t || note.P("Turn").Known() && note.I("Turn")!=t ||
            notices.Any(n=>n.I("ParticipantVerdictNotificationId")==number) ||
            offered.Any(p=>p.ValueKind!=JsonValueKind.Object) ||
            dismissed && note.S("Flags").Split(new[]{'|',',',' '},StringSplitOptions.RemoveEmptyEntries).Contains("DeletionLock")))
            return false;
        var pins=offered.Where(x=>x.S("ReportId")==key.Handle ||
            x.P("ResultBattleGuid").Value()==key.Battle).Take(2).ToArray();
        if(dismissed ? pins.Length!=0 : pins is not [var pin] || !CurrentPin(pin,seat,t) ||
           key.Scope.Phase>1 && (!WakeId(pin.P("ResultBattleGuid")) || pin.P("TileIndex").Known()) ||
           pin.S("Action")!="ack_battle_aftermath" || pin.S("ReportId")!=key.Handle ||
           pin.P("ResultBattleGuid").Value()!=key.Battle || pin.S("Phase")!=status)return false;
        return sim.I("Seat")==seat && sim.I("PersonalReadback")==1 &&
            sim.List("Aftermath").Where(x=>x.P("Battle").Value()==key.Battle || x.I("Notice")==number)
                .Take(2).ToArray() is [var result] && result.I("Viewer")==seat && result.B("Contender") &&
            (key.Scope.Phase==1 ? WholeObject(result,7) : WakeNoticeShape(result,note,lost,key,dismissed)) &&
            WakeId(result.P("Battle")) && result.P("Battle").Value()==key.Battle && result.I("Notice")==number &&
            result.I("Rounds")==0 && result.S("State")==status && WakeFlag(result,"Obsolete",false);
    }

    // Shared preconditions are order, sidecar, paired views and the existing independent result.
    // Neither the side table nor the later command is an input to DirectResult or CheckValue.
    static ExitLeg? ExitRead(ActionWitness w,J row,J tool,TargetAssessment value,
        SimulationWitness a,SimulationWitness b,IReadOnlyDictionary<(int,int),List<J>> timeline,int receiver)
    {
        bool ack=w.Kind=="ack_battle_aftermath";
        int source=tool.I("ProviderCallSequence");
        string call=row.S("ActionId"),receipt=row.S("ReceiptId"),message=row.S("VerificationMessage");
        var left=w.Before.P("Meta");var right=w.After.P("Meta");
        bool wake=w.Phase>1;
        string phase=wake?"WakeUp":"Interactive";
        if(w.Phase<=0 || row.S("PhaseKind")!=phase || w.Round<=0 || w.Seat is <0 or >3 ||
           tool.P("PhaseKind").Known() && tool.S("PhaseKind")!=phase ||
           wake && (row.I("SubPhase")!=(w.Phase-1L)*20+w.Round ||
               tool.P("SubPhaseIndex").ValueKind!=JsonValueKind.Undefined && tool.I("SubPhaseIndex")!=w.Phase ||
               tool.P("PhaseKind").ValueKind!=JsonValueKind.Undefined && tool.S("PhaseKind")!=phase ||
               !WakeExitSignature(w,tool,message,ack)) ||
           w.Kind!=(ack?"ack_battle_aftermath":"retreat_battle") ||
           w.Order!=(ack?"OrderChangeNotificationStatus":"OrderBattleRetreat") ||
           call!=tool.S("ToolCallId") || !OwnSingleActionBound(w,row,tool,0,1,ack?"acknowledge_report":"battle_command") ||
           !DraftCancellationClock(tool,w.Before,w.After) || !WholeObject(w.Args,ack?1:2) ||
           !WholeObject(w.Parameters,1) || !SuccessfulOrder(row) || !SuccessfulOrder(w.Primary) ||
           !UniqueKeys(w.Primary) || w.Primary.I("OutcomeKind")!=1 || w.Primary.S("ActionType")!=w.Kind ||
           w.Primary.S("OrderType")!=w.Order || w.Primary.S("VerificationMessage")!=message ||
           w.Primary.EnumerateObject().Any(x=>x.Value.Known() &&
              (x.Name.StartsWith("Observed",StringComparison.Ordinal) || x.Name.StartsWith("Submitted",StringComparison.Ordinal) ||
               x.Name is "EngagementReceipt" or "PathResultStatus")) ||
           a.NativeSha256!=value.NativeBefore || b.NativeSha256!=value.NativeAfter ||
           value.Pre is not {Length:64} pre || value.Post is not {Length:64} post || pre.Same(post) ||
           !WitnessPair(a,b,w.T,w.Seat,left.I("SandboxFrame"),w.Frame) || right.I("SandboxFrame")!=w.Frame ||
           a.Snapshot.I("Process")<=0 || a.Snapshot.S("Token")=="" || left.S("GameId")=="" || left.S("LoadId")=="")
            return null;
        var scope=new ExitScope(w.T,w.Seat,left.S("GameId"),left.S("LoadId"),left.P("EmpireGuid").Value(),
            a.Snapshot.S("Token"),a.Snapshot.I("Process"),a.Width,a.Height,a.Scale,left.B("WorldWrap"),w.Phase);
        if(ExitReading(w.Before,a,pre,scope,timeline) is not {} start ||
           ExitReading(w.After,b,post,scope,timeline) is not {} finish || start.Captured>=finish.Began)return null;
        string battle;
        if(ack){
            string token=w.Parameters.S("reportId");
            if(value is not {State:"Match",Evidence:"OwnAftermathNotification"} || token!=w.Args.S("reportId") ||
               PlayerDismissal(w.Before,w.After,token,w.Seat,w.T) is not {Rounds:0,Old:"None"} selected ||
               DismissalObserved(selected,a.Actual,b.Actual).State!="Match" ||
               message!="The same battle notification is now Dismissed. No battle orders were issued. [Stage=PinDismissed; DistinctFrom=OrderBattleResultAcknowledge,TurnRelease]")
                return null;
            battle=selected.Battle;
            bool Picked(string side,bool dismissed)=>tool.At("Observation."+side).List("Selections").ToArray() is [var pick] &&
                WholeObject(pick,6) && pick.S("ActionId")==call && WakeId(pick.P("Battle")) &&
                pick.P("Battle").Value()==selected.Battle && pick.I("ObservedAtTurn")==w.T && pick.B("SameNotification") &&
                WakeFlag(pick,"Pending",!dismissed) && pick.S("Status")==(dismissed?"Dismissed":"None");
            if(!Picked("Input",false) || !Picked("Returned",true))return null;
        }else{
            battle=w.Parameters.S("battleGuid");
            if(value is not {State:"Unavailable",Evidence:"NoRetainedContender"} || w.Delivery!=null || receiver<=source ||
               !PositiveId(battle) || w.Args.S("action")!="retreat" || w.Args.S("battleId")!=battle ||
               (wake ? value is not {OwnWithdrawalObservation:"OwnMemberMovedAndNativeRetreatDefeat",
                       WakeDefenseReadback:null,SingleDefenseReadback:null} :
                   message!=$"Your new battle report confirms withdrawal from battle {battle}. Own group Defender. Native result Defeat, Retreat. Reported rounds 0. [Stage=AftermathConfirmed; ReportPin=check_reports; AckOrder=separate; TurnRelease=separate]") ||
               w.Body!="SUCCESS: "+message || VerifiedBody(tool.P("Delivery"),w.Body)!=w.Body ||
               !ExitOrigin(w,tool,battle,a,b,timeline))return null;
        }
        var v=ack?w.Before:w.After;
        if(Pins(v,battle) is not [var pin] || Results(v,battle) is not [var note] || pin.S("ReportId").Length!=64 ||
           !pin.S("ReportId").All(char.IsAsciiHexDigit) || pin.S("Phase")!="None")return null;
        var key=new ExitPin(scope,battle,note.I("NotificationId"),note.I("ParticipantVerdictNotificationId"),
            note.P("Payload").I("DefenderUnits"),pin.S("ReportId"),pin.S("Phase"));
        if(wake){
            if(WakeSeal(v,ack?a.Actual:b.Actual,key) is not {} seal)return null;
            key=key with{Seal=seal};
        }
        if(!ExitNotice(v,ack?a.Actual:b.Actual,key,false) || ack && !ExitNotice(w.After,b.Actual,key,true))return null;
        return new(key with{Handle=Digest(key.Handle)},source,w.Round,ack?0:receiver,call,receipt,start,finish,ack);
    }

    static bool ExitOrigin(ActionWitness w,J tool,string id,SimulationWitness a,SimulationWitness b,
        IReadOnlyDictionary<(int,int),List<J>> timeline)
    {
        if(w.Before.P("Military").List("ActiveBattles").Take(2).ToArray() is not [var old] ||
           !WakeId(old.P("BattleGuid")) || old.P("BattleGuid").Value()!=id || old.I("DefenderEmpireIndex")!=w.Seat ||
           old.S("BattleType")!="Normal" || old.S("BattleState")!="Confirmation" || old.P("CurrentRound").D()!=-1 ||
           !WakeFlag(old,"DefenderConfirmationReady",false) || !WakeFlag(old,"IsAmbush",false) ||
           !WakeFlag(old,"IsFinished",false) || !old.P("Report").B("Available") ||
           old.At("Report.SimulationBattleState").Value()!="Confirmation" || old.At("Report.RoundCount").D()!=-1 ||
           !WakeSelection(w,tool,old,out var note,out int count))return false;
        var units=old.P("Report").List("Units").Where(x=>x.I("EmpireIndex")==w.Seat).ToArray();
        if(count<=0 || units.Length!=count ||
           units.Any(u=>!u.B("IsVisibleToViewer") || !WakeFlag(u,"IsDead",false) ||
              u.S("BattleUnitState")!="BeforeBattle" || !WakeId(u.P("BattleUnitGuid")) ||
              !WakeId(u.P("UnitGuid")) || u.P("HealthRatio").D() is not (>0 and <=1)) ||
           !UniquePositive(units.Select(u=>u.P("UnitGuid").Value())) ||
           !UniquePositive(units.Select(u=>u.P("BattleUnitGuid").Value())))return false;
        if(w.Phase>1)
            return units is [var subject] && WakeObservation(w.Before,a,timeline,id,note,units,false,out _) &&
                WakeRosterOrigin(w,tool,old,note,subject,a,b);
        return WakeObservation(w.Before,a,timeline,id,note,units,false,out _) &&
               WakeObservation(w.After,b,timeline,id,note,units,true,out _);
    }

    void ObserveExitPin(ActionWitness w,J row,J tool,TargetAssessment value,int receiver,J wakeNext=default)
    {
        if(value.Pre==null || value.Post==null || !directByView.TryGetValue(value.Pre,out var a) ||
           !directByView.TryGetValue(value.Post,out var b) ||
           !attemptLinks.TryGetValue(row,out var links) || links is not [{Slot:0,Count:1} link] ||
           link.Call!=tool.I("ProviderCallSequence") || link.Digest!=Digest(row.S("ReceiptId")) ||
           w.Kind=="retreat_battle" && link.State!="ExactToolBody" ||
           orders.Count(x=>x.I("Turn")==w.T && x.I("EmpireIndex")==w.Seat &&
              (x.S("ActionId")==row.S("ActionId") || x.S("ReceiptId")==row.S("ReceiptId") ||
               x.S("ToolCallId")==row.S("ToolCallId")))!=1)return;
        if(w.Phase>1 && !WakeExitBatch(w,tool,receiver,calls,tools,SignPassage,m.P("RedactedConfig"),wakeNext))return;
        if(ExitRead(w,row,tool,value,a,b,revisions,receiver) is {} leg)exitLegs.Add(leg);
    }

    static bool ExitLinked(ExitLeg a,ExitLeg b,IEnumerable<J> orders)
    {
        if(a.Dismiss || !b.Dismiss || a.Key!=b.Key || a.Source<=0 || a.Source>=b.Source ||
           a.SignedReceiver!=b.Source || a.Round+1!=b.Round || a.Receipt==b.Receipt || a.Action==b.Action)return false;
        var x=a.End;var y=b.Start;
        // Exact reuse, a fresh player read of the same native revision, or a later, separate native reading.
        bool later=x.Obs<y.Obs && x.Captured<y.Captured && !x.View.Same(y.View);
        // A wake handoff must be a fresh, immediately adjacent player capture of this very sample.
        if(a.Key.Scope.Phase>1 && (a.Key.Seal==null || !later || y.Obs!=x.Obs+1L || y.Frame!=x.Frame))return false;
        if(x!=y && !(later && (x.Frame==y.Frame && x.Revision==y.Revision && x.Began==y.Began &&
            x.End==y.End && x.Simulation.Same(y.Simulation) || x.Frame<y.Frame && x.Captured<y.Began)))return false;
        var relative=orders.Where(o=>o.I("Turn")==a.Key.Scope.Turn && o.I("EmpireIndex")==a.Key.Scope.Seat &&
            (o.P("Parameters").S("battleGuid")==a.Key.Battle ||
             o.P("Parameters").S("reportId") is {Length:64} pin && Digest(pin)==a.Key.Handle)).Take(3).ToArray();
        bool Is(J o,ExitLeg d)=>o.S("ActionId")==d.Action && o.S("ReceiptId")==d.Receipt &&
            o.S("ActionType")==(d.Dismiss?"ack_battle_aftermath":"retreat_battle");
        return relative.Length==2 && relative.Count(o=>Is(o,a))==1 && relative.Count(o=>Is(o,b))==1;
    }

    static object ExitPinHistory(IReadOnlyList<(Outcome Order,TargetAssessment Evidence)> directTargets,
        IReadOnlyList<ExitLeg> exitLegs,IReadOnlySet<int> transitProviders,IEnumerable<J> orders)
    {
        var rows=new List<object>();
        foreach(var entry in directTargets.Where(x=>x.Order.Action=="retreat_battle" &&
            x.Evidence is {State:"Unavailable",Evidence:"NoRetainedContender"})){
            var o=entry.Order;
            bool Same(ExitLeg leg,Outcome y)=>y.Sequence==leg.Source && y.Ordinal==0 &&
                y.Round==leg.Round && y.Turn==leg.Key.Scope.Turn && y.Seat==leg.Key.Scope.Seat &&
                y.InputFrame==leg.Start.Frame && y.Frame==leg.End.Frame && y.Acknowledged=="Match" &&
                y.State=="Match" && y.NativePaired && y.Issues==0 &&
                y.Before is {Clock:"AsOf",SimulationAligned:true} && y.After is {Clock:"AsOf",SimulationAligned:true};
            var matches=exitLegs.Where(x=>!x.Dismiss && Same(x,o)).Take(2).ToArray();
            ExitLeg? linked=null;
            bool report=false,ack=false;
            if(matches is [var start] && FullyReturned(o) && transitProviders.Contains(start.Source) &&
               transitProviders.Contains(start.SignedReceiver)){
                report=true;
                if(exitLegs.Where(y=>y.Dismiss && y.Key==start.Key).Take(2).ToArray() is [var end] &&
                   directTargets.Count(d=>d.Order.Action=="ack_battle_aftermath" && Same(end,d.Order) &&
                       d.Evidence is {State:"Match",Evidence:"OwnAftermathNotification"})==1){
                    ack=true;
                    if(ExitLinked(start,end,orders))linked=end;
                }
            }
            rows.Add(new{o.Turn,o.Seat,o.Sequence,o.InputFrame,o.Frame,
                Original=entry.Evidence.Evidence,OriginalReadback=entry.Evidence.OwnWithdrawalObservation,
                SignedOwnReportWithNewNativeNotice=report,SameKeyDismissalCandidate=ack,
                Relation=linked==null?"Unverified":"SignedOwnReportThenSameNativeNotificationDismissed",
                DismissalCall=linked?.Source,BeforeDismissal=linked?.Start.Frame,AfterDismissal=linked?.End.Frame});
        }
        return new{DiagnosticOnly=true,NewTargetCredit=0,NewReceiptCredit=0,
            Scope="Only the participant notice and its later dismissal. Retreat and Defeat are player report fields. No order attribution, movement, other seat or dismissal receipt inferred.",Rows=rows};
    }
}
