using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using System.Linq;
using static Source;

internal sealed partial class Trial
{
    // The fixture exercises the actual release selection with in-memory file
    // observations. It never writes a receipt or a synthetic readiness order.
    sealed record LossArchive(J Root);
    Trial(LossArchive archive)
    {
        var a=archive.Root;
        path=output="";m=a.P("Manifest");live=m.S("Status")=="Running";preparation=false;
        id=m.S("RunId");game=m.S("GameId");load=m.S("LastLoadId");
        calls=a.List("Calls").ToArray();tools=a.List("Tools").ToArray();
        orders=a.List("Orders").ToArray();views=a.List("Views").ToArray();
        foreach(var v in a.List("Players"))
            RememberReleaseOpening(v,7,v.At("Meta.EmpireIndex").GetInt32(),10,Digest(v.GetRawText()));
    }

    static J LossCase(bool terminal=false,bool gate=false,bool two=false)
    {
        const string run="example",game="fixture",load="branch",utc="2001-01-01T00:00:00Z";
        int[] active=two ? new[]{0,1,2} : new[]{0,1};
        int[] stopped=two ? new[]{1,2} : new[]{1};
        static J Row(object o)=>JsonSerializer.SerializeToElement(o);
        bool Alive(int seat)=>seat!=2 || two;
        var original=Enumerable.Range(0,4).Select(i=>new{EmpireIndex=i,IsAlive=Alive(i)}).ToArray();
        var held=Enumerable.Range(0,4).Select(i=>new{EmpireIndex=i,IsAlive=i==0 || i==3}).ToArray();
        var players=active.Select(e=>Row(new{Meta=new{GameId=game,LoadId=load,Turn=7,EmpireIndex=e,
            SandboxFrame=10,IsAlive=true,NumberOfMajorEmpires=4},UnavailableSections=Array.Empty<string>()})).ToArray();
        var hook=new{HookBound=true,Enabled=true,ReadFailures=0,ObservedForcedReleases=0};
        var term=new{GameId=game,LoadId=load,Turn=7,SandboxFrame=15};
        var manifest=new{RunId=run,GameId=game,LastLoadId=load,NumberOfMajorEmpires=4,
            Status="Completed",LastRecordedTurn=7,ConfirmedGameEnd=terminal,GameResult=terminal?term:null,
            RedactedConfig=new{EmpireCount=4,PlayerSeats=new[]{0,1,2},RequireModelDecisions=true,
                RequireManualBattles=true,EnableTacticalBattles=true}};
        var op=new{Schema=1,Mode="IndependentPlayerOpening",PreparationId="fixture",RunId=run,GameId=game,
            LoadId=load,Turn=7,SandboxFrame=10,NumberOfMajorEmpires=4,BarrierEnabled=true,BarrierFrame=11,
            RequireModelDecisions=true,ManualBattleWait=hook,MetricOpening=new{Turn=7,Frame=10,Status="LastTurn",Empires=original},
            Config=new{Enabled=true,HoldTurnUntilLlmReady=true,SuppressNativeAiBrainOnLlmEmpires=true,
                AutoDelegateActiveBattlesOnEndTurn=false,EnableTacticalBattles=true,RequireManualBattles=true,
                LlmControlledEmpireIndices=new[]{0,1,2}},
            Control=original.Select(p=>new{p.EmpireIndex,p.IsAlive,IsLlmControlled=p.EmpireIndex!=3,
                IsEngineReady=false,HasSubmittedEndTurnForCurrentTurn=false}),
            ArchiveSeatSha256=players.Select(p=>new{Seat=p.At("Meta.EmpireIndex").GetInt32(),Sha256=Digest(p.GetRawText())})};
        var metric=new{Turn=7,Played=true,OpeningFrame=10,EndGameStatus="LastTurn",Empires=original,
            RoundCapAutoFinalizedSessions=0,RoundCapAutoFinalizedEmpires=Array.Empty<int>(),
            BeforeRelease=new{Turn=7,Frame=13,Status="LastTurn",Empires=held},
            BeforeReadyWait=new{Turn=7,BarrierFrame=14,hook.HookBound,hook.Enabled,hook.ReadFailures,hook.ObservedForcedReleases},
            Following=new{Turn=terminal?7:8,Frame=15,Status=terminal?"EndGame":"LastTurn",Empires=held}};
        var loss=new{Schema=1,Mode="EliminatedBeforeRelease",RunId=run,GameId=game,LoadId=load,Turn=7,
            OverviewFrame=13,BarrierFrame=14,Seats=stopped.Select(Seat=>new{Seat,OverviewAlive=false,ControlAlive=false,Controlled=true})};
        var name=gate?"end_turn":"view_panel";var key="decision";
        var arguments=gate?"{}":"{\"tab\":\"military\"}";
        var call=new{Turn=7,EmpireIndex=1,Round=1,CallSequence=11,PhaseKind="Interactive",SubPhaseIndex=1,
            Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,SseChunkCount=0,
            RequestedModel="fixture",ServedModel="fixture",ReturnedToolDigests=new[]{ToolDigest(key,name,arguments)},
            DecisionView=new{Schema=1,Turn=7,Seat=1,Frame=10}};
        var body=gate?"End request recorded for T7 E1. Engine readiness is checked separately.":"Synthetic observation";
        var tool=new{Turn=7,EmpireIndex=1,ProviderCallSequence=11,Round=1,ToolName=name,ToolCallId=key,
            Succeeded=true,IsEndTurnGate=gate,DegradedSoftGatePass=false,GateBlockingCategories=Array.Empty<string>(),
            GateDecision=gate?new{Schema=1,Allowed=true,Blockers=0,Session="Interactive",AdvisoryCategories=Array.Empty<string>()}:null,
            ReceiptId=(string?)null,OrderRows=gate?(int?)null:0,PendingVerification=false,VerifiedActions=0,
            ErrorCode="",ArgumentsJson=arguments,StateDiffSummary=body,Delivery=new{Schema=1,BodyChars=body.Length,
            BodySha256=Digest(body),InputFrame=12,ReturnedFrame=12,InputObservation=4,ReturnedObservation=4,
            InputCapturedAtUtc=utc,ReturnedCapturedAtUtc=utc}};
        var ready=new{Turn=7,EmpireIndex=0,ActionId="survivor",ActionType="end_turn",SubPhase=99,
            PhaseKind="BarrierRelease",Outcome="TurnControl",OrderType="OrderEmpireReady",Succeeded=true,IsTimeout=false,
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
            FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()};
        var marker=new{GameId=game,LoadId=load,Turn=7,Seat=1,CallId=key,Id="11111111-2222-3333-4444-555555555555"};
        return Row(new{Manifest=manifest,Opening=op,Players=players,Metrics=new[]{metric},Claims=new[]{loss},
            Calls=new[]{call},Tools=new[]{tool},Orders=new[]{ready},Views=Array.Empty<int>(),Attempted=false,
            Markers=gate ? new object[]{marker} : Array.Empty<object>()});
    }

    static (Trial Test,int[] Required) TryLoss(J doc)
    {
        var tr=new Trial(new LossArchive(doc));
        var turns=doc.List("Metrics").ToArray();var losses=doc.List("Claims").ToArray();
        var op=doc.P("Opening");
        var selected=op.List("Control").Where(x=>x.B("IsAlive") && x.B("IsLlmControlled")).Select(x=>x.I("EmpireIndex")).ToArray();
        var ready=tr.orders.Where(x=>x.I("Turn")==7 && x.S("ActionType")=="end_turn" && x.S("Outcome")=="TurnControl").ToArray();
        var required=tr.ReleaseControllers(turns[0],op,turns,selected,ready,losses,tr.EliminationJournalBound(turns,losses),
            (_,e)=>new(doc.B("Attempted"),e==1?doc.List("Markers").FirstOrDefault():default));
        return (tr,required);
    }

    static void EliminationReleaseControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        var plain=LossCase();var early=LossCase(gate:true);var ended=LossCase(terminal:true);
        void Case(bool ok,string name)=>check(ok,"release-loss."+name);
        void Bound(J doc,string name,int n=1,int gates=0)
        {
            var (tr,required)=TryLoss(doc);
            Case(required.SequenceEqual([0]) && tr.gateProofs.Count==n &&
                tr.gateProofs.All(x=>x.State=="EliminatedBeforeRelease" && x.ReadyOrders==0 && x.Seat is 1 or 2) &&
                tr.gateProofs.Sum(x=>x.SuccessfulGates)==gates && tr.gateProofs.Sum(x=>x.Phases.Length)==gates &&
                tr.checks.Count(x=>x.Stage=="ReleaseExemption" && x.Status=="Match")==n &&
                tr.checks.All(x=>x.Status=="Match" && x.Stage!="TurnRelease") &&
                tr.calls.Length==1 && tr.tools.Length==1 && tr.orders.Length==1 &&
                tr.calls[0].I("CallSequence")==11 && tr.tools[0].I("EmpireIndex")==1 && tr.orders[0].I("EmpireIndex")==0,name);
        }
        void Block(J doc,string name)
        {
            var (tr,required)=TryLoss(doc);
            Case(tr.gateProofs.Count==0 && tr.checks.All(x=>x.Stage!="ReleaseExemption") &&
                tr.checks.Any(x=>x.Stage=="TurnRelease" && x.Status=="Mismatch") &&
                tr.checks.Any(x=>x.Stage=="TurnTransition" && x.Key=="Controllers" && x.Status=="Mismatch") &&
                required.Length==doc.P("Opening").List("Control").Count(x=>x.B("IsAlive") && x.B("IsLlmControlled")),name);
        }

        Bound(plain,"before-next-turn");
        Bound(edit(plain,n=>{
            n["Manifest"]!["RedactedConfig"]!["PlayerSeats"]=null;
            n["Opening"]!["Control"]![3]!["IsAlive"]=false;
            n["Opening"]!["MetricOpening"]!["Empires"]![3]!["IsAlive"]=false;
            foreach(var v in new[]{n["Metrics"]![0]!,n["Metrics"]![0]!["BeforeRelease"]!,n["Metrics"]![0]!["Following"]!})
                v["Empires"]![3]!["IsAlive"]=false;
        }),"implicit-all-remaining");
        var running=TryLoss(edit(plain,n=>n["Manifest"]!["Status"]="Running"));
        Case(running.Required.SequenceEqual([0,1]) && running.Test.gateProofs.Count==0 &&
            running.Test.checks.All(x=>x.Stage!="ReleaseExemption"),"live-unsettled");
        Bound(ended,"same-turn-game-over");
        Bound(early,"decision-before-loss",gates:1);
        Bound(LossCase(two:true),"two-seats-atomic",2);
        Bound(edit(ended,n=>{n["Manifest"]!["Status"]="EndedWithoutScoreboard";n["Manifest"]!["GameResult"]=null;}),
            "no-podium-no-winner");
        Bound(edit(ended,n=>{n["Metrics"]![0]!["Following"]!["Turn"]=8;n["Manifest"]!["GameResult"]!["Turn"]=8;}),
            "next-turn-game-over");
        Bound(edit(plain,n=>n["Metrics"]![0]!["Following"]!["Frame"]=14),"barrier-at-following-frame");

        // An eliminated player may have lost the seat before the first model
        // request. The release exemption cannot supply missing seat coverage.
        var noCall=TryLoss(edit(plain,n=>{n["Calls"]=new JsonArray();n["Tools"]=new JsonArray();}));
        noCall.Test.expectedPlayers.Add((7,1));noCall.Test.openings.Add((7,1),10);
        noCall.Test.CheckSeatCoverage();
        Case(noCall.Required.SequenceEqual([0]) && noCall.Test.calls.Length==0 &&
            noCall.Test.checks.Any(x=>x.Stage=="SeatCoverage" && x.Key=="Interactive" && x.Status=="Missing"),
            "no-phantom-call");
        var laterTurn=edit(plain,n=>{
            var after=n["Metrics"]![0]!["Following"]!["Empires"]!.DeepClone();
            n["Metrics"]!.AsArray().Add(new JsonObject{["Turn"]=8,["OpeningFrame"]=16,["Empires"]=after});
        });
        Bound(laterTurn,"stays-dead");
        Block(edit(laterTurn,n=>n["Metrics"]![1]!["Empires"]![1]!["IsAlive"]=true),"resurrected-next-turn");
        Block(edit(plain,n=>{
            var affected=n["Metrics"]![0]!["BeforeRelease"]!["Empires"]!.DeepClone();
            n["Metrics"]!.AsArray().Add(new JsonObject{["Turn"]=6,["OpeningFrame"]=3,["Empires"]=affected});
        }),"earlier-death");
        // A death first seen after release leaves every opening obligation intact.
        var later=edit(ended,n=>{
            n["Claims"]=new JsonArray();
            n["Metrics"]![0]!["BeforeRelease"]!["Empires"]![1]!["IsAlive"]=true;
            var second=n["Orders"]![0]!.DeepClone();second["EmpireIndex"]=1;second["ActionId"]="real";
            n["Orders"]!.AsArray().Add(second);
        });
        var unchanged=TryLoss(later);
        Case(unchanged.Required.SequenceEqual([0,1]) && unchanged.Test.gateProofs.Count==0 &&
            unchanged.Test.checks is [{Stage:"TurnTransition",Key:"Controllers",Status:"Match",Expected:"2",Seen:"2"}],
            "terminal-after-release");
        Block(edit(ended,n=>n["Metrics"]![0]!["BeforeRelease"]!["Empires"]![1]!["IsAlive"]=true),
            "no-retroactive-exemption");
        Block(edit(LossCase(two:true),n=>n["Claims"]![0]!["Seats"]!.AsArray().RemoveAt(1)),"missing-second");
        Block(edit(LossCase(two:true),n=>n["Claims"]![0]!["Seats"]![1]!["Seat"]=1),"duplicate-second");

        foreach(var (name,change) in new (string,Action<JsonNode>)[]{
            ("absent",n=>n["Claims"]=new JsonArray()),
            ("duplicate",n=>n["Claims"]!.AsArray().Add(n["Claims"]![0]!.DeepClone())),
            ("orphan",n=>{var k=n["Claims"]![0]!.DeepClone();k["Turn"]=9;n["Claims"]!.AsArray().Add(k);}),
            ("attempt",n=>n["Attempted"]=true),
            ("posted",n=>{var k=n["Orders"]![0]!.DeepClone();k["EmpireIndex"]=1;n["Orders"]!.AsArray().Add(k);}),
            ("timeout",n=>{var k=n["Orders"]![0]!.DeepClone();k["EmpireIndex"]=1;k["Outcome"]="PendingOrUnverified";
                k["IsTimeout"]=true;n["Orders"]!.AsArray().Add(k);}),
            ("claimed-marker",n=>n["Markers"]=JsonNode.Parse(early.P("Markers").GetRawText())),
            ("wrong-release",n=>n["Orders"]![0]!["EmpireIndex"]=3),
            ("duplicate-release",n=>n["Orders"]!.AsArray().Add(n["Orders"]![0]!.DeepClone())),
            ("late-decision",n=>n["Calls"]![0]!["DecisionView"]!["Frame"]=14),
            ("provider-failed",n=>n["Calls"]![0]!["Succeeded"]=false),
            ("later-input",n=>{var k=n["Calls"]![0]!.DeepClone();k["Turn"]=8;n["Calls"]!.AsArray().Add(k);}),
            ("wrong-digest",n=>n["Calls"]![0]!["ReturnedToolDigests"]![0]=Digest("other")),
            ("tool-clock",n=>n["Tools"]![0]!["Delivery"]!["ReturnedFrame"]=14),
            ("late-view",n=>n["Views"]=new JsonArray(new JsonObject{["Turn"]=7,["Seat"]=1,["SandboxFrame"]=14})),
            ("cross-load",n=>n["Manifest"]!["LastLoadId"]="other"),
            ("inactive-register",n=>n["Opening"]!["Control"]![1]!["IsAlive"]=false),
            ("native-register",n=>n["Opening"]!["Control"]![1]!["IsLlmControlled"]=false),
            ("operator-hash",n=>n["Opening"]!["ArchiveSeatSha256"]![1]!["Sha256"]=Digest("different")),
            ("actor-dead",n=>n["Players"]![1]!["Meta"]!["IsAlive"]=false),
            ("actor-missing",n=>n["Players"]!.AsArray().RemoveAt(1)),
            ("controller-list",n=>n["Opening"]!["Config"]!["LlmControlledEmpireIndices"]=new JsonArray(0,1,3)),
            ("manifest-list",n=>n["Manifest"]!["RedactedConfig"]!["PlayerSeats"]=new JsonArray(0,1,3)),
            ("implicit-native",n=>n["Manifest"]!["RedactedConfig"]!["PlayerSeats"]=null),
            ("changed-policy",n=>n["Opening"]!["Config"]!["AutoDelegateActiveBattlesOnEndTurn"]=true),
            ("opening-ready",n=>n["Opening"]!["Control"]![1]!["IsEngineReady"]=true),
            ("round-cap",n=>n["Metrics"]![0]!["RoundCapAutoFinalizedSessions"]=1),
            ("missing-life",n=>n["Opening"]!["MetricOpening"]!["Empires"]![1]!.AsObject().Remove("IsAlive")),
            ("metric-life",n=>n["Metrics"]![0]!["Empires"]![1]!["IsAlive"]=false),
            ("pre-life-null",n=>n["Metrics"]![0]!["BeforeRelease"]!["Empires"]![1]!["IsAlive"]=null),
            ("pre-life-duplicate",n=>n["Metrics"]![0]!["BeforeRelease"]!["Empires"]![2]!["EmpireIndex"]=1),
            ("no-reappearance",n=>n["Metrics"]![0]!["Following"]!["Empires"]![1]!["IsAlive"]=true),
            ("held-frame",n=>n["Metrics"]![0]!["BeforeRelease"]!["Frame"]=12),
            ("held-turn",n=>n["Metrics"]![0]!["BeforeRelease"]!["Turn"]=8),
            ("wrong-barrier",n=>n["Metrics"]![0]!["BeforeReadyWait"]!["BarrierFrame"]=13),
            ("other-release-load",n=>n["Metrics"]![0]!["BeforeRelease"]!["LoadId"]="different"),
            ("future-wait",n=>n["Metrics"]![0]!["BeforeReadyWait"]!["LastCheckedTurn"]=8),
            ("skewed-opening",n=>n["Opening"]!["BarrierFrame"]=14),
            ("missing-barrier",n=>n["Metrics"]![0]!.AsObject().Remove("BeforeReadyWait")),
            ("read-failure",n=>n["Metrics"]![0]!["BeforeReadyWait"]!["ReadFailures"]=1),
            ("forced",n=>n["Metrics"]![0]!["BeforeReadyWait"]!["ObservedForcedReleases"]=1),
            ("following-prior",n=>n["Metrics"]![0]!["Following"]!["Frame"]=13),
            ("following-same",n=>n["Metrics"]![0]!["Following"]!["Turn"]=7),
            ("following-skipped",n=>n["Metrics"]![0]!["Following"]!["Turn"]=9),
            ("old-barrier",n=>{n["Metrics"]![0]!["BeforeReadyWait"]!["BarrierFrame"]=12;n["Claims"]![0]!["BarrierFrame"]=12;}),
            ("opening-equal",n=>{n["Opening"]!["BarrierFrame"]=10;n["Metrics"]![0]!["BeforeRelease"]!["Frame"]=10;
                n["Claims"]![0]!["OverviewFrame"]=10;})})
            Block(edit(plain,change),name);
        foreach(var (name,change) in new (string,Action<JsonNode>)[]{
            ("schema",n=>n["Schema"]=2),("mode",n=>n["Mode"]="ObservedLater"),("game",n=>n["GameId"]="other"),
            ("load",n=>n["LoadId"]="other"),("turn",n=>n["Turn"]=8),("run",n=>n["RunId"]="different"),
            ("string-turn",n=>n["Turn"]="7"),("extra-field",n=>n["Alias"]=false),
            ("no-seat",n=>n["Seats"]=new JsonArray()),("old-death",n=>n["Seats"]![0]!["Seat"]=2),
            ("native",n=>n["Seats"]![0]!["Seat"]=3),("string-seat",n=>n["Seats"]![0]!["Seat"]="1"),
            ("control-unknown",n=>n["Seats"]![0]!["Controlled"]=null),
            ("control-false",n=>n["Seats"]![0]!["Controlled"]=false),
            ("alive",n=>n["Seats"]![0]!["ControlAlive"]=true),
            ("string-life",n=>n["Seats"]![0]!["ControlAlive"]="false"),
            ("overview-unknown",n=>n["Seats"]![0]!.AsObject().Remove("OverviewAlive")),
            ("overview-living",n=>n["Seats"]![0]!["OverviewAlive"]=true)})
            Block(edit(plain,n=>change(n["Claims"]![0]!)),name);
        foreach(var (name,change) in new (string,Action<JsonNode>)[]{
            ("gate-marker-missing",n=>n["Markers"]=new JsonArray()),
            ("gate-other-seat",n=>n["Markers"]![0]!["Seat"]=0),
            ("gate-other-id",n=>n["Markers"]![0]!["CallId"]="other"),
            ("gate-attempt",n=>n["Attempted"]=true),
            ("gate-decision",n=>n["Tools"]![0]!["GateDecision"]!["Allowed"]=false),
            ("gate-corrupt",n=>n["Tools"]![0]!["StateDiffSummary"]="other"),
            ("gate-receipt",n=>n["Tools"]![0]!["ReceiptId"]="game-order")})
            Block(edit(early,change),name);
        Block(edit(ended,n=>n["Manifest"]!["ConfirmedGameEnd"]=false),"terminal-signal");
        Block(edit(ended,n=>n["Manifest"]!["GameResult"]!["LoadId"]="copy"),"terminal-load");
        Block(edit(ended,n=>n["Manifest"]!["GameResult"]!["SandboxFrame"]=16),"terminal-clock");

        var ordinary=JsonSerializer.SerializeToElement(new{Turn=7,EmpireIndex=1,SubPhase=99,PhaseKind="Interactive",
            SubPhaseIndex=1,Round=99,Request=new{Commands=new[]{new{ActionType="move_army"}}},
            Response=new{EmpireMarkedReady=false,Results=new[]{new{ActionType="move_army",OrderType="OrderGoTo"}}}});
        Case(!ReleaseArtifact(ordinary,7,1) && ReleaseArtifact(edit(ordinary,n=>n["PhaseKind"]="BarrierRelease"),7,1) &&
            ReleaseArtifact(edit(ordinary,n=>n["Response"]!["EmpireMarkedReady"]=true),7,1),"ordinary-round-99");
    }
}
