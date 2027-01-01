using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // These joins are local to the audit. No request, ticket text or identifier
    // is exported. CompareMessages has verified the two archived request files.
    readonly Dictionary<J,(TransitEcho Echo,bool Progress)> battleTicketReceivers=[];
    readonly List<(int From,int To,string Action,bool Progress)> battleTicketSuffixes=[];

    static string BattleTicketId(string text)=>text.StartsWith(Notice,StringComparison.Ordinal)
        ? Match(text[Notice.Length..],"^\u0060battleId=\"([1-9][0-9]{0,19})\"\u0060 @ "):"";

    // ReportRemainingResponses appends a host clock only to the final tool.
    // Admit one exact, independently bounded form on a single approach. No
    // part of the clock supplies a ticket fact or identifies a missing battle.
    static bool BattleTicketClock(J sent,J receiver,J proof,string body,string wire,int limit,
        HashSet<string> before,HashSet<string> after)
    {
        int t=receiver.I("Turn"),e=receiver.I("EmpireIndex"),r=receiver.I("Round")-1;
        var point=receiver.P("DecisionView");
        if(limit is <6 or >100 || r<2 || r>limit-4 || wire.Length<=body.Length || wire.Length-body.Length>1024 ||
           body!=body.TrimEnd() || VerifiedBody(proof,wire)!=body || !DecisionKeys(proof) || !DecisionKeys(receiver) ||
           point.I("Turn")!=t || point.I("Seat")!=e || DecisionPoint(point) is not {} decision ||
           DecisionUtc(proof,"ReturnedCapturedAtUtc")==null || CivicPanelClock(proof,"Returned")!=decision ||
           before.Contains("battle_command") || !after.SetEquals(before.Append("battle_command")))return false;
        string battle=BattleTicketId(body),footer=wire[body.Length..];
        string tick=FormattableString.Invariant($"\n\n[T{t} E{e} turn response {r+1}/{limit}] {limit-r} response(s) left including this one.");
        return PositiveId(battle) && footer.Contains(tick,StringComparison.Ordinal) &&
            HeldClock(sent.List("messages").LastOrDefault(),footer,t,e,r,decision.Frame,battle,
                "ContenderRound",true,before,after);
    }

    static TransitEcho? BattleTicketEcho(J source,J receiver,J[] stream,J sent,J next,J[] issued,J tool,string body,int limit=0)
    {
        int turn=source.I("Turn"),seat=source.I("EmpireIndex"),round=source.I("Round");
        bool Call(J c,int r)=>Valid(c) && UniqueKeys(c) && c.S("PhaseKind")=="Interactive" &&
            c.I("SubPhaseIndex")==1 && c.I("SubPhase")==1 && c.I("Round")==r && c.I("CallIndexWithinTurn")==r &&
            c.I("Attempts")==1 && !c.List("PriorRetries").Any();
        var proof=tool.P("Delivery");
        if(turn<1 || seat is <0 or >3 || round<1 || !Call(source,round) || !Call(receiver,round+1) ||
           source.S("ServedModel")!=receiver.S("ServedModel") || source.S("RequestSha256")==receiver.S("RequestSha256") ||
           !CivicPanelMenu(source,sent,out var menu) || !CivicPanelMenu(receiver,next,out var current) ||
           !UniqueKeys(sent) || !UniqueKeys(next) || !UniqueKeys(tool) || tool.I("OrderRows")!=1 ||
           stream.Count(x=>x.I("CallSequence")==source.I("CallSequence"))!=1 ||
           stream.Count(x=>x.I("CallSequence")==receiver.I("CallSequence"))!=1 ||
           !QueueReceiptKey(tool.S("ReceiptId")) || tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False ||
           proof.I("BodyChars")!=body.Length || proof.S("BodySha256")!=Digest(body) ||
           TransitRecipient(source,receiver,tool,stream,issued.Length,body) is not {Immediate:true} echo ||
           !ContiguousToolResults(next,issued,1))return null;
        var hashes=source.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        var messages=next.List("messages").ToArray();
        int parent=messages.Length-1-issued.Length;
        if(!OneToOne(issued,hashes) || parent<0 || messages[parent].S("role")!="assistant")return null;
        var calls=messages[parent].List("tool_calls").ToArray();
        if(calls.Length!=issued.Length)return null;
        int selected=0;
        for(int i=0;i<issued.Length;i++)
        {
            var t=issued[i];var answer=messages[parent+1+i];
            string id=t.S("ToolCallId"),name=t.S("ToolName");
            if(!UniqueKeys(t) || !Binds(t,turn,seat,round,hashes,menu) || t.I("ProviderCallSequence")!=source.I("CallSequence") ||
               hashes[i]!=ToolDigest(id,name,t.S("ArgumentsJson")) || calls[i].I("index")!=i ||
               calls[i].S("type")!="function" || !TypedEcho(calls[i],t) ||
               answer.S("role")!="tool" || answer.S("tool_call_id")!=id || answer.P("name").Known() && answer.S("name")!=name ||
               messages.Count(m=>m.S("role")=="tool" && m.S("tool_call_id")==id)!=1)return null;
            if(!t.Equals(tool))continue;
            string wire=answer.S("content");
            if(wire!=body && (issued.Length!=1 || name!="attack" ||
               !BattleTicketClock(sent,receiver,proof,body,wire,limit,menu,current)))return null;
            selected++;
        }
        return selected==1?echo:null;
    }

    // The command menu and lock must be closed on the first line. A retreat
    // flag for the other side cannot supply the viewer's lock.
    static bool BattleTicketMenu(J battle,int viewer,string id,string text)
    {
        string failure=battle.S(battle.I("AttackerEmpireIndex")==viewer?"AttackerRetreatFailures":"DefenderRetreatFailures");
        if(battle.P("ViewerTurn").B("CanRetreatNow") || string.IsNullOrWhiteSpace(failure) || failure=="None" ||
           failure.Split(", ",StringSplitOptions.None).Any(x=>x.Length==0 || x.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_')))return false;
        string note=failure.Equals("Invalid",StringComparison.OrdinalIgnoreCase)?
            "\u0060Invalid\u0060 (retreat not permitted in current battle state/role)":$"\u0060{failure}\u0060";
        string start=$", RetreatLocked={note}) => Call \u0060battle_command(battleId=\"{id}\", action=";
        if(!text.StartsWith(start,StringComparison.Ordinal) ||
           text[start.Length..].Split(")\u0060",StringSplitOptions.None) is not [var commands,var tail])return false;
        var items=commands.Split(" | ",StringSplitOptions.None);
        string[] menu=["move_unit","attack_unit","move_attack","attack_district","move_attack_district",
            "swap_units","end_unit","deploy_reserve","reorder_reserve","end_round","ai","auto_deploy"];
        if(!items.Contains("\"end_round\"") || items.Distinct().Count()!=items.Length ||
           items.Except(menu.Select(s=>"\""+s+"\"")).Any())return false;
        string toggles=items.Any(x=>x is "\"ai\"" or "\"auto_deploy\"")?
            " Control toggles require an explicit \u0060enabled\u0060 value.":"";
        return tail==toggles+$" Open view_panel(tab=\"military\", targetId=\"battle:{id}\")"+
            " for visible terrain, own units and phase orders. Choose one operation, then refresh.";
    }

    // The tactical round and report Rounds are different fields.
    // Check the structural anchors without granting credit for the unit prose.
    static bool BattleTicketRounds(J b,string tail)
    {
        var report=b.P("Report");
        string max=b.I("MaximumRoundCount")>=0?b.I("MaximumRoundCount").ToString():"unknown";
        if(b.I("CurrentRound")<0 || b.P("CanHumanInstantResolve").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
           !DecisionKeys(report) || !report.B("Available") || report.I("RoundCount")<0)return false;
        bool instant=b.B("CanHumanInstantResolve");
        string label=$"{b.I("CurrentRound")}/{max}\u0060, CanHumanInstantResolve=\u0060{instant}\u0060"+
            (instant && b.P("ViewerTurn").B("RequireManualBattles")?" (engine flag; disabled by manual-battles policy)":"");
        if(!tail.StartsWith(label,StringComparison.Ordinal) ||
           tail[label.Length..].Split(", Report=(Rounds=",StringSplitOptions.None) is not [var units,var recorded] ||
           units.Length!=0 && !(units.StartsWith(", VisibleUnits=[",StringComparison.Ordinal) ||
               units.StartsWith(", EngagedArmies=[",StringComparison.Ordinal)))return false;
        if(units.Length!=0 && !units.EndsWith(']') &&
           !units.EndsWith(" visible units in \u0060view_panel(tab=\"military\")\u0060)",StringComparison.Ordinal))return false;
        string n=report.I("RoundCount").ToString();
        int close=recorded.IndexOf(')');
        if(close<n.Length || !recorded.StartsWith(n,StringComparison.Ordinal) || recorded[n.Length] is not (',' or ')'))return false;
        string remainder=recorded[(close+1)..];
        return remainder=="" || remainder.StartsWith(", Reinforcements=(",StringComparison.Ordinal) ||
            remainder.StartsWith(", BombardPreview=OnDemand(",StringComparison.Ordinal);
    }

    // Recognize the two-line boundary against the input page alone. This proves
    // neither the intervening prose nor the truth of the alert or its telemetry.
    static bool BattleTicketBoundary(ActionWitness w,string success)
    {
        if(w.Body.Split("\n\n",StringSplitOptions.None) is not [var prefix,var core] || core!=success ||
           w.Body.Split("SUCCESS:",StringSplitOptions.None).Length!=2 ||
           prefix.Split('\n') is not [var header,var telemetry] || !EnvelopeNotice(prefix+"\n\n",true) ||
           w.Body.Any(c=>c!='\n' && char.IsControl(c) || c is '\u2028' or '\u2029') ||
           w.Body.Split('\n').Any(s=>s.Length>0 && char.IsWhiteSpace(s[^1])) ||
           w.Body.Split(Notice,StringSplitOptions.None).Length!=2 || w.Body.Split(Detail,StringSplitOptions.None).Length!=2 ||
           !header.StartsWith(Notice+"\u0060battleId=\"",StringComparison.Ordinal))return false;
        string id=BattleTicketId(header);
        var m=w.Before.P("Meta");
        if(!PositiveId(id) || w.Before.P("Military").List("ActiveBattles").Where(x=>x.P("BattleGuid").Value()==id)
           .Take(2).ToArray() is not [var b] || !UniqueKeys(b) || !DecisionKeys(b) || !DecisionKeys(b.P("ViewerTurn")) ||
           RosterNumber(b.P("BattleGuid")).ToString()!=id || b.P("IsFinished").ValueKind!=JsonValueKind.False ||
           b.S("BattleState")!="ContenderRound" || b.At("ViewerTurn.BattleState").Value()!=b.S("BattleState") ||
           !b.P("ViewerTurn").B("OwnContenderVerified") || b.P("ViewerTurn").I("EmpireIndex")!=w.Seat)return false;
        int x=b.I("BattleColumn"),y=b.I("BattleRow"),a=b.I("AttackerEmpireIndex"),d=b.I("DefenderEmpireIndex");
        if(a is <0 or >3 || d is <0 or >3 || a==d || a!=w.Seat && d!=w.Seat || x<0 || y<0 ||
           x>=m.I("WorldWidth") || y>=m.I("WorldHeight") || (long)y*m.I("WorldWidth")+x!=b.I("BattleTileIndex"))return false;
        string point=$"\u0060battleId=\"{id}\"\u0060 @ ({x},{y})";
        string state="State=\u0060ContenderRound\u0060, Attacker=";
        string left=Detail+point+" | "+state;
        bool Once(string line,string key){
            int i=line.IndexOf(key,StringComparison.OrdinalIgnoreCase);
            return i>=0 && line.IndexOf(key,i+key.Length,StringComparison.OrdinalIgnoreCase)<0;
        }
        if(!new[]{"Round=","Rounds=","Report=(","CanHumanInstantResolve=","RetreatLocked=","Open view_panel("}
               .All(key=>Once(prefix,key)) ||
           new[]{header,telemetry}.Any(s=>!Once(s,"(You)") || !Once(s,"State=") || !Once(s,"Attacker=") ||
               !Once(s,"Defender=") || !Once(s,"ContenderRound")) ||
           !telemetry.StartsWith(left,StringComparison.Ordinal) ||
           telemetry[left.Length..].Split(", Round=\u0060",StringSplitOptions.None) is not [var sides,var tail] ||
           sides.Split(" vs Defender=",StringSplitOptions.None) is not [var attacker,var defender] ||
           !header.StartsWith(Notice+point+" ("+state+sides,StringComparison.Ordinal))return false;
        string rest=header[(Notice+point+" ("+state+sides).Length..];
        if(!BattleTicketMenu(b,w.Seat,id,rest) ||
           prefix.Split("battleId=\"",StringSplitOptions.None).Skip(1).Any(s=>!s.StartsWith(id+"\"",StringComparison.Ordinal)) ||
           prefix.Split("battle:",StringSplitOptions.None).Skip(1).Any(s=>!s.StartsWith(id,StringComparison.Ordinal) ||
               s.Length<=id.Length || s[id.Length] is not ('"' or '.')))return false;
        bool Side(string label,int index)=>index==w.Seat ? label==$"E{index} (You)" :
            label==$"E{index}" || label.StartsWith($"E{index} (",StringComparison.Ordinal) && label.EndsWith(')');
        return Side(attacker,a) && Side(defender,d) && BattleTicketRounds(b,tail);
    }

    // Opening the pages can append thousands of independent round-zero
    // projection checks. Keep the full ledger and every actual order check.
    static Check[] BattleTicketActionChecks(List<Check> all,int start,int opening,int resumed)
    {
        if(start<0 || opening!=start+1 || resumed<opening || resumed>all.Count)return [];
        for(int i=opening;i<resumed;i++)
            if(all[i].Round!=0 || all[i].Stage is "OrderReceipt" or "ActionFrames" or "ExecutionPair" or
                "GameEffect" or "NativeApproach" or "FeedbackFacts")return [];
        return [all[start],..all.Skip(resumed)];
    }

    // The same battle must still be the viewer's manual phase on the page
    // that the single-tool response and the receiver decision both used.
    static bool BattleTicketManual(ActionWitness w)
    {
        if(w.Kind!="goto_and_create_battle" ||
           w.After.P("Military").List("ActiveBattles").ToArray() is not [var b] ||
           !DecisionKeys(b) || !UniqueKeys(b) || b.P("IsFinished").ValueKind!=JsonValueKind.False ||
           RosterNumber(b.P("BattleGuid")).ToString()!=BattleTicketId(w.Body) ||
           b.S("BattleState")!="ContenderRound" || b.I("CurrentRound")<0 || b.I("EmpirePlayingIndex")!=w.Seat)return false;
        int attacker=b.I("AttackerEmpireIndex"),defender=b.I("DefenderEmpireIndex");
        if(attacker is <0 or >3 || defender is <0 or >3 || attacker==defender ||
           attacker!=w.Seat && defender!=w.Seat)return false;
        var v=b.P("ViewerTurn");
        return DecisionKeys(v) && v.I("EmpireIndex")==w.Seat && v.S("BattleState")==b.S("BattleState") &&
            v.I("CurrentTurn")>=0 && v.B("PlayerControlEnabled") && v.B("RequireManualBattles") &&
            v.B("OwnContenderVerified") && v.P("ForceAIControl").ValueKind==JsonValueKind.False;
    }

    // CompareActions supplies the original checks from the physical action
    // pages. A synthetic ticket and observations alone do not meet this gate.
    static bool BattleTicketArchive(ActionWitness w,J row,J tool,Check[] facts,bool progress=false)=>
        facts.Count(c=>c.Stage=="OrderReceipt" && c.Key==w.Kind && c.Frame==-1)==1 &&
        facts.Count(c=>c.Stage=="OrderReceipt" && c.Key==w.Kind+".Execution" && c.Frame==w.Frame)==1 &&
        facts.Count(c=>c.Stage=="OrderReceipt")==2 &&
        facts.Count(c=>c.Stage=="ActionFrames" && c.Frame==w.Frame && c.Key==w.Kind)==1 &&
        BattleTicketSuffix(w,row,tool,facts) && (!progress || BattleTicketManual(w));

    static bool BattleTicketSuffix(ActionWitness w,J row,J tool,Check[] facts)
    {
        string name=tool.S("ToolName"),vm=w.Primary.S("VerificationMessage"),core="SUCCESS: "+vm;
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        if(w.Delivery!=null || w.Phase!=1 || vm.Split('\n') is not [_,_] || row.S("VerificationMessage")!=vm ||
           row.S("ActionId")!=tool.S("ToolCallId") || !SuccessfulOrder(row) || !SuccessfulOrder(w.Primary) ||
           w.Primary.I("OutcomeKind")!=1 || w.Primary.S("ActionType")!=w.Kind || w.Primary.S("OrderType")!=w.Order ||
           !UniqueKeys(w.Primary) || !UniqueKeys(w.Args) || !UniqueKeys(w.Parameters) ||
           !OwnSingleActionBound(w,row,tool,0,1,name) || !DraftCancellationClock(tool,w.Before,w.After) ||
           tool.S("ArgumentsJson")!=w.Args.GetRawText() || tool.S("ErrorCode")!="" ||
           tool.At("Delivery.OrderText").Known() || tool.At("Delivery.MovementAlert").Known() ||
           VerifiedBody(tool.P("Delivery"),w.Body)!=w.Body || a.S("GameId")=="" || a.S("GameId")!=b.S("GameId") ||
           a.S("LoadId")=="" || a.S("LoadId")!=b.S("LoadId") || !PositiveId(a.P("EmpireGuid").Value()) ||
           !SameData(a.P("EmpireGuid"),b.P("EmpireGuid")) || b.I("SandboxFrame")!=w.Frame ||
           new[]{a,b}.Any(m=>!UniqueKeys(m) || m.I("EmpireIndex")!=w.Seat || m.I("Turn")!=w.T ||
               m.S("BridgeVersion")!="0.6.20" || m.I("NumberOfMajorEmpires")!=4 || !m.B("IsAlive") || m.P("WorldSeed").Known()) ||
           new[]{w.Before,w.After}.Any(v=>!HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any()) ||
           !BattleTicketBoundary(w,core))return false;
        if(facts.Any(c=>c.Turn!=w.T || c.Seat!=w.Seat || c.Round!=w.Round || c.Stage is
                ("ActionFrames" or "ExecutionPair" or "OrderReceipt" or "GameEffect") && c.Status!="Match") ||
           facts.Count(c=>c.Stage=="ExecutionPair" && c.Frame==w.Frame && c.Key==w.Kind)!=1)return false;
        var feedback=facts.Where(c=>c.Stage=="FeedbackFacts").ToArray();
        if(feedback.Any(c=>c.Frame!=w.Frame))return false;
        if((name,w.Kind,w.Order)==("attack","goto_and_create_battle","OrderGoToAndCreateBattle"))
        {
            string actor=w.Parameters.S("attackerArmyGuid");
            J[] Own(J v)=>v.P("Military").List("OwnArmies").Where(x=>x.P("ArmyGuid").Value()==actor).Take(2).ToArray();
            return feedback is [{Key:"goto_and_create_battle.QueuedOnly",Status:"Missing"},
                                {Key:"goto_and_create_battle.Position",Status:"Missing"}] &&
                new[]{"Intent","Actor","VisibleTarget","Route","NewApproach"}.All(key=>
                    facts.Count(c=>c.Stage=="GameEffect" && c.Key==w.Kind+"."+key && c.Frame==w.Frame)==1) &&
                w.Primary.S("SubmittedTargetKind")=="Army" && PositiveId(actor) && w.Args.P("armyId").Value()==actor &&
                ApproachOptions(w.Args,w.Parameters) && Own(w.Before) is [var from] && Own(w.After) is [var to] &&
                ApproachFeedback(core,actor,from,to,a,b,w.Seat,w.Primary.I("SubmittedTargetTile"));
        }
        return (name,w.Kind,w.Order)==("army_upkeep","further_actions","OrderFurtherActions") &&
            feedback is [{Key:"RoutePositionsDestinationAndStatus",Status:"Mismatch"}] &&
            facts.Count(c=>c.Stage=="GameEffect" && c.Key=="SelectedRoutesAndStatus" && c.Frame==w.Frame)==1 &&
            Continuations(w) is [{Active:false,AtSite:true}] routes &&
            ContinuationText(core,a.I("SandboxFrame"),w.Frame,routes,w)==true;
    }

    bool BattleTicketPassage(int sender,int recipient)=>MilitaryPassage(sender) && MilitaryPassage(recipient);

    object ReceiptWindowReport()
    {
        const string scope="Next recorded same-session call versus the legacy comparison call. A retry attempt is not a new call. No receipt or billing inferred.";
        var rows=battleTicketSuffixes.Where(x=>BattleTicketPassage(x.From,x.To)).ToArray();
        if(rows.Length==0)return new{DiagnosticOnly=true,DeliveryCredit=0,Scope=scope,Rows=receiptWindows};
        return new{DiagnosticOnly=true,DeliveryCredit=0,Scope=scope,Rows=receiptWindows,
            BattleAlertTicketSuffix=new{ScoreCredit=0,AlertVerified=false,
                Scope="Only the exact success suffix of the signed body matches the original ticket. Separate host progress, alert text and telemetry receive no credit. Original findings remain unchanged.",
                WithSeparateProgress=rows.Count(x=>x.Progress),
                QueuedApproaches=rows.Count(x=>x.Action=="goto_and_create_battle"),
                RouteContinuations=rows.Count(x=>x.Action=="further_actions")}};
    }
}
