using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// Standalone controls. Run(false) documents the old inference. Run(true) requires the correction.
public static class R279AgentContactTests
{
    private enum Scene { Here, Gone, BeyondSight, Concealed, DetectionUnknown, OldHexFog, Relocated, Replaced }

    private static EmpireCompleteHumanView View(int frame,Scene scene=Scene.Here)
    {
        var v=new EmpireCompleteHumanView
        {
            Meta=new()
            {
                EmpireIndex=1, EmpireGuid=1001, GameId="fixture", LoadId="fresh", IsAlive=true,
                Turn=58, BridgeVersion=ArenaRelease.Current, NumberOfMajorEmpires=4, SandboxFrame=frame,
                CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame), SeatObservationSequence=frame,
                WorldWidth=12, WorldHeight=10,
                KnownFameStandings=new() { new(){EmpireIndex=1,IsSelf=true}, new(){EmpireIndex=2} }
            },
            Map=new(){ HexTilesIncluded=true, TotalWorldTiles=120, ExploredTileCount=4,
                       VisibleTileCount=scene==Scene.OldHexFog ? 2 : 3 }
        };
        v.Diplomacy.ExpansionActive=true;
        for(int i=0;i<4;i++)
            v.Map.ExploredHexTiles.Add(new()
            {
                TileIndex=i,Column=i,Row=0,TerrainType="Plain",BattleUnitIndex=-1,MovementCost=null,BorderDistance=-1,
                VisibilityState=i==3 || i==2 && scene==Scene.OldHexFog ? "ExploredFogged":"LiveVisible",
                // Deliberately keep a stale handle in the unprojected input.
                VisibleArmyGuid=i==0 ? 33UL : i==2 ? 500UL : 0UL
            });
        v.Military.OwnArmies.Add(new()
        {
            OwnerEmpireIndex=1,ArmyGuid=33,TileIndex=0,Column=0,Row=0,State="Idle",IsLocked=false,IsIntelGatherer=true,
            UnitsTotalCount=2,Units=new()
            {
                new(){UnitGuid=31,DefinitionName="Spy",HealthRatio=1,OwnCondition=new(),
                    OwnAbilityTags=new(){"Agent","TrackArmy","DisorganizeArmy"}},
                new(){UnitGuid=32,DefinitionName="Escort",HealthRatio=1,OwnCondition=new()}
            }
        });
        v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=1;
        if(scene!=Scene.Gone)
        {
            int tile=scene==Scene.BeyondSight?3:scene==Scene.Relocated?1:2;
            bool? concealed=scene==Scene.DetectionUnknown ? null : scene==Scene.Concealed;
            var input=new ArmyCompleteState { OwnerEmpireIndex=2, ArmyGuid=scene==Scene.Replaced ? 501UL : 500UL,
                TileIndex=tile,Column=tile,Row=0,UnitsTotalCount=1 };
            var seen=SeatReadProjection.DetectedArmy(v.Meta,1,2,2,
                v.Map.ExploredHexTiles[tile].VisibilityState=="LiveVisible",concealed,input);
            if(seen!=null)v.Military.VisibleForeignArmies.Add(seen);
        }
        v.Military.VisibleForeignArmyCount=v.Military.VisibleForeignArmiesTotalCount=v.Military.VisibleForeignArmies.Count;
        ViewerArmyProjection.Refresh(v,1);
        return v;
    }

    private static Dictionary<string,string> Args(string op)=>new()
    {
        ["op"]=op, ["armyId"]="33", ["x"]="2", ["y"]="0", ["unitId"]="31", ["targetArmyId"]="500"
    };

    private static GameActionResultDto Ticket(string op)=>new()
    {
        ActionId="test-op",ActionType=op,Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",
        PostOrderResponseValue=1,OutcomeKind=OrderOutcomeKind.PendingOrUnverified,
        OrderType=op=="track_army"?"OrderTrackArmy":"OrderDisorganizeArmy"
    };

    private static ActiveInfiltrationDto Own(string op)=>new()
    {
        ArmyGuid=33,ArmyEmpireIndex=1,TileIndex=2,Column=2,Row=0,OwnUnitGuid=31,TargetEmpireIndex=2,
        InfiltrationType=FieldOperationRules.Tag(op),IsFinished=false
    };

    // No inner handler, sockets, provider, persistence, or external endpoint.
    private sealed class MemoryReplies(string op,EmpireCompleteHumanView after) : HttpMessageHandler
    {
        internal int Posts,Reads;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            string json;
            if(request.Method==HttpMethod.Post && ++Posts==1 && Reads==0)
                json=JsonSerializer.Serialize(new GameActionBatchResponse
                { EmpireIndex=1,Turn=58,TotalCommands=1,SucceededCount=1,Results=new(){Ticket(op)} });
            else if(request.Method==HttpMethod.Get && ++Reads==1 && Posts==1)
                json=JsonSerializer.Serialize(after);
            else throw new InvalidOperationException("Unexpected additional dispatch or observation.");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(json)});
        }
    }

    public static int Run(bool patched)
    {
        int checks=0;
        void Check(bool ok,string label)
        {
            if(!ok)throw new InvalidOperationException("R279 agent contact: "+label);
            checks++;
        }

        foreach(string op in new[]{"track_army","disorganize_army"})
        {
            var before=View(500);
            PlayerViewBoundary.Check(before,1,before.Meta.GameId,58);
            GameActionCommandDto? Issue(EmpireCompleteHumanView input)=>
                SimulationOrderToolHandler.TranslateToBridgeCommand("test-op","agent_action",Args(op),input).Cmd;
            var cmd=Issue(before) ?? throw new InvalidOperationException("Fixture translation failed.");
            Check(FieldOperationRules.HasAgent(before.Military.OwnArmies.Single()) &&
                  cmd.Parameters["targetGuid"]=="500" && cmd.Parameters["observedOwner"]=="2" &&
                  SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,before)==null,"initial visible selection");
            Check(SimulationOrderToolHandler.IsFastFieldOrAckNextFrameOrder(op),"fast field routing");

            (OrderOutcomeKind Outcome,string Feedback) Compare(EmpireCompleteHumanView after,GameActionResultDto? ticket=null,
                EmpireCompleteHumanView? input=null) =>
                SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket??Ticket(op),input??before,after);
            string? lostText=null;
            foreach(var scene in new[]{Scene.Gone,Scene.BeyondSight,Scene.Concealed,Scene.DetectionUnknown})
            {
                var after=View(501,scene);
                PlayerViewBoundary.Check(after,1,after.Meta.GameId,58);
                Check(after.Map.ExploredHexTiles[2] is { VisibilityState:"LiveVisible", VisibleArmyGuid:0 } &&
                    after.Military.VisibleForeignArmies.Count==0 && Issue(after)==null,"same redacted input "+scene);
                var read=Compare(after);
                lostText??=read.Feedback;
                Check(lostText==read.Feedback,"invisible cause must not change the output");
                Check(patched
                    ? read.Outcome==OrderOutcomeKind.PendingOrUnverified &&
                      read.Feedback.StartsWith("Do not resubmit automatically.",StringComparison.Ordinal) &&
                      read.Feedback.Contains("no longer confirms",StringComparison.Ordinal) &&
                      !read.Feedback.Contains("decoy",StringComparison.OrdinalIgnoreCase) &&
                      !read.Feedback.Contains("destroy",StringComparison.OrdinalIgnoreCase) &&
                      !read.Feedback.Contains("500",StringComparison.Ordinal)
                    : read.Outcome==OrderOutcomeKind.Applied &&
                      read.Feedback.Contains("decoy exposed and destroyed",StringComparison.Ordinal), "loss verdict "+scene);
            }

            foreach(var scene in new[]{Scene.OldHexFog,Scene.Relocated,Scene.Replaced})
            {
                var after=View(501,scene);
                PlayerViewBoundary.Check(after,1,after.Meta.GameId,58);
                Check(Issue(after)==null && Compare(after).Outcome==OrderOutcomeKind.PendingOrUnverified,scene.ToString());
            }
            var active=View(501);
            active.Military.ActiveInfiltrations.Add(Own(op));
            var ok=Compare(active);
            Check(ok.Outcome==OrderOutcomeKind.Applied &&
                  ok.Feedback=="Verified "+op+" for formation 33. Observed matching operation in progress.","operation only");
            active.Military.ActiveInfiltrations[0].TargetEmpireIndex=null;
            Check(Compare(active).Outcome==OrderOutcomeKind.Applied,"a redacted owner is not an explicit contradiction");
            Check(Compare(View(501)).Outcome==OrderOutcomeKind.PendingOrUnverified,"no effect yet");
            var prior=View(500);
            prior.Military.ActiveInfiltrations.Add(Own(op));
            Check(Compare(active,input:prior).Outcome==OrderOutcomeKind.PendingOrUnverified,"already active");
            var rejected=Ticket(op);
            rejected.Succeeded=false;
            rejected.OrderResponse=rejected.PostOrderResponse="Invalid";
            Check(Compare(active,rejected).Outcome==OrderOutcomeKind.Failed,"actual rejection");

            void Guard(Action<EmpireCompleteHumanView> edit,string name)
            {
                var image=View(501);
                image.Military.ActiveInfiltrations.Add(Own(op));
                edit(image);
                Check(Compare(image).Outcome==OrderOutcomeKind.PendingOrUnverified,name);
            }
            Guard(v=>v.Meta.EmpireIndex=2,"other player");
            Guard(v=>v.Meta.EmpireGuid=1002,"changed live empire");
            Guard(v=>v.Meta.Turn++,"other turn");
            Guard(v=>v.Meta.LoadId="other","other load");
            Guard(v=>v.Meta.GameId="other","other game");
            Guard(v=>v.Meta.SandboxFrame=500,"same frame");
            Guard(v=>v.UnavailableSections.Add("Military"),"partial");
            Guard(v=>v.Military.OwnArmies[0].Units.RemoveAt(0),"actor left");
            Guard(v=>v.Military.VisibleForeignArmies[0].OwnerEmpireIndex=3,"new owner");
            Guard(v=>v.Military.ActiveInfiltrations[0].IsFinished=true,"finished only");
            Guard(v=>v.Military.ActiveInfiltrations[0].ArmyEmpireIndex=2,"foreign operation");
            Guard(v=>v.Military.ActiveInfiltrations[0].InfiltrationType="WatchCity","other operation");
            Guard(v=>v.Military.ActiveInfiltrations[0].TileIndex=1,"different tile");
            if(patched)
            {
                Guard(v=>v.Military.ActiveInfiltrations.Add(Own(op)),"duplicate active");
                Guard(v=>{var x=Own(op);x.IsFinished=true;v.Military.ActiveInfiltrations.Add(x);},"finished and active");
                Guard(v=>v.Military.ActiveInfiltrations[0].TurnCompleted=58,"contradictory completion");
                Guard(v=>v.Military.ActiveInfiltrations[0].TargetEmpireIndex=3,"other target empire");
                Guard(v=>v.Military.ActiveInfiltrations[0].OwnUnitGuid=32,"other operative");
                Guard(v=>v.Military.ActiveInfiltrations[0].OwnUnitGuid=null,"missing actor link");
                Guard(v=>v.Military.VisibleForeignArmies[0].Column=3,"misplaced marker");
                Guard(v=>v.Military.VisibleForeignArmies.Add(new(){ArmyGuid=500,OwnerEmpireIndex=2,TileIndex=1,Column=1}),"duplicate id");
                Guard(v=>v.Military.ActiveInfiltrations=null!,"missing operations");
                Guard(v=>v.Military.ActiveInfiltrations.Add(null!), "missing row");
                var lossWithWork=View(501,Scene.Concealed);
                lossWithWork.Military.ActiveInfiltrations.Add(Own(op));
                Check(Compare(lossWithWork).Outcome==OrderOutcomeKind.PendingOrUnverified,"activity cannot replace contact");
                var done=View(500);
                var old=Own(op);old.IsFinished=true;done.Military.ActiveInfiltrations.Add(old);
                Check(Compare(active,input:done).Outcome==OrderOutcomeKind.PendingOrUnverified,"prior matching entry");
                foreach(Action<GameActionResultDto> corrupt in new Action<GameActionResultDto>[]
                {
                    r=>r.ActionId="",r=>r.ActionId="other",r=>r.ActionType="other",r=>r.OrderType="other",
                    r=>r.OrderResponse="Invalid",r=>r.PostOrderResponse=null!,r=>r.PostOrderResponseValue=null,
                    r=>r.PostOrderResponseValue=0,r=>r.ValidationStatus="Unavailable",r=>r.ValidationFrame=501,
                    r=>r.EngineFailureFlags=new(){"failure"},r=>r.FailureCode="failure",r=>r.IsTimeout=true
                })
                {
                    var bad=Ticket(op);corrupt(bad);
                    Check(Compare(active,bad).Outcome==OrderOutcomeKind.PendingOrUnverified,"unverified ticket");
                }
            }

            var lost=View(501,Scene.BeyondSight);
            int probes=0;
            var observed=SimulationOrderToolHandler.PollFastNextFrameEvidenceAsync(1,cmd,Ticket(op),before,View(500),
                (_,_)=>Task.FromResult(++probes==1?lost:active),()=>false,CancellationToken.None).GetAwaiter().GetResult();
            Check(probes==1 && ReferenceEquals(lost,observed),"stop at loss after lag");
            probes=0;
            observed=SimulationOrderToolHandler.PollFastNextFrameEvidenceAsync(1,cmd,Ticket(op),before,View(500),
                (_,_)=>Task.FromResult(View(500+(++probes))),()=>false,CancellationToken.None).GetAwaiter().GetResult();
            Check(probes==2 && observed.Meta.SandboxFrame==502,"preserve ordinary pending read limit");
            probes=0;
            active=View(502);
            active.Military.ActiveInfiltrations.Add(Own(op));
            observed=SimulationOrderToolHandler.PollFastNextFrameEvidenceAsync(1,cmd,Ticket(op),before,View(501),
                (_,_)=>{probes++;return Task.FromResult(active);},()=>false,CancellationToken.None).GetAwaiter().GetResult();
            Check(probes==1 && Compare(observed).Outcome==OrderOutcomeKind.Applied,"allow a current positive after lag");

            using var handler=new MemoryReplies(op,lost);
            using var client=new HttpClient(handler){BaseAddress=new Uri("http://test.invalid")};
            using var bridge=new BridgeApiClient(client);
            bridge.BindLiveMatch(new(){IsInGame=true,PluginVersion=before.Meta.BridgeVersion,
                GameId=before.Meta.GameId,LoadId=before.Meta.LoadId});
            bridge.BindPlayerTurn(58);
            var ctx=new ToolSessionContext(58,1,new ArenaMatchConfig{MapDiskSyncMode="Disabled"},bridge,null!,null!);
            Check(!ctx.ShouldSyncMapOnEveryMutation,"fixture must not sync a local map");
            var call=new LlmToolCall { Id=cmd.ActionId, Name="agent_action" };
            var output=new SimulationOrderToolHandler().ExecuteAsync(ctx,call,TurnToolCatalog.AllSpecs["agent_action"],
                Args(op),before,CancellationToken.None).GetAwaiter().GetResult();
            Check(handler.Posts==1 && handler.Reads==1 && output.AuditedActions.Count==1 &&
                  output.UpdatedView.Meta.SandboxFrame==501,"one submission and the original stopped observation");
            var verdict=output.AuditedActions.Single().Res;
            Check(verdict.Succeeded && verdict.PostOrderResponse=="Valid" && verdict.PostOrderResponseValue==1 &&
                  verdict.VerificationMessage==lostText,"native verdict preserved");
            Check(patched
                ? !output.Succeeded && output.ErrorCode=="PendingOrUnverified" && ctx.NeedsFreshViewBeforeNextMutation &&
                  verdict.OutcomeKind==OrderOutcomeKind.PendingOrUnverified &&
                  output.Feedback=="WARNING [PendingOrUnverified] "+lostText && output.Feedback.Length<=180
                : output.Succeeded && verdict.OutcomeKind==OrderOutcomeKind.Applied && output.Feedback=="SUCCESS: "+lostText,
                "caller disposition and short first line");
            ctx.RecordToolOutcomeForRejectionFeedback("agent_action",output.TargetKey,output.Succeeded,
                output.ErrorCode,output.Feedback);
            var reminders=ctx.CollectTopUnrecoverableRejections();
            Check(patched ? reminders.Count==1 && reminders[0].EndsWith(output.Feedback,StringComparison.Ordinal)
                : reminders.Count==0,"retain the complete pending notice only");
        }
        return checks;
    }
}
