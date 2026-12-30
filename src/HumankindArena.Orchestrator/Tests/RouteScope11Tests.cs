using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RouteScope11Tests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView View(int seat=2)
        {
            var v=TacticalView(seat);v.Meta.IsAlive=true;v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Military.ActiveBattles.Clear();
            v.Military.OwnArmies=[new(){ArmyGuid=11,OwnerEmpireIndex=seat,TileIndex=0,Column=0,Row=0,IsLocked=false,
                UnitsTotalCount=1,Units=[new(){UnitGuid=1}]}];
            return v;
        }
        static RouteOptions Options()=>new(){MaxTurns=2,ForcedPenultimateTile=1,AcceptHostileAtDestination=false,
            AcceptFriendlyAtDestination=true,OneStepBeforeDestinationMustBeStoppable=true,
            LastTransitionShouldNotEmbarkOrDisembark=true,AcceptDirectTransition=false};
        static RoutePreviewRequestDto Ask()=>new(){LoadId="active",ExpectedTurn=3,ArmyGuid=11,ExpectedOriginTileIndex=0,
            TargetTileIndex=2,Options=Options()};
        static RoutePreviewResponseDto Answer()=>new(){LoadId="active",Turn=3,ViewerEmpireIndex=1,ArmyGuid=11,
            OriginTileIndex=0,TargetTileIndex=2,Succeeded=true,PathResultStatus="Success",RequestStatus="Completed",
            EffectiveOptions=Options(),TurnsRequired=1,TotalSteps=2,StepTileIndices=[1,2],Steps=[new(){StepIndex=0,
                TileIndex=1,Column=1,Row=0,IsExplored=true,TurnIndex=1,TransitionFlags="MovingOnRiver",TransitionCost=0.75m,
                TransitionCostRaw=750},new(){StepIndex=1,TileIndex=2,Column=2,Row=0,IsExplored=true,
                TransitionFlags="None",TurnIndex=1,TransitionCost=0,TransitionCostRaw=0}]};
        static bool Accept(RoutePreviewResponseDto reply,RoutePreviewRequestDto? request=null,int calls=1)
        {
            var stub=new ScriptedObservations();stub.Add(reply);
            using var bridge=new BridgeApiClient(new HttpClient(stub){BaseAddress=new Uri("http://route.invalid")});
            bridge.BindLiveMatch(LifeGame(true));bridge.BindPlayerTurn(3);
            bool ok=bridge.TryPreviewArmyRouteAsync(1,request??Ask(),default).GetAwaiter().GetResult()!=null;
            Assert(stub.Requests.Count==calls && stub.Requests.All(x=>x.EndsWith("/route-preview")),
                "Unbound query, retry or extra order.");
            return ok;
        }

        run("RouteScope11 ordinary exploration stays possible while optional endpoint probes require sight",()=>
        {
            foreach(int seat in Enumerable.Range(0,4))
            {
                var v=View(seat);
                var c=new GameActionCommandDto{ActionType="move_army",Parameters=new(){{"armyGuid","11"},
                    {"tileIndex","3"},{"maxTurns","2"}}};
                string? Check()=>SimulationOrderToolHandler.ValidateAgainstLiveState(c,v);
                foreach(var target in new[]{"3","119"})
                {
                    c.Parameters["tileIndex"]=target;
                    Assert(Check()==null,"Ordinary exploration rejected.");
                    foreach(string key in PlayerRouteInput.Keys.Skip(1))
                    {
                        foreach(string value in key=="forcedPenultimateTile"?new[]{"1"}:new[]{"false","true"})
                        {
                            c.Parameters[key]=value;
                            string? no=Check();
                            Assert(no?.Contains("EndpointNotVisible")==true && c.Parameters[key]==value &&
                                c.Parameters["maxTurns"]=="2","An unseen conditional path was accepted or substituted.");
                            v.Map.ExploredHexTiles[3].NodeFlags="SECRET";v.Map.ExploredHexTiles[3].VisibleArmyGuid=22;
                            Assert(no==Check() && !no!.Contains("SECRET"),"Hidden information changed an error.");
                            c.Parameters["tileIndex"]="2";Assert(Check()==null,"Legal visible option suppressed.");
                            c.Parameters["tileIndex"]=target;c.Parameters.Remove(key);
                        }
                    }
                }
                v.Military.OwnArmies[0].OwnerEmpireIndex=(seat+1)%4;Assert(Check()!=null,"Other seat could move the actor.");
            }
        });
        run("RouteScope11 HTTP path preview binds the exact switches, horizon, live turn and origin",()=>
        {
            Assert(Accept(Answer()),"Exact live reply lost.");
            foreach(Action<RouteOptions> mutate in new Action<RouteOptions>[] {o=>o.AcceptDirectTransition=true,
                o=>o.LastTransitionShouldNotEmbarkOrDisembark=false,o=>o.OneStepBeforeDestinationMustBeStoppable=false,
                o=>o.AcceptFriendlyAtDestination=false,o=>o.AcceptHostileAtDestination=true,
                o=>o.ForcedPenultimateTile=null,o=>o.MaxTurns=4})
            {
                var r=Answer();mutate(r.EffectiveOptions);Assert(!Accept(r),"A route override was substituted.");
            }
            var q=Ask();q.LoadId="other";Assert(!Accept(Answer(),q,0),"Wrong load.");
            q=Ask();q.ExpectedTurn++;Assert(!Accept(Answer(),q,0),"Wrong turn.");
            q=Ask();q.Options.MaxTurns=null;Assert(!Accept(Answer(),q,0),"Missing horizon.");
            var exact=Answer();exact.OriginTileIndex=1;Assert(!Accept(exact),"Moved source.");
        });
        run("RouteScope11 a matching option echo cannot override the returned approach tile",()=>
        {
            var q=Ask();var a=Answer();
            // Both step arrays agree, but the selected via was bypassed.
            q.Options.ForcedPenultimateTile=a.EffectiveOptions.ForcedPenultimateTile=3;
            Assert(!Accept(a,q),"A forced approach was accepted on the strength of its echo.");
            q.Options.ForcedPenultimateTile=a.EffectiveOptions.ForcedPenultimateTile=1;
            Assert(Accept(a,q),"Matching approach lost.");
            q.Options.ForcedPenultimateTile=a.EffectiveOptions.ForcedPenultimateTile=null;
            Assert(Accept(a,q),"An ordinary route needs no forced approach.");
        });
        run("RouteScope11 the origin is the only possible approach for a one-step route",()=>
        {
            var q=Ask();var a=Answer();
            q.TargetTileIndex=a.TargetTileIndex=1;
            a.Steps.RemoveAt(1);a.StepTileIndices.RemoveAt(1);a.TotalSteps=1;
            q.Options.ForcedPenultimateTile=a.EffectiveOptions.ForcedPenultimateTile=0;
            Assert(Accept(a,q),"A one-step route from the requested origin was lost.");
            q.Options.ForcedPenultimateTile=a.EffectiveOptions.ForcedPenultimateTile=3;
            Assert(!Accept(a,q),"A one-step route invented an intermediate tile.");
        });
        run("RouteScope11 ordinary direct Unset and terrain-only replies retain their boundaries",()=>
        {
            var q=Ask();var a=Answer();
            q.TargetTileIndex=a.TargetTileIndex=1;
            a.Steps.RemoveAt(1);a.StepTileIndices.RemoveAt(1);a.TotalSteps=1;
            q.Options.ForcedPenultimateTile=a.EffectiveOptions.ForcedPenultimateTile=null;
            q.Options.AcceptDirectTransition=a.EffectiveOptions.AcceptDirectTransition=true;
            a.AStarResultStatus="Unset";
            Assert(Accept(a,q),"A legitimate direct transition requires no intermediate step.");
            var fog=new RoutePreviewResponseDto{LoadId="active",Turn=3,ViewerEmpireIndex=1,ArmyGuid=11,
                OriginTileIndex=0,TargetTileIndex=2,TerrainOnly=true};
            Assert(Accept(fog),"An undisclosed route must not need a visible approach.");
            fog.StepTileIndices.Add(1);
            Assert(!Accept(fog),"An undisclosed approach leaked a tile.");
        });
        run("RouteScope11 failed or interrupted HTTP previews cannot carry a residual route",()=>
        {
            var failed=Answer();
            failed.Succeeded=false;failed.PathResultStatus="Fail";
            Assert(!Accept(failed),"Failed route exposed a prefix.");
            failed.TotalSteps=0;failed.StepTileIndices.Clear();failed.Steps.Clear();failed.TurnsRequired=null;
            Assert(Accept(failed),"Verified native failure lost.");
            failed.RequestStatus="Stale";Assert(!Accept(failed),"Stale path status exposed.");
            failed.EffectiveOptions=null;failed.PathResultStatus=null;Assert(Accept(failed),"Empty transport failure lost.");
            failed.RequestStatus=null;failed.TerrainOnly=true;Assert(Accept(failed),"Bare terrain envelope lost.");
            failed.AStarResultStatus="Fail";Assert(!Accept(failed),"Fogged path status leaked.");
        });
        run("RouteScope11 HTTP step disclosure requires current provenance without occupancy or truncation markers",()=>
        {
            foreach(Action<RoutePreviewResponseDto> mutate in new Action<RoutePreviewResponseDto>[]{
                r=>r.RequestStatus="Stale",r=>r.RequestStatus=null,r=>r.TruncatedByUnexplored=true,
                r=>r.UnexploredBoundaryTileIndex=1,r=>r.Steps[0].IsExplored=false,r=>r.Steps[0].StepIndex=1,
                r=>r.Steps[0].TransitionFlags="InvisibleArmy",r=>r.Steps[0].DestinationFlags="EnemyOnTile",
                r=>r.Steps[0].DestinationFlags="Stoppable|UnderFogOfWar",r=>r.TurnsRequired=2})
            {
                var a=Answer();mutate(a);Assert(!Accept(a),"Unconfirmed route detail passed the live boundary.");
            }
        });
        run("RouteScope11 discarded result status and costs remain private for hidden or unbound prefixes",()=>
        {
            var v=View(1);v.Meta.LoadId="active";v.Meta.Turn=3;
            string Show(RoutePreviewResponseDto r)=>LiveMapDatabase.FormatRoutePreview(v,v.Military.OwnArmies[0],2,0,r);
            var a=Answer();Assert(Show(a).Contains("0.75"),"Valid visible step lost.");
            foreach(Action<RoutePreviewResponseDto> mutate in new Action<RoutePreviewResponseDto>[]{
                r=>r.ViewerEmpireIndex=-1,r=>r.OriginTileIndex=-1,r=>r.TargetTileIndex=-1,r=>r.ArmyGuid=0,
                r=>r.Steps[0].DestinationFlags="InvisibleArmy",r=>r.Steps[0].IsExplored=false})
            {
                var r=Answer();mutate(r);Assert(!Show(r).Contains("0.75"),"Unbound or hidden detail leaked.");
            }
            a.PathResultStatus="Fail";a.Succeeded=false;a.AStarResultStatus="Trespassing";
            v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";
            string hidden=Show(a);
            Assert(!hidden.Contains("status Fail") && !hidden.Contains("Trespassing") &&
                !hidden.Contains("0.75"),"Path verdict leaked from a hidden prefix.");
        });
        run("RouteScope11 the bridge commits the full visible route atomically and suppresses auxiliary hidden checks",()=>
        {
            var route=V065Source("src/HumankindLLMBridge/Orders/MilitaryAndCombatOrdersRoutePreview.cs");
            var diagnostics=V065Source("src/HumankindLLMBridge/SandboxOrderDiagnostics.cs");
            int capture=route.IndexOf("bool projected=PreviewLockRetry.TryWorkerLocked",StringComparison.Ordinal);
            int first=route.IndexOf("!VisiblePathNow(viewer,request)",StringComparison.Ordinal);
            int via=route.IndexOf("!RouteDisclosure.Bound(input,copy)",StringComparison.Ordinal);
            int second=route.LastIndexOf("!VisiblePathNow(viewer,request)",StringComparison.Ordinal);
            int publish=route.IndexOf("published=copy",StringComparison.Ordinal);
            Assert(capture>0 && first>capture && via>first && second>via && publish>second &&
                route.Contains("gameSnap.SandboxFrame!=frame") && route.Contains("PathfindingFlags.DetectEverything") &&
                route.Contains("RouteDisclosure.EndpointOptions(options)") && diagnostics.Contains("CursorPathVisible(seat,route.AStarResults)") &&
                diagnostics.Contains("command.PathResult==PathResultStatus.Success.ToString()"),"An earlier proof escaped its publication.");
        });
    }
}
