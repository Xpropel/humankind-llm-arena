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
}
