using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Only this exact success sentence is allowed to sit between notices.
    // The target, direction, level change and reviewed terms are verified
    // separately against the two views, never read out of a notice.
    static bool SignedSentence(string text)
    {
        if(text.Length is <50 or >320 || text.Any(char.IsControl))return false;
        return System.Text.RegularExpressions.Regex.IsMatch(text,
            @"\AConfirmed SignAgreement with E[0-9]{1,3}\. State (Peace|Alliance) -> \1\. (Military|Economical|Cultural|Information) agreement [A-Za-z][A-Za-z0-9_]{0,69} -> [A-Za-z][A-Za-z0-9_]{0,69}\.\z",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    }

    static bool SigningSideText(string left,string right)=>
        !new[]{"SignAgreement","agreement ","State ","Confirmed ","Earlier agreement result"}
            .Any(x=>left.Contains(x,StringComparison.OrdinalIgnoreCase) || right.Contains(x,StringComparison.OrdinalIgnoreCase));

    bool SignedWithNotice(ActionWitness w,J tool,J pre,J post,string expected)
    {
        var proof=tool.P("Delivery");var note=tool.P("Observation");var result=w.Primary;
        var arg=w.Args;int peer=arg.I("empireId");string id=result.S("ActionId");
        if(w.Kind!="diplomatic_action" || w.Order!="OrderDiplomaticAction" || w.Delivery!=null ||
           !WholeObject(arg,2) || !WholeObject(w.Parameters,3) || arg.S("action")!="SignAgreement" ||
           arg.P("empireId").ValueKind!=JsonValueKind.Number || peer<0 || arg.P("empireId").GetRawText()!=peer.ToString() ||
           id=="" || !UniqueKeys(result) || !result.B("Succeeded") || result.P("IsTimeout").ValueKind!=JsonValueKind.False ||
           result.I("PostOrderResponseValue")!=1 || result.S("OrderResponse")!="Valid" || result.S("PostOrderResponse")!="Valid" ||
           result.S("ActionType")!=w.Kind || result.S("OrderType")!=w.Order || result.S("FailureCode")!="" ||
           result.List("EngineFailureFlags").Any() || result.S("VerificationMessage") is not {Length:>0} verified ||
           !SignedSentence(verified) || expected!="SUCCESS: "+verified || !BoundOrderScope(w,tool) ||
           tool.S("ErrorCode")!="" || tool.S("ToolName")!="diplomacy" || tool.I("OrderRows")!=1 ||
           !UniqueKeys(proof) || proof.I("Schema")!=1 || proof.P("MovementAlert").Known() ||
           VerifiedBody(proof,w.Body)!=w.Body || note.S("GameId")!=w.Before.At("Meta.GameId").Value() ||
           note.S("LoadId")!=w.Before.At("Meta.LoadId").Value() || note.I("Turn")!=w.T || note.I("EmpireIndex")!=w.Seat ||
           note.I("InputFrame")!=proof.I("InputFrame") || note.I("ReturnedFrame")!=w.Frame ||
           note.List("ActionIds").ToArray() is not [var single] || single.Value()!=id ||
           new[]{w.Before,w.After}.Any(v=>!HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
               v.At("Meta.BridgeVersion").Value()!="0.6.20") ||
           SignedLevelText(w.Before,w.After,w.Parameters,w.T,w.Seat,peer,w.Frame)==null)return false;

        bool Bound(J index,string stage,int frame)=>index.I("Turn")==w.T && index.I("Seat")==w.Seat &&
            index.S("ActionId")==id && index.S("ToolName")=="diplomacy" && index.S("ActionType")==w.Kind &&
            index.S("Stage")==stage && index.I("SandboxFrame")==frame && index.I("Seq")>0 &&
            views.Count(v=>v.I("Seq")==index.I("Seq"))==1;
        if(!Bound(pre,"pre_action",proof.I("InputFrame")) || !Bound(post,"post_settle",w.Frame) ||
            post.I("Seq")<=pre.I("Seq"))return false;
        // A present but invalid boundary cannot fall back to the legacy path.
        if(proof.P("OrderText").ValueKind!=JsonValueKind.Undefined)
            return BoundOrderBody(w,tool)==expected;
        if(!w.Body.StartsWith(PlayerInboxBanner,StringComparison.Ordinal) || w.Body.Length>expected.Length+512)return false;
        var previous=views.Where(x=>x.I("Seat")==w.Seat && x.I("Turn")==w.T && x.I("Seq")<pre.I("Seq"))
            .OrderByDescending(x=>x.I("Seq")).FirstOrDefault();
        if(!previous.Known() || previous.I("Seq")<1 || previous.I("SandboxFrame")<0 ||
            previous.I("SandboxFrame")>=pre.I("SandboxFrame") || views.Count(v=>v.I("Seq")==previous.I("Seq"))!=1)return false;
        var prior=DecodeVerifiedView(previous.S("RelativePath"),w.T,w.Seat,previous.I("SandboxFrame"),previous.S("Sha256"),false);
        return MoveInboxStep(prior,w.Before,w.After,w.Seat,w.T,out var notice) &&
            w.Body==notice+"\n\n"+expected;
    }
}
