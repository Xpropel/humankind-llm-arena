using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A menu mounted after an order is not a statement about its effects.
    // Only the signed prefix may supply the partner, topic and old/new levels.
    static int ReductionNoticeReceiver(J source,J next,J[] stream,J sent,J received,J[] issued,J tool,
        J[] replies,string body,int limit)
    {
        int t=source.I("Turn"),e=source.I("EmpireIndex"),r=source.I("Round");
        if(issued is not [var only] || !only.Equals(tool) || replies is not [var row] ||
           tool.S("ToolName")!="diplomacy" || !tool.B("Succeeded") || tool.I("OrderRows")!=1 ||
           tool.I("VerifiedActions")!=1 || tool.P("PendingVerification").ValueKind!=JsonValueKind.False ||
           tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False || tool.S("ErrorCode")!="" ||
           !QueueReceiptKey(tool.S("ReceiptId")) || t<1 || e<0 || r<2 || limit is <5 or >100 || r>limit-4 ||
           source.I("SubPhaseIndex")!=1 || next.I("SubPhaseIndex")!=1 ||
           source.S("PhaseKind")!="Interactive" || next.S("PhaseKind")!="Interactive" ||
           source.I("CallIndexWithinTurn")!=r || next.I("CallIndexWithinTurn")!=r+1 ||
           source.S("ServedModel")!=next.S("ServedModel") || !Valid(source) || !Valid(next) ||
           !OneToOne(issued,source.List("ReturnedToolDigests").Select(z=>z.Value()).ToArray()) ||
           TransitRecipient(source,next,tool,stream,1,body) is not {Immediate:true} target ||
           !CivicPanelMenu(source,sent,out var old) || !CivicPanelMenu(next,received,out var current) ||
           !old.Contains("diplomacy") || old.Contains("use_affinity") || !current.Contains("use_affinity") ||
           current.Count!=old.Count+1 || !old.IsSubsetOf(current) ||
           RetirementPalette(source,next,old,current) is not {Length:>0} menu)return 0;

        var prior=sent.List("messages").LastOrDefault();var rows=received.List("messages").ToArray();
        var args=Parse(tool.S("ArgumentsJson"));string key=tool.S("ToolCallId");
        if(!WholeObject(args,2) || args.I("empireId")<0 || args.I("empireId")==e ||
           args.S("action") is not ("BreakMilitaryAgreement" or "BreakInformationAgreement" or
               "BreakEconomicalAgreement" or "BreakCulturalAgreement") ||
           row.S("role")!="tool" || row.S("tool_call_id")!=key ||
           row.P("name").Known() && row.S("name")!="diplomacy" || !UniqueKeys(row) ||
           !ContiguousToolResults(received,issued,1) || !CivicBatchEcho(source,issued,rows) ||
           !SameData(rows[^1],row) || rows.Count(v=>v.S("role")=="tool" && v.S("tool_call_id")==key)!=1 ||
           !body.StartsWith("SUCCESS: Confirmed "+args.S("action")+" with E"+args.I("empireId")+". ",StringComparison.Ordinal) ||
           (body.Contains('\r') || body.Contains('\n')) || prior.S("role")!="tool")return 0;
        string stem=$"\n\n[T{t} E{e} turn response ";
        string Tick(int round)=>stem+$"{round}/{limit}] {limit-round+1} response(s) left including this one.";
        string previous=prior.S("content");
        return previous.EndsWith(Tick(r),StringComparison.Ordinal) &&
            previous.IndexOf(stem,StringComparison.Ordinal)==previous.Length-Tick(r).Length &&
            row.S("content")==body+menu+Tick(r+1)?target.Received:0;
    }

    // These local facts never enter the score, target, receipt, action or
    // diplomatic-detail collections. Both providers are checked by the normal
    // pass before the report is read. No raw message or view is kept here.
    readonly Dictionary<int,(int Receiver,int Extra)> reductionSuffixes=[];
    readonly List<(int Source,int Receiver,int Turn,int Seat,int Round,int Input,int Frame,int Signed,int Extra)> reductionNotes=[];

    void NoteReductionTranscript(ActionWitness w,J row,J tool,J pre,J post)
    {
        int seq=tool.I("ProviderCallSequence");
        if(!reductionSuffixes.TryGetValue(seq,out var note) || note.Receiver<=seq || note.Extra<=0 ||
           w.Delivery!=null || w.ExactReceiver!=0 || w.Phase!=1 || !BoundOrderScope(w,tool) ||
           !OwnSingleActionBound(w,row,tool,0,1,"diplomacy") || !DraftCancellationClock(tool,w.Before,w.After) ||
           !SuccessfulOrder(row) || row.S("PhaseKind")!="Interactive" || row.I("SubPhase")!=w.Round ||
           tool.S("ToolCallId")!=row.S("ActionId") || pre.S("Stage")!="pre_action" || post.S("Stage")!="post_settle" ||
           pre.I("Seq")<1 || post.I("Seq")<=pre.I("Seq") || pre.S("Sha256").Same(post.S("Sha256")) ||
           !new[]{pre,post}.All(z=>z.I("Turn")==w.T && z.I("Seat")==w.Seat && z.S("ToolName")=="diplomacy" &&
               z.S("ActionId")==row.S("ActionId") && z.S("ActionType")==w.Kind && z.S("Sha256").Length==64 &&
               z.S("Sha256").All(char.IsAsciiHexDigit) && views.Count(v=>v.I("Seq")==z.I("Seq"))==1) ||
           pre.I("SandboxFrame")!=w.Before.P("Meta").I("SandboxFrame") || post.I("SandboxFrame")!=w.Frame ||
           new[]{"OrderText","PanelAlert","MovementAlert","ReadAlert"}.Any(k=>tool.P("Delivery").P(k).Known()) ||
           orders.Count(o=>o.S("ReceiptId").Same(row.S("ReceiptId")) || o.I("Turn")==w.T &&
              o.I("EmpireIndex")==w.Seat && o.S("ActionId")==row.S("ActionId"))!=1 ||
           tools.Count(x=>x.S("ReceiptId").Same(tool.S("ReceiptId")))!=1 ||
           ReadReduction(w) is not {} d || row.S("VerificationMessage")!=ReductionText(d) ||
           row.S("VerificationMessage")!=w.Primary.S("VerificationMessage") ||
           w.Body!="SUCCESS: "+ReductionText(d) || VerifiedBody(tool.P("Delivery"),w.Body)!=w.Body)return;
        reductionNotes.Add((seq,note.Receiver,w.T,w.Seat,w.Round,d.First,w.Frame,w.Body.Length,note.Extra));
    }

    sealed record ReductionNotice(int Turn,int Seat,int Round,int Call,int InputFrame,int Frame,string Original,
        string Diagnostic,int? Receiver,int? SignedChars,int? SuffixChars,int FeedbackCredit=0);
    ReductionNotice[] ReductionNotices()
    {
        var report=new List<ReductionNotice>();
        foreach(var (o,evidence) in directTargets){
            if(o is not {Action:"diplomatic_action",Tool:"diplomacy",Ordinal:0,Acknowledged:"Match",State:"Match",
                    Returned:"MissingExactReceiver",Receipt:"FullBody",EffectChecks:3,FeedbackChecks:1} ||
               evidence is not {State:"Match",Evidence:"BothPartiesReportOneAgreementLevelReduced"})continue;
            ReductionNotice item=new(o.Turn,o.Seat,o.Round,o.Sequence,o.InputFrame,o.Frame,o.Returned,
                "NoBoundReductionEnvelope",null,null,null);
            if(reductionNotes.Where(n=>n.Source==o.Sequence).ToArray() is [var p] &&
               p.Seat==o.Seat && p.Turn==o.Turn && p.Round==o.Round && p.Frame==o.Frame && p.Input==o.InputFrame &&
               calls.Where(x=>x.I("CallSequence")==p.Source).ToArray() is [var a] &&
               calls.Where(x=>x.I("CallSequence")==p.Receiver).ToArray() is [var b] &&
               SignPassage(a) && SignPassage(b) && a.I("Turn")==o.Turn && a.I("EmpireIndex")==o.Seat &&
               a.I("Round")==o.Round && b.I("Turn")==o.Turn && b.I("EmpireIndex")==o.Seat && b.I("Round")==o.Round+1)
                item=item with{Diagnostic="SignedReductionAndMenuClock",Receiver=p.Receiver,SignedChars=p.Signed,SuffixChars=p.Extra};
            report.Add(item);
        }
        return report.ToArray();
    }
}
