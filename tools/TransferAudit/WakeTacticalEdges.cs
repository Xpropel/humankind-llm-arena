using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // Capture a small, private selection witness while the verified action pages
    // are in scope. No raw page, tool body or identifier is exported by the report.
    sealed record TacticalEdge(int Turn,int Seat,int Phase,int Round,string Owner,string ActionId,
        string Operation,string Battle,string Selection,string History,RetiredStamp Start,RetiredStamp End);
    readonly List<TacticalEdge> tacticalEdges=[];

    void RememberTacticalEdge(ActionWitness w,J[] prior,J[] next)
    {
        if(w.Phase<=1 || w.Kind!="battle_tactical" || w.Delivery is not ("NoFollowingRequest" or "WakeBoundary" or "Pending") ||
           prior is not [var a] || next is not [var z] ||
           !m.P("RedactedConfig").B("RequireManualBattles") || string.IsNullOrWhiteSpace(game) ||
           string.IsNullOrWhiteSpace(load) || w.T<1 || w.Seat is <0 or >3)return;
        var p=w.Parameters;var args=w.Args;var raw=w.Primary;
        string op=p.S("operation"),bid=p.S("battleGuid"),uid=p.S("battleUnitGuid");
        bool end=op=="end_round",move=op=="move_unit";
        string order=end?"OrderBattleEndRound":move?"OrderBattleMove":"OrderBattleAttack";
        if(op is not ("attack_unit" or "move_unit" or "end_round") || order!=w.Order || order!=raw.S("OrderType") ||
           !SuccessfulOrder(raw) || raw.I("OutcomeKind")!=1 || raw.S("ActionType")!=w.Kind ||
           raw.S("ActionId")=="" || !DecisionKeys(raw) || !DecisionKeys(p) || !WholeObject(p,9) ||
           !DecisionKeys(args) || !WholeObject(args,end?2:5) || !PositiveId(bid) ||
           args.S("action")!=op || args.S("battleId")!=bid || p.S("phase")!="ContenderRound")return;
        var old=w.Before.P("Meta");var now=w.After.P("Meta");
        int width=old.I("WorldWidth"),height=old.I("WorldHeight");
        int round=a.I("CurrentRound"),turn=a.P("ViewerTurn").I("CurrentTurn");
        string role=a.P("ViewerTurn").S("OwnGroupRole"),owner=old.P("EmpireGuid").Value();
        if(!PositiveId(owner) || round<0 || turn<0 || p.S("round")!=round.ToString() || p.S("battleTurn")!=turn.ToString() ||
           width<=0 || height<=0 || (long)width*height>int.MaxValue || role is not ("Attacker" or "Defender") ||
           a.I("EmpirePlayingIndex")!=w.Seat || a.S("BattleState")!="ContenderRound" ||
           CivicPanelClock(old,"") is not {} start || CivicPanelClock(now,"") is not {} finish ||
           finish.Frame!=w.Frame || finish.Frame<=start.Frame || !DecisionOrdered(start,finish))return;
        bool Scoped(J view,J b)
        {
            var meta=view.P("Meta");var v=b.P("ViewerTurn");
            return DecisionKeys(meta) && DecisionUtc(meta,"CapturedAtUtc")!=null &&
                meta.S("GameId")==game && meta.S("LoadId")==load && meta.I("Turn")==w.T && meta.I("EmpireIndex")==w.Seat &&
                meta.B("IsAlive") && meta.P("EmpireGuid").ValueKind==K.Number && meta.P("EmpireGuid").Value()==owner &&
                meta.S("BridgeVersion")=="0.6.20" && meta.I("NumberOfMajorEmpires")==4 && !meta.P("WorldSeed").Known() &&
                meta.I("WorldWidth")==width && meta.I("WorldHeight")==height && HasRows(view,"UnavailableSections") &&
                !view.List("UnavailableSections").Any() && b.P("BattleGuid").Value()==bid && b.P("Report").B("Available") &&
                v.I("EmpireIndex")==w.Seat && v.S("BattleState")==b.S("BattleState") && v.S("OwnGroupRole")==role &&
                v.B("OwnContenderVerified") && v.B("RequireManualBattles") && v.B("PlayerControlEnabled") &&
                v.P("AutoDeploy").ValueKind==K.False && v.P("ForceAIControl").ValueKind==K.False;
        }
        if(!Scoped(w.Before,a) || !Scoped(w.After,z) ||
           a.I("AttackerEmpireIndex")<0 || a.I("DefenderEmpireIndex")<0 || a.I("AttackerEmpireIndex")==a.I("DefenderEmpireIndex") ||
           a.I("AttackerEmpireIndex")!=z.I("AttackerEmpireIndex") || a.I("DefenderEmpireIndex")!=z.I("DefenderEmpireIndex") ||
           a.I("AttackerEmpireIndex")==w.Seat && role!="Attacker" || a.I("DefenderEmpireIndex")==w.Seat && role!="Defender")return;
        string eventName=end?"ObservedEndRound":move?"ObservedBattleMove":"ObservedTargetImpact";
        var proof=raw.P(eventName);var q=end?proof:proof.P("Selection");
        if(raw.P("EngagementReceipt").Known() || raw.EnumerateObject().Any(k=>k.Name.StartsWith("Observed",StringComparison.OrdinalIgnoreCase) &&
              k.Name!=eventName && k.Value.Known()) ||
           !DecisionKeys(proof) || !DecisionKeys(q) || q.S("GameId")!=game || q.S("LoadId")!=load ||
           q.I("Viewer")!=w.Seat || q.I("Turn")!=w.T || q.P("BattleGuid").ValueKind!=K.Number || q.P("BattleGuid").Value()!=bid || q.P("Unit").Value()!=uid ||
           q.S("Phase")!="ContenderRound" || q.I("BattleTurn")!=turn || q.I("Round")!=round ||
           q.P("From").Value()!=p.S("from") || q.P("To").Value()!=p.S("tileIndex") ||
           q.S("Target")!=p.S("target") || q.I("ReservePosition")!=0 || q.P("PenultimateTileIndex").Known())return;
        string vm=raw.S("VerificationMessage"),selection="",history;
        if(vm.Length==0 || vm.Contains("[BattleBatch",StringComparison.OrdinalIgnoreCase) ||
           vm.Contains("[Earlier own tactic",StringComparison.OrdinalIgnoreCase) ||
           vm.Contains("[Earlier battle result",StringComparison.OrdinalIgnoreCase))return;
        string verified=$"Battle {bid} verified {op}. Phase={z.S("BattleState")}, round={z.I("CurrentRound")}.";
        if(end){
            if(uid!="0" || p.S("from")!="-1" || p.S("tileIndex")!="-1" || p.S("target")!="" ||
               !vm.StartsWith(verified,StringComparison.Ordinal) ||
               ExitText(a,z,w.T,w.Seat,w.Frame,bid) is not {} text)return;
            history=text;
        }else{
            int x=args.I("x"),y=args.I("y");
            bool Actor(J b,out J actor)
            {
                actor=default;
                if(b.P("Report").List("Units").Where(u=>u.P("BattleUnitGuid").Value()==uid).ToArray() is not [var one] ||
                   one.I("EmpireIndex")!=w.Seat || !PositiveId(one.P("UnitGuid").Value()) || !PositiveId(one.P("ArmyGuid").Value()) ||
                   one.S("DefinitionName")=="" || !one.B("IsVisibleToViewer") || one.P("IsDead").ValueKind!=K.False ||
                   one.P("IsUndeployed").ValueKind!=K.False || one.I("TileIndex")<0 || one.I("TileIndex")>=width*height ||
                   one.I("Column")!=one.I("TileIndex")%width || one.I("Row")!=one.I("TileIndex")/width)return false;
                actor=one;return true;
            }
            if(a.P("Report").I("OwnEndRoundCount")<0 || a.P("Report").I("OwnEndRoundCount")!=z.P("Report").I("OwnEndRoundCount") ||
               q.P("Unit").ValueKind!=K.Number || proof.P("OwnUnitGuid").ValueKind!=K.Number ||
               !PositiveId(uid) || args.S("battleUnitId")!=uid || x<0 || x>=width || y<0 || y>=height ||
               q.I("To")!=y*width+x || q.I("To")==q.I("From") || z.S("BattleState")!="ContenderRoundAcknowledge" ||
               z.P("ViewerTurn").I("CurrentTurn")!=turn || z.I("CurrentRound")!=round ||
               !Actor(a,out var u) || !Actor(z,out var v) || u.I("TileIndex")!=q.I("From") ||
               !SameData(u.P("UnitGuid"),v.P("UnitGuid")) || !SameData(u.P("ArmyGuid"),v.P("ArmyGuid")) ||
               u.S("DefinitionName")!=v.S("DefinitionName") || proof.S("ActionId")!=raw.S("ActionId") ||
               proof.P("OwnUnitGuid").Value()!=u.P("UnitGuid").Value() || proof.S("OrderType")!=order ||
               proof.I("SelectionFrame")<start.Frame || proof.I("ObservedAtFrame")<proof.I("SelectionFrame") ||
               proof.I("ObservedAtFrame")>finish.Frame)return;
            if(move){
                if(!vm.StartsWith(verified,StringComparison.Ordinal) || q.S("Target")!="open" ||
                   proof.I("DestinationTile")!=q.I("To") || v.I("TileIndex")!=q.I("To") ||
                   !vm.Contains($"battleUnitId={uid} position ({u.I("Column")},{u.I("Row")}) -> ({x},{y})",StringComparison.Ordinal))return;
            }else if(!p.S("target").StartsWith("visible:",StringComparison.Ordinal) ||
                proof.P("PrimaryAttackDamage").D() is not decimal damage || damage<0 || proof.P("OwnIsDead").ValueKind!=K.False ||
                !vm.StartsWith($"Battle {bid} recorded your attack_unit in round {round}. "+
                    $"The selected contact's native damage ratio for this attack was {Number(damage)}. ",StringComparison.Ordinal))return;
            selection=$" requested battleUnitId={uid} cell=({x},{y})";
            history=$"[Earlier own tactic T{w.T} E{w.Seat} F{w.Frame}] Battle {bid} recorded your {op} "+
                $"with battleUnitId={uid} in battleTurn={turn} round={round}. Historical only. Check current controls.";
        }
        tacticalEdges.Add(new(w.T,w.Seat,w.Phase,w.Round,owner,raw.S("ActionId"),op,bid,selection,history,start,finish));
    }

    static string TacticalIssue(TacticalEdge edge,string vm,string? first)
    {
        string body="SUCCESS: "+vm;
        if(first==null)return body;
        string executed=edge.Operation=="end_round"?first:first+","+edge.ActionId;
        return body+$"\n[BattleBatch: Executed ({edge.ActionId}, \u0060{edge.Operation}\u0060){edge.Selection} "+
            $"[SeatObsSeq={edge.End.Observation}, Frame=F{edge.End.Frame}]. | BatchBreakdown: Executed=[{executed}] | "+
            "HaltedForRefresh=[none] | Rejected=[none] | PendingOrUnverified=[none]]";
    }
}
