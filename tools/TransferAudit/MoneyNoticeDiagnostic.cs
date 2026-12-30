using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The order ticket, not the appended host text, supplies the ordered G -> D links.
    // Keep only scoped metadata after the already-bound request pair is checked.
    sealed record MoneyNoticeWindow(TransitEcho Echo,int Signed,int Added);
    readonly Dictionary<J,MoneyNoticeWindow> moneyNoticeWindows=[];
    readonly List<(MoneyNoticeWindow Window,int Turn,int Seat,int Round,int Input,int Frame,string Pre,string Post)> moneyNotes=[];

    static string MoneyNoticeClock(int t,int e,int round,int limit,int f)=>
        $"\n\n[T{t} E{e} turn response {round}/{limit}] {limit-round+1} response(s) left including this one."+
        $" Tactical instructions from frames before T{t} E{e} F{f} have expired. Check current controls before acting."+
        $"\nAt T{t} E{e} F{f}, no tactical input is due from you. Continue other actions if needed. "+
        "If finished, use end_turn(summary=\"...\") last with your own nonempty summary. This records your intent. "+
        "The game can ask you for further decisions this turn.";

    static MoneyNoticeWindow? DetectMoneyNotice(J source,J receiver,J[] stream,J sent,J next,
        J[] issued,J tool,J[] replies,string core,int limit)=>
        MoneyNoticeShape(source,receiver,stream,sent,next,issued,tool,replies,core,limit,false);

    static MoneyNoticeWindow? MoneyNoticeShape(J source,J receiver,J[] stream,J sent,J next,
        J[] issued,J tool,J[] replies,string core,int limit,bool additional)
    {
        int t=source.I("Turn"),e=source.I("EmpireIndex"),r=source.I("Round");
        var d=tool.P("Delivery");int first=d.I("InputFrame"),last=d.I("ReturnedFrame");
        bool Call(J c,int n)=>Valid(c) && c.S("PhaseKind")=="Interactive" && c.I("SubPhaseIndex")==1 &&
            c.I("SubPhase")==1 && c.I("CallIndexWithinTurn")==n && c.I("Round")==n;
        if(!UniqueKeys(tool) || issued is not [var only] || !only.Equals(tool) || replies is not [var reply] ||
           tool.S("ToolName")!="grievance" || t<=0 || e is <0 or >3 || limit is <6 or >100 ||
           r<2 || r>limit-4 || first<0 || last<=first || !Call(source,r) || !Call(receiver,r+1) ||
           source.S("ServedModel")!=receiver.S("ServedModel") ||
           source.S("RequestSha256").Same(receiver.S("RequestSha256")) ||
           !OneToOne(issued,source.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray()) ||
           TransitRecipient(source,receiver,tool,stream,1,core) is not {Immediate:true} via ||
           !CivicPanelMenu(source,sent,out var old) || !CivicPanelMenu(receiver,next,out var now) ||
           !old.Remove("grievance") || !old.SetEquals(now) || !now.Contains("end_turn") ||
           now.Contains("battle_command") || !UniqueKeys(receiver.P("ExcludedTools")) ||
           receiver.P("ExcludedTools").S("grievance")!=ConversionReason ||
           !ContiguousToolResults(next,issued,1) || !UniqueKeys(reply))return null;
        string key=tool.S("ToolCallId");var messages=next.List("messages").ToArray();
        if(!CivicBatchEcho(source,issued,messages) || !SameData(messages[^1],reply) ||
           reply.S("role")!="tool" || reply.S("tool_call_id")!=key ||
           reply.P("name").Known() && reply.S("name")!="grievance" ||
           messages.Count(x=>x.S("role")=="tool" && x.S("tool_call_id")==key)!=1 ||
           messages.Where(x=>x.S("role")=="assistant").SelectMany(x=>x.List("tool_calls")).Count(x=>x.S("id")==key)!=1 ||
           core!=core.TrimEnd() || core.Contains('\r') ||
           core.Contains('\n') && (!additional || !PriceLineShape(d,core)))return null;
        var prior=sent.List("messages").LastOrDefault();
        string Clock(int n,int f)=>additional?
            $"\n\n[T{t} E{e} turn response {n}/{limit}] {limit-n+1} response(s) left including this one."+
            $" Tactical instructions from frames before T{t} E{e} F{f} have expired. Check current controls before acting.":
            MoneyNoticeClock(t,e,n,limit,f);
        string text=prior.S("content"),stamp=Clock(r,first);
        string tail=ConversionPalette+Clock(r+1,last);
        if(prior.S("role")!="tool" || !UniqueKeys(prior) || !text.EndsWith(stamp,StringComparison.Ordinal) ||
           text.IndexOf($"\n\n[T{t} E{e} turn response ",StringComparison.Ordinal)!=text.Length-stamp.Length ||
           reply.S("content")!=core+tail)return null;
        return new(via,core.Length,tail.Length);
    }

    static bool MoneyNoticePassive(J v,int seat)
    {
        if(v.P("Meta").List("MandatoryTurnBlockers").ToArray() is not [var blocker] ||
           blocker.S("Category")!="ActiveBattle" ||
           v.P("Military").List("ActiveBattles").ToArray() is not [var b] ||
           !HasRows(v.P("EventsAndNotifications"),"PendingNarrativeEvents") ||
           v.P("EventsAndNotifications").List("PendingNarrativeEvents").Any() ||
           v.P("EventsAndNotifications").B("HasPendingNarrativeChoice") ||
           !UniqueKeys(blocker) || !UniqueKeys(b) || !PositiveId(b.P("BattleGuid").Value()) ||
           b.P("BattleGuid").Value()!=blocker.P("ReferenceId").Value() || !FieldFalse(b,"IsFinished") ||
           b.S("BattleState")!="ContenderRound" || b.I("CurrentRound")<0 ||
           b.I("EmpirePlayingIndex")<0 || b.I("EmpirePlayingIndex")==seat)return false;
        var q=b.P("ViewerTurn");
        return UniqueKeys(q) && q.I("EmpireIndex")==seat && q.S("ViewerRole") is ("Attacker" or "Defender") &&
            q.S("BattleState")==b.S("BattleState") && q.B("OwnContenderVerified") && q.B("PlayerControlEnabled") &&
            q.B("RequireManualBattles") && FieldFalse(q,"ForceAIControl") &&
            q.P("CanAcknowledgeResultNow").ValueKind is (JsonValueKind.Null or JsonValueKind.False) &&
            q.P("CanContinueSiegeNow").ValueKind is (JsonValueKind.Null or JsonValueKind.False);
    }

    // Invoked only after CheckMoneyBatch verified the isolated action, frames, selection,
    // every link and a byte-bound primary receipt. A notice must never become ExactReceiver.
    void NoteMoneyNotice(ActionWitness w,J tool,J before,J after)
    {
        if(w.ExactReceiver!=0 || !moneyNoticeWindows.TryGetValue(tool,out var notice) ||
           !TrespassReceiver(w,tool,notice.Echo.Received) || !MoneyNoticePassive(w.After,w.Seat) ||
           tool.At("Delivery.TurnAlert").Known() || notice.Signed!=w.Body.Length ||
           tools.Count(x=>x.S("ReceiptId").Same(tool.S("ReceiptId")))!=1 ||
           orders.Count(x=>x.S("ReceiptId").Same(tool.S("ReceiptId")))!=1 ||
           views.Count(x=>x.I("Seq")==before.I("Seq") || x.I("Seq")==after.I("Seq"))!=2)return;
        moneyNotes.Add((notice,w.T,w.Seat,w.Round,before.I("SandboxFrame"),w.Frame,before.S("Sha256"),after.S("Sha256")));
    }

    sealed record ClaimNotice(int Turn,int Seat,int Round,int Call,int Receiver,int Input,int Frame,
        int SignedChars,int AddedChars,int Links,string Original,string Diagnostic);
    ClaimNotice[] MoneyNotices()
    {
        var report=new List<ClaimNotice>();
        foreach(var (o,p) in directTargets){
            if(o is not {Action:"grievance_action_batch",Tool:"grievance",Ordinal:0,State:"Match",Acknowledged:"Match",
                    Receipt:"FullBody",Returned:"BoundActionCoreOnly",EffectChecks:1,FeedbackChecks:1} ||
               p is not {State:"Match",Evidence:"OwnOutgoingMoneySlotsAndEffectiveValidity",Pre:{} pre,Post:{} post,
                    OwnMoneyDemandSlots:{Feedback:"ActionCoreOnly",AmountInActionCore:false,PaymentEstablished:false} claims} ||
               moneyNotes.Where(n=>n.Window.Echo.Issued==o.Sequence).ToArray() is not [var verified] ||
               verified.Turn!=o.Turn || verified.Seat!=o.Seat || verified.Round!=o.Round ||
               verified.Input!=o.InputFrame || verified.Frame!=o.Frame ||
               !verified.Pre.Same(pre) || !verified.Post.Same(post))continue;
            int receiver=verified.Window.Echo.Received;
            bool Signed(int n,int r)=>transitProviders.Contains(n) &&
                calls.Where(c=>c.I("CallSequence")==n).ToArray() is [var call] && SignPassage(call) &&
                call.I("Turn")==o.Turn && call.I("EmpireIndex")==o.Seat && call.I("Round")==r;
            if(!Signed(o.Sequence,o.Round) || !Signed(receiver,o.Round+1))continue;
            report.Add(new(o.Turn,o.Seat,o.Round,o.Sequence,receiver,o.InputFrame,o.Frame,
                verified.Window.Signed,verified.Window.Added,claims.PlayerLinks.Length,o.Returned,
                "SignedLinksWithGrievanceRemovalClockAndPassiveNotice"));
        }
        return report.ToArray();
    }
}
