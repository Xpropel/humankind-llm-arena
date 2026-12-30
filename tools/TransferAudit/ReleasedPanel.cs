using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A frame stamped onto a retiring panel belongs to the emitted batch.
    // The next observation may be later even without intervening player orders.
    // A historical match never certifies a current panel or a new observation.
    sealed record BattleChange(int Proposer,ulong Id);
    const string MountedBattle="\n[Dynamic Palette Update — Newly Mounted Tool(s) Now Active in Your Function List for the Next Round: `battle_command`]";
    static BattleChange? PendingDecisions(J view,int turn,int seat)
    {
        var meta=view.P("Meta");
        if(meta.I("Turn")!=turn || meta.I("EmpireIndex")!=seat || !HasRows(view,"UnavailableSections") ||
           view.List("UnavailableSections").Any() || !HasRows(view.P("Diplomacy"),"MajorRelations") ||
           !HasRows(view.P("Military"),"ActiveBattles") || !HasRows(meta,"MandatoryTurnBlockers"))return null;
        var rows=view.P("Diplomacy").List("MajorRelations").ToArray();
        if(rows.Any(x=>x.P("OtherEmpireIndex").D() is not >=0 || x.I("OtherEmpireIndex")==seat) ||
           rows.Select(x=>x.I("OtherEmpireIndex")).Distinct().Count()!=rows.Length ||
           rows.Where(x=>x.P("PendingAgreementProposition").Known()).ToArray() is not [var peer])return null;
        int other=peer.I("OtherEmpireIndex");
        var offer=peer.P("PendingAgreementProposition");
        if(offer.S("Status")!="Proposed" || offer.P("InitiatorEmpireIndex").D()!=other ||
           offer.P("SignerEmpireIndex").D()!=seat || offer.P("TurnProposed").D() is not >0 || offer.I("TurnProposed")>turn ||
           meta.List("MandatoryTurnBlockers").ToArray() is not [var blocker] || blocker.S("Category")!="ActiveBattle" ||
           !ulong.TryParse(blocker.S("ReferenceId"),System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out ulong id) ||
           id==0 || id.ToString(System.Globalization.CultureInfo.InvariantCulture)!=blocker.S("ReferenceId"))return null;
        if(view.P("Military").List("ActiveBattles").Where(x=>x.P("BattleGuid").Value()==blocker.S("ReferenceId")).ToArray() is not [var fight] ||
           fight.S("BattleState")!="ContenderRound" || fight.P("IsFinished").ValueKind!=JsonValueKind.False ||
           fight.At("ViewerTurn.EmpireIndex").D()!=seat || !fight.P("ViewerTurn").B("OwnContenderVerified") ||
           fight.At("ViewerTurn.BattleState").Value()!="ContenderRound")return null;
        return new(other,id);
    }

    static bool ActiveBattleChanged(J before,J after,J afterRequest)
    {
        // Bind the newly available action to the two verified tool lists.
        if(!HasRows(before,"ActiveTools") || !HasRows(after,"ActiveTools") || !HasRows(afterRequest,"tools"))return false;
        var left=before.List("ActiveTools").Select(x=>x.Value()).ToArray();
        var right=after.List("ActiveTools").Select(x=>x.Value()).ToArray();
        var actual=afterRequest.List("tools").Select(x=>x.At("function.name").Value()).ToArray();
        return left.Length>0 && left.All(x=>x!="") && !left.Contains("battle_command") &&
            left.Distinct().Count()==left.Length && right.Length==left.Length+1 && right.Length==actual.Length &&
            left.Append("battle_command").ToHashSet().SetEquals(right) && right.ToHashSet().SetEquals(actual);
    }

    static bool ReleasedPanelClock(J panel,string wire,J operation,string tail,int turn,int seat,int response,
        int resumed,decimal? observed,bool offered,out string original,BattleChange? battle=null)
    {
        original="";
        int from=panel.I("InputFrame"),sent=operation.I("ReturnedFrame");
        if(!offered || from<0 || sent<=from || resumed<sent || turn<=0 || seat<0 || response<2 ||
           operation.I("InputFrame")!=from || operation.At("InputObservation").D()!=panel.P("ReturnedObservation").D() ||
           !(operation.P("ReturnedObservation").D()>operation.P("InputObservation").D()) ||
           !(observed>=operation.P("ReturnedObservation").D()) ||
           resumed>sent && !(observed>operation.P("ReturnedObservation").D()) ||
           VerifiedBody(operation,tail) is not {} clean)return false;
        string footer=tail[clean.Length..];
        if(footer.Length>880)return false;
        if(battle!=null){
            if(battle.Proposer<0 || battle.Proposer==seat || battle.Id==0 ||
               !footer.StartsWith(MountedBattle,StringComparison.Ordinal))return false;
            footer=footer[MountedBattle.Length..];
        }
        string clock=$"\n\n[T{turn} E{seat} turn response {response}/";
        int stop=footer.IndexOf(']');
        if(!footer.StartsWith(clock,StringComparison.Ordinal) || stop<=clock.Length ||
           !int.TryParse(footer[clock.Length..stop],System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out int limit) ||
           limit<response || limit>10000)return false;
        string reminder=battle==null?
           $"\nAt T{turn} E{seat} F{sent}, no tactical input is due from you. Continue other actions if needed. "+
           "If finished, use end_turn(summary=\"...\") last with your own nonempty summary. This records your intent. "+
           "The game can ask you for further decisions this turn.":
           $" Tactical instructions from frames before T{turn} E{seat} F{sent} have expired. Check current controls before acting."+
           $" Your observed decisions at frame {sent}: DiplomaticProposal {battle.Proposer}:Agreement:Proposed, ActiveBattle {battle.Id}.\n"+
           $"Manual input for E{seat} at T{turn} F{sent}. Instant resolution and AI delegation are disabled.\n"+
           $"battleId={battle.Id}, phase=ContenderRound. Inspect view_panel(tab=\"military\",targetId=\"battle:{battle.Id}\"). "+
           "Use end_round to finish this phase.";
        string exact=clock+$"{limit}] {limit-response+1} response(s) left including this one."+reminder;
        if(footer!=exact)return false;
        if(wire.EndsWith("\r\n",StringComparison.Ordinal))wire=wire[..^2];
        return ReverseOldPanel(panel,wire,turn,seat,response,sent,out original);
    }

    static bool SameReleasedBatch(J[] group,J request,int turn,int seat,int round,int seq,J panel,string text)
    {
        if(group.Length<2 || group.Length>128 || !SameMapEchoBlock(request,group))return false;
        var entries=request.List("messages").ToArray();
        var end=entries.Reverse().TakeWhile(x=>x.S("role")=="tool").Reverse().ToArray();
        if(end.Length!=group.Length || entries.Length<=end.Length)return false;
        var assistant=entries[entries.Length-end.Length-1];
        var echo=assistant.List("tool_calls").ToArray();
        if(assistant.S("role")!="assistant" || echo.Length!=group.Length)return false;
        var start=panel.P("Delivery");bool found=false;
        for(int i=0;i<group.Length;i++){
            var row=group[i];var stamp=row.P("Delivery");string id=row.S("ToolCallId");
            if(row.I("Turn")!=turn || row.I("EmpireIndex")!=seat || row.I("Round")!=round || !row.B("Succeeded") ||
               row.P("PendingVerification").ValueKind!=JsonValueKind.False || row.I("ProviderCallSequence")!=seq ||
               id=="" || end[i].S("tool_call_id")!=id || !TypedEcho(echo[i],row) ||
               entries.Count(x=>x.S("role")=="tool" && x.S("tool_call_id")==id)!=1 ||
               stamp.I("Schema")!=1 || stamp.I("InputFrame")!=start.I("InputFrame") ||
               stamp.P("InputObservation").D()!=start.P("InputObservation").D())return false;
            if(i==group.Length-1){
                if(row.S("ToolName") is not ("city_workers" or "research_queue") || row.I("OrderRows")!=1 || row.I("VerifiedActions")!=1 ||
                   row.S("ReceiptId")=="")return false;
                continue;
            }
            if(row.S("ToolName") is not ("map_atlas" or "map_pins" or "map_route" or "view_panel" or "map_hex" or "inspect_definition" or "read_manual") ||
               row.I("OrderRows")!=0 || row.I("VerifiedActions")!=0 || row.S("ReceiptId")!="" ||
               stamp.I("ReturnedFrame")!=start.I("InputFrame") ||
               stamp.P("ReturnedObservation").D()!=start.P("InputObservation").D())return false;
            if(id!=panel.S("ToolCallId"))continue;
            if(found || end[i].S("content")!=text || row.S("ToolName")!="view_panel" ||
               stamp.GetRawText()!=start.GetRawText())return false;
            found=true;
        }
        return found;
    }

    bool ReleasedPanel(J tool,string text,J first,J next,J request,J resumed,int current,out string old)
    {
        old="";
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round"),seq=first.I("CallSequence");
        if(first.S("PhaseKind")!="Interactive" || next.S("PhaseKind")!="Interactive" ||
           !Valid(first) || !Valid(next) || !resumed.B("Succeeded") || resumed.I("ProviderCallSequence")!=next.I("CallSequence") ||
           resumed.I("Turn")!=t || resumed.I("EmpireIndex")!=e || resumed.I("Round")!=r+1 ||
           resumed.At("Delivery.InputFrame").D()!=current || resumed.At("Delivery.Schema").D()!=1 ||
           request.List("tools").Count(x=>x.At("function.name").Value()=="end_turn")!=1)return false;
        var group=tools.Where(k=>k.I("ProviderCallSequence")==seq).ToArray();
        if(!OneToOne(group,first.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray()) ||
           !SameReleasedBatch(group,request,t,e,r,seq,tool,text))return false;
        var last=group[^1];var anchor=last.P("Delivery");
        bool research=last.S("ToolName")=="research_queue";
        if(orders.Where(z=>z.S("ReceiptId")==last.S("ReceiptId")).ToArray() is not [var op] ||
           op.I("Turn")!=t || op.I("EmpireIndex")!=e || op.I("Round")!=r || op.S("ActionId")=="" ||
           op.S("ToolCallId")!=last.S("ToolCallId") || op.S("ActionType")!=(research?"move_technology":"adjust_workplace_population") ||
           op.S("OrderType")!=(research?"OrderMoveTechnologyInQueue":"OrderMoveWorkplacePopulation") || op.S("Outcome")!="Applied" || !SuccessfulOrder(op))return false;
        var bound=views.Where(v=>v.S("ActionId")==op.S("ActionId")).OrderBy(v=>v.I("Seq")).ToArray();
        if(bound is not [var before,var after] || before.I("Seq")<=0 || after.I("Seq")!=before.I("Seq")+1)return false;
        BattleChange? pending=null;
        bool View(J v,string kind,string side){
            int f=anchor.I(side+"Frame");
            if(v.S("Stage")!=kind || v.I("Turn")!=t || v.I("Seat")!=e || v.I("SandboxFrame")!=f ||
               v.S("ToolName")!=last.S("ToolName") || v.S("ActionType")!=op.S("ActionType") || v.S("Sha256").Length!=64)return false;
            var view=ReadView(v.S("RelativePath"),t,e,f,v.S("Sha256"),false);
            var n=view.At("Meta.SeatObservationSequence").D();
            if(research && side=="Returned")pending=PendingDecisions(view,t,e);
            return n>0 && n==anchor.P(side+"Observation").D();
        }
        if(!View(before,"pre_action","Input") || !View(after,research?"post_accept":"post_settle","Returned") ||
            BoundCompletionRows(bound,op,last).Length!=1 || research && (pending==null || !ActiveBattleChanged(first,next,request)))return false;
        return ReleasedPanelClock(tool.P("Delivery"),text,anchor,request.List("messages").Last().S("content"),
            t,e,r+1,current,resumed.At("Delivery.InputObservation").D(),true,out old,pending);
    }
}
