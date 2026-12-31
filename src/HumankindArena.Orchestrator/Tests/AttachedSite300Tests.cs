using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal static class AttachedSite300Tests
{
    private const string Header="\n[Own settlement requests at F80. A route or arrival does not prove settlement. A site alone cannot establish which order created it.]\n";
    private const string Original="T6 army 432, requested (4,1), current (4,1): ArrivedWithoutSite.";
    private const string Note=" This tile is the administrative center of territory 7, attached to your city (cityId=92).";

    private static void Check(bool ok,string reason)
    {
        if(!ok)throw new InvalidOperationException(reason);
    }

    private static ActionAuditLine March(string target="14")=>new()
    {
        Turn=6,EmpireIndex=1,ActionId="march",ActionType="goto_and_settle",OrderType="OrderGoToAndSettle",
        Hash=new string('a',64),Succeeded=true,Outcome=OrderAudit.Pending,
        OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
        Parameters=new(){{"armyGuid","432"},{"tileIndex",target},{"convertIntoCity","false"},{"maxTurns","4"}}
    };

    private static EmpireCompleteHumanView Page(int frame=80)=>new()
    {
        Meta=new(){GameId="sample",LoadId="load",Turn=8,EmpireIndex=1,EmpireGuid=101,NumberOfMajorEmpires=4,
            WorldWidth=10,WorldHeight=8,IsAlive=true,IsReady=false,BridgeVersion="0.6.20",
            SandboxFrame=frame,SeatObservationSequence=frame,CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame)},
        Military=new(){OwnArmyCount=1,OwnArmiesTotalCount=1,OwnArmies=[new()
        {
            ArmyGuid=432,TileIndex=14,Column=4,Row=1,TerritoryIndex=7,OwnerEmpireIndex=1,
            IsAutoExplore=false,IsLocked=false,State="Idle",UnitsTotalCount=1,
            Units=[new(){UnitGuid=433,DefinitionName="Synthetic"}],
            OwnCondition=new(){OwnRosterVerified=true,HasGoToAction=false,CanFurtherGoToAction=false,IsLockedByBattle=false}
        }]},
        Settlements=[new(){SettlementGuid=92,Status="City",CityFlags="None",TileIndex=31,Column=1,Row=3,
            Name="SampleName",MainTerritoryIndex=9,AttachedTerritoryIndices=[9,7]}],
        Map=new(){HexTilesIncluded=true,TotalWorldTiles=80,ExploredTileCount=2,VisibleTileCount=2,
            ExploredHexTiles=[
                new(){TileIndex=14,Column=4,Row=1,TerritoryIndex=7,VisibilityState="LiveVisible",VisibleArmyGuid=432},
                new(){TileIndex=31,Column=1,Row=3,TerritoryIndex=9,VisibilityState="LiveVisible"}],
            ExploredTerritories=[
                new(){TerritoryIndex=7,Claimed=true,IsOwnedByCity=true,OwnerEmpireIndex=1,SettlementGuid=92,
                    SettlementStatus="City",SettlementCenterTileIndex=31,AdminCenterTileIndex=14},
                new(){TerritoryIndex=9,Claimed=true,IsOwnedByCity=true,OwnerEmpireIndex=1,SettlementGuid=92,
                    SettlementStatus="City",SettlementCenterTileIndex=31,AdminCenterTileIndex=31}]}
    };

    internal static void Register(Action<string,Action> run)
    {
        run("R300 attached site explains the current administrative center without crediting the journey",()=>
        {
            var routes=new SettlementRoutes();
            var pending=March();
            routes.Accept(pending,"sample","load");
            var prior=Page(70);
            prior.Meta.Turn=7;
            var a=prior.Military.OwnArmies.Single();
            a.TileIndex=13;a.Column=3;a.GoToDestinationTileIndex=14;
            a.OwnCondition.HasGoToAction=true;
            prior.Settlements.Clear();
            prior.Map.ExploredTerritories.Clear();
            prior.Map.ExploredHexTiles[0].VisibleArmyGuid=0;
            prior.Map.ExploredHexTiles[1]=new(){TileIndex=13,Column=3,Row=1,TerritoryIndex=7,
                VisibilityState="LiveVisible",VisibleArmyGuid=432};
            Check(routes.Advance(prior).Single().State=="InTransit","Synthetic approach did not remain active.");
            string history=routes.Describe(prior,1,7);
            Check(history.Contains("T6 army 432, requested (4,1), current (3,1): InTransit.") &&
                !history.Contains("administrative center"),"The in-transit line changed.");

            var view=Page();
            var state=routes.Advance(view).Single();
            Check(state is {State:"ArrivedWithoutSite",CurrentTile:14,CauseAction:null,CauseHash:null} &&
                state.Order.Hash==pending.Hash && pending.Outcome==OrderAudit.Pending,"Arrival credited a site.");
            string text=routes.Describe(view,1,8);
            Check(text==Header+Original+Note && routes.Describe(view,1,8)==text && !routes.Advance(view).Any() &&
                SettlementRoutes.Evaluate(state.Order,view)==state && routes.ObservedSeats(9).SequenceEqual([1]),
                "The note lost its frame, changed the pending action, or used a hidden name.");
            Check(routes.Describe(view,0,8)=="" && routes.Describe(view,1,9)=="","Wrong player or turn.");
            view.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";
            Check(routes.Describe(view,1,8)==Header+Original,"Reused visibility from a previous read.");
            view.Map.ExploredHexTiles[0].VisibilityState="LiveVisible";
            view.Settlements[0].AttachedTerritoryIndices.Remove(7);
            Check(routes.Describe(view,1,8)==Header+Original,"Reused an attachment after the roster changed.");
            view.Meta.LoadId="reloaded";
            Check(routes.Describe(view,1,8)=="","Another load received the observation.");
        });

        run("R300 attached site requires two visible centers and one current holder",()=>
        {
            void Skip(string reason,Action<EmpireCompleteHumanView> edit)
            {
                var routes=new SettlementRoutes();
                routes.Accept(March(),"sample","load");
                var v=Page();
                routes.Advance(v).Single();
                edit(v);
                Check(routes.Describe(v,1,8)==Header+Original,"Unexpected attachment after "+reason);
            }
            Skip("legacy page",v=>v.Meta.BridgeVersion="0.6.19");
            Skip("missing owner",v=>v.Meta.EmpireGuid=0);
            Skip("closed turn",v=>v.Meta.IsReady=true);
            Skip("missing stamp",v=>v.Meta.CapturedAtUtc=default);
            Skip("missing serial",v=>v.Meta.SeatObservationSequence=null);
            Skip("missing cells",v=>v.Map.HexTilesIncluded=false);
            Skip("lost flag",v=>v.Map.ExploredHexTiles[0].VisibleArmyGuid=0);
            Skip("foreign flag",v=>v.Map.ExploredHexTiles[0].VisibleArmyGuid=999);
            Skip("second flag",v=>v.Map.ExploredHexTiles[1].VisibleArmyGuid=432);
            Skip("unverified roster",v=>v.Military.OwnArmies[0].OwnCondition.OwnRosterVerified=false);
            Skip("wrong army region",v=>v.Military.OwnArmies[0].TerritoryIndex=9);
            Skip("other army here",v=>v.Military.OwnArmies.Add(new(){ArmyGuid=888,TileIndex=14,OwnerEmpireIndex=1}));
            Skip("city missing",v=>v.Settlements.Clear());
            Skip("city repeated",v=>v.Settlements.Add(v.Settlements[0]));
            Skip("city moved",v=>v.Settlements[0].TileIndex=32);
            Skip("wrong city coordinates",v=>v.Settlements[0].Column=0);
            Skip("camp",v=>v.Settlements[0].Status="Camp");
            Skip("capture",v=>v.Settlements[0].CityFlags="Captured");
            Skip("wrong city",v=>v.Settlements[0].SettlementGuid=32);
            Skip("main area swapped",v=>v.Settlements[0].MainTerritoryIndex=7);
            Skip("missing attachment",v=>v.Settlements[0].AttachedTerritoryIndices=[9]);
            Skip("duplicate attachment",v=>v.Settlements[0].AttachedTerritoryIndices.Add(7));
            Skip("missing main area",v=>v.Settlements[0].AttachedTerritoryIndices=[7]);
            Skip("overlap",v=>v.Settlements.Add(new(){SettlementGuid=13,TileIndex=23,MainTerritoryIndex=7}));
            Skip("second holder",v=>v.Settlements.Add(new(){SettlementGuid=13,TileIndex=23,AttachedTerritoryIndices=[7]}));
            Skip("missing regions",v=>v.Map.ExploredTerritories.Clear());
            Skip("another settlement here",v=>v.Map.ExploredTerritories.Add(new(){TerritoryIndex=5,SettlementCenterTileIndex=14}));
            for(int i=0;i<2;i++)
            {
                Skip("fog",v=>v.Map.ExploredHexTiles[i].VisibilityState="ExploredFogged");
                Skip("detected only",v=>v.Map.ExploredHexTiles[i].VisibilityState="Detected");
                Skip("omniscient",v=>v.Map.ExploredHexTiles[i].VisibilityState="GodOmniscient");
                Skip("duplicate tile",v=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[i]));
                Skip("wrong coordinate",v=>v.Map.ExploredHexTiles[i].Row++);
                Skip("wrong area",v=>v.Map.ExploredHexTiles[i].TerritoryIndex=18);
                Skip("duplicate territory",v=>v.Map.ExploredTerritories.Add(v.Map.ExploredTerritories[i]));
                Skip("center mismatch",v=>v.Map.ExploredTerritories[i].SettlementCenterTileIndex=11);
                Skip("missing administrative center",v=>v.Map.ExploredTerritories[i].AdminCenterTileIndex=-1);
                Skip("unclaimed",v=>v.Map.ExploredTerritories[i].Claimed=false);
                Skip("uncertain",v=>v.Map.ExploredTerritories[i].IsOwnedByCity=null);
                Skip("foreign",v=>v.Map.ExploredTerritories[i].OwnerEmpireIndex=2);
                Skip("unknown",v=>v.Map.ExploredTerritories[i].OwnerEmpireIndex=null);
                Skip("changed city",v=>v.Map.ExploredTerritories[i].SettlementGuid=93);
                Skip("unfinished",v=>v.Map.ExploredTerritories[i].SettlementStatus="BeingSettled");
            }
        });

        run("R300 attached site keeps unresolved, exact-site and conflicting readings separate",()=>
        {
            var v=Page();
            var routes=new SettlementRoutes();
            routes.Accept(March(),"sample","load");
            var twin=March();
            twin.ActionId="second";twin.Hash=new string('c',64);
            routes.Accept(twin,"sample","load");
            Check(routes.Advance(v).Count()==2 && !routes.Describe(v,1,8).Contains(Note),
                "Two pending journeys acquired one attachment note.");

            var single=new SettlementRoutes();
            single.Accept(March(),"sample","load");
            single.Advance(v).Single();
            v.UnavailableSections.Add("Domain5.Map");
            Check(single.Describe(v,1,8).EndsWith("unknown: Unknown.",StringComparison.Ordinal),
                "A missing map supplied current ownership.");
            v.UnavailableSections.Clear();
            v.Meta.SandboxFrame=81;
            v.Settlements.Add(new(){SettlementGuid=81,Status="BeingSettled",TileIndex=14,Column=4,Row=1,MainTerritoryIndex=7});
            Check(single.Advance(v).Single().State=="SettlementStarted" &&
                !single.Describe(v,1,8).Contains(Note),"Overwrote a roster entry at the actual target.");
            v.Meta.SandboxFrame=82;
            v.Settlements[1].Status="Camp";
            Check(single.Advance(v).Single() is {State:"SiteObserved",CauseAction:null} &&
                single.ObservedSeats(9).Length==0,"An actual site did not retain its original status.");
        });

        run("R300 attached site describes a separate direct order without asserting completion",()=>
        {
            foreach(string status in new[]{"BeingSettled","Camp"})
            {
                var routes=new SettlementRoutes();
                var pending=March("17");
                routes.Accept(pending,"sample","load");
                var before=Page();
                var after=Page(81);
                foreach(var view in new[]{before,after})
                {
                    view.Settlements.Clear();
                    view.Map.ExploredTerritories.Clear();
                }
                after.Settlements.Add(new(){SettlementGuid=48,TileIndex=14,Column=4,Row=1,MainTerritoryIndex=7,
                    Status=status,FoundationTurn=8,CityFlags="None",AttachedTerritoryIndices=[7]});
                var cmd=new GameActionCommandDto{ActionId="different",ActionType="found_outpost",
                    Parameters=new(){{"armyGuid","432"},{"tileIndex","14"},{"convertIntoCity","false"}}};
                var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,OrderType="OrderArmySettle",
                    OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,Succeeded=true};
                var read=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,before,after);
                bool started=status=="BeingSettled";
                Check(read.Outcome==OrderOutcomeKind.Applied && read.Feedback.StartsWith(
                    started?"Started outpost construction":"Founded Camp",StringComparison.Ordinal) &&
                    read.Feedback.Contains("still in progress")==started,"Immediate status changed.");
                var direct=new ActionAuditLine{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Parameters=cmd.Parameters,
                    EmpireIndex=1,Turn=8,OrderType=ticket.OrderType,OrderResponse=ticket.OrderResponse,
                    PostOrderResponse=ticket.PostOrderResponse,PostOrderResponseValue=1,Succeeded=true,
                    Outcome=OrderAudit.Applied,VerificationMessage=read.Feedback,Hash=new string('b',64)};
                var change=routes.Accept(direct,"sample","load").Single();
                Check(change is {State:"Superseded",CurrentTile:14,CauseAction:"different"} &&
                    change.CauseHash==direct.Hash && change.Order.Hash==pending.Hash && pending.Outcome==OrderAudit.Pending,
                    "The second order overwrote the old target or credited the march.");
                const string line="T6 army 432, requested (7,1): movement Superseded on T8. "+
                    "A separate order requested an outpost at (4,1). Original site unconfirmed.";
                Check(routes.Describe(after,1,8).EndsWith(line,StringComparison.Ordinal),"Overstated the direct result.");
                var next=Page(90);
                next.Meta.Turn=9;
                Check(routes.Describe(next,1,9).EndsWith(line,StringComparison.Ordinal) &&
                    routes.Describe(next,0,9)=="" && direct.VerificationMessage==read.Feedback,
                    "A later map changed the historical request.");
                next.Meta.Turn=10;
                Check(routes.Describe(next,1,10)=="","Kept the alternate-site note for another turn.");
            }
        });
    }
}
