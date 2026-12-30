using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static bool SuccessfulOrder(J a)=>a.B("Succeeded") && a.P("IsTimeout").ValueKind==JsonValueKind.False &&
        a.S("OrderResponse")=="Valid" && a.S("PostOrderResponse")=="Valid" && a.I("PostOrderResponseValue")==1 &&
        (a.P("FailureCode").ValueKind==JsonValueKind.Null ||
            a.P("FailureCode").ValueKind==JsonValueKind.String && a.S("FailureCode")=="") &&
        (a.P("EngineFailureFlags").ValueKind==JsonValueKind.Null ||
            a.P("EngineFailureFlags").ValueKind==JsonValueKind.Array && !a.List("EngineFailureFlags").Any());

    void CheckBoundaries()
    {
        bool archivedFrames=!tools.Any(t=>t.P("Delivery").P("InputObservation").ValueKind!=JsonValueKind.Undefined ||
            t.P("Delivery").P("ReturnedObservation").ValueKind!=JsonValueKind.Undefined ||
            t.P("Delivery").P("InputCapturedAtUtc").ValueKind!=JsonValueKind.Undefined ||
            t.P("Delivery").P("ReturnedCapturedAtUtc").ValueKind!=JsonValueKind.Undefined);
        bool typed=tools.Any(t=>t.S("ToolName")=="end_turn" && t.P("GateDecision").Known());
        var played=ReadRows("turn_metrics.jsonl").Where(x=>x.B("Played")).ToArray();
        var completed=played.Select(x=>x.I("Turn")).ToArray();
        Require(completed.Distinct().Count()==completed.Length && completed.Skip(1).Select((x,i)=>x-completed[i]).All(gap=>gap==1),
            "Turn sequence discontinuity");
        if(!live)CheckValue("ClosedTrial",0,-1,0,-1,"TurnRows",m.P("TotalTurnsCompleted").Value(),played.Length.ToString());
        // An in-progress ledger can still be appending a release. Never excuse a
        // missing post from a live prefix. An unmatched closed claim is a conflict.
        J[] losses=live ? Array.Empty<J>() : ReadRows("operator_eliminations.jsonl");
        bool journal=EliminationJournalBound(played,losses);
        if(!journal)CheckValue("TurnRelease",0,-1,0,-1,"EliminationJournal","bound","invalid");
        foreach(var row in played)
        {
            int t=row.I("Turn"),f=row.I("OpeningFrame");
            var op=Parse(ReadPublishedBytes(Child($"operator_control/turn_{t:D4}.json")));
            var controlled=op.List("Control").Where(a=>a.B("IsAlive") && a.B("IsLlmControlled")).Select(a=>a.I("EmpireIndex")).ToArray();
            Require(controlled.Length>0 && controlled.Distinct().Count()==controlled.Length && op.I("SandboxFrame")==f,
                "Lost control roster");
            var ready=orders.Where(a=>a.I("Turn")==t && a.S("Outcome")=="TurnControl" && a.S("ActionType")=="end_turn").ToArray();
            var following=row.P("Following");var gate=row.P("BeforeReadyWait");
            var required=ReleaseControllers(row,op,played,controlled,ready,losses,journal,ReadUnsentDecision);
            CheckValue("TurnTransition",t,-1,0,f,"NoRoundCap","0",row.P("RoundCapAutoFinalizedSessions").Value());
            bool clean=gate.B("HookBound") && gate.B("Enabled") && gate.I("ReadFailures")==0 && gate.I("ObservedForcedReleases")==0;
            CheckValue("TurnTransition",t,-1,0,f,"Barrier","bound",clean?"bound":"uncertain");
            bool terminal=following.S("Status")=="EndGame" || row.S("EndGameStatus")=="EndGame";
            CheckValue("TurnTransition",t,-1,0,f,"NextTurn",(t+1).ToString(),following.P("Turn").Value(),terminal?"EndGame":null);
            if(!terminal)CheckValue("TurnTransition",t,-1,0,f,"NextFrame","advanced",following.I("Frame")>f?"advanced":"stale");
            foreach(int seat in required)
            {
                string path=$"turns/turn_{t:D4}/empire_{seat}";
                void Result(string name,bool ok)=>CheckValue("TurnRelease",t,seat,0,f,name,"verified",ok?"verified":"invalid");
                var subset=tools.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==seat).ToArray();
                var stream=calls.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==seat).ToArray();
                var posts=orders.Where(a=>a.I("Turn")==t && a.I("EmpireIndex")==seat &&
                    (a.S("ActionType")=="end_turn" || a.S("OrderType")=="OrderEmpireReady")).ToArray();
                var phases=EndOfTurnPhases(t,seat,f,stream,subset,posts,archivedFrames,typed);
                gateProofs.Add(new(t,seat,f,subset.Count(x=>x.S("ToolName")=="end_turn" && x.B("Succeeded")),
                    posts.Length,phases==null?"Unbound":"Linked",phases??[]));
                Result("SingleReadyOrder",posts.Length==1);
                Result("BoundEndTurnAndWakes",phases!=null);
                if(phases==null)continue;
                var post=posts[0];string call=post.S("ActionId");
                bool BoundOrder(J a)=>a.S("ActionId")==call && a.S("ActionType")=="end_turn" && a.S("OrderType")=="OrderEmpireReady"
                    && SuccessfulOrder(a);
                Result("Ledger",call.Length>0 && post.I("SubPhase")==99 && BoundOrder(post));
                var mark=ReadPublishedBytes(Child(path+"/session_complete.marker"));
                var rec=Parse(mark);
                bool author=UniqueKeys(rec) && rec.S("CallId")==call && rec.I("Turn")==t && rec.I("Seat")==seat &&
                    rec.S("GameId")==game && rec.S("LoadId")==load && Guid.TryParse(rec.S("Id"),out var stamp) &&
                    stamp!=Guid.Empty && ReadPublishedBytes(Child(path+$"/session_complete.marker.{stamp:N}.attempt")).SequenceEqual(mark);
                Result("SessionMarker",author);
                var exec=Parse(ReadPublishedBytes(Child(path+"/execution_subphase_99.json")));
                var req=exec.P("Request");var res=exec.P("Response");
                var cmd=req.List("Commands").ToArray();var echoes=res.List("Results").ToArray();
                Result("Submitted",UniqueKeys(exec) && exec.I("Turn")==t && exec.I("EmpireIndex")==seat &&
                    exec.I("SubPhase")==99 && exec.S("PhaseKind")=="BarrierRelease" && req.I("ExpectedTurn")==t &&
                    cmd.Length==1 && cmd[0].S("ActionId")==call && cmd[0].S("ActionType")=="end_turn");
                Result("EngineReady",res.I("EmpireIndex")==seat && res.I("Turn")==t && res.B("EmpireMarkedReady") &&
                    res.I("TotalCommands")==1 && res.I("FailedCount")==0 && res.I("SucceededCount")==1 &&
                    echoes.Length==1 && BoundOrder(echoes[0]));
                var accepted=orders.Where(a=>a.I("Turn")==t && a.I("EmpireIndex")==seat && a.S("ActionType")=="evolve_culture"
                    && a.S("Outcome")=="Applied" && SuccessfulOrder(a)).ToArray();
                if(accepted.Length>0 && !terminal && bool.TryParse(accepted[^1].At("Parameters.confirm").Value(),out bool confirm) && confirm)
                {
                    string next=following.List("Empires").Single(x=>x.I("EmpireIndex")==seat).S("CurrentFactionName");
                    CheckValue("NextTurnEffect",t,seat,0,following.I("Frame"),"CultureActivated",accepted[^1].At("Parameters.factionName").Value(),next);
                }
            }
        }
    }
}
