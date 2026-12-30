using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static string EnemyKey(bool accepted)=>accepted?"ReviewedDemandRemoved":"OutgoingDemandCreated";

    static string EnemyReply(EnemyFact f,bool detailed)
    {
        if(!f.Accept){
            string line=FiledReply(f.Filing!,false);
            return detailed?line.Replace(" Native crisis ",
                " Your embassy lists this DiplomaticAction request as Valid. Acceptance and any alliance change remain unconfirmed. Native crisis ",
                StringComparison.Ordinal):line;
        }
        int peer=f.Peer;
        string mine=Number(f.Mine),theirs=Number(f.Theirs),cash=Number(f.Funds);
        string note=detailed?$" The reviewed DiplomaticAction demand is no longer listed by your embassy. No alliance change is confirmed."+
            $" Observed treasury {cash} → {cash}. The +{f.Preview.ToString("G29",CultureInfo.InvariantCulture)} war support preview did not appear as an immediate increase.":"";
        string old=detailed?"":$" [Note: preview MyWS={f.Preview.ToString("+0.###;-0.###;0",CultureInfo.InvariantCulture)} is registered via "+
            "DiplomaticMoralHelper.Register (may apply as instant/next-turn delta or be cleared when CrisisStatus resets moral; not guaranteed immediate in-frame)]";
        return $"SUCCESS: Diplomatic action `AcceptDemands` with Empire #{peer}. AcceptDemands confirmed for "+
            $"[Demand#D{f.Index}({EnemyKind}, Created=T{f.Created}, RawStatus=Valid)]. Native crisis OnGoing → None. Current trade flags None."+
            $"{note} | WarSupport(E{peer}): Mine=`{mine} -> {mine}`, Theirs=`{theirs} -> {theirs}`{old}";
    }

    bool EnemyActionBound(ActionWitness w,J action,J tool,J pre,J post,int n,int count)
    {
        string name=w.Kind=="diplomatic_action"?"diplomacy":"grievance";
        if(!OwnSingleActionBound(w,action,tool,n,count,name) || !DraftCancellationClock(tool,w.Before,w.After) ||
           !SuccessfulOrder(action) || tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False || tool.S("ErrorCode")!="" ||
           !Guid.TryParseExact(tool.S("ReceiptId"),"N",out var receipt) || receipt==Guid.Empty ||
           action.S("ActionId")!=tool.S("ToolCallId") || w.Phase!=1 || action.S("PhaseKind")!="Interactive" ||
           action.I("SubPhase")!=w.Round || w.Primary.S("VerificationMessage")!=action.S("VerificationMessage") ||
           pre.S("Stage")!="pre_action" || post.S("Stage")!="post_settle" || pre.I("Seq")<1 ||
           (long)pre.I("Seq")+1!=post.I("Seq") || pre.I("SandboxFrame")!=w.Before.P("Meta").I("SandboxFrame") ||
           post.I("SandboxFrame")!=w.Frame || pre.S("Sha256").Same(post.S("Sha256")) ||
           views.Count(z=>z.S("ActionId")==action.S("ActionId"))!=2 ||
           orders.Count(z=>z.S("ActionId")==action.S("ActionId") || z.S("ReceiptId").Same(action.S("ReceiptId")) ||
               z.S("ToolCallId")==tool.S("ToolCallId") && z.I("Turn")==w.T && z.I("EmpireIndex")==w.Seat)!=1 ||
           tools.Count(z=>z.S("ReceiptId").Same(tool.S("ReceiptId")) ||
               z.S("ToolCallId")==tool.S("ToolCallId") && z.I("Turn")==w.T && z.I("EmpireIndex")==w.Seat)!=1)return false;
        return new[]{pre,post}.All(z=>z.S("ActionId")==action.S("ActionId") &&
            z.S("ActionType")==w.Kind && z.S("ToolName")==name && z.I("Turn")==w.T && z.I("Seat")==w.Seat &&
            z.S("Sha256").Length==64 && z.S("Sha256").All(char.IsAsciiHexDigit) &&
            views.Count(x=>x.I("Seq")==z.I("Seq"))==1);
    }

    const string EnemyPending="UnboundAllyReceiver";
    readonly record struct PendingEnemy(int Source,int Receiver,int OutcomeAt,int FactsAt,int DetailAt,bool Accept,bool Detailed);
    readonly List<PendingEnemy> enemyWaiting=[];

    void CheckEnemyAction(ActionWitness w,J action,J tool,J pre,J post,int n,int count)
    {
        var f=EnemyActionBound(w,action,tool,pre,post,n,count)?ReadEnemyAction(w):null;
        string key=EnemyKey(w.Kind=="diplomatic_action");
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,key,"verified",f!=null?"verified":"",
            f==null?"UnboundAllyClaim":null);
        if(f==null)return;
        var d=tool.P("Delivery");
        bool detailed=w.Body==EnemyReply(f,true);
        bool exact=(detailed || w.Body==EnemyReply(f,false)) && "SUCCESS: "+w.Primary.S("VerificationMessage")==w.Body &&
            d.I("Schema")==1 && d.I("BodyChars")==w.Body.Length && UpperDigest(d.S("BodySha256")) &&
            VerifiedBody(d,w.Body)==w.Body && !new[]{"OrderText","MovementAlert","ReadAlert","PanelAlert","March"}.Any(k=>d.P(k).Known());
        bool signed=TrespassReceiver(w,tool,w.ExactReceiver);
        if(exact && signed)enemyWaiting.Add(new(tool.I("ProviderCallSequence"),w.ExactReceiver,outcomes.Count,
            checks.Count,f.Accept?diplomaticDetailRows.Count:-1,f.Accept,detailed));
        string? reason=w.Delivery??(!signed || exact?EnemyPending:null);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,key,"exact","different",reason);
        CheckValue("AlliedActionDetail",w.T,w.Seat,w.Round,w.Frame,key,"explicit","",reason??"Unverified");
    }

    // Require both providers' normal checks. Keep only indices and flags while
    // the next request is being verified. Missing or rejected calls stay unbound.
    void FinishEnemyActions()
    {
        foreach(var p in enemyWaiting){
            if(p.FactsAt<1 || p.FactsAt+1>=checks.Count || p.OutcomeAt<0 || p.OutcomeAt>=outcomes.Count ||
               p.OutcomeAt>=directTargets.Count || p.Accept && (p.DetailAt<0 || p.DetailAt>=diplomaticDetailRows.Count) ||
               enemyWaiting.Count(x=>x.FactsAt==p.FactsAt || x.OutcomeAt==p.OutcomeAt || p.Accept && x.DetailAt==p.DetailAt)!=1 ||
               calls.Where(x=>x.I("CallSequence")==p.Source).ToArray() is not [var first] ||
               calls.Where(x=>x.I("CallSequence")==p.Receiver).ToArray() is not [var next] ||
               !SignPassage(first) || !SignPassage(next))continue;
            var o=outcomes[p.OutcomeAt];var target=directTargets[p.OutcomeAt];string key=EnemyKey(p.Accept);
            if(o is not {Ordinal:0,Acknowledged:"Match",State:"Match",Returned:EnemyPending,Receipt:"FullBody",EffectChecks:1,FeedbackChecks:1} ||
               o.Action!=(p.Accept?"diplomatic_action":"grievance_action") || o.Tool!=(p.Accept?"diplomacy":"grievance") ||
               o.Sequence!=p.Source || !ReferenceEquals(target.Order,o) || first.I("Turn")!=o.Turn ||
               first.I("EmpireIndex")!=o.Seat || first.I("Round")!=o.Round || next.I("Turn")!=o.Turn ||
               next.I("EmpireIndex")!=o.Seat || next.I("Round")!=o.Round+1)continue;
            if(p.Accept){
                var detail=diplomaticDetailRows[p.DetailAt];
                if(detail.State!="PrimaryReceiptIncomplete" || detail.Call!=o.Sequence || detail.Turn!=o.Turn ||
                   detail.Seat!=o.Seat || detail.Round!=o.Round || detail.Frame!=o.Frame ||
                   detail.Ordinal!=o.Ordinal || detail.Details.Length!=0)continue;
            }
            var effect=checks[p.FactsAt-1];var reply=checks[p.FactsAt];var note=checks[p.FactsAt+1];
            if(effect.Stage!="GameEffect" || effect.Status!="Match" ||
               reply is not {Stage:"FeedbackFacts",Status:EnemyPending,Expected:"exact",Seen:"different"} ||
               note is not {Stage:"AlliedActionDetail",Status:EnemyPending,Expected:"explicit",Seen:""} ||
               new[]{reply,effect,note}.Any(c=>c.Key!=key || c.Turn!=o.Turn || c.Seat!=o.Seat ||
                c.Round!=o.Round || c.Frame!=o.Frame))continue;
            var links=byAction.Where(x=>x.Key.Turn==o.Turn && x.Key.Seat==o.Seat &&
                x.Value.Any(v=>ReferenceEquals(v,o))).Take(2).ToArray();
            if(links is not [var link] || link.Value.Count!=1)continue;
            var updated=o with{Returned="Match"};
            checks[p.FactsAt]=reply with{Status="Match",Seen="exact"};
            checks[p.FactsAt+1]=note with{Status=p.Detailed?"Match":"AllianceEffectNotAddressed",Seen=p.Detailed?"explicit":""};
            outcomes[p.OutcomeAt]=link.Value[0]=updated;
            directTargets[p.OutcomeAt]=(updated,target.Evidence);
            if(p.Accept)diplomaticDetailRows[p.DetailAt]=diplomaticDetailRows[p.DetailAt] with{State="NoCompanionRule"};
        }
        enemyWaiting.Clear();
    }
}
