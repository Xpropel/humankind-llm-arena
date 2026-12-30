using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    public static void RunSR36InterfaceTests(Action<string,Action> run)
    {
        RunNoticeScope272(run);
        run("SR36-22 retire earlier tactical advice across assistant turns without rewriting prior wire history",()=>
        {
            var v=TacticalView(1); v.Meta.IsAlive=true; v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.SandboxFrame=1023;
            const string prior="[Player view T127 E1 F1017]\nWait for your own phase.";
            void Check(string earlier,bool expired)
            {
                var m=new List<LlmChatMessage>{
                    new(){Role="tool",Name="battle_preview",Content=earlier},
                    new(){Role="assistant",Content="seen"},
                    new(){Role="tool",Name="map_hex",Content="map observation"}};
                for(int repeat=0;repeat<2;++repeat)
                    EmpireTurnToolSession.ReportRemainingResponses(m,v,1,127,3,80,false,true);
                Assert(m[0].Content==earlier && m[1].Content=="seen" &&
                    m[2].Content!.Split("F1023 have expired").Length==(expired?2:1),
                    "History changed, expiry missing or repeated, or wrong observation scope.");
            }
            Check(prior,true);
            Check(prior.Replace("1017","1023"),false);
            Check(prior.Replace("E1","E2"),false);
            Check(prior.Replace("127","128"),false);
        });
        run("SR36-22 previous waiting panel cannot override the next own tactical frame",()=>
        {
            var v=TacticalView(1); v.Meta.IsAlive=true; v.Meta.BridgeVersion=ArenaRelease.Current;
            var b=v.Military.ActiveBattles.Single(); var t=b.ViewerTurn;
            t.RequireManualBattles=true; t.OwnContenderVerified=true; t.OwnGroupRole="Attacker";
            v.Meta.SandboxFrame=1017;
            const string old="Battle 99. No current unit input for this seat. Wait for your own phase before using :unit or tactical orders.";
            var prior=EmpireTurnToolSession.FramePlayerPanel(new(){Name="view_panel",ArgumentsJson="""{"tab":"military","targetId":"battle:99"}"""},v,old);
            Assert(EmpireTurnToolSession.FramePlayerPanel(new(){Name="view_panel",ArgumentsJson="""{"tab":"messages"}"""},v,old)==old,
                "Private correspondence cannot become a tactical panel.");
            v.Meta.SandboxFrame=1023;
            var m=new List<LlmChatMessage>{
                new(){Role="user",Content="prior"},
                new(){Role="tool",Name="view_panel",Content=prior},
                new(){Role="tool",Name="map_hex",Content="map observation"}};
            void Refresh()=>EmpireTurnToolSession.ReportRemainingResponses(m,v,1,127,2,80,false,true);
            Refresh(); Refresh();
            Assert(m[0].Content=="prior" && m[1].Content!.Contains("Superseded") &&
                !m[1].Content!.Contains("Wait for your own phase") &&
                m[^1].Content!.Split("end_round").Length==2 && m[^1].Content!.Contains("F1023"),
                "Tactical reply did not retire obsolete waiting advice across a mixed tool batch.");
        });
        run("SR36-24 unavailable reinforcement data, empty and visible edges remain distinct",()=>
        {
            var v=TacticalView(1);var b=v.Military.ActiveBattles.Single();
            var t=b.ViewerTurn; t.OwnContenderVerified=true;t.OwnGroupRole="Attacker";
            string Read()=>ReinforcementReadout.FormatVisibleEdgeSummary(v,b);
            t.VisibleReinforcementEdges=null!;
            Assert(Read().Contains("unavailable"),"Unread edges mistaken for zero.");
            t.VisibleReinforcementEdges=new();
            Assert(Read().StartsWith("0 visible"),"Native empty list lost.");
            t.VisibleReinforcementEdges.AddRange([1,1,3]);
            Assert(Read().Contains("(1,0)") && !Read().Contains("(3,0)"),"Visibility or deduplication failed.");
            v.Map.HexTilesIncluded=false;
            Assert(Read().Contains("unavailable"),"Missing map mistaken for no edges.");
        });
        RunFirstPanelError272(run);
        run("SR36-25 occupation reports observed lock separately from reference rules",()=>
        {
            var v=TacticalView(1);
            var s=new SettlementCompleteState{Status="City",CityFlags="Captured",OriginalEmpireIndex=3,IsAbleToProduce=false};
            string text=OccupationReading.City(v,s);
            Assert(text.Contains("Production unavailable") && !text.Contains("E3") &&
                !text.Contains("100 - 2") && !text.Contains("No partisan") && text.Contains("Reference"),
                "Unobserved stability and partisan claims shown as native player facts.");
        });
        run("SR36-27 separate path, progress, arrival, observed settlement and reassignment by load and seat",()=>
        {
            var v=TacticalView(1);
            var m=v.Meta;
            var rt=new SettlementRoutes();
            var ord=new ActionAuditLine{Turn=m.Turn-1, EmpireIndex=1, ActionType="goto_and_settle", ActionId="journey", OrderType="OrderGoToAndSettle",
                Hash=new string('a',64), PostOrderResponse="Valid", PostOrderResponseValue=1, Succeeded=true,
                Outcome=OrderAudit.Pending, Parameters=new(){{"armyGuid","7001"},{"tileIndex","2"},{"convertIntoCity","false"}}};
            rt.Accept(ord,m.GameId,m.LoadId);
            var army=new ArmyCompleteState{ArmyGuid=7001,OwnerEmpireIndex=1,TileIndex=0,GoToDestinationTileIndex=2,OwnCondition=new(){HasGoToAction=true}};
            v.Military.OwnArmies.Add(army);
            string Step(){ m.SandboxFrame++; return rt.Advance(v).Single().State; }
            Assert(Step()=="InTransit" && !rt.Advance(v).Any(),"Duplicate frame or lost route.");
            Assert(rt.Describe(v,1,m.Turn).Contains("InTransit") && rt.Describe(v,2,m.Turn)=="","Wrong seat.");
            string load=m.LoadId;m.LoadId="reload";
            Assert(!rt.Advance(v).Any() && rt.Describe(v,1,m.Turn)=="","Cross-load route disclosed.");
            m.LoadId=load;
            army.OwnCondition.HasGoToAction=false; Assert(Step()=="Unknown","Missing route is not an automatic cancellation.");
            army.TileIndex=2; Assert(Step()=="ArrivedWithoutSite","Arrival is not settlement.");
            v.Settlements.Add(new(){Status="BeingSettled",SettlementGuid=72,TileIndex=2});
            Assert(Step()=="SettlementStarted","Camp start dropped.");
            v.Settlements.Single().Status="Camp";Assert(Step()=="SiteObserved","Settlement missing.");
            Assert(ord.Outcome==OrderAudit.Pending && !rt.Advance(v).Any(),"Observation mutated the historical verdict.");
            v.Settlements.Clear(); army.TileIndex=1;army.GoToDestinationTileIndex=0;army.OwnCondition.HasGoToAction=true;
            rt.Accept(ord,m.GameId,m.LoadId);Assert(Step()=="RouteChanged","Changed destination ignored.");
        });
        run("SR36-28 continue_routes refusal gives the exact current own selection only",()=>
        {
            var v=TacticalView(1);
            v.Military.OwnArmies.Add(new(){ArmyGuid=7001,OwnerEmpireIndex=1,TileIndex=0,Column=0,Row=0,
                OwnCondition=new(){HasGoToAction=true,CanFurtherGoToAction=true}});
            var args=new Dictionary<string,string>{{"op","continue_routes"},{"armyIds","7002"}};
            var (err,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand("bad","army_upkeep",args,v);
            Assert(cmd==null && err?.Contains("F332")==true && err.Contains("7001") && !err.Contains("7002"),
                $"Missing current own roster and frame, or untrusted selection echoed: {err}");
            v.Military.OwnArmies[0].OwnerEmpireIndex=2;
            var (other,foreign)=SimulationOrderToolHandler.TranslateToBridgeCommand("bad","army_upkeep",args,v);
            Assert(foreign==null && other!=null && !other.Contains("7001"),"Foreign roster leaked on rejection.");
        });
        run("SR36-30 decision readout limits actionable facts to verified current player observations",()=>
        {
            var v=TacticalView(1);v.Meta.IsAlive=true;
            var b=v.Military.ActiveBattles.Single();b.ViewerTurn.OwnContenderVerified=true;
            v.Settlements.Add(new(){SettlementGuid=18,Status="City",CityFlags="Captured",IsAbleToProduce=false});
            string Cue()=>PlayerDecisionReadout.Render(v,1,127);
            Assert(Cue().Contains("Battle 99 phase ContenderRound.") && Cue().Contains("Captured city 18 production unavailable."),
                "Current phase or observed city production missing.");
            Assert(PlayerDecisionReadout.Render(v,2,127)=="" && PlayerDecisionReadout.Render(v,1,128)=="","Seat/turn mismatch.");
            b.ViewerTurn.OwnContenderVerified=false;
            Assert(!Cue().Contains("Battle 99"),"Unverified battle included.");
            v.Settlements.Clear(); Assert(Cue()=="","Empty observations must not imply zero.");
        });
        run("SR36-30 influence buyout permission is not an affordability verdict",()=>
        {
            var v=TacticalView(1);v.Meta.IsAlive=true;
            var d=new DepositDevelopmentOptionDto{DepositIndex=1,TileIndex=0,Column=0,Row=0,TerritoryIndex=7,
                ExtractorDefinitionName="test",CanBuyWithMoney=true,CanAffordMoney=true,CanBuyWithInfluence=true,CanAffordInfluence=false};
            v.Map.ExploredHexTiles[0].TerritoryIndex=7;
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=7,OwnerEmpireIndex=1,SettlementGuid=18});
            v.Settlements.Add(new(){SettlementGuid=18,Status="City",CityFlags="None",DepositDevelopmentOptions=new(){d}});
            string Cue()=>PlayerDecisionReadout.Render(v,1,127);
            Assert(Cue().Contains("rule allowed, affordable no."),"Money alternative hid insufficient influence.");
            d.CanAffordInfluence=null;
            Assert(Cue().Contains("affordable unknown."),"Missing affordability must stay unknown.");
            d.CanBuyWithInfluence=false; d.CanAffordInfluence=true;
            Assert(Cue().Contains("rule blocked, affordable yes."),"Funds do not grant permission.");
            v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";
            Assert(!Cue().Contains("deposit tile"),"Old map memory must not expose a current offer.");
        });
        run("SR36-26 a missing native camp offer is not an observed empty list",()=>
        {
            var req=new CampRequestDto();
            Assert(req.OfferedCampGuids==null,"DTO initialization manufactured a camp list.");
            var v=TacticalView(1);
            Assert(MinorArmyRules.Choices(v,req).Count==0,"Unbound request must disclose no camp choices.");
        });
    }
}
