using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // R264 ExecuteTacticalOrder returns this filtered cursor failure before
    // constructing OrderBattleMoveAndAttack. A blank OrderType alone is inconclusive.
    const string MovementLimit="OutOfRoundMovement";
    const string CursorResponse="BattleCursorUnavailable";
    readonly HashSet<J> unsentBattleCursors=[];
    bool BattleCursorNotSent(J a)=>unsentBattleCursors.Contains(a) &&
        attemptLinks.TryGetValue(a,out var links) && links is [{Slot:0,Count:1,State:"ExactToolBody"}];

    static bool TacticalCursorTicket(J ticket,int frame)
    {
        static bool Absent(J item,params string[] fields)=>fields.All(k=>item.P(k).ValueKind==JsonValueKind.Null);
        return UniqueKeys(ticket) && ticket.S("ActionType")=="battle_tactical" && ticket.S("ActionId")!="" &&
            ticket.P("OrderType").ValueKind==JsonValueKind.String && ticket.S("OrderType")=="" &&
            ticket.S("OrderResponse")==CursorResponse && FieldFalse(ticket,"Succeeded") && FieldFalse(ticket,"IsTimeout") &&
            ticket.S("Message")==MovementLimit && frame>=0 && ticket.I("ValidationFrame")==frame &&
            Absent(ticket,"PostOrderResponse","PostOrderResponseValue","ValidationStatus","FailureCode",
                "VerificationMessage","PathResultStatus") &&
            !ticket.EnumerateObject().Any(k=>k.Value.Known() && (k.Name.StartsWith("Observed",StringComparison.Ordinal) ||
                k.Name is "EngagementReceipt" or "SubmittedTargetKind" or "SubmittedTargetTile" or "SubmittedVisibleSettlement")) &&
            ticket.List("ValidationReadings").ToArray() is [var reading] && WholeObject(reading,7) &&
            reading.S("Source")=="RequestBattleUnitActionAt.ActionFailureFlags" &&
            Absent(reading,"Accepted","OwnUnitId","ProviderEmpireIndex","Conditions","CampPrice") &&
            reading.List("Masks").ToArray() is [var mask] && WholeObject(mask,3) &&
            mask.S("EnumType")=="BattleAttackFailureFlags" && mask.S("MaskHex")=="0x100000" &&
            mask.List("Names").ToArray() is [var name] && name.ValueKind==JsonValueKind.String &&
            name.Value()==MovementLimit && SameData(ticket.P("EngineFailureFlags"),mask.P("Names"));
    }

    static bool CursorParticipant(J view,J p,int seat,int from,int to,out (string Unit,string Army,string Side) own)
    {
        own=default;
        var m=view.P("Meta");int width=m.I("WorldWidth");
        var b=OneBattle(view,p.S("battleGuid"));var t=b.P("ViewerTurn");var report=b.P("Report");
        var tiles=view.P("Map");
        bool Here(J x,int i)=>x.I("Column")==i%width && x.I("Row")==i/width;
        bool Visible(int tile)=>t.List("VisibleArenaTiles").Count(i=>i.D()==tile)==1 &&
            !t.List("BattleSightOnly").Any(i=>i.D()==tile) &&
            tiles.List("ExploredHexTiles").Where(h=>h.I("TileIndex")==tile).Take(2).ToArray() is [var h] &&
            Here(h,tile) && h.S("VisibilityState")=="LiveVisible";
        int owner=VisibleOwner(p);
        string side=t.S("OwnGroupRole");
        if(side is not ("Attacker" or "Defender") || t.S("ViewerRole")!=side ||
           b.I(side+"EmpireIndex")!=seat || b.I(side=="Defender"?"AttackerEmpireIndex":"DefenderEmpireIndex")!=owner ||
           owner<0 || owner==seat || b.I("ArenaSize")<=0 || b.I("EmpirePlayingIndex")!=seat ||
           !FieldFalse(b,"IsFinished") || b.S("BattleState")!="ContenderRound" ||
           t.S("BattleState")!=b.S("BattleState") || !t.B("RequireManualBattles") || !FieldFalse(t,"ForceAIControl") ||
           !t.B("PlayerControlEnabled") || !t.B("OwnContenderVerified") || t.I("EmpireIndex")!=seat ||
           t.I("CurrentTurn")<0 || p.S("battleTurn")!=t.I("CurrentTurn").ToString() ||
           b.I("CurrentRound")<0 || p.S("round")!=b.I("CurrentRound").ToString() ||
           !report.B("Available") || report.I("RoundCount")!=b.I("CurrentRound") ||
           report.S("SimulationBattleState")!=b.S("BattleState") ||
           !HasRows(t,"VisibleArenaTiles") || !HasRows(t,"BattleSightOnly") || !Visible(from) || !Visible(to) ||
           OwnVisibleContact(view,b,seat,owner,to)!=true ||
           report.List("Units").Where(q=>q.I("TileIndex")==to && q.B("IsVisibleToViewer") &&
             FieldFalse(q,"IsDead") && FieldFalse(q,"IsUndeployed")).Take(2).ToArray() is not [var contact] ||
           !MemoryName(contact.S("DefinitionName")) || p.S("target")!=$"visible:{owner}:{contact.S("DefinitionName")}" ||
           report.List("Units").Where(u=>u.P("BattleUnitGuid").Value()==p.S("battleUnitGuid") ||
              u.I("TileIndex")==from && u.B("IsVisibleToViewer") && FieldFalse(u,"IsDead") &&
              FieldFalse(u,"IsUndeployed")).Take(2).ToArray() is not [var actor])return false;
        own=(JoinedNumber(actor.P("UnitGuid")),JoinedNumber(actor.P("ArmyGuid")),side);
        var v=actor.P("ViewerTurn");
        string member=own.Unit;
        return own.Unit!="" && own.Army!="" && JoinedNumber(actor.P("BattleUnitGuid"))==p.S("battleUnitGuid") &&
            actor.I("EmpireIndex")==seat && actor.S("BattleUnitState")=="Deployed" && actor.I("TileIndex")==from &&
            Here(actor,from) && actor.B("IsVisibleToViewer") && FieldFalse(actor,"IsDead") && FieldFalse(actor,"IsUndeployed") &&
            actor.B("CanMove") && actor.B("CanAttack") && v.B("IsDeployedAndIdle") && FieldFalse(v,"IsTurnFinished") &&
            v.I("AttackCount")==0 && v.I("MoveAttackCount")==0 &&
            report.List("Units").Count(u=>u.P("UnitGuid").Value()==member)==1;
    }

    static bool CursorStopPair(J row,J tool,J before,J after,string body,out bool detailed)
    {
        detailed=false;
        var p=row.P("Parameters");var arg=Parse(tool.S("ArgumentsJson"));
        var a=before.P("Meta");var z=after.P("Meta");var d=tool.P("Delivery");var o=tool.P("Observation");
        int frame=row.I("ValidationFrame"),seat=row.I("EmpireIndex"),turn=row.I("Turn");
        int x=arg.I("x"),y=arg.I("y"),width=a.I("WorldWidth"),height=a.I("WorldHeight");
        bool Clock(J v,string prefix){
            var m=v.P("Meta");
            return m.I("EmpireIndex")==seat && m.I("Turn")==turn && m.I("SandboxFrame")==frame && m.B("IsAlive") &&
                m.I("SeatObservationSequence")==d.I(prefix+"Observation") && m.I("SeatObservationSequence")>0 &&
                Stamp(m,"CapturedAtUtc")==Stamp(d,prefix+"CapturedAtUtc") && !m.P("WorldSeed").Known() &&
                o.I(prefix+"Frame")==frame && d.I(prefix+"Frame")==frame &&
                HasRows(v,"UnavailableSections") && !v.List("UnavailableSections").Any() &&
                HasRows(o.P(prefix),"UnavailableSections") && !o.P(prefix).List("UnavailableSections").Any();
        }
        if(!WholeObject(p,9) || !WholeObject(arg,5) || arg.S("action")!="move_attack" || arg.S("action")!=p.S("operation") ||
           !PositiveId(arg.S("battleId")) || arg.S("battleId")!=p.S("battleGuid") ||
           !PositiveId(arg.S("battleUnitId")) || arg.S("battleUnitId")!=p.S("battleUnitGuid") ||
           p.S("phase")!="ContenderRound" || width<1 || height<1 || (long)width*height>int.MaxValue ||
           x<0 || x>=width || y<0 || y>=height || p.S("tileIndex")!=(y*width+x).ToString() ||
           !int.TryParse(p.S("from"),out int from) || p.S("from")!=from.ToString() || from<0 || from>=width*height ||
           !Clock(before,"Input") || !Clock(after,"Returned") || !(Stamp(a,"CapturedAtUtc")<Stamp(z,"CapturedAtUtc")) ||
           a.I("SeatObservationSequence")>=z.I("SeatObservationSequence") ||
           a.S("GameId")=="" || a.S("LoadId")=="" || JoinedNumber(a.P("EmpireGuid"))=="" ||
           !Version.TryParse(a.S("BridgeVersion"),out var version) || version<new Version(0,6,20) ||
           new[]{"GameId","LoadId","EmpireGuid","BridgeVersion","WorldWidth","WorldHeight","WorldWrap"}
             .Any(k=>!SameData(a.P(k),z.P(k))) ||
           o.I("Turn")!=turn || o.I("EmpireIndex")!=seat || o.S("GameId")!=a.S("GameId") || o.S("LoadId")!=a.S("LoadId") ||
           o.List("ActionIds").ToArray() is not [var id] || id.ValueKind!=JsonValueKind.String || id.Value()!=row.S("ActionId") ||
           d.I("Schema")!=1 || VerifiedBody(d,body)!=body)return false;
        int target=y*width+x;
        if(target==from || !CursorParticipant(before,p,seat,from,target,out var first) ||
           !CursorParticipant(after,p,seat,from,target,out var last) || first!=last)return false;
        const string old="ERROR [BattleCursorUnavailable] OutOfRoundMovement Engine validation [OutOfRoundMovement].";
        string suffix=$" No order sent. The F{frame} cursor check stopped before order creation. Battle {p.S("battleGuid")} round {p.S("round")}, unit {p.S("battleUnitGuid")} lacked movement for this attack to ({x},{y}). Check battle:{p.S("battleGuid")}:roster for current options.";
        detailed=body==old+suffix;
        return body==old || detailed;
    }

    // Called only after NativeReceipt, including WakeUp attempts. Do not
    // reopen a provider message, infer a post from clock equality, or add an effect.
    void ReviewBattleCursor(J tool,J row,J[] entries,string body,string? delivery)
    {
        int turn=row.I("Turn"),seat=row.I("EmpireIndex"),frame=row.I("ValidationFrame"),phase=row.I("SubPhaseIndex");
        if(delivery!=null || row.S("Outcome")!="Rejected" || row.S("ActionType")!="battle_tactical" ||
           row.S("OrderResponse")!=CursorResponse || Dispatched(row) || !AttemptIds(row,tool,phase,0,1) ||
           phase<1 || row.S("PhaseKind") is not ("WakeUp" or "Interactive") ||
           tool.S("ToolName")!="battle_command" || tool.S("ToolCallId")!=row.S("ActionId") ||
           !FieldFalse(tool,"Succeeded") || !FieldFalse(tool,"PendingVerification") || tool.I("VerifiedActions")!=0 ||
           tool.S("ErrorCode")!=CursorResponse || !TacticalCursorTicket(row,frame) ||
           orders.Count(q=>q.I("Turn")==turn && q.I("EmpireIndex")==seat &&
             (q.S("ActionId")==row.S("ActionId") || q.S("ReceiptId")==row.S("ReceiptId") ||
              q.S("ToolCallId")==row.S("ToolCallId")))!=1 ||
           !attemptLinks.TryGetValue(row,out var links) || links is not [{Slot:0,Count:1,State:"ExactToolBody"} link] ||
           link.Call!=tool.I("ProviderCallSequence") || link.Digest!=Digest(row.S("ReceiptId")) ||
           !evidenceBySeat.TryGetValue((turn,seat),out var sidecars) ||
           sidecars[row.S("ReceiptId")].Take(2).ToArray() is not [var hit] ||
           !AlignExecution(row,hit.row,0,1,out var actual) || actual.I("OutcomeKind")!=0 ||
           !TacticalCursorTicket(actual,frame) || !SameData(row.P("ValidationReadings"),actual.P("ValidationReadings")) ||
           entries.OrderBy(q=>q.I("Seq")).ToArray() is not [var first,var last] ||
           first.S("Stage")!="pre_action" || last.S("Stage")!="post_reject" || first.I("Seq")<0 ||
           first.I("Seq")>=last.I("Seq") || first.I("SandboxFrame")!=frame || last.I("SandboxFrame")!=frame ||
           first.S("Sha256").Length!=64 || last.S("Sha256").Length!=64 || first.S("Sha256").Same(last.S("Sha256")))return;
        // Only bind these two already sealed public projections. Register no new samples.
        J View(J e)=>DecodeVerifiedView(e.S("RelativePath"),turn,seat,frame,e.S("Sha256"),false);
        if(!CursorStopPair(row,tool,View(first),View(last),body,out bool detailed))return;
        unsentBattleCursors.Add(row);
        CheckValue("TacticalCursorStop",turn,seat,row.I("Round"),frame,"BeforeOrderConstruction","yes","yes");
        CheckValue("TacticalCursorStop",turn,seat,row.I("Round"),frame,"Notice","explicit",detailed?"explicit":"",
            detailed?null:"FlagOnly");
    }
}
