using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // One row per gameplay attempt, including declines and pending responses.
    // Receipts are shared by the actions in one tool. A delivered tool body
    // does not show that the body describes every action in the tool.
    sealed record DeliveryLink(int Call,int Slot,int Count,string Digest,string State);
    readonly Dictionary<J,List<DeliveryLink>> attemptLinks=[];

    static string AttemptLane(bool preflight,bool posted,bool pathFail,bool unknownRoute,bool site,bool resource,
        bool cursor=false,bool readUnavailable=false)
    {
        int n=(preflight?1:0)+(posted?1:0)+(pathFail?1:0)+(unknownRoute?1:0)+(site?1:0)+
            (resource?1:0)+(cursor?1:0)+(readUnavailable?1:0);
        if(n>1)return "ConflictingMarkers";
        return preflight?"Preflight":posted?"Posted":pathFail?"PathFailed":
            unknownRoute?"PathUndisclosed":site?"PlacementNotSent":resource?"ResourceNotSent":
            cursor?"BattleCursorNotSent":readUnavailable?"PathReadUnavailable":"DispatchUnknown";
    }

    static string AttemptReturn(J proof,string body,string? state)
    {
        if(state!=null)return state switch{
            "LastBatch" or "TurnClosed" or "WakeBoundary" or "Pending" or "NoFollowingRequest" or
            "RetiredView" or "UnboundBody" or "ReusedId" or "Ambiguous" or "UnboundAssistant"=>state,
            _=>"Unverified"};
        if(!proof.Known())return "Legacy";
        return UniqueKeys(proof) && VerifiedBody(proof,body)==body?"ExactToolBody":"Unverified";
    }

    static bool AttemptIds(J row,J tool,int phase,int slot,int n)
    {
        if(!UniqueKeys(row) || !UniqueKeys(tool) || slot<0 || slot>=n || n!=tool.I("OrderRows") ||
            row.S("ActionId").Length==0 || row.S("ActionType").Length==0 || tool.S("ToolName").Length==0 ||
            row.I("Turn")<1 || row.I("EmpireIndex") is <0 or >3 || row.I("Round")<1 ||
            phase<0 || row.I("SubPhaseIndex")!=phase || tool.P("SubPhaseIndex").Known() && tool.I("SubPhaseIndex")!=phase ||
            tool.I("ProviderCallSequence")<1)return false;
        foreach(string id in new[]{"ReceiptId","ToolCallId"})
            if(string.IsNullOrWhiteSpace(row.S(id)) || row.S(id)!=tool.S(id))return false;
        foreach(string field in new[]{"Turn","EmpireIndex","Round"})
            if(row.I(field)!=tool.I(field))return false;
        return true;
    }

    void RememberAttempt(J row,J tool,int phase,int slot,int n,string body,string? state)
    {
        if(row.S("Outcome") is "TurnControl" or "NotGameOrder" || !AttemptIds(row,tool,phase,slot,n))return;
        if(!attemptLinks.TryGetValue(row,out var links))attemptLinks[row]=links=[];
        links.Add(new(tool.I("ProviderCallSequence"),slot,n,Digest(row.S("ReceiptId")),
            AttemptReturn(tool.P("Delivery"),body,state)));
    }

    static string AttemptResponse(J row)
    {
        if(!row.P("PostOrderResponse").Known() && !row.P("PostOrderResponseValue").Known())return "NoPostFields";
        if(SuccessfulOrder(row))return "Valid";
        return row.S("PostOrderResponse")=="Invalid"?"Invalid":"OtherPostFields";
    }

    object AttemptEvidence()
    {
        var entries=orders.Where(a=>a.S("Outcome") is not ("TurnControl" or "NotGameOrder")).ToArray();
        var byKey=entries.ToLookup(a=>(a.I("Turn"),a.I("EmpireIndex"),a.S("ActionId")));
        var result=entries.Select((a,i)=>{
            int t=a.I("Turn"),seat=a.I("EmpireIndex");
            string id=a.S("ActionId");
            bool unique=id.Length!=0 && byKey[(t,seat,id)].Count()==1;
            var matches=attemptLinks.GetValueOrDefault(a);
            var link=unique && matches is [var one]?one:null;
            bool native=false;
            if(link!=null && evidenceBySeat.TryGetValue((t,seat),out var files) &&
                files[a.S("ReceiptId")].Take(2).ToArray() is [var hit])
                native=AlignExecution(a,hit.row,link.Slot,link.Count,out _);
            string lane=AttemptLane(Preflight(a),Dispatched(a),IsPathStop(a),NoRouteStatus(a),StoppedSite(a),StoppedDeposit(a),
                BattleCursorNotSent(a),BusyPathNotSent(a));
            string observation=!unique?"DuplicateOrEmptyAction":matches==null?"Unbound":
                link==null?"MultipleTools":native?"Matched":"UnverifiedExecution";
            return new{Row=i+1,Turn=t,Seat=seat,Phase=a.I("SubPhaseIndex"),Round=a.I("Round"),Call=link?.Call,
                Ordinal=link?.Slot,BatchSize=link?.Count,Action=a.S("ActionType"),ActionSha=unique?Digest(id):null,
                ReceiptSha=link?.Digest,Lane=lane,Disposition=a.S("Outcome"),Response=AttemptResponse(a),
                Binding=observation,ToolReturn=link?.State??"Unbound",Timeout=a.B("IsTimeout")};
        }).ToArray();
        return new{Schema=1,DiagnosticOnly=true,
            Scope="Tool bodies are shared within a tool. Transport and native matching do not certify each action's effect or message content.",
            Attempts=result.Length,Matched=result.Count(z=>z.Binding=="Matched"),
            ExactToolBody=result.Count(z=>z.Binding=="Matched" && z.ToolReturn=="ExactToolBody"),
            Posted=result.Count(z=>z.Lane=="Posted"),Applied=result.Count(z=>z.Lane=="Posted" && z.Disposition=="Applied"),
            Unresolved=result.Count(z=>z.Lane is "DispatchUnknown" or "ConflictingMarkers"),Rows=result};
    }
}
