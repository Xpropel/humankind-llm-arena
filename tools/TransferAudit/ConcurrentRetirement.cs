using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // Separate the host stamp attached to an obsolete panel at the end
    // of a tool batch from the next time this player reaches the engine.
    // No private readings from another player enter a player message.
    sealed record InterleavedClock(int Seat,int Turn,int Open,int Sent,int Resumed,int First,int Next,int PostSeq,int PreSeq);
    sealed record LinkedTransition(int Turn,int Seat,int Seq,int Stop,int StartFrame,int EndFrame,int Call);
    static bool ContiguousOtherSeat(InterleavedClock w,IReadOnlyList<LinkedTransition> steps)
    {
        if(w.Seat<0 || w.Turn<=0 || w.Open<0 || w.Open>=w.Sent || w.Sent>=w.Resumed ||
           w.First<1 || w.Next<=w.First || w.PostSeq<1 || steps.Count<1 || steps.Count>64 ||
           (long)w.PreSeq-w.PostSeq!=1+2L*steps.Count)return false;
        int frame=w.Sent,seq=w.PostSeq,last=w.First;
        foreach(var x in steps){
            if(x.Turn!=w.Turn || x.Seat<0 || x.Seat==w.Seat || x.Seq!=seq+1 || x.Stop!=x.Seq+1 ||
               x.StartFrame!=frame || x.EndFrame<=x.StartFrame || x.EndFrame>w.Resumed ||
               x.Call<=w.First || x.Call<last || x.Call>=w.Next)return false;
            frame=x.EndFrame;seq=x.Stop;last=x.Call;
        }
        return frame==w.Resumed && seq+1==w.PreSeq;
    }
    static bool ReconstructConcurrent(InterleavedClock w,IReadOnlyList<LinkedTransition> steps,J p,string text,
        J receipt,string tail,int reply,string phase,out string old,ulong deployment=0)
    {
        old="";
        if(phase!="Interactive" || !ContiguousOtherSeat(w,steps) || p.I("InputFrame")!=w.Open ||
            receipt.I("InputFrame")!=w.Open || receipt.I("ReturnedFrame")!=w.Sent ||
            receipt.P("InputObservation").D()!=p.P("ReturnedObservation").D() ||
            !(receipt.P("ReturnedObservation").D()>receipt.P("InputObservation").D()) ||
            !SharedHistoryClock(receipt,tail,w.Turn,w.Seat,reply,w.Sent,phase,false,deployment))return false;
        // Earlier tools can retain exactly one renderer CRLF.
        if(text.EndsWith("\r\n",StringComparison.Ordinal))text=text[..^2];
        return ReverseOldPanel(p,text,w.Turn,w.Seat,reply,w.Sent,out old);
    }
    bool ConcurrentRetirement(J tool,string text,J first,J next,J request,J resumed,int current,out string original)
    {
        original="";
        int turn=tool.I("Turn"),seat=tool.I("EmpireIndex"),seq=first.I("CallSequence"),after=next.I("CallSequence");
        var p=tool.P("Delivery");var start=p.I("InputFrame");
        if(first.S("PhaseKind")!="Interactive" || next.S("PhaseKind")!="Interactive" ||
            !Valid(first) || !Valid(next) || tool.I("OrderRows")!=0 || tool.I("VerifiedActions")!=0 ||
            tool.I("PendingVerification")>0 || !tool.B("Succeeded") || !resumed.B("Succeeded") ||
            resumed.I("ProviderCallSequence")!=after || resumed.I("Round")!=tool.I("Round")+1 ||
            resumed.At("Delivery.InputFrame").D()!=current)return false;
        var group=tools.Where(x=>x.I("ProviderCallSequence")==seq).ToArray();
        var messages=request.List("messages").Reverse().TakeWhile(x=>x.S("role")=="tool").Reverse().ToArray();
        if(group.Length!=2 || messages.Length!=2 || group[0].S("ToolCallId")!=tool.S("ToolCallId") ||
           !OneToOne(group,first.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray()) ||
           !group.Select(x=>x.S("ToolCallId")).SequenceEqual(messages.Select(x=>x.S("tool_call_id"))) ||
           messages[0].S("content")!=text)return false;
        var last=group[1];var proof=last.P("Delivery");
        int sent=proof.I("ReturnedFrame");
        if(last.I("EmpireIndex")!=seat || last.I("Turn")!=turn || last.I("Round")!=tool.I("Round") ||
           last.S("ToolName")!="move_army" || resumed.S("ToolName")!="battle_command" ||
           start<0 || sent<=start || current<=sent || !(resumed.At("Delivery.InputObservation").D()>proof.P("ReturnedObservation").D()))
            return false;

        J Operation(J toolRow){
            if(!toolRow.B("Succeeded") || toolRow.I("OrderRows")!=1 || toolRow.I("VerifiedActions")!=1 ||
               toolRow.I("PendingVerification")>0 || toolRow.S("ReceiptId")=="" || toolRow.S("ToolCallId")=="")return default;
            var match=orders.Where(o=>o.I("Turn")==turn && o.I("EmpireIndex")==toolRow.I("EmpireIndex") &&
               o.I("Round")==toolRow.I("Round") && o.S("ToolCallId")==toolRow.S("ToolCallId") && o.S("ReceiptId")==toolRow.S("ReceiptId")).ToArray();
            return match is [var v] && v.S("Outcome")=="Applied" && SuccessfulOrder(v) && v.S("ActionId")!=""?v:default;
        }
        J At(J record,J source,string kind,int frame,string observation){
            var matches=views.Where(x=>x.S("ActionId")==record.S("ActionId") && x.S("Stage")==kind).ToArray();
            if(matches is not [var v] || v.I("Seat")!=source.I("EmpireIndex") || v.I("Turn")!=turn || v.I("SandboxFrame")!=frame ||
               v.S("ActionType")!=record.S("ActionType") || v.S("ToolName")!=source.S("ToolName") || v.I("Seq")<=0 ||
               source.I("Round")!=record.I("Round") || source.I("Turn")!=turn || v.S("Sha256").Length!=64)return default;
            var view=ReadView(v.S("RelativePath"),turn,v.I("Seat"),frame,v.S("Sha256"),false);
            var stamp=view.At("Meta.SeatObservationSequence").D();
            if(stamp is not >0 || stamp!=source.At("Delivery."+observation).D())return default;
            return v;
        }
        var action=Operation(last);var resumedAction=Operation(resumed);
        if(action.S("ActionType")!="move_army" || resumedAction.S("ActionType")!="battle_tactical")return false;
        var prior=At(action,last,"pre_action",start,"InputObservation");
        var post=At(action,last,"post_settle",sent,"ReturnedObservation");
        var pre=At(resumedAction,resumed,"pre_action",current,"InputObservation");
        if(!prior.Known() || !post.Known() || !pre.Known() || prior.I("Seq")+1!=post.I("Seq"))return false;
        var scope=new InterleavedClock(seat,turn,start,sent,current,seq,after,post.I("Seq"),pre.I("Seq"));
        var middle=views.Where(x=>x.I("Seq")>scope.PostSeq && x.I("Seq")<scope.PreSeq).OrderBy(x=>x.I("Seq")).ToArray();
        if(middle.Length<2 || middle.Length>128 || middle.Length%2!=0)return false;
        var steps=new List<LinkedTransition>();
        for(int i=0;i<middle.Length;i+=2){
            var v=middle[i];var b=middle[i+1];
            if(v.S("ActionId")!=b.S("ActionId") || v.S("ActionId")=="" || v.S("Stage")!="pre_action" || b.S("Stage")!="post_settle" ||
               orders.Where(x=>x.S("ActionId")==v.S("ActionId")).ToArray() is not [var foreign] ||
               tools.Where(x=>x.S("ReceiptId")==foreign.S("ReceiptId") && x.S("ToolCallId")==foreign.S("ToolCallId")).ToArray() is not [var src] ||
               Operation(src).S("ActionId")!=v.S("ActionId") || src.At("Delivery.InputFrame").D()!=v.I("SandboxFrame") ||
               src.At("Delivery.ReturnedFrame").D()!=b.I("SandboxFrame") ||
               !(src.At("Delivery.ReturnedObservation").D()>src.At("Delivery.InputObservation").D()) ||
               !At(foreign,src,"pre_action",v.I("SandboxFrame"),"InputObservation").Known() ||
               !At(foreign,src,"post_settle",b.I("SandboxFrame"),"ReturnedObservation").Known())return false;
            steps.Add(new(v.I("Turn"),v.I("Seat"),v.I("Seq"),b.I("Seq"),v.I("SandboxFrame"),b.I("SandboxFrame"),src.I("ProviderCallSequence")));
        }
        var args=Parse(resumed.S("ArgumentsJson"));
        var act=resumedAction.P("Parameters");
        if(resumedAction.S("OrderType")!="OrderBattleEndDeployment" || act.S("operation")!="end_deployment" ||
           act.S("phase")!="Deployment" || !UniqueKeys(args) || args.ValueKind!=JsonValueKind.Object || args.EnumerateObject().Count()!=2 ||
           args.S("action")!="end_deployment" || !ulong.TryParse(act.S("battleGuid"),out ulong deployed) || deployed==0 ||
           deployed.ToString(System.Globalization.CultureInfo.InvariantCulture)!=act.S("battleGuid") ||
           args.P("battleId").Value()!=act.S("battleGuid"))return false;
        foreach(var item in new[]{post,pre}){
           var view=ReadView(item.S("RelativePath"),turn,seat,item.I("SandboxFrame"),item.S("Sha256"),false);
           if(!HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
              view.P("Military").List("ActiveBattles").Where(x=>x.P("BattleGuid").Value()==act.S("battleGuid")).ToArray() is not [var active] ||
              active.S("BattleState")!="Deployment" || active.At("Report.SimulationBattleState").Value()!="Deployment" ||
              active.P("IsFinished").ValueKind!=JsonValueKind.False || !active.P("ViewerTurn").B("OwnContenderVerified") ||
              active.At("ViewerTurn.DeploymentReady").ValueKind!=JsonValueKind.False ||
              active.At("ViewerTurn.CurrentTurn").Value()!=act.S("battleTurn"))return false;
        }
        return ReconstructConcurrent(scope,steps,p,text,proof,messages[^1].S("content"),next.I("Round"),next.S("PhaseKind"),out original,deployed);
    }
}
