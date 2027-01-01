using System.Text;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // CompareMessages calls this only after matching the indexed source
    // request, menu, typed argument echo and signed body in the next request.
    // Do not call ReadView here; these rows share the same snapshot and must
    // not create fresh observations, native comparisons or queue history.
    void NoteProjectStop(J source,J receiver,J[] stream,J next,J[] issued,J tool,string body)
    {
        if(ProjectStopPair(tool,tools,orders,views) is not {} pair ||
           !SelectionEnvelope(source,receiver,stream,next,issued,tool,body,out int extra))return;
        var p=pair.Before;int t=p.I("Turn"),seat=p.I("Seat"),f=p.I("SandboxFrame");
        string hash=p.S("Sha256");
        J view;
        try{view=DecodeVerifiedView(p.S("RelativePath"),t,seat,f,hash,false);}
        catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException){return;}
        string json=view.GetRawText();
        if(Encoding.UTF8.GetByteCount(json)!=p.I("Bytes") || !Digest(json).Same(hash) ||
           BlockedProjectAt(tool,view) is not {} x || SelectionHeading(body,tool,view,x,out bool hazard) is not {} form)return;
        projectStopCandidates.Add(new(t,seat,tool.I("Round"),source.I("CallSequence"),receiver.I("CallSequence"),
            f,tool.At("Delivery.InputObservation").GetInt32(),p.I("Seq"),pair.After.I("Seq"),x.City,x.Item,x.Tile,
            x.Availability,form,hazard,extra,Digest(tool.S("ToolCallId")),Digest(body),hash));
    }

    static bool IndependentStop(SelectionProof x,IEnumerable<SelectionProof> all,HashSet<int> used)
    {
        if(used.Contains(x.StartSeq) || used.Contains(x.EndSeq) || x.StartSeq<1 ||
           (long)x.StartSeq+1!=x.EndSeq || x.Call<1 || x.Receiver<=x.Call)return false;
        return all.Count(y=>y.StartSeq==x.StartSeq || y.StartSeq==x.EndSeq || y.EndSeq==x.StartSeq ||
            y.EndSeq==x.EndSeq || y.Call==x.Call || y.ToolIdentitySha256==x.ToolIdentitySha256)==1;
    }

    void ConfirmProjectStops()
    {
        if(live)return;
        foreach(var x in projectStopCandidates){
            bool Signed(int n,int r)=>transitProviders.Contains(n) &&
                calls.Where(c=>c.I("CallSequence")==n).Take(2).ToArray() is [var call] && SignPassage(call) &&
                call.I("Turn")==x.Turn && call.I("EmpireIndex")==x.Seat && call.I("SubPhaseIndex")==1 &&
                call.I("Round")==r && call.S("PhaseKind")=="Interactive";
            if(!IndependentStop(x,projectStopCandidates,stoppedFrames) ||
               !Signed(x.Call,x.Round) || !Signed(x.Receiver,x.Round+1) ||
               calls.Any(c=>c.I("EmpireIndex")==x.Seat && c.I("CallSequence")>x.Call && c.I("CallSequence")<x.Receiver))continue;
            stoppedFrames.Add(x.StartSeq);stoppedFrames.Add(x.EndSeq);
            projectStops.Add(x);
        }
    }

    sealed record UnconfirmedSiteProof(int Turn,int Seat,int Round,int Call,int Receiver,int Frame,
        int StartSeq,int EndSeq,string ErrorCode,string ToolIdentitySha256,string BodySha256,string ViewSha256);
    readonly List<UnconfirmedSiteProof> unconfirmedSiteCandidates=[];

    static SelectionRows? UnconfirmedSiteStopPair(J tool,J[] tools,J[] orders,J[] views)
    {
        string id=tool.S("ToolCallId"),key=id+"_0",err=tool.S("ErrorCode");
        int t=tool.I("Turn"),seat=tool.I("EmpireIndex"),r=tool.I("Round");
        var d=tool.P("Delivery");
        if(string.IsNullOrWhiteSpace(id) || !UniqueKeys(tool) || t<=0 || seat is <0 or >3 || r<1 ||
           tool.I("ProviderCallSequence")<=0 || tool.S("ToolName")!="city_queue" ||
           err is not ("InvalidWonderPlacementSite" or "PlacementUnverified") || !FieldFalse(tool,"Succeeded") ||
           !FieldFalse(tool,"PendingVerification") || !FieldFalse(tool,"IsEndTurnGate") ||
           tool.I("OrderRows")!=0 || tool.I("VerifiedActions")!=0 || tool.P("ReceiptId").ValueKind!=JsonValueKind.Null ||
           tool.P("Observation").ValueKind!=JsonValueKind.Null || d.I("Schema")!=1 ||
           d.I("InputFrame")<0 || d.I("InputObservation")<=0 ||
           d.I("InputFrame")!=d.I("ReturnedFrame") || d.I("InputObservation")!=d.I("ReturnedObservation") ||
           Stamp(d,"InputCapturedAtUtc") is not {} time || Stamp(d,"ReturnedCapturedAtUtc")!=time ||
           new[]{"OrderText","MovementAlert","ReadAlert","PanelAlert"}.Any(k=>d.P(k).Known()) ||
           tools.Count(x=>x.S("ToolCallId").Same(id))!=1)return null;
        bool Related(string candidate)=>candidate.Same(id) || candidate.StartsWith(id+"_",StringComparison.OrdinalIgnoreCase);
        if(orders.Any(x=>x.S("ToolCallId").Same(id) || Related(x.S("ActionId"))))return null;
        var rows=views.Where(x=>Related(x.S("ActionId")) || Related(x.S("BatchId"))).Take(3).ToArray();
        if(rows is not [var p,var q])return null;
        int n=p.I("Seq");
        if(n<=0 || n>=views.Length || q.I("Seq")!=(long)n+1 ||
           views.Count(v=>v.I("Seq")==n)!=1 || views.Count(v=>v.I("Seq")==n+1)!=1 ||
           !views[n-1].Equals(p) || !views[n].Equals(q) || p.S("Stage")!="pre_action" || p.S("Disposition")!="pre_action" ||
           q.S("Stage")!="post_unsubmitted" || q.S("Disposition")!="not_submitted" ||
           !q.B("Deduplicated") || p.S("Sha256").Length!=64 || !p.S("Sha256").All(char.IsAsciiHexDigit) ||
           p.S("Sha256")!=q.S("Sha256") || p.I("Bytes")<=0 || q.I("Bytes")!=p.I("Bytes") ||
           p.S("RelativePath")!=q.S("RelativePath") || Stamp(p,"TimestampUtc") is not {} start ||
           start<time || !(Stamp(q,"TimestampUtc")>start))return null;
        if(!p.B("Deduplicated")){
            if(p.S("RelativePath")!=$"action_views/T{t:D4}_E{seat}_seq{n:D4}_pre_action.json")return null;
        }else if(!views.Take(n-1).Any(o=>!o.B("Deduplicated") && o.I("Turn")==t && o.I("Seat")==seat &&
            o.I("SandboxFrame")==d.I("InputFrame") && o.S("RelativePath")==p.S("RelativePath") &&
            o.S("Sha256")==p.S("Sha256") && o.I("Bytes")==p.I("Bytes")))return null;
        string wantAct=err=="InvalidWonderPlacementSite"?PlaceShared:"enqueue_construction";
        string wantNat=err=="InvalidWonderPlacementSite"?PlaceNative:"OrderEnqueueConstructible";
        if(rows.Any(x=>!UniqueKeys(x) || x.I("Turn")!=t || x.I("Seat")!=seat ||
            x.S("ActionId")!=key || x.S("BatchId")!=key || x.S("ToolName")!="city_queue" ||
            x.S("ActionType")!=wantAct || x.S("NativeOrder")!=wantNat ||
            x.I("ItemIndex")!=1 || x.I("BatchTotal")!=1 || x.I("SandboxFrame")!=d.I("InputFrame") ||
            x.P("AutoQueuedPrerequisites").Known()))return null;
        return new(p,q);
    }

    static bool UnconfirmedSiteEnvelope(J source,J receiver,J[] stream,J sent,J next,J[] issued,J tool,string body)
    {
        if(!ContiguousToolResults(next,issued,1) || !OneToOne(issued,source.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray()) ||
           TransitRecipient(source,receiver,tool,stream,issued.Length,body) is not {Immediate:true} ||
           source.S("PhaseKind")!="Interactive" || receiver.S("PhaseKind")!="Interactive" || source.I("SubPhaseIndex")!=1 ||
           source.S("ServedModel")=="" || source.S("ServedModel")!=receiver.S("ServedModel") ||
           source.I("CallIndexWithinTurn")<=0 || receiver.I("CallIndexWithinTurn")!=(long)source.I("CallIndexWithinTurn")+1 ||
           source.I("Round")!=tool.I("Round") || source.I("EmpireIndex")!=tool.I("EmpireIndex") ||
           source.I("Turn")!=tool.I("Turn"))return false;
        int slot=Array.FindIndex(issued,x=>x.Equals(tool));
        if(slot<0)return false;
        var messages=next.List("messages").ToArray();
        int at=Array.FindIndex(messages,m=>m.S("role")=="assistant" && m.List("tool_calls")
            .Any(x=>x.S("id")==tool.S("ToolCallId")));
        if(at<0 || (long)at+issued.Length>=messages.Length)return false;
        var assistant=messages[at].List("tool_calls").ToArray();
        if(assistant.Length!=issued.Length)return false;
        for(int i=0;i<issued.Length;i++){
            var req=issued[i];var resp=messages[at+i+1];
            if(!TypedEcho(assistant[i],req) || req.I("ProviderCallSequence")!=source.I("CallSequence") ||
               req.I("Turn")!=tool.I("Turn") || req.I("EmpireIndex")!=tool.I("EmpireIndex") ||
               req.I("Round")!=tool.I("Round") || resp.S("role")!="tool" ||
               resp.S("tool_call_id")!=req.S("ToolCallId") ||
               resp.P("name").Known() && resp.S("name")!=req.S("ToolName") ||
               messages.Count(m=>m.S("role")=="tool" && m.S("tool_call_id")==req.S("ToolCallId"))!=1)return false;
        }
        string msg=messages[at+1+slot].S("content");
        if(VerifiedBody(tool.P("Delivery"),msg)!=body || !msg.StartsWith(body,StringComparison.Ordinal))return false;
        if(msg.Length==body.Length)return true;
        if(slot!=issued.Length-1)return false;
        string suffix=msg[body.Length..];
        if(DeniedClockBody(source,sent,suffix) is not {} trimmed)return false;
        return (trimmed.StartsWith("\r\n",StringComparison.Ordinal) || trimmed.StartsWith("\n",StringComparison.Ordinal)) &&
            !new[]{"ERROR [","Attempted ","Matched replies ","SUCCESS","start_shared request "}.Any(trimmed.Contains);
    }

    void NoteUnconfirmedSiteStop(J source,J receiver,J[] stream,J sent,J next,J[] issued,J tool,string body)
    {
        if(UnconfirmedSiteStopPair(tool,tools,orders,views) is not {} pair ||
           !UnconfirmedSiteEnvelope(source,receiver,stream,sent,next,issued,tool,body))return;
        var p=pair.Before;int t=p.I("Turn"),seat=p.I("Seat"),f=p.I("SandboxFrame");
        string hash=p.S("Sha256"),err=tool.S("ErrorCode");
        J view;
        try{view=DecodeVerifiedView(p.S("RelativePath"),t,seat,f,hash,false);}
        catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException){return;}
        string json=view.GetRawText();
        if(Encoding.UTF8.GetByteCount(json)!=p.I("Bytes") || !Digest(json).Same(hash))return;
        var arg=Parse(tool.S("ArgumentsJson"));var meta=view.P("Meta");
        int width=meta.I("WorldWidth"),height=meta.I("WorldHeight"),x=arg.I("x"),y=arg.I("y");
        string cityId=arg.S("cityId"),item=arg.S("item"),op=arg.S("op");
        bool validOp=err=="InvalidWonderPlacementSite"?op=="start_shared":op is "add" or "insert";
        if(arg.ValueKind!=JsonValueKind.Object || !UniqueKeys(arg) || !validOp || !PositiveId(cityId) ||
           cityId!=tool.S("TargetKey") || !MemoryName(item) || width<=0 || height<=0 || x<0 || y<0 ||
           x>=width || y>=height || meta.I("Turn")!=t || meta.I("EmpireIndex")!=seat ||
           meta.I("SandboxFrame")!=f || meta.I("SeatObservationSequence")!=tool.At("Delivery.InputObservation").GetInt32() ||
           view.List("Settlements").Where(c=>c.P("SettlementGuid").Value()==cityId && c.S("Status")=="City").Take(2).ToArray().Length!=1)return;
        int nl=body.IndexOf('\n');
        string head=(nl>0?body[..nl]:body).TrimEnd('\r');
        string prefix=$"ERROR [{err}] cityId={cityId} {op} request 1/1 (0 confirmed) {item} ({x},{y}). ";
        if(!head.StartsWith(prefix,StringComparison.Ordinal) ||
           !head.EndsWith(" Attempted 0/1. Matched replies 0.",StringComparison.Ordinal))return;
        unconfirmedSiteCandidates.Add(new(t,seat,tool.I("Round"),source.I("CallSequence"),receiver.I("CallSequence"),
            f,p.I("Seq"),pair.After.I("Seq"),err,Digest(tool.S("ToolCallId")),Digest(body),hash));
    }

    void ConfirmUnconfirmedSiteStops()
    {
        if(live)return;
        foreach(var x in unconfirmedSiteCandidates){
            if(stoppedFrames.Contains(x.StartSeq) || stoppedFrames.Contains(x.EndSeq) ||
               x.StartSeq<1 || (long)x.StartSeq+1!=x.EndSeq || x.Call<1 || x.Receiver<=x.Call)continue;
            if(unconfirmedSiteCandidates.Count(y=>y.StartSeq==x.StartSeq || y.StartSeq==x.EndSeq ||
                y.EndSeq==x.StartSeq || y.EndSeq==x.EndSeq || y.ToolIdentitySha256==x.ToolIdentitySha256)!=1)continue;
            bool Signed(int n,int r)=>transitProviders.Contains(n) &&
                calls.Where(c=>c.I("CallSequence")==n).Take(2).ToArray() is [var call] && SignPassage(call) &&
                call.I("Turn")==x.Turn && call.I("EmpireIndex")==x.Seat && call.I("SubPhaseIndex")==1 &&
                call.I("Round")==r && call.S("PhaseKind")=="Interactive";
            if(!Signed(x.Call,x.Round) || !Signed(x.Receiver,x.Round+1) ||
               calls.Any(c=>c.I("EmpireIndex")==x.Seat && c.I("CallSequence")>x.Call && c.I("CallSequence")<x.Receiver))continue;
            stoppedFrames.Add(x.StartSeq);stoppedFrames.Add(x.EndSeq);
        }
    }
}
