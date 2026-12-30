using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // Separate from CheckExpiredView. A reversible heading is not the original signed body.
    sealed record ConfirmationInterleave(int Turn,int Seat,int Round,int Sender,int Receiver,
        int PreSeq,int InterposedSeq,int PostSeq,int PanelFrame,long PanelObservation,
        int CommandFrame,long CommandObservation,int NextToolFrame,long NextToolObservation,
        int OriginalChars,int PresentedChars,int CommandChars,int FooterChars)
    {
        public string OriginalPanelStatus=>"Mismatch";
        public string HistoricalStatus=>"UnverifiedRetirement";
        public string ReceivedForm=>"Superseded";
        public bool OriginalBodyReceived=>false;
        public bool ReconstructedOriginalDigestMatches=>true;
        public int RendererCRLFChars=>2;
    }

    object ConfirmationInterleavingReport(Func<J,J> request,Func<string,int,int,int,string,bool,J> read)
    {
        var rows=new List<ConfirmationInterleave>();int unreadable=0;
        foreach(var miss in checks.Where(x=>x.Stage=="WholeFeedbackBody" && x.Key=="view_panel" && x.Status=="Mismatch")){
            try{
                var result=ConfirmationInterleaving(miss,request,read);
                if(result!=null)rows.Add(result);
            }
            // Missing optional corroboration cannot change any primary validation or grant a row.
            catch(Exception error) when(error is InvalidDataException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException){
                unreadable++;
            }
        }
        return new{Schema=1,DiagnosticOnly=true,FullBodyCredit=0,CurrentPanelCredit=0,FeedbackCredit=0,
            TargetCredit=0,ScoreCredit=0,Scope="The next same-seat request contains a historical panel. Only its heading and final CRLF differ. One other seat's pre-action index row separates the confirmation views. The next tool has its own observation.",
            Unreadable=unreadable,Rows=rows};
    }

    ConfirmationInterleave? ConfirmationInterleaving(Check miss,Func<J,J> request,Func<string,int,int,int,string,bool,J> read)
    {
        int t=miss.Turn,e=miss.Seat,r=miss.Round,limit=m.P("RedactedConfig").I("PlayerRoundsPerTurn");
        var facts=checks.Where(c=>c.Turn==t && c.Seat==e && c.Round==r).ToArray();
        bool Fact(string stage,string key,int frame,string status="Match")=>
            facts.Where(x=>x.Stage==stage && x.Key==key).ToArray() is [var item] && item.Status==status && item.Frame==frame;
        if(t<1 || e is <0 or >3 || limit is <1 or >100 || r<2 || r>=limit || miss.Frame<0 ||
           string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load) ||
           !Fact("ToolBatch","OneToOne",-1) || !Fact("HistoricalPanel","RetiredAt",miss.Frame,"UnverifiedRetirement") ||
           !Fact("WholeFeedbackBody","view_panel",miss.Frame,"Mismatch") ||
           facts.Any(x=>x.Stage=="HistoricalConfirmation") ||
           new[]{"ChosenTool","ArgumentSchema","FeedbackInRequest"}.Any(stage=>facts.Where(x=>x.Stage==stage).ToArray()
               is not [{Key:"view_panel",Status:"Match"},{Key:"battle_command",Status:"Match"}]))return null;

        bool Bound(J call,int round){
            int number=call.I("CallSequence");
            return number>0 && call.I("Turn")==t && call.I("EmpireIndex")==e && call.I("Round")==round &&
                call.I("SubPhaseIndex")==1 && call.S("PhaseKind")=="Interactive" && call.I("CallIndexWithinTurn")==round &&
                call.I("Attempts")==1 && call.P("CompactionApplied").ValueKind==K.False &&
                call.At("BudgetCheck.WireCompaction.Applied").ValueKind is (K.Undefined or K.Null or K.False) &&
                transitProviders.Contains(number) && SignPassage(call) && wireMeasures.TryGetValue(number,out var measure) && measure.Binding=="Bound";
        }
        if(calls.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==e && x.I("Round")==r && x.I("SubPhaseIndex")==1)
           .ToArray() is not [var first] || !Bound(first,r))return null;
        int from=first.I("CallSequence");
        var next=calls.Where(x=>x.I("EmpireIndex")==e && x.I("CallSequence")>from).OrderBy(x=>x.I("CallSequence")).FirstOrDefault();
        if(!Bound(next,r+1) || next.S("ServedModel")!=first.S("ServedModel"))return null;
        int to=next.I("CallSequence");
        var group=tools.Where(x=>x.I("ProviderCallSequence")==from).ToArray();
        var following=tools.Where(x=>x.I("ProviderCallSequence")==to).ToArray();
        if(group is not [var panel,var command] || panel.S("ToolName")!="view_panel" || command.S("ToolName")!="battle_command" ||
           following.Length is <1 or >64 || following.Any(x=>x.S("ToolName")!="view_panel" || x.I("OrderRows")!=0 ||
               x.I("VerifiedActions")!=0 || !x.B("Succeeded") || x.P("PendingVerification").ValueKind!=K.False ||
               x.S("ErrorCode")!="" || x.P("ReceiptId").Known() || x.P("Observation").Known() || x.At("Delivery.Schema").D()!=1))return null;
        bool Batch(J call,J doc,J[] items){
            var hashes=call.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
            return doc.Known() && CivicPanelMenu(call,doc,out var menu) && menu.Contains("view_panel") && menu.Contains("battle_command") &&
                Digest(doc.GetRawText()).Same(call.S("RequestSha256")) && OneToOne(items,hashes) &&
                !items.Where((x,i)=>!Binds(x,t,e,call.I("Round"),hashes,menu) ||
                    !hashes[i].Same(ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson")))).Any();
        }
        var source=request(first);var received=request(next);
        var ids=group.Concat(following).Select(x=>x.S("ToolCallId")).ToHashSet(StringComparer.Ordinal);
        if(ids.Count!=2+following.Length || tools.Count(x=>x.I("Turn")==t && x.I("EmpireIndex")==e &&
            ids.Contains(x.S("ToolCallId")))!=ids.Count || !Batch(first,source,group) || !Batch(next,received,following) ||
            !SameMapEchoBlock(received,group))return null;
        var messages=received.List("messages").ToArray();
        var p=panel.P("Delivery");var d=command.P("Delivery");var nextRead=following[0].P("Delivery");
        if(CivicPanelClock(p,"Input") is not {} start || start.Frame!=miss.Frame || CivicPanelClock(p,"Returned")!=start ||
           CivicPanelClock(d,"Input")!=start || CivicPanelClock(d,"Returned") is not {} end ||
           CivicPanelClock(nextRead,"Input") is not {} later || later.Frame!=end.Frame ||
           later.Observation<=end.Observation || later.Time<=end.Time ||
           messages.Length<3 || messages[^3].S("role")!="assistant" || messages[^3].List("tool_calls").ToArray() is not [var left,var right] ||
           !TypedEcho(left,panel) || !TypedEcho(right,command) ||
           !PreservedControlLabels(source,messages[..^3],t,e,start.Frame,out bool expired) || !expired)return null;
        for(int i=0;i<2;i++){
            var x=group[i];var item=messages[messages.Length-2+i];string key=x.S("ToolCallId");
            if(!x.B("Succeeded") || x.I("OrderRows")!=i || x.I("VerifiedActions")!=i || x.S("ErrorCode")!="" ||
               x.P("IsEndTurnGate").ValueKind!=K.False || x.P("PendingVerification").ValueKind!=K.False ||
               item.S("role")!="tool" || item.S("tool_call_id")!=key || item.P("name").Known() && item.S("name")!=x.S("ToolName") ||
               messages.Count(v=>v.S("tool_call_id")==key)!=1 || source.List("messages").Any(z=>
                   z.S("tool_call_id")==key || z.List("tool_calls").Any(a=>a.S("id")==key)))return null;
        }
        string wire=messages[^2].S("content"),tail=messages[^1].S("content");
        J args,selection;
        try{args=Parse(panel.S("ArgumentsJson"));selection=Parse(command.S("ArgumentsJson"));}
        catch(System.Text.Json.JsonException){return null;}
        string id=selection.P("battleId").Value();
        if(!WholeObject(args,2) || !WholeObject(selection,2) || selection.S("action")!="confirm" ||
           !PositiveId(id) || !ulong.TryParse(id,out ulong battle) || args.S("targetId")!="battle:"+id ||
           panel.P("Observation").Known() || panel.P("ReceiptId").Known() ||
           !wire.EndsWith("\r\n",StringComparison.Ordinal) || VerifiedBody(p,wire)!=null ||
           RestoredText(panel,wire,1,t,e,r,start.Frame,end.Frame,out var linked) is not {CRLF:true,Alert:false} old || linked!=id ||
           VerifiedBody(d,tail) is not {} signed || signed!=signed.TrimEnd() ||
           !tail[signed.Length..].StartsWith($"\n\n[T{t} E{e} turn response {r+1}/{limit}] ",StringComparison.Ordinal) ||
           !SharedHistoryClock(d,tail,t,e,r+1,end.Frame,"Interactive",false,battle))return null;

        const string kind="confirm_battle";
        string action=command.S("ToolCallId"),ticket=command.S("ReceiptId");
        var obs=command.P("Observation");
        if(!Fact("WholeFeedbackBody","battle_command",end.Frame) || !Fact("ActionFrames",kind,end.Frame) ||
           !Fact("ExecutionPair",kind,end.Frame) || !Fact("OrderReceipt",kind,-1) || !Fact("OrderReceipt",kind+".Execution",end.Frame) ||
           !QueueReceiptKey(ticket) || tools.Count(x=>x.S("ReceiptId").Same(ticket))!=1 ||
           orders.Count(x=>x.S("ReceiptId").Same(ticket) || x.S("ActionId")==action || x.S("ToolCallId")==action)!=1 ||
           orders.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==e && x.I("Round")==r && x.I("SubPhaseIndex")==1)
               .ToArray() is not [var order] || !AttemptIds(order,command,1,0,1) || order.S("ActionId")!=action ||
           order.S("ActionType")!=kind || order.S("OrderType")!="OrderBattleConfirmation" || order.S("PhaseKind")!="Interactive" ||
           order.I("SubPhase")!=r || !SuccessfulOrder(order) || order.S("Outcome")!="Applied" ||
           !WholeObject(order.P("Parameters"),1) || order.P("Parameters").S("battleGuid")!=id ||
           obs.S("GameId")!=game || obs.S("LoadId")!=load || obs.I("Turn")!=t || obs.I("EmpireIndex")!=e ||
           obs.I("InputFrame")!=start.Frame || obs.I("ReturnedFrame")!=end.Frame ||
           obs.List("ActionIds").ToArray() is not [var keyId] || keyId.ValueKind!=K.String || keyId.Value()!=action ||
           !evidenceBySeat.TryGetValue((t,e),out var cache) || cache[ticket].ToArray() is not [var execution] ||
           !AlignExecution(order,execution.row,0,1,out var raw) || raw.I("OutcomeKind")!=1)return null;

        // Seq is run-wide. Admit exactly one independently bound foreign pre-action row.
        // Neither the other seat's observations nor the next tool replace an endpoint.
        if(views.Where(x=>x.S("ActionId")==action).ToArray() is not [var pre,var post] ||
           pre.S("Stage")!="pre_action" || post.S("Stage")!="post_settle" ||
           pre.I("SandboxFrame")!=start.Frame || post.I("SandboxFrame")!=end.Frame ||
           new[]{pre,post}.Any(x=>x.I("Turn")!=t || x.I("Seat")!=e || x.S("ActionType")!=kind || x.S("ToolName")!="battle_command"))return null;
        int seq=pre.I("Seq");
        int index=Array.FindIndex(views,x=>x.I("Seq")==seq);
        if(seq<=0 || seq+2L!=post.I("Seq") || index<0 || index+2L>=views.Length ||
           views.Count(x=>x.I("Seq")>=seq && x.I("Seq")<=seq+2)!=3 ||
           views[index+1].I("Seq")!=seq+1 || views[index+2].I("Seq")!=seq+2)return null;
        var other=views[index+1];int peer=other.I("Seat"),f=other.I("SandboxFrame");
        string foreign=other.S("ActionId");
        if(peer is <0 or >3 || peer==e || other.I("Turn")!=t || f<=start.Frame || f>=end.Frame ||
           other.S("Stage")!="pre_action" || string.IsNullOrWhiteSpace(foreign) || foreign==action ||
           views.Count(x=>x.S("ActionId")==foreign && x.S("Stage")=="pre_action")!=1 ||
           orders.Where(x=>x.S("ActionId")==foreign).ToArray() is not [var independent] ||
           independent.I("Turn")!=t || independent.I("EmpireIndex")!=peer || independent.S("ActionType")!=other.S("ActionType") ||
           independent.S("ToolCallId")==action ||
           orders.Count(x=>x.S("ReceiptId").Same(independent.S("ReceiptId")) || x.S("ToolCallId")==independent.S("ToolCallId"))!=1 ||
           !QueueReceiptKey(independent.S("ReceiptId")) || independent.S("ReceiptId").Same(ticket) ||
           tools.Where(x=>x.S("ReceiptId").Same(independent.S("ReceiptId"))).ToArray() is not [var tool] ||
           tool.S("ToolName")!=other.S("ToolName") || !AttemptIds(independent,tool,1,0,1) ||
           tools.Count(x=>x.S("ToolCallId")==tool.S("ToolCallId"))!=1 ||
           calls.Where(x=>x.I("CallSequence")==tool.I("ProviderCallSequence")).ToArray() is not [var interleavingCall] ||
           interleavingCall.I("Turn")!=t || interleavingCall.I("EmpireIndex")!=peer || interleavingCall.I("Round")!=tool.I("Round") ||
           interleavingCall.I("SubPhaseIndex")!=1 || interleavingCall.S("PhaseKind")!="Interactive" ||
           tool.At("Delivery.Schema").D()!=1 || tool.At("Delivery.InputFrame").D()!=f || CivicPanelClock(tool.P("Delivery"),"Input") is not {} interposed ||
           interposed.Time<=start.Time || interposed.Time>=end.Time)return null;
        var triple=new[]{pre,other,post};
        if(triple.Any(x=>string.IsNullOrWhiteSpace(x.S("RelativePath")) || x.S("Sha256").Length!=64 ||
              !x.S("Sha256").All(char.IsAsciiHexDigit)) ||
           triple.Select(x=>x.S("RelativePath")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=3 ||
           triple.Select(x=>x.S("Sha256")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=3)return null;
        J Load(J x)=>read(x.S("RelativePath"),t,x.I("Seat"),x.I("SandboxFrame"),x.S("Sha256"),false);
        var before=Load(pre);var after=Load(post);var middle=Load(other).P("Meta");
        if(middle.S("GameId")!=game || middle.S("LoadId")!=load || middle.I("EmpireIndex")!=peer || middle.I("Turn")!=t ||
           CivicPanelClock(middle,"")!=interposed || before.At("Meta.GameId").Value()!=game || before.At("Meta.LoadId").Value()!=load ||
           !ConfirmedDeployment(before,after,p,d,nextRead,t,e,battle))return null;
        return new(t,e,r,from,to,seq,seq+1,seq+2,start.Frame,start.Observation,end.Frame,end.Observation,
            later.Frame,later.Observation,old.OriginalChars,wire.Length,signed.Length,tail.Length-signed.Length);
    }
}
