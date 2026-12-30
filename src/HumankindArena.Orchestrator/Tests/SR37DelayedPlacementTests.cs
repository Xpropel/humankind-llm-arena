using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDelayedPlacementTests(Action<string,Action> run)
    {
        run("SR37-18 later publication in the same frame resolves an exact new camp without resubmission",()=>
        {
            EmpireCompleteHumanView View(int seq,int frame=95,bool town=false){
                var v=FieldView(3);v.Meta.Turn=1;v.Meta.BridgeVersion=ArenaRelease.Current;
                v.Meta.SeatObservationSequence=seq;v.Meta.SandboxFrame=frame;
                v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMilliseconds(250*seq);
                var army=v.Military.OwnArmies.Single(a=>a.ArmyGuid==33);
                army.TileIndex=army.Row=army.Column=0; v.Settlements.Clear();
                v.Map.ExploredHexTiles=[new(){TileIndex=0,Row=0,Column=0,TerritoryIndex=44,VisibilityState="LiveVisible"}];
                if(town)v.Settlements.Add(new(){SettlementGuid=757,TileIndex=0,Row=0,Column=0,Status="Camp",MainTerritoryIndex=44});
                return v;
            }
            var cmd=new GameActionCommandDto{ActionId="found",ActionType="found_outpost",
                Parameters=new(){{"armyGuid","33"},{"tileIndex","0"},{"convertIntoCity","false"}}};
            var ack=new GameActionResultDto{ActionId="found",ActionType="found_outpost",OrderType="OrderArmySettle",
                Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            var before=View(41,92);var lag=View(44);
            int calls=0;
            EmpireCompleteHumanView Read(EmpireCompleteHumanView start,Func<int,EmpireCompleteHumanView> next,
                Func<bool>? stop=null,CancellationToken ct=default){
                calls=0;
                return SimulationOrderToolHandler.ReadDirectPlacementAsync(3,cmd,ack,before,start,
                    (_,_)=>Task.FromResult(next(++calls)),stop??(()=>false),ct).GetAwaiter().GetResult();
            }
            bool Complete(EmpireCompleteHumanView v)=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(3,cmd,ack,before,v)
                .Outcome==OrderOutcomeKind.Applied;
            var confirmed=Read(lag,n=>View(44+n,95,n>=4));
            Assert(calls==4 && Complete(confirmed) && confirmed.Meta.SeatObservationSequence==48,"Missed late camp");
            Assert(Complete(Read(confirmed,_=>throw new Exception("already confirmed"))) && calls==0,"Confirmed twice");
            Assert(!Complete(Read(lag,n=>View(44+n))) && calls==16,"Unbounded or invented camp");
            Assert(!Complete(Read(lag,_=>View(48,95,true),()=>true)) && calls==0,"Closed turn was polled");
            Assert(!Complete(Read(lag,_=>View(48,95,true),()=>calls>0)) && calls==1,"Late read crossed boundary");
            void Invalid(Action<EmpireCompleteHumanView> edit){
                var another=View(48,95,true);edit(another);
                Assert(!Complete(Read(lag,_=>another)) && calls==1,"Stale, partial or unrelated read accepted");
            }
            Invalid(v=>v.Meta.SeatObservationSequence=44);
            Invalid(v=>v.Meta.CapturedAtUtc=lag.Meta.CapturedAtUtc);
            Invalid(v=>v.Meta.SandboxFrame--);
            Invalid(v=>v.Meta.Turn++);Invalid(v=>v.Meta.EmpireIndex=1);
            Invalid(v=>v.Meta.LoadId="other");Invalid(v=>v.Meta.GameId="other");
            Invalid(v=>v.UnavailableSections.Add("Domain5.Map"));Invalid(v=>v.Map.HexTilesIncluded=false);
            Invalid(v=>v.Settlements[0].MainTerritoryIndex=12);
            Invalid(v=>v.Settlements.Add(v.Settlements[0]));
            var otherSite=View(45,95,true);otherSite.Settlements[0].TileIndex=1;
            Assert(Complete(Read(lag,n=>n==1?otherSite:View(47,96,true))) && calls==2,"Another site counted as the target");
            bool cancelled=false;
            try{Read(lag,_=>View(45),ct:new CancellationToken(true));}catch(OperationCanceledException){cancelled=true;}
            Assert(cancelled && calls==0,"Cancellation lost");
            ack.IsTimeout=true;Read(lag,n=>View(45));Assert(calls==0,"Polled timed-out ticket");ack.IsTimeout=false;
            ack.PostOrderResponseValue=0;Read(lag,n=>View(45));Assert(calls==0,"Contradictory acknowledgment");
            ack.PostOrderResponseValue=1;ack.ActionId="other";Read(lag,n=>View(45));Assert(calls==0,"Other receipt");
        });
    }
}
