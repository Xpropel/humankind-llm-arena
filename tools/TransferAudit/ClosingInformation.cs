using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A later read can establish a historical pending offer only. LastBatch
    // remains LastBatch, with no same-turn tool body or acceptance inferred.
    readonly Dictionary<(int,int,int,int,string),string> lastInfoOffers=[];

    static string ClosingInformation(ActionWitness w,J tool,J order)
    {
        int peer=w.Args.I("empireId");
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        if(w.Delivery!="LastBatch" || w.ExactReceiver!=0 || w.Body!="" ||
            !OwnSingleActionBound(w,order,tool,0,1,"diplomacy") || !DraftCancellationClock(tool,w.Before,w.After) ||
            !SuccessfulOrder(order) || !SuccessfulOrder(w.Primary) || w.Primary.I("OutcomeKind")!=1 ||
            tool.S("ToolCallId")!=order.S("ActionId") || tool.S("ErrorCode")!="" ||
            w.Primary.S("ActionType")!=w.Kind || w.Primary.S("OrderType")!=w.Order ||
            a.S("GameId")=="" || a.S("LoadId")=="" || a.S("GameId")!=b.S("GameId") || a.S("LoadId")!=b.S("LoadId") ||
            a.S("BridgeVersion")=="" || a.S("BridgeVersion")!=b.S("BridgeVersion") ||
            a.I("NumberOfMajorEmpires")!=b.I("NumberOfMajorEmpires") || a.I("NumberOfMajorEmpires")<=Math.Max(w.Seat,peer) ||
            !PositiveId(a.P("EmpireGuid").Value()) || !SameData(a.P("EmpireGuid"),b.P("EmpireGuid")) ||
            b.I("SandboxFrame")!=w.Frame || a.I("SandboxFrame")<0 ||
            new[]{w.Before,w.After}.Any(v=>v.At("Meta.Turn").D()!=w.T || v.At("Meta.EmpireIndex").D()!=w.Seat ||
                !v.P("Meta").B("IsAlive") || v.At("Meta.WorldSeed").Known() ||
                v.P("Meta").List("KnownFameStandings").Count(k=>k.I("EmpireIndex")==peer)!=1 ||
                !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any()) ||
            InformationProposal(w,peer) is not {} core || w.Primary.S("VerificationMessage")!=core ||
            order.S("VerificationMessage")!=core || tool.At("Delivery.OrderText").Known() ||
            VerifiedBody(tool.P("Delivery"),"SUCCESS: "+core)!="SUCCESS: "+core)return "";
        var prior=Peer(w.Before,w.Seat,peer);
        string active=prior.At("CurrentLevels.Information").Value(),next=prior.At("NextLevels.Information").Value();
        return $" proposed Information={next} to E{peer} (then active={active}, reply pending)";
    }

    void NoteClosingInformation(ActionWitness w,J tool,J row){
        var key=(w.T,w.Seat,tool.I("ProviderCallSequence"),w.Frame,row.S("ActionId"));
        if(!lastInfoOffers.TryAdd(key,ClosingInformation(w,tool,row)))lastInfoOffers[key]="";
    }

    string EarlierInformation(int t,int e,int frame,J tool,J order,J next)
    {
        int s=tool.I("ProviderCallSequence"),r=tool.I("Round");
        if(!lastInfoOffers.TryGetValue((t,e,s,frame,order.S("ActionId")),out var text) || text.Length==0 ||
            !next.Known() || next.I("Turn")!=t+1 || next.I("EmpireIndex")!=e || next.I("CallIndexWithinTurn")!=1 ||
            next.I("SubPhaseIndex")!=1 || next.I("Round")!=1 || next.S("PhaseKind")!="Interactive" ||
            !LaterResponse(s,next.I("CallSequence")) || calls.Count(k=>k.I("CallSequence")==next.I("CallSequence"))!=1 ||
            calls.Any(k=>k.I("EmpireIndex")==e && (k.I("Turn")==t+1 && k.I("CallSequence")<next.I("CallSequence") ||
                k.I("Turn")==t && k.I("CallSequence")>s)) ||
            calls.Where(k=>k.I("CallSequence")==s).ToArray() is not [var source] ||
            source.I("Turn")!=t || source.I("EmpireIndex")!=e ||
            source.S("PhaseKind")!="Interactive" || source.I("SubPhaseIndex")!=1 || source.I("Round")!=r ||
            source.I("CallIndexWithinTurn")!=r || !SignPassage(source) || !SignPassage(next) ||
            source.S("ServedModel")!=next.S("ServedModel") || !openings.TryGetValue((t+1,e),out int opening) ||
            gateProofs.Where(p=>p.Turn==t && p.Seat==e).ToArray() is not
                [{State:"Linked",SuccessfulGates:1,ReadyOrders:1,Phases:[var end]}] ||
            end.Kind!="Interactive" || end.ProviderCall!=s || end.Round!=r || end.Phase!=1 || end.Frame<frame ||
            end.Clock!="FrameAndObservation" || end.AdvisorySource!="GateDecision" || opening<=end.Frame ||
            !directTargets.Any(x=>x.Order is {Receipt:"LastBatch",Returned:"LastBatch",Acknowledged:"Match",State:"Match",
                Action:"diplomatic_action",Tool:"diplomacy",Ordinal:0} && x.Order.Frame==frame && x.Order.Sequence==s &&
                x.Order.Turn==t && x.Order.Seat==e && x.Order.Round==r &&
                x.Evidence is {State:"Match",Evidence:"TermsProposed"}))return "";
        return text;
    }
}
