using System.Text.Json;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // Private transient observation. No carried text or request is stored in a table.
    sealed record ProcessionOrigin(int Turn,int Seat,int Call,int Round,string City,int Center,int Region,
        string Empire,int Width,int Height,bool Wrap,int Frame,int Observation,RetiredStamp Released,DateTimeOffset GateTime,
        decimal Quote,decimal Before,decimal After,int Duration);
    readonly List<ProcessionOrigin> processionOrigins=[];

    void RememberProcessionOrigin(ActionWitness w,int seq,ProcessionObservation verified,RetiredStamp release,DateTimeOffset closed)
    {
        var v=w.After;var m=v.P("Meta");
        if(verified.Closing is not {} issue || m.I("NumberOfMajorEmpires")!=4 ||
           m.P("WorldWrap").ValueKind is not (K.True or K.False) ||
           v.List("Settlements").Where(c=>c.P("SettlementGuid").Value()==verified.City).ToArray() is not [var home])return;
        processionOrigins.Add(new(w.T,w.Seat,seq,w.Round,verified.City,home.I("TileIndex"),home.I("MainTerritoryIndex"),
            JoinedNumber(m.P("EmpireGuid")),m.I("WorldWidth"),m.I("WorldHeight"),m.B("WorldWrap"),
            w.Frame,verified.After.Observation,release,closed,issue.Quote,verified.Before.Treasury,verified.After.Treasury,verified.ViewerDuration));
    }

    static bool ProcessionLine(ProcessionOrigin p,J view,J doc,DateTimeOffset sent,string gameId,string loadId)
    {
        var m=view.P("Meta");var map=view.P("Map");
        int t=p.Turn,e=p.Seat;
        if(!UniqueKeys(view) || string.IsNullOrWhiteSpace(gameId) || string.IsNullOrWhiteSpace(loadId) ||
           m.S("GameId")!=gameId || m.S("LoadId")!=loadId || t<1 || m.I("Turn")!=t+1L ||
           e is <0 or >3 || m.I("EmpireIndex")!=e || JoinedNumber(m.P("EmpireGuid"))!=p.Empire || p.Empire=="" ||
           m.I("NumberOfMajorEmpires")!=4 || m.I("WorldWidth")!=p.Width || m.I("WorldHeight")!=p.Height ||
           m.P("WorldWrap").ValueKind is not (K.True or K.False) || m.B("WorldWrap")!=p.Wrap ||
           m.S("BridgeVersion")!="0.6.20" || m.P("WorldSeed").Known() || !m.B("IsAlive") || m.P("IsReady").ValueKind!=K.False ||
           !map.B("HexTilesIncluded") || !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
           CivicPanelClock(m,"") is not {} opening || opening.Frame<=p.Released.Frame ||
           opening.Observation<=p.Released.Observation || opening.Time<=p.GateTime || opening.Time>=sent ||
           !HasRows(view,"Settlements") || view.List("Settlements").Any(s=>!HasRows(s,"AttachedTerritoryIndices")) ||
           view.List("Settlements").Where(s=>s.P("SettlementGuid").Value()==p.City || s.I("TileIndex")==p.Center ||
              s.I("MainTerritoryIndex")==p.Region || s.List("AttachedTerritoryIndices").Any(z=>z.D()==p.Region)).ToArray() is not [var c] ||
           c.S("Status")!="City" || c.I("TileIndex")!=p.Center || JoinedNumber(c.P("SettlementGuid"))!=p.City ||
           c.I("MainTerritoryIndex")!=p.Region || c.I("MainTerritoryIndex")<0 ||
           c.List("ActiveStatuses").ToArray() is not [var status] || status.S("State")!="Running" ||
           status.S("DefinitionName")!="Status_Settlement_Procession" || status.I("TurnWhenApplied")!=t ||
           p.Duration<=1 || status.I("InitialDuration")!=p.Duration || status.I("RemainingTurns")!=p.Duration-1 ||
           map.List("ExploredHexTiles").Where(h=>h.I("TileIndex")==p.Center ||
               h.I("Column")==c.I("Column") && h.I("Row")==c.I("Row")).ToArray() is not [var tile] ||
           tile.S("VisibilityState")!="LiveVisible" || tile.I("TileIndex")!=p.Center ||
           tile.I("TerritoryIndex")!=p.Region || !ExactSite(tile,c,p.Width,p.Height) ||
           map.List("ExploredTerritories").Where(a=>a.I("TerritoryIndex")==p.Region).ToArray() is not [var land] ||
           !land.B("Claimed") || !land.B("IsOwnedByCity") || land.I("OwnerEmpireIndex")!=e ||
           land.I("SettlementCenterTileIndex")!=p.Center || JoinedNumber(land.P("SettlementGuid"))!=p.City ||
           land.S("SettlementStatus")!="City" || p.Before-p.After!=p.Quote || p.Quote<=0 || p.After<0 ||
           !EditMemoryHeader(doc,t,e,[$"city_admin verified=1 F{p.Frame}"]))return false;
        const string tag="[Prior procession T";
        const string layer="<!-- LAYER 4: PERSISTENT CROSS-TURN STRATEGIC MEMORY NOTEBOOK -->";
        var messages=doc.List("messages").ToArray();
        var user=messages[1].S("content");
        int start=user.IndexOf(tag,StringComparison.OrdinalIgnoreCase);
        if(start<0 || start>0 && user[start-1]!='\n' || start!=user.LastIndexOf(tag,StringComparison.OrdinalIgnoreCase) ||
           messages[0].S("content").Contains(tag,StringComparison.OrdinalIgnoreCase) ||
           messages.Any(z=>z.S("content").Contains("[Prior buyout T",StringComparison.OrdinalIgnoreCase) ||
               z.P("tool_call_id").Known() || z.P("tool_calls").Known()))return false;
        string line=FormattableString.Invariant(
            $"[Prior procession T{t} E{e} F{p.Frame} O{p.Observation}] City {p.City} showed a running procession ({p.Duration}/{p.Duration}t). Quote {p.Quote:G29} Money. Treasury then {p.Before:G29} -> {p.After:G29}. T{t+1} F{opening.Frame} O{opening.Observation}: T{t} status still listed ({p.Duration-1}/{p.Duration}t). Do not resubmit.");
        return line.Length<=256 && user.AsSpan(start).StartsWith(line+"\n"+layer,StringComparison.Ordinal);
    }

    bool ProcessionFirstRequest(ProcessionOrigin p,J next,Func<J,J> request,Func<string,int,int,int,string,bool,J> read)
    {
        int t=p.Turn,e=p.Seat,seq=p.Call,n=next.I("CallSequence");
        var profile=AuditProfile(m.P("RedactedConfig"),e);
        bool Auth(J c){
            int s=c.I("CallSequence");
            return c.I("Attempts")==1 && SignPassage(c) && transitProviders.Contains(s) &&
                wireMeasures.TryGetValue(s,out var wire) && wire.Binding=="Bound" &&
                c.S("RequestedModel")==RelayModel && UpperDigest(c.S("RequestSha256")) && RetriesMatch(c,profile) &&
                c.B("WireMatches") && c.At("BudgetCheck.Enforced").ValueKind==K.True &&
                !c.At("BudgetCheck.PreflightViolation").Known() && !c.At("BudgetCheck.PostflightViolation").Known() &&
                c.P("CompactionApplied").ValueKind==K.False && c.At("BudgetCheck.WireCompaction.Applied").ValueKind is K.Null or K.Undefined or K.False;
        }
        bool ReleaseCheck(string stage,int seat,string key)=>checks.Where(x=>x.Stage==stage && x.Turn==t && x.Seat==seat &&
            x.Round==0 && x.Key==key).ToArray() is [{Status:"Match"}];
        if(t>=int.MaxValue || profile.S("ProviderName")!="XS" || profile.S("Model")!=RelayModel ||
           !profile.B("RequireServedModelMatch") || !profile.B("ParallelToolCalls") || profile.P("Stream").ValueKind!=K.False ||
           n<=seq || next.I("EmpireIndex")!=e || next.I("Turn")!=t+1 || next.I("Round")!=1 || next.I("CallIndexWithinTurn")!=1 ||
           next.S("PhaseKind")!="Interactive" || next.I("SubPhaseIndex")!=1 || next.I("ContinuationChars")!=0 ||
           next.P("PreviousRoundReceiptId").Known() || next.P("PreviousQueueReceiptId").Known() ||
           next.P("PreviousAgreementReceiptIds").Known() && !HasRows(next,"PreviousAgreementReceiptIds") ||
           next.List("PreviousAgreementReceiptIds").Any() ||
           calls.Where(x=>x.I("CallSequence")==seq).ToArray() is not [var prior] ||
           prior.I("Turn")!=t || prior.I("EmpireIndex")!=e || prior.I("Round")!=p.Round ||
           !Auth(prior) || !Auth(next) || Stamp(next,"TimestampUtc") is not {} sent ||
           calls.Any(c=>c.I("EmpireIndex")==e && (c.I("Turn")==t && c.I("CallSequence")>seq ||
                c.I("Turn")==t+1 && c.I("CallSequence")<n)) ||
           !expectedPlayers.Contains((t,e)) || !expectedPlayers.Contains((t+1,e)) ||
           gateProofs.Where(x=>x.Turn==t && x.Seat==e).ToArray() is not
                [{State:"Linked",ReadyOrders:1,SuccessfulGates:1,Phases:[var gate]}] ||
           gate.ProviderCall!=seq || gate.Phase!=1 || gate.Kind!="Interactive" || gate.Round!=p.Round ||
           gate.Clock!="FrameAndObservation" || gate.AdvisorySource!="GateDecision" ||
           gate.Frame!=p.Released.Frame || gate.Observation!=p.Released.Observation ||
           !new[]{"SingleReadyOrder","BoundEndTurnAndWakes","Ledger","SessionMarker","Submitted","EngineReady"}.All(k=>ReleaseCheck("TurnRelease",e,k)) ||
           !new[]{"Controllers","NoRoundCap","Barrier","NextTurn","NextFrame"}.All(k=>ReleaseCheck("TurnTransition",-1,k)) ||
           !openings.TryGetValue((t+1,e),out int f) || !CorePromptFacts(checks,t+1,e,f) ||
           !signOpeningHashes.TryGetValue((t+1,e),out var h) || !UpperDigest(h.ToUpperInvariant()))return false;
        var opening=read($"turns/turn_{t+1:D4}/empire_{e}/human_view.json.gz",t+1,e,f,h,true);
        return opening.At("Meta.SandboxFrame").D()==f && ProcessionLine(p,opening,request(next),sent,game,load);
    }

    object ProcessionOpenings(Func<J,J> request,Func<string,int,int,int,string,bool,J> read,Func<bool> resumed)
    {
        var candidates=outcomes.Where(o=>o is {Action:"settlement_procession",Tool:"city_admin",Returned:"LastBatch",Receipt:"LastBatch"}).ToArray();
        var rows=new List<object>();
        bool enabled=!live && !preparation && m.S("Status")=="Completed" && candidates.Length>0;
        if(enabled)try{enabled=!resumed();}catch(Exception x) when(x is IOException or JsonException or InvalidDataException or UnauthorizedAccessException){enabled=false;}
        foreach(var o in candidates){
            var next=calls.Where(c=>c.I("EmpireIndex")==o.Seat && c.I("CallSequence")>o.Sequence).OrderBy(c=>c.I("CallSequence")).FirstOrDefault();
            string status=enabled && !next.Known()?"NoFollowingSeatRequest":"Unknown";
            if(enabled && next.Known() && processionOrigins.Where(p=>p.Turn==o.Turn && p.Seat==o.Seat &&
                p.Call==o.Sequence && p.Frame==o.Frame && p.Round==o.Round).ToArray() is [var prior]){
                try{
                    if(ProcessionFirstRequest(prior,next,request,read))status="FirstRequestAndOpeningAgree";
                }catch(Exception x) when(x is IOException or JsonException or InvalidDataException or UnauthorizedAccessException or
                    ArgumentException or FormatException or InvalidOperationException or OverflowException){status="Unknown";}
            }
            rows.Add(new{o.Turn,o.Seat,o.Sequence,o.Frame,State=status,Next=next.Known()?next.I("CallSequence"):(int?)null});
        }
        return new{DiagnosticOnly=true,ScoreCredit=0,ToolBodyCredit=0,FeedbackCredit=0,NativeStatusCredit=0,
            Scope="Exact user line before the ordinary L4 header and a matching signed opening. Does not prove private runtime origin, gate status visibility, historic delivery or comprehension.",
            Rows=rows};
    }
}
