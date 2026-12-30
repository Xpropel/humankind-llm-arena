using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A new round can reset the actor's current flags before a result arrives.
    // This rule covers only one bound UnitEndTurn and the next acknowledge phase.
    sealed record EndUnitInterval(string Battle,string Member,string Role,int From,int Turn,int Round,
        int Start,int End,int GroupEnds,decimal BeforeHP,decimal AfterHP,bool SameRound=false);

    static bool EndUnitOperation(ActionWitness w)=>w.Kind=="battle_tactical" && w.Parameters.S("operation")=="end_unit";

    static EndUnitInterval? ReadUnitEnd(ActionWitness w){
        var p=w.Parameters;var arg=w.Args;var ticket=w.Primary;var a=w.Before.P("Meta");var b=w.After.P("Meta");
        int seat=w.Seat,width=a.I("WorldWidth"),height=a.I("WorldHeight"),start=a.I("SandboxFrame");
        string fight=p.S("battleGuid"),who=p.S("battleUnitGuid");
        static bool Id(J x,string k)=>x.P(k).ValueKind==JsonValueKind.Number && x.P(k).TryGetUInt64(out var n) && n>0;
        static bool Mark(J x,string k,bool b)=>x.P(k).ValueKind==(b?JsonValueKind.True:JsonValueKind.False);
        static bool Int(string s,out int n)=>int.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out n) &&
            n>=0 && n<int.MaxValue && n.ToString(CultureInfo.InvariantCulture)==s;
        if(!EndUnitOperation(w) || w.Order!="OrderBattleEndUnitRound" || !SuccessfulOrder(ticket) ||
            ticket.S("OrderType")!=w.Order || ticket.S("ActionType")!=w.Kind || ticket.I("OutcomeKind")!=1 ||
            ticket.S("ActionId")=="" || !UniqueKeys(ticket) || !UniqueKeys(p) || !UniqueKeys(arg) ||
            ticket.EnumerateObject().Any(k=>k.Value.Known() && (k.Name=="EngagementReceipt" ||
                k.Name.StartsWith("Observed",StringComparison.Ordinal))) ||
            p.ValueKind!=JsonValueKind.Object || p.EnumerateObject().Count()!=9 || p.S("phase")!="ContenderRound" ||
            p.S("tileIndex")!="-1" || p.P("target").ValueKind!=JsonValueKind.String || p.S("target")!="" ||
            !Int(p.S("from"),out int tile) || !Int(p.S("round"),out int round) || !Int(p.S("battleTurn"),out int local) ||
            !PositiveId(fight) || !PositiveId(who) || fight==who || arg.ValueKind!=JsonValueKind.Object ||
            arg.EnumerateObject().Count()!=3 || arg.S("action")!="end_unit" || arg.S("battleId")!=fight || arg.S("battleUnitId")!=who ||
            width<1 || height<1 || (long)width*height>int.MaxValue || tile>=width*height || start<0 || start>=w.Frame ||
            b.I("SandboxFrame")!=w.Frame || w.T<1 || seat is <0 or >=4 || !Id(a,"EmpireGuid") ||
            !SameData(a.P("EmpireGuid"),b.P("EmpireGuid")) || !IsReadyFlag(a,"WorldWrap") || !SameData(a.P("WorldWrap"),b.P("WorldWrap")) ||
            new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>a.S(k)=="" || a.S(k)!=b.S(k)) ||
            a.I("SeatObservationSequence")<=0 || b.I("SeatObservationSequence")<=a.I("SeatObservationSequence") ||
            Stamp(a,"CapturedAtUtc") is not {} first || Stamp(b,"CapturedAtUtc") is not {} last || first>=last)return null;

        // When it is still this seat's turn, both masks must refer to this unit and this round.
        var lastBattle=OneBattle(w.After,fight);
        bool same=lastBattle.S("BattleState")=="ContenderRound" && lastBattle.I("CurrentRound")==round;
        J Member(J v,bool ended,out J g){
            string phase=ended && !same?"ContenderRoundAcknowledge":"ContenderRound";
            g=OneBattle(v,fight);var m=v.P("Meta");var t=g.P("ViewerTurn");var report=g.P("Report");
            string role=t.S("OwnGroupRole");int n=round+(ended && !same?1:0);
            if(m.I("Turn")!=w.T || m.I("EmpireIndex")!=seat || m.I("WorldWidth")!=width || m.I("WorldHeight")!=height ||
                !m.B("IsAlive") || m.P("WorldSeed").Known() || !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
                !Id(g,"BattleGuid") || !UniqueKeys(g) || g.S("BattleState")!=phase || !Mark(g,"IsFinished",false) ||
                g.I("CurrentRound")!=n || g.I("ArenaSize")<1 || g.I("AttackerEmpireIndex")<0 || g.I("DefenderEmpireIndex")<0 ||
                g.I("AttackerEmpireIndex")==g.I("DefenderEmpireIndex") || role is not ("Attacker" or "Defender") ||
                g.I(role+"EmpireIndex")!=seat || t.S("ViewerRole")!=role || t.S("BattleState")!=phase ||
                t.I("EmpireIndex")!=seat || t.I("CurrentTurn")!=local || !t.B("OwnContenderVerified") || !t.B("PlayerControlEnabled") || !t.B("RequireManualBattles") ||
                !Mark(t,"ForceAIControl",false) || !Mark(t,"AutoDeploy",false) || (!ended || same) && g.I("EmpirePlayingIndex")!=seat ||
                !report.B("Available") || report.I("RoundCount")!=n || report.S("SimulationBattleState")!=phase ||
                report.I("OwnEndRoundCount")<0 || !HasRows(g,"BattleUnits") || !HasRows(report,"Units"))return default;
            bool Here(J u)=>u.I("TileIndex")==tile && u.B("IsVisibleToViewer") && Mark(u,"IsDead",false);
            bool At(J u)=>Here(u) && u.I("Column")==tile%width && u.I("Row")==tile/width && u.I("EmpireIndex")==seat;
            if(g.List("BattleUnits").Where(z=>z.P("OwnBattleUnitGuid").Value()==who || Here(z)).Take(2).ToArray() is not [var seen] ||
                seen.P("OwnBattleUnitGuid").Value()!=who || !Id(seen,"OwnBattleUnitGuid") || !At(seen) || seen.S("State")!="Deployed" ||
                OwnBattleMask(seen.S("OwnActionDoneInBattleFlags"))!=(ended?65536:0) ||
                report.List("Units").Where(z=>z.P("BattleUnitGuid").Value()==who || Here(z) && !z.B("IsUndeployed"))
                    .Take(2).ToArray() is not [var actor] || !At(actor) || actor.P("BattleUnitGuid").Value()!=who ||
                !Id(actor,"BattleUnitGuid") || !Id(actor,"UnitGuid") || !Id(actor,"ArmyGuid") || !MemoryName(actor.S("DefinitionName")) ||
                actor.S("BattleUnitState")!="Deployed" || !Mark(actor,"IsUndeployed",false) || actor.P("HealthRatio").D() is not (>0 and <=1) ||
                v.P("Military").List("ActiveBattles").SelectMany(z=>z.P("Report").List("Units")).Count(u=>u.I("EmpireIndex")==seat &&
                    (u.P("UnitGuid").Value()==actor.P("UnitGuid").Value() || u.P("BattleUnitGuid").Value()==who))!=1)return default;
            var state=actor.P("ViewerTurn");
            if(same && (seen.P("CombatHealthRatio").D()!=actor.P("HealthRatio").D() ||
                seen.S("DefinitionName")!=actor.S("DefinitionName") ||
                !IsReadyFlag(state,"IsDeployedAndIdle") || !IsReadyFlag(state,"IsTurnFinished")))return default;
            if(!Mark(state,"IsTurnFinished",ended && same) || !Mark(state,"IsDeployedAndIdle",!(ended && same)) ||
                state.I("AttackCount")!=0 ||
                state.I("MoveAttackCount")!=0 || state.I("EndUnitOrderCount")!=(ended?1:0) ||
                OwnRoundMask(state.P("OwnRoundActions"))!=(ended && same?65536:0))return default;
            return actor;
        }
        var old=Member(w.Before,false,out var g);var now=Member(w.After,true,out var h);
        if(!old.Known() || !now.Known() || !SameData(old.P("UnitGuid"),now.P("UnitGuid")) ||
            !SameData(old.P("ArmyGuid"),now.P("ArmyGuid")) || old.S("DefinitionName")!=now.S("DefinitionName") ||
            g.I("AttackerEmpireIndex")!=h.I("AttackerEmpireIndex") || g.I("DefenderEmpireIndex")!=h.I("DefenderEmpireIndex") ||
            g.At("ViewerTurn.OwnGroupRole").Value()!=h.At("ViewerTurn.OwnGroupRole").Value() ||
            same && (old.P("HealthRatio").D()!=now.P("HealthRatio").D() ||
                old.At("ViewerTurn.OwnRoundActions.Names").GetArrayLength()!=0 ||
                !now.At("ViewerTurn.OwnRoundActions.Names").EnumerateArray().Select(x=>x.Value()).SequenceEqual(new[]{"HasEndedRound"})) ||
            g.At("Report.OwnEndRoundCount").D()!=h.At("Report.OwnEndRoundCount").D())return null;
        return new(fight,who,g.At("ViewerTurn.OwnGroupRole").Value(),tile,local,round,start,w.Frame,g.P("Report").I("OwnEndRoundCount"),
            old.P("HealthRatio").D()!.Value,now.P("HealthRatio").D()!.Value,same);
    }

    static bool UnitEndBinding(ActionWitness w,J row,J tool,int position,int count){
        if(position!=0 || count!=1 || !AttemptIds(row,tool,w.Phase,position,count) || tool.S("ToolName")!="battle_command" ||
            !tool.B("Succeeded") || tool.I("VerifiedActions")!=1 || tool.P("PendingVerification").ValueKind!=JsonValueKind.False ||
            tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() || row.S("Outcome")!="Applied" || row.S("OrderType")!=w.Order ||
            row.S("ActionType")!=w.Kind || row.S("ActionId")!=w.Primary.S("ActionId") || row.I("Turn")!=w.T ||
            row.I("EmpireIndex")!=w.Seat || row.I("Round")!=w.Round || !OrderedPairs(row.P("Parameters"),w.Parameters))return false;
        var o=tool.P("Observation");var d=tool.P("Delivery");
        bool View(J v,string key,bool after){
            var m=v.P("Meta");var note=o.P(key);var g=OneBattle(v,w.Parameters.S("battleGuid"));
            if(o.S("GameId")!=m.S("GameId") || o.S("LoadId")!=m.S("LoadId") || o.I(key+"Frame")!=m.I("SandboxFrame") ||
                d.I(key+"Frame")!=m.I("SandboxFrame") || d.I(key+"Observation")!=m.I("SeatObservationSequence") ||
                Stamp(m,"CapturedAtUtc")!=Stamp(d,key+"CapturedAtUtc") || !HasRows(note,"UnavailableSections") ||
                note.List("UnavailableSections").Any() || note.List("Selections").ToArray() is not [var selected])return false;
            var own=selected.P("OwnBattle");var actor=own.P("OwnActor");var ctrl=g.P("ViewerTurn");
            if(g.P("Report").List("Units").Where(u=>u.P("BattleUnitGuid").Value()==w.Parameters.S("battleUnitGuid"))
                .Take(2).ToArray() is not [var unit])return false;
            bool stillActing=g.S("BattleState")=="ContenderRound" && g.I("EmpirePlayingIndex")==w.Seat;
            return new[]{"BattleGuid","BattleState","CurrentRound","IsFinished"}.All(k=>SameData(own.P(k),g.P(k))) &&
                new[]{"EmpireIndex","ViewerRole","OwnGroupRole","OwnContenderVerified","CurrentTurn","PlayerControlEnabled","RequireManualBattles","ForceAIControl","AutoDeploy"}
                    .All(k=>SameData(ctrl.P(k),own.P(k))) && (after && !stillActing?own.P("OwnActing").ValueKind==JsonValueKind.Null:own.B("OwnActing")) &&
                own.I("OwnEndRoundCount")==g.P("Report").I("OwnEndRoundCount") &&
                new[]{"BattleUnitGuid","UnitGuid","TileIndex","IsDead","IsUndeployed"}.All(k=>SameData(actor.P(k),unit.P(k))) &&
                new[]{"EndUnitOrderCount","AttackCount","MoveAttackCount","IsTurnFinished","IsDeployedAndIdle"}
                    .All(k=>SameData(actor.P(k),unit.P("ViewerTurn").P(k)));
        }
        return o.I("EmpireIndex")==w.Seat && o.I("Turn")==w.T && o.List("ActionIds").ToArray() is [var id] &&
            id.Value()==w.Primary.S("ActionId") && View(w.Before,"Input",false) && View(w.After,"Returned",true);
    }

    // Legacy text identifies the selected HP row. The optional sentence also
    // binds the prior round and the unchanged whole-side event count.
    static string EndUnitDelivery(ActionWitness w,EndUnitInterval e,J tool){
        if(w.Delivery!=null)return w.Delivery;
        if(VerifiedBody(tool.P("Delivery"),w.Body)!=w.Body)return "UnboundBody";
        if(e.SameRound){
            // Only the signed ending for the selected unit is evaluated here. Battle contacts are a separate read.
            string description=w.Primary.S("VerificationMessage");
            string start=$"Battle {e.Battle} verified end_unit. Phase=ContenderRound, round={e.Round}. ";
            string check=$" Check battle:{e.Battle}:roster before another unit order.";
            string note=$" Own battleUnitId={e.Member} recorded end_unit in round {e.Round}. Your side's end_round count stayed at {e.GroupEnds}.";
            if(w.Body!="SUCCESS: "+description || !description.StartsWith(start,StringComparison.Ordinal) ||
                description.IndexOfAny(['\n','\r','\u2028','\u2029'])>=0)return "UnboundBody";
            if(description.EndsWith(check,StringComparison.Ordinal))return "BattleOnly";
            if(!description.EndsWith(check+note,StringComparison.Ordinal) || description.Split(" Own battleUnitId=").Length!=2 ||
                description.Split(" recorded end_unit in round ").Length!=2 || description.Split("end_round count stayed").Length!=2)
                return "UnboundSelectedUnit";
            return "Match";
        }
        if(e.BeforeHP<=e.AfterHP || decimal.Round(e.BeforeHP,5)!=e.BeforeHP || decimal.Round(e.AfterHP,5)!=e.AfterHP)
            return "NoRetainedHealthDecrease";
        bool Own(J u)=>u.I("EmpireIndex")==w.Seat && u.B("IsVisibleToViewer") && PositiveId(u.P("BattleUnitGuid").Value());
        var prior=OneBattle(w.Before,e.Battle).P("Report").List("Units").Where(Own).ToArray();
        foreach(var z in OneBattle(w.After,e.Battle).P("Report").List("Units").Where(Own)){
            string id=z.P("BattleUnitGuid").Value();
            if(id==e.Member)continue;
            if(prior.Where(u=>u.P("BattleUnitGuid").Value()==id).Take(2).ToArray() is [var a] &&
                a.P("HealthRatio").D()!=z.P("HealthRatio").D())return "OtherUnitChanges";
        }
        string head=$"Battle {e.Battle} verified end_unit. Phase=ContenderRoundAcknowledge, round={e.Round+1}. "+
            "The engine is completing the previous phase. No ack is needed. Refresh the battle panel to see the next decision.";
        string observations=$"Own observations F{e.Start} -> F{e.End}: battleUnitId={e.Member} HP "+
            $"{Number(e.BeforeHP*100)}% -> {Number(e.AfterHP*100)}%. Other actions may have occurred in this interval.";
        string detail=FormattableString.Invariant($" Own battleUnitId={e.Member} recorded end_unit in round {e.Round}. Your side's end_round count stayed at {e.GroupEnds}.");
        bool Exact(string s)=>w.Primary.S("VerificationMessage")==s && w.Body=="SUCCESS: "+s;
        if(Exact(head))return "BattleOnly";
        return Exact(head+"\n"+observations) || Exact(head+detail+"\n"+observations)?"Match":"Mismatch";
    }

    void CheckUnitEnd(ActionWitness w,J row,J tool,int position,int count){
        var e=UnitEndBinding(w,row,tool,position,count)?ReadUnitEnd(w):null;
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"end_unit.SelectedUnitEndAndPhase",
            "bound",e!=null?"bound":"",e==null?"NoBoundUnitEnd":null);
        if(e==null)return;
        string state=EndUnitDelivery(w,e,tool);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,e.SameRound?"end_unit.SelectedMemberAndSideCount":"end_unit.BattlePhaseAndMemberHealth",
            "bound",state=="Match"?"bound":"",state);
    }
}
