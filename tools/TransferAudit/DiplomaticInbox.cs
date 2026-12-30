using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The action proof and pending offer determine the text. A separately
    // authenticated notice can never supply missing terms or an acceptance.
    static string? InformationProposal(ActionWitness w,int peer)
    {
        const string op="ProposeInformationAgreement";
        if(w.Kind!="diplomatic_action" || w.Order!="OrderDiplomaticAction" || w.T<1 || w.Seat<0 || peer<0 || w.Seat==peer ||
            !WholeObject(w.Parameters,2) || w.Parameters.S("action")!=op || w.Parameters.S("otherEmpireIndex")!=peer.ToString() ||
            !WholeObject(w.Args,2) || w.Args.S("action")!=op || w.Args.P("empireId").ValueKind!=JsonValueKind.Number ||
            w.Args.P("empireId").GetRawText()!=peer.ToString())return null;
        var a=Peer(w.Before,w.Seat,peer);var b=Peer(w.After,w.Seat,peer);
        string state=a.S("DiplomaticState"),current=a.At("CurrentLevels.Information").Value(),next=a.At("NextLevels.Information").Value();
        if((state,current,next) is not (("Alliance","ShareVision","ScientificAgreement") or
            ("Peace","ShareCapitalPosition","ShareMaps")) || a.At("MaximumLevels.Information").Value()!=next ||
            a.At("Conflict.Agreement.Status").Value() is "Proposed" or "Countered" ||
            new[]{a,b}.Any(v=>v.At("Conflict.EffectiveState").Value()!=state) ||
            ProposedTerms(a,b,op,w.Seat,peer,w.T) is not {Length:>0} change)return null;
        return $"Confirmed {op} with E{peer}. State {state} -> {state}. Your proposal is awaiting their reply."+change;
    }

    static bool DiplomaticNoticeOrder(ActionWitness w,J order,J tool)
    {
        var result=w.Primary;var d=tool.P("Delivery");int peer=w.Args.I("empireId");
        return w.ExactReceiver>tool.I("ProviderCallSequence") && w.Delivery==null && !string.IsNullOrWhiteSpace(w.Body) && w.Body.Length<=4096 &&
            w.Body.StartsWith(PlayerInboxBanner,StringComparison.Ordinal) && w.Body.Split(PlayerInboxBanner).Length==2 &&
            !w.Body.Any(c=>c!='\n' && (char.IsControl(c) || c is '\u2028' or '\u2029')) &&
            w.Body.Split("SUCCESS: ").Length==2 && w.Kind=="diplomatic_action" && w.Order=="OrderDiplomaticAction" &&
            BoundOrderScope(w,tool) && OwnSingleActionBound(w,order,tool,0,1,"diplomacy") && DraftCancellationClock(tool,w.Before,w.After) &&
            SuccessfulOrder(order) && SuccessfulOrder(result) && UniqueKeys(result) && result.I("OutcomeKind")==1 &&
            result.S("ActionType")==w.Kind && result.S("OrderType")==w.Order &&
            result.S("VerificationMessage")==order.S("VerificationMessage") && tool.S("ErrorCode")=="" &&
            d.P("OrderText").ValueKind==JsonValueKind.Undefined && !d.P("MovementAlert").Known() &&
            !d.P("PanelAlert").Known() && !d.P("ReadAlert").Known() && VerifiedBody(d,w.Body)==w.Body &&
            new[]{w.Before,w.After}.All(v=>v.At("Meta.NumberOfMajorEmpires").D()>peer &&
                v.At("Meta.KnownFameStandings").ValueKind==JsonValueKind.Array &&
                v.P("Meta").List("KnownFameStandings").Count(x=>x.I("EmpireIndex")==peer)==1);
    }

    static string? DiplomaticInboxLine(ActionWitness w,J order,J tool,J prior,bool fromOpening=false)
    {
        if(!DiplomaticNoticeOrder(w,order,tool))return null;
        if(fromOpening)return AllianceInboxReply(w,tool,prior);
        if(InformationProposal(w,w.Args.I("empireId")) is not {} message ||
            message!=w.Primary.S("VerificationMessage") ||
            !MoveInboxStep(prior,w.Before,w.After,w.Seat,w.T,out var label))return null;
        string line="SUCCESS: "+message;
        return w.Body==label+"\n\n"+line?line:null;
    }

    string? BoundDiplomaticInbox(ActionWitness w,J row,J tool,J pre,J post,int receiver)
    {
        string id=w.Primary.S("ActionId");
        bool Bound(J index,string stage,int frame)=>index.I("Turn")==w.T && index.I("Seat")==w.Seat &&
            index.S("ToolName")=="diplomacy" && index.S("ActionType")==w.Kind && index.S("ActionId")==id &&
            index.S("Stage")==stage && index.I("SandboxFrame")==frame && index.I("Seq")>0 &&
            views.Count(z=>z.I("Seq")==index.I("Seq"))==1;
        if(receiver!=w.ExactReceiver || receiver<=tool.I("ProviderCallSequence") || !w.Body.StartsWith(PlayerInboxBanner,StringComparison.Ordinal) ||
            w.Parameters.S("action") is not ("ProposeInformationAgreement" or "SignTreaty") ||
            !Bound(pre,"pre_action",w.Before.P("Meta").I("SandboxFrame")) || !Bound(post,"post_settle",w.Frame) ||
            pre.I("Seq")>=post.I("Seq") || w.Delivery!=null)return null;
        var prev=views.Where(x=>x.I("Seat")==w.Seat && x.I("Turn")==w.T && x.I("Seq")<pre.I("Seq"))
            .OrderByDescending(x=>x.I("Seq")).FirstOrDefault();
        if(!prev.Known() && w.Parameters.S("action")=="SignTreaty"){
            if(!openings.TryGetValue((w.T,w.Seat),out int f) || f<0 || f>=pre.I("SandboxFrame") ||
                !signOpeningHashes.TryGetValue((w.T,w.Seat),out var hash) || hash.Length!=64 || !hash.All(char.IsAsciiHexDigit))return null;
            var opening=DecodeVerifiedView($"turns/turn_{w.T:D4}/empire_{w.Seat}/human_view.json.gz",w.T,w.Seat,f,hash,true);
            return DiplomaticInboxLine(w,row,tool,opening,true);
        }
        if(w.Parameters.S("action")!="ProposeInformationAgreement" || prev.I("Seq")<1 || views.Count(x=>x.I("Seq")==prev.I("Seq"))!=1 ||
            prev.I("SandboxFrame")<0 || prev.I("SandboxFrame")>=pre.I("SandboxFrame") ||
            prev.S("Sha256").Length!=64 || !prev.S("Sha256").All(char.IsAsciiHexDigit))return null;
        var prior=DecodeVerifiedView(prev.S("RelativePath"),w.T,w.Seat,prev.I("SandboxFrame"),prev.S("Sha256"),false);
        return DiplomaticInboxLine(w,row,tool,prior);
    }
}
