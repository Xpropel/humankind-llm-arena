using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // Delivery only. No battle/army/route evidence and no scoring calls.
    private sealed record TextPage(int Slot,int OriginalChars,int PresentedChars,bool CRLF,bool Alert);
    private sealed record TextReceipt(int Turn,int Seat,int Round,int Sent,int Received,int Tools,
        int OpenFrame,long OpenObservation,int RetiredFrame,long RetiredObservation,int NextFrame,long NextObservation,
        int ConfirmedOrders,int RejectedOrders,int FailedReads,int FooterChars,TextPage[] Pages);
    private readonly List<TextReceipt> textCandidates=[];

    private TextReceipt[] RetiredTextRows()
    {
        var stricter=IssuedArmyHistory().Select(h=>h.Sent).ToHashSet();
        return textCandidates.Where(row=>!stricter.Contains(row.Sent) &&
            textCandidates.Count(x=>x.Sent==row.Sent || x.Received==row.Received)==1 &&
            calls.Where(x=>x.I("CallSequence")==row.Sent).ToArray() is [var a] && SignPassage(a) &&
            calls.Where(x=>x.I("CallSequence")==row.Received).ToArray() is [var b] && SignPassage(b)).ToArray();
    }
    private object RetiredTextReport()
    {
        var rows=RetiredTextRows();
        return new{DiagnosticOnly=true,FullBodyCredit=0,CurrentPanelCredit=0,TargetCredit=0,
            Scope="Exact old text in the next same-seat request. Only the historical heading and one optional renderer CRLF differ. No view or execution result is inferred.",
            RestoredText=rows.Sum(x=>x.Pages.Length),Rows=rows};
    }

    private static TextPage? RestoredText(J tool,string wire,int slot,int t,int e,int r,int start,int end,out string battle)
    {
        battle="";
        J arg;try{arg=Parse(tool.S("ArgumentsJson"));}catch(JsonException){return null;}
        var p=tool.P("Delivery");
        if(tool.S("ToolName")!="view_panel" || !tool.B("Succeeded") || !WholeObject(arg,2) ||
           !UniqueKeys(arg) || arg.S("tab")!="military" || p.P("OrderText").Known() ||
           p.P("ReadAlert").Known() || p.P("MovementAlert").Known() || wire.Length is <2 or >1000000)return null;
        string[] id=arg.S("targetId").Split(':');
        if(id is ["battle",_] or ["battle",_,"roster" or "support" or "targets"] && PositiveId(id[1]))battle=id[1];
        else if(id is not ["range",_,"1" or "2"] || !PositiveId(id[1]))return null;
        bool cr=wire.EndsWith("\r\n",StringComparison.Ordinal);
        string body=cr?wire[..^2]:wire;
        string label=$"[Player view T{t} E{e} F{start}]\n";
        if(body!=body.TrimEnd() || !ReverseOldPanel(p,body,t,e,r+1,end,out var original) ||
           !original.StartsWith(label,StringComparison.Ordinal) || original!=original.TrimEnd() ||
           original[label.Length..]!=body[(body.IndexOf('\n')+1)..] ||
           PanelAnswer(tool,original,out var clean)!=(p.P("PanelAlert").Known()?"Separated":"AsRecorded") ||
           !clean.StartsWith(label+"[Panel page 1/1]\n",StringComparison.Ordinal) ||
           clean.Split("[Panel page ",StringSplitOptions.None).Length!=2)return null;
        return new(slot,original.Length,wire.Length,cr,p.P("PanelAlert").Known());
    }

    // Rebuild only the deterministic menu notices. Unknown events, battle cards,
    // changed reasons or extra lines leave the whole batch unresolved.
    private static string? RetirementPalette(J source,J next,HashSet<string> old,HashSet<string> fresh)
    {
        if(old.SetEquals(fresh))return "";
        if(old.Concat(fresh).Any(x=>x.Length is <1 or >64 || !x.All(c=>char.IsAsciiLetterLower(c)||c=='_'||char.IsAsciiDigit(c))))return null;
        bool Lock(string name)=>name is "battle_command" or "surrender_terms" or "answer_event" or
            "resolve_osmosis" or "resolve_event" or "culture_transition";
        var add=next.List("ActiveTools").Select(x=>x.Value()).Where(x=>!old.Contains(x)).ToArray();
        var drop=source.List("ActiveTools").Select(x=>x.Value()).Where(x=>!fresh.Contains(x)).ToArray();
        var locked=drop.Where(Lock).ToArray();
        string Quoted(string s)=>"\u0060"+s+"\u0060";
        var notices=new List<string>();
        if(add.Length>0)notices.Add($"[Dynamic Palette Update — Newly Mounted Tool(s) Now Active in Your Function List for the Next Round: {string.Join(", ",add.Select(Quoted))}]");
        if(locked.Length>0)notices.Add($"[Dynamic Palette Update] Currently unavailable: {string.Join(", ",locked.Select(Quoted))}. Check the current panel for pending choices. Removing a tool does not confirm resolution.");
        if(drop.Length>0 && !UniqueKeys(next.P("ExcludedTools")))return null;
        var reasons=new List<string>();
        foreach(var action in drop.Where(x=>!Lock(x))){
            string reason=next.P("ExcludedTools").S(action);
            if(reason.Length is <1 or >96 || reason.Any(c=>!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-' or '.')))return null;
            reasons.Add(Quoted(action)+" ("+Quoted(reason)+")");
        }
        if(reasons.Count>0)notices.Add($"[Dynamic Palette Update — Unmounted Action Tool(s) After Mid-Turn State Change: {string.Join(", ",reasons)} (live palette tracks current Influence/Money/MP/targets rather than turn-start HUD labels)]");
        return notices.Count==0?null:"\n"+string.Join("\n",notices);
    }

    private static bool TextRetirementClock(J prev,string tail,int t,int e,int r,int at,string battle,string palette,bool expired)
    {
        if(prev.S("role")!="tool" || tail.Length>2048 || r<2)return false;
        string stem=$"\n\n[T{t} E{e} turn response ";
        string last=prev.S("content");
        if(last.Split(stem,StringSplitOptions.None).Length!=2)return false;
        string before=last[(last.IndexOf(stem,StringComparison.Ordinal)+stem.Length)..];
        int split=before.IndexOf(']');
        if(split<0 || split>7 || !int.TryParse(before[..split].Split('/').Last(),out int limit) ||
           limit>100 || limit-r<=3)return false;
        string Tick(int n)=>stem+$"{n}/{limit}] {limit-n+1} response(s) left including this one.";
        if(!last.Contains(Tick(r),StringComparison.Ordinal))return false;
        string text=palette+Tick(r+1)+(expired?
            $" Tactical instructions from frames before T{t} E{e} F{at} have expired. Check current controls before acting.":"");
        return tail==text || PositiveId(battle) && tail==text+$" Your observed decisions at frame {at}: ActiveBattle {battle}.";
    }

    private bool TextLedger(J x,J order,bool refused,int t,int e,int r,int from,int to)
    {
        var obs=x.P("Observation");string tool=x.S("ToolName"),id=x.S("ToolCallId"),receipt=x.S("ReceiptId");
        var (kind,native)=tool switch{
            "city_queue"=>("enqueue_construction","OrderEnqueueConstructible"),
            "move_army"=>("move_army","OrderGoTo"),
            "city_buyout"=>("buyout_available_construction","OrderBuyoutAvailableConstruction"),
            "diplomacy"=>("diplomatic_action","OrderDiplomaticAction"),
            "grievance"=>("grievance_action","OrderExecuteGrievanceAction"),_=>("","")};
        string actionId=tool=="city_queue"?id+"_0":id;
        if(kind=="" || id=="" || !QueueReceiptKey(receipt) || x.I("OrderRows")!=1 || x.I("VerifiedActions")!=(refused?0:1) ||
           tools.Count(k=>k.S("ReceiptId").Same(receipt))!=1 || orders.Count(a=>a.S("ReceiptId").Same(receipt))!=1 ||
           orders.Count(a=>a.S("ToolCallId")==id || a.S("ActionId")==actionId)!=1 ||
           game=="" || load=="" || obs.S("GameId")!=game || obs.S("LoadId")!=load ||
           obs.I("Turn")!=t || obs.I("EmpireIndex")!=e || obs.I("InputFrame")!=from || obs.I("ReturnedFrame")!=to ||
           obs.List("ActionIds").ToArray() is not [var link] || link.Value()!=actionId ||
           order.S("ToolCallId")!=id || order.S("ActionId")!=actionId || order.S("ReceiptId")!=receipt ||
           order.S("OrderType")!=native || order.S("ActionType")!=kind || order.S("PhaseKind")!="Interactive" ||
           order.I("Turn")!=t || order.I("EmpireIndex")!=e || order.I("Round")!=r || order.I("SubPhase")!=r ||
           order.I("SubPhaseIndex")!=1 || SidecarsFor(order) is not [var evidence] ||
           !AlignExecution(order,evidence.row,0,1,out _))return false;
        if(!refused)return from<to && order.S("Outcome")=="Applied" && SuccessfulOrder(order);
        return tool=="city_buyout" && from==to && order.S("Outcome")=="Rejected" &&
            order.P("Succeeded").ValueKind==JsonValueKind.False && order.P("IsTimeout").ValueKind==JsonValueKind.False &&
            order.S("OrderResponse")=="Invalid" && order.S("PostOrderResponse")=="Invalid" && order.I("PostOrderResponseValue")==2;
    }

    private void NoteTextOnly(J source,J receiver,J sent,J received,J[] batch,J[] following,HashSet<string> repeated)
    {
        if(batch.Length is <2 or >64 || following.Length is <1 or >64 || batch[0].S("ToolName")!="view_panel")return;
        int turn=source.I("Turn"),seat=source.I("EmpireIndex"),round=source.I("Round");
        int seq=source.I("CallSequence"),dest=receiver.I("CallSequence");
        bool Call(J c,int n)=>Valid(c) && c.I("EmpireIndex")==seat && c.I("Turn")==turn && c.I("Round")==n &&
            c.I("CallIndexWithinTurn")==n && c.I("SubPhaseIndex")==1 && c.I("SubPhase")==1 && c.S("PhaseKind")=="Interactive";
        if(seq<1 || seat<0 || turn<1 || dest<=seq || !Call(source,round) || !Call(receiver,round+1) ||
           source.S("ServedModel")!=receiver.S("ServedModel") ||
           calls.Any(c=>c.I("EmpireIndex")==seat && c.I("CallSequence")>seq && c.I("CallSequence")<dest) ||
           !CivicPanelMenu(source,sent,out var before) || !CivicPanelMenu(receiver,received,out var after) ||
           RetirementPalette(source,receiver,before,after) is not {} palette || !SameMapEchoBlock(received,batch))return;

        var names=batch.Select(x=>x.S("ToolName")).ToArray();
        var history=checks.Where(x=>x.Turn==turn && x.Seat==seat && x.Round==round).ToArray();
        var full=history.Where(c=>c.Stage=="WholeFeedbackBody").TakeLast(batch.Length).ToArray();
        int n=full.TakeWhile(x=>x.Status=="Mismatch").Count();
        if(n==0 || n>=batch.Length || names.Take(n).Any(k=>k!="view_panel"))return;
        var unbound=history.Where(c=>c.Stage=="HistoricalPanel").TakeLast(n).ToArray();
        if(unbound.Length!=n || unbound.Any(x=>x.Status!="UnverifiedRetirement" || x.Frame!=full[0].Frame))return;
        int orderCount=batch.Count(x=>x.I("OrderRows")==1);
        if(orderCount<1)return;
        var ledger=orders.Select((a,i)=>(a,i)).Where(x=>x.a.I("EmpireIndex")==seat && x.a.I("Turn")==turn &&
            x.a.I("Round")==round && x.a.I("SubPhaseIndex")==1).ToArray();
        if(ledger.Length!=orderCount || ledger.Where((x,i)=>x.i!=ledger[0].i+i).Any())return;

        // Emitted in order by CompareMessages. Other phases can reuse both turn and round.
        foreach(var stage in new[]{"ChosenTool","ArgumentSchema","FeedbackInRequest","WholeFeedbackBody"}){
            var rows=history.Where(c=>c.Stage==stage).TakeLast(batch.Length).ToArray();
            if(!rows.Select(c=>c.Key).SequenceEqual(names) || rows.Where((c,i)=>
                c.Status!=(stage=="WholeFeedbackBody" && i<n?"Mismatch":"Match") ||
                stage=="WholeFeedbackBody" && c.Frame!=batch[i].P("Delivery").I("ReturnedFrame")).Any())return;
        }
        var digests=source.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        var reply=receiver.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        var all=batch.Concat(following).ToArray();var msgs=received.List("messages").ToArray();int pos=msgs.Length-batch.Length;
        if(!OneToOne(batch,digests) || !OneToOne(following,reply) || pos<1 || msgs[pos-1].S("role")!="assistant" ||
           all.Any(x=>!UniqueKeys(x) || repeated.Contains(x.S("ToolCallId"))) ||
           all.Select(x=>x.S("ToolCallId")).Distinct().Count()!=all.Length ||
           following.Where((x,i)=>x.I("ProviderCallSequence")!=dest || !Binds(x,turn,seat,round+1,reply,after) ||
              !reply[i].Same(ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson")))).Any() ||
           following[0].P("Delivery").I("Schema")!=1 ||
           CivicPanelClock(batch[0].P("Delivery"),"Input") is not {} open ||
           CivicPanelClock(batch[^1].P("Delivery"),"Returned") is not {} final ||
           CivicPanelClock(following[0].P("Delivery"),"Input") is not {} next ||
           next.Frame<final.Frame || next.Observation<=final.Observation || next.Time<=final.Time ||
           !PreservedControlLabels(sent,msgs[..(pos-1)],turn,seat,open.Frame,out bool past))return;

        var echo=msgs[pos-1].List("tool_calls").ToArray();if(echo.Length!=batch.Length)return;
        var list=new List<TextPage>();string last="",battle="";
        RetiredStamp previous=open;int ord=0,rejected=0,failed=0;
        for(int i=0;i<batch.Length;i++){
            var x=batch[i];var wire=msgs[pos+i];string name=names[i],id=x.S("ToolCallId");
            var d=x.P("Delivery");string shown=wire.S("content");
            bool posted=x.I("OrderRows")==1;
            bool refused=posted && name=="city_buyout";
            string reason=refused?"Invalid":!posted && name=="siege_command"?"BattleSelectionUnavailable":
                !posted && name=="battle_preview" && !x.B("Succeeded")?"BattlePreviewUnavailable":"";
            if(!Binds(x,turn,seat,round,digests,before) || x.I("ProviderCallSequence")!=seq || !TypedEcho(echo[i],x) ||
               !digests[i].Same(ToolDigest(id,name,x.S("ArgumentsJson"))) ||
               x.P("Succeeded").ValueKind!=(reason==""?JsonValueKind.True:JsonValueKind.False) ||
               x.S("ErrorCode")!=reason || x.P("IsEndTurnGate").ValueKind!=JsonValueKind.False ||
               x.P("PendingVerification").ValueKind!=JsonValueKind.False ||
               wire.S("role")!="tool" || wire.S("tool_call_id")!=id || wire.P("name").Known() && wire.S("name")!=name ||
               msgs.Count(z=>z.S("role")=="tool" && z.S("tool_call_id")==id)!=1 ||
               d.I("Schema")!=1 || d.I("BodyChars")<1 || !UpperDigest(d.S("BodySha256")) ||
               CivicPanelClock(d,"Input") is not {} a || CivicPanelClock(d,"Returned") is not {} b ||
               a.Frame<previous.Frame || a!=previous && (a.Time<=previous.Time || a.Observation<=previous.Observation))return;
            if(posted){
                if(i<n || a.Time>=b.Time || a.Observation>=b.Observation ||
                   !TextLedger(x,ledger[ord++].a,refused,turn,seat,round,a.Frame,b.Frame))return;
                if(refused)rejected++;
            }else{
                if(name is not ("view_panel" or "inspect_definition" or "map_route" or "map_hex" or "battle_preview" or "siege_command") ||
                   x.I("OrderRows")!=0 || x.I("VerifiedActions")!=0 || x.S("ReceiptId")!="" ||
                   x.P("Observation").Known() || a!=b || i<n && a!=open)return;
                if(reason!="")failed++;
            }
            previous=b;
            if(i<n){
                if(RestoredText(x,shown,i+1,turn,seat,round,open.Frame,final.Frame,out string marker) is not {} row)return;
                if(marker!=""){if(battle!="" && marker!=battle)return;battle=marker;}
                list.Add(row);continue;
            }
            if(VerifiedBody(d,shown) is not {} clean || clean!=clean.TrimEnd() || i!=batch.Length-1 && clean!=shown)return;
            if(i==batch.Length-1)last=shown[clean.Length..];
        }
        if(ord<=rejected || !TextRetirementClock(sent.List("messages").LastOrDefault(),last,turn,seat,round,final.Frame,battle,palette,past))return;
        textCandidates.Add(new(turn,seat,round,seq,dest,batch.Length,open.Frame,open.Observation,final.Frame,final.Observation,
            next.Frame,next.Observation,ord-rejected,rejected,failed,last.Length,list.ToArray()));
    }
}
