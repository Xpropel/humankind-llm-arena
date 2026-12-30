using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void DeferredNotice275()
    {
        const string oldText="DEFERRED [ActionErrorInSameRound]: A tool failed or its effect is unverified. Review the current state before deciding whether to retry. Call `end_turn` again when ready.";
        const string waitText="DEFERRED [ActionErrorInSameRound]: Order verification is pending. Review the current state. Do not resubmit pending orders. Call `end_turn` again when ready.";
        static string Notice(params GameActionResultDto[] rows)
        {
            bool pending=false;
            foreach(var row in rows)pending|=OrderAudit.Kind(row)==OrderAudit.Pending;
            return EmpireTurnToolSession.DeferredActionNotice(pending);
        }
        var validation=new GameActionResultDto{Succeeded=false,OrderType="PreFlightValidation",OrderResponse="InvalidArguments",
            Message="PendingOrUnverified"};
        var unposted=new GameActionResultDto{Succeeded=false,OrderResponse="SelectionUnconfirmed"};
        var rejected=new GameActionResultDto{Succeeded=false,OrderType="OrderMoveTechnologyInQueue",OrderResponse="Invalid"};
        var accepted=new GameActionResultDto{Succeeded=true,OrderType="OrderMoveTechnologyInQueue",OrderResponse="Valid",
            PostOrderResponse="Valid",PostOrderResponseValue=1,OutcomeKind=OrderOutcomeKind.PendingOrUnverified};
        var lost=new GameActionResultDto{Succeeded=false,OrderResponse="NoResponse",OutcomeKind=OrderOutcomeKind.PendingOrUnverified};
        Assert(Notice()==oldText && Notice(validation,unposted,rejected)==oldText &&
            Notice(accepted)==waitText && Notice(accepted,validation)==waitText && Notice(validation,accepted)==waitText &&
            Notice(lost,rejected)==waitText && Notice(unposted)==oldText,"End gate mixed refusal with pending status");
        Assert(waitText.Length<=oldText.Length && !waitText.Contains("retry") && !waitText.Contains("submitted") &&
            waitText.Contains("Do not resubmit pending orders.") && waitText.EndsWith("Call `end_turn` again when ready."),
            "Pending instruction invites a repeat or claims dispatch");
    }

    // Uses the existing SR33 fixture after its last assertion. No extra files,
    // real requests, or synthetic clock adjustments to the production observer.
    internal static void PreviewTimeline275(CultureChoiceTimelineTracker timeline)
    {
        const int turn=43;
        void Bind(EmpireCompleteHumanView v,ulong owner,int frame)
        {
            var m=v.Meta;
            m.GameId="g1";m.LoadId="L3";m.Turn=turn;m.EmpireIndex=0;m.EmpireGuid=owner;
            m.IsAlive=true;m.SandboxFrame=frame;m.NumberOfMajorEmpires=4;
            v.EraAndCulture.CurrentEraIndex=2;
        }
        void Probe(bool city)
        {
            var source=city?ExplicitQueueView(67):FieldView(0);
            var next=city?ExplicitQueueView(398):TacticalView(0);
            Bind(source,200,67);Bind(next,201,398);
            next.Military.ActiveBattles.Clear();
            // A blind Apply would remove seat 0's earlier pending choice.
            next.EraAndCulture.NextFactionChoice=new(){IsChosen=false,IsConfirmed=false};
            var wire=new ScriptedObservations();
            if(city)
            {
                foreach(var v in new[]{source,next}){
                    v.Map.VisibleTileCount=v.Map.ExploredTileCount=1;
                    v.Map.TotalWorldTiles=v.Meta.WorldWidth*v.Meta.WorldHeight;
                    v.Military.OwnArmies.Clear();
                }
                wire.Add(new DistrictPlacementPreviewResponseDto{Scope=PlacementIdentity.For(source.Meta,source.Settlements.Single()),
                    ViewerEmpireIndex=0,SettlementGuid=791,DistrictDefinitionName="Quarter",RequestStatus="Stale",
                    ObservationIssue="SnapshotBusy",ResultFrame=-1,Succeeded=false});
            }
            else
                wire.Add(new BattlePreviewDto{ViewerEmpireIndex=0,AttackerEmpireIndex=0,AttackerArmyGuid=33,
                    AttackerTileIndex=0,Turn=turn,GameId="g1",LoadId="L3",ResultFrame=397,DefenderGuid=500,
                    DefenderKind="Army",DefenderEmpireIndex=1,BattleTileIndex=2,Succeeded=true,IsValid=false,
                    EngineValid=false,IsFinished=false,RequestStatus="Completed",UnavailableReason="InvalidTarget"});
            PlayerViewBoundary.Check(next,0,"g1",turn);
            wire.Add(next);
            using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://test.invalid")});
            bridge.AttachCultureChoiceTimeline(timeline);
            var ctx=new ToolSessionContext(turn,0,new(),bridge,null!,null!);
            string name=city?"map_city":"battle_preview";
            Dictionary<string,string> args=city?new(){{"cityId","791"},{"previewItem","Quarter"},{"compact","true"}}:
                new(){{"armyId","33"},{"targetArmyId","500"}};
            var result=new InspectionAndMetaToolHandler().ExecuteAsync(ctx,new(){Id="local",Name=name},
                TurnToolCatalog.AllSpecs[name],args,source,default).GetAwaiter().GetResult();
            Assert(!result.Succeeded && ReferenceEquals(result.UpdatedView,source) && result.AuditedActions.Count==0 &&
                result.Feedback.Contains(city?"ScopeChanged":"Refresh the military panel for current player observations.") &&
                wire.Requests.SequenceEqual(new[]{"POST /api/v1/empires/0/"+(city?"placement-preview":"battle-preview"),
                    "GET /api/v1/empires/0/human-view?includeHexes=true&fresh=true"}),"Unbound preview or repeat "+name);
            Assert(timeline.GetFirstObservedPendingTurn(0)==40,"Rejected refresh modified culture history "+name);

            // Same viewer retains the existing floor; nothing is written to the shared source view.
            next.Meta.EmpireGuid=200;
            next.EraAndCulture.NextFactionName="Era2_Romans";
            next.EraAndCulture.NextFactionChoice=new(){IsChosen=true,IsConfirmed=false,NextFactionName="Era2_Romans",
                FirstObservedPendingTurn=turn};
            wire.Add(next);
            var live=bridge.ReadToolRefreshAsync(0,true,default,source).GetAwaiter().GetResult();
            Assert(live?.EraAndCulture.NextFactionChoice?.FirstObservedPendingTurn==40 &&
                timeline.GetFirstObservedPendingTurn(0)==40 && wire.Requests.Count==3,"Same-owner history suppressed "+name);
        }
        Assert(timeline.GetFirstObservedPendingTurn(0)==40,"Missing SR33 floor");
        Probe(true);Probe(false);
    }
}
