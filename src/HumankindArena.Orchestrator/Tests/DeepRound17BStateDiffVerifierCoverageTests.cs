using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class DeepRound17BStateDiffVerifierCoverageTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static EmpireCompleteHumanView BuildLiveView(int seat = 1, int turn = 120, int frame = 500, int width = 20, int height = 15)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r17b",
                LoadId = "load-r17b",
                SandboxFrame = frame,
                Turn = turn,
                WorldWidth = width,
                WorldHeight = height,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = $"Empire{seat}",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "E0", IsSelf = seat == 0, IsAlive = true },
                    new() { EmpireIndex = 1, EmpireName = "E1", IsSelf = seat == 1, IsAlive = true },
                    new() { EmpireIndex = 2, EmpireName = "E2", IsSelf = seat == 2, IsAlive = true }
                },
                EmpireInfo = new EmpireInfoExtraDto { CapitalSettlementIndex = 0 }
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 1500f,
                MoneyStockExact = 1500m,
                InfluenceStock = 900f,
                InfluenceStockExact = 900m,
                ResearchNet = 40f,
                MoneyNet = 25f
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                TotalWorldTiles = width * height
            }
        };
    }

    private static EmpireCompleteHumanView BuildLegacyView(int seat = 0, int turn = 12, int width = 76, int height = 43)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = string.Empty,
                GameId = string.Empty,
                LoadId = string.Empty,
                SandboxFrame = 0,
                Turn = turn,
                WorldWidth = width,
                WorldHeight = height,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = $"Empire{seat}",
                NumberOfMajorEmpires = 4,
                IsAlive = true
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 500f,
                InfluenceStock = 300f,
                ResearchNet = 20f,
                MoneyNet = 10f
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                TotalWorldTiles = width * height
            }
        };
    }

    private static GameActionResultDto OkTicket(string actionType, string orderType = "") => new()
    {
        ActionId = "act-17b",
        ActionType = actionType,
        OrderType = orderType,
        Succeeded = true,
        OrderResponse = "Valid",
        PostOrderResponse = "Valid"
    };

    private static GameActionCommandDto Cmd(string actionType, Dictionary<string, string> parameters) => new()
    {
        ActionId = "act-17b",
        ActionType = actionType,
        Parameters = parameters
    };

    public static void Run(ref int passed, ref int failed)
    {
        int localPassed = passed;
        int localFailed = failed;
        Run((name, test) =>
        {
            try
            {
                test();
                localPassed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                localFailed++;
                Console.WriteLine($"  [FAIL] {name} -> {ex.Message}\n{ex.StackTrace}");
            }
        });
        passed = localPassed;
        failed = localFailed;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR17B-1: Uncovered City Admin actions (merge_city, buy_neighbour_territory, liberate_settlement, change_capital) verify real diffs and reject no-ops & stale frames", () =>
        {
            // 1a. merge_city
            EmpireCompleteHumanView MakeMergeView(int frame, bool merged)
            {
                var v = BuildLiveView(seat: 1, frame: frame);
                var primary = new SettlementCompleteState
                {
                    SettlementGuid = 1001UL, Name = "Babylon", Status = "City", IsCapital = true,
                    MainTerritoryIndex = 10, AttachedTerritoryIndices = merged ? new() { 10, 11 } : new() { 10 },
                    Population = merged ? 18f : 10f
                };
                v.Settlements.Add(primary);
                if (!merged)
                {
                    v.Settlements.Add(new SettlementCompleteState
                    {
                        SettlementGuid = 1002UL, Name = "Ur", Status = "City", IsCapital = false,
                        MainTerritoryIndex = 11, AttachedTerritoryIndices = new() { 11 }, Population = 8f
                    });
                }
                else
                {
                    v.Economy.InfluenceStock = 650f;
                    v.Economy.InfluenceStockExact = 650m;
                }
                return v;
            }
            var mergeCmd = Cmd("merge_city", new() { ["cityToMergeGuid"] = "1002", ["targetCityGuid"] = "1001" });
            var mergeOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, mergeCmd, OkTicket("merge_city", "OrderMergeCityIntoCity"), MakeMergeView(500, false), MakeMergeView(501, true));
            Assert(mergeOk.Outcome == OrderOutcomeKind.Applied && mergeOk.Feedback.Contains("Merged City", StringComparison.Ordinal),
                $"merge_city positive must be Applied. Got: {mergeOk.Outcome} | {mergeOk.Feedback}");
            var mergeNoOp = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, mergeCmd, OkTicket("merge_city", "OrderMergeCityIntoCity"), MakeMergeView(500, false), MakeMergeView(501, false));
            Assert(mergeNoOp.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"merge_city missing evidence should remain pending (never Applied). Got: {mergeNoOp.Outcome}");
            var mergeStale = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, mergeCmd, OkTicket("merge_city", "OrderMergeCityIntoCity"), MakeMergeView(500, false), MakeMergeView(500, true));
            Assert(mergeStale.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"merge_city stale live frame must remain pending. Got: {mergeStale.Outcome}");

            var populationOnly=MakeMergeView(501,false);
            populationOnly.Settlements[0].Population=11;
            var lost=MakeMergeView(501,false);lost.Settlements.RemoveAt(1);
            var other=MakeMergeView(501,true);other.Settlements[0].AttachedTerritoryIndices=new(){10,12};
            var duplicate=MakeMergeView(501,true);duplicate.Settlements.Add(duplicate.Settlements[0]);
            var incomplete=MakeMergeView(501,true);incomplete.UnavailableSections.Add("Map");
            foreach(var noisy in new[]{populationOnly,lost,other,duplicate,incomplete})
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,mergeCmd,
                    OkTicket("merge_city","OrderMergeCityIntoCity"),MakeMergeView(500,false),noisy)
                    .Outcome==OrderOutcomeKind.PendingOrUnverified,"Incidental change or missing frame credited as a merge.");
            var wrong=OkTicket("merge_city","OrderMergeCityIntoCity");wrong.ActionId="other";
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,mergeCmd,wrong,MakeMergeView(500,false),MakeMergeView(501,true))
                .Outcome==OrderOutcomeKind.PendingOrUnverified,"Ticket from another action credited.");
            wrong.Succeeded=false;wrong.OrderResponse="Invalid";
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,mergeCmd,wrong,MakeMergeView(500,false),MakeMergeView(501,true))
                .Outcome==OrderOutcomeKind.Failed,"Real rejection ignored.");

            // 1b. buy_neighbour_territory
            EmpireCompleteHumanView MakeBuyTerrView(int frame, bool ownedByViewer, bool attached)
            {
                var v = BuildLiveView(seat: 1, frame: frame);
                v.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = 2001UL, Name = "Memphis", Status = "City", MainTerritoryIndex = 20,
                    AttachedTerritoryIndices = attached ? new() { 20, 21 } : new() { 20 }
                });
                v.Map.ExploredTerritories.Add(new TerritoryCompleteState
                {
                    TerritoryIndex = 21, Name = "Sinai", OwnerEmpireIndex = ownedByViewer ? 1 : 2
                });
                return v;
            }
            var buyTerrCmd = Cmd("buy_neighbour_territory", new() { ["settlementGuid"] = "2001", ["territoryIndex"] = "21" });
            var buyTerrByOwner = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, buyTerrCmd, OkTicket("buy_neighbour_territory", "OrderBuyNeighbourTerritoryWithMoney"), MakeBuyTerrView(500, false, false), MakeBuyTerrView(501, true, false));
            Assert(buyTerrByOwner.Outcome == OrderOutcomeKind.PendingOrUnverified, "Missing or ambiguous evidence: buyTerrByOwner");
            var buyTerrByAttach = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, buyTerrCmd, OkTicket("buy_neighbour_territory", "OrderBuyNeighbourTerritoryWithMoney"), MakeBuyTerrView(500, false, false), MakeBuyTerrView(501, false, true));
            Assert(buyTerrByAttach.Outcome == OrderOutcomeKind.PendingOrUnverified, "Missing or ambiguous evidence: buyTerrByAttach");
            var buyTerrNoOp = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, buyTerrCmd, OkTicket("buy_neighbour_territory", "OrderBuyNeighbourTerritoryWithMoney"), MakeBuyTerrView(500, false, false), MakeBuyTerrView(501, false, false));
            Assert(buyTerrNoOp.Outcome == OrderOutcomeKind.PendingOrUnverified, "Missing or ambiguous evidence: buyTerrNoOp");

            var both=MakeBuyTerrView(501,true,true);
            both.Map.ExploredTerritories[0].SettlementGuid=2001;
            OrderOutcomeKind CheckBuy(EmpireCompleteHumanView b,EmpireCompleteHumanView a)=>
                SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,buyTerrCmd,
                    OkTicket("buy_neighbour_territory","OrderBuyNeighbourTerritoryWithMoney"),b,a).Outcome;
            Assert(CheckBuy(MakeBuyTerrView(500,false,false),both)==OrderOutcomeKind.Applied,"Matching city transfer missed.");
            both.Map.ExploredTerritories[0].SettlementGuid=9021;
            Assert(CheckBuy(MakeBuyTerrView(500,false,false),both)==OrderOutcomeKind.PendingOrUnverified,"Conflicting owner accepted.");
            var oldCamp=MakeBuyTerrView(500,false,false);var newCamp=MakeBuyTerrView(501,true,false);
            foreach(var x in new[]{oldCamp,newCamp})
            {
                x.Map.ExploredTerritories[0].SettlementStatus="Camp";
                x.Map.ExploredTerritories[0].SettlementGuid=2111;
            }
            newCamp.Settlements.Add(new(){SettlementGuid=2111,MainTerritoryIndex=21,Status="Camp"});
            Assert(CheckBuy(oldCamp,newCamp)==OrderOutcomeKind.Applied,"A transferred outpost need not merge into the receiving city.");

            var hiddenCamp=MakeBuyTerrView(500,false,false);
            var previousArea=hiddenCamp.Map.ExploredTerritories[0];
            previousArea.IsOwnedByCity=false;
            var ownedArea=newCamp.Map.ExploredTerritories[0];
            ownedArea.SettlementCenterTileIndex=newCamp.Settlements[1].TileIndex=31;
            Assert(CheckBuy(hiddenCamp,newCamp)==OrderOutcomeKind.Applied && previousArea.SettlementGuid==0 &&
                string.IsNullOrEmpty(previousArea.SettlementStatus),"Fogged outpost transfer missed or pre-state mutated.");
            void PendingCamp(string reason)=>Assert(CheckBuy(hiddenCamp,newCamp)==OrderOutcomeKind.PendingOrUnverified,reason);
            previousArea.OwnerEmpireIndex=null;
            PendingCamp("Unknown previous owner credited.");previousArea.OwnerEmpireIndex=2;
            previousArea.IsOwnedByCity=true;
            PendingCamp("Former city presented as an outpost.");previousArea.IsOwnedByCity=false;
            previousArea.SettlementGuid=100;
            PendingCamp("Conflicting disclosed settlement identity ignored.");previousArea.SettlementGuid=0;
            newCamp.Settlements[1].Status="City";
            PendingCamp("Wrong settlement type credited.");newCamp.Settlements[1].Status="Camp";
            ownedArea.SettlementCenterTileIndex=30;
            PendingCamp("Conflicting center credited.");ownedArea.SettlementCenterTileIndex=31;
            newCamp.Settlements[1].MainTerritoryIndex=22;
            PendingCamp("Wrong territory credited.");newCamp.Settlements[1].MainTerritoryIndex=21;
            hiddenCamp.Settlements.Add(newCamp.Settlements[1]);
            PendingCamp("Pre-existing owned camp credited.");hiddenCamp.Settlements.RemoveAt(1);
            newCamp.Settlements.Add(newCamp.Settlements[1]);
            PendingCamp("Ambiguous camp credited.");newCamp.Settlements.RemoveAt(2);
            newCamp.Settlements[0].AttachedTerritoryIndices.Add(21);
            PendingCamp("Camp attached to another city credited.");

            // 1c. liberate_settlement
            EmpireCompleteHumanView MakeLibView(int frame, bool liberated)
            {
                var v = BuildLiveView(seat: 1, frame: frame);
                if (!liberated)
                {
                    v.Settlements.Add(new SettlementCompleteState
                    {
                        SettlementGuid = 3001UL, Name = "Carthage", Status = "City", MainTerritoryIndex = 30, OriginalEmpireIndex = 2
                    });
                }
                v.Map.ExploredTerritories.Add(new TerritoryCompleteState
                {
                    TerritoryIndex = 30, Name = "Tunisia", OwnerEmpireIndex = liberated ? 5 : 1
                });
                return v;
            }
            var libCmd = Cmd("liberate_settlement", new() { ["settlementGuid"] = "3001", ["detachAllTerritories"] = "false" });
            var libOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, libCmd, OkTicket("liberate_settlement", "OrderLiberateSettlement"), MakeLibView(500, false), MakeLibView(501, true));
            Assert(libOk.Outcome == OrderOutcomeKind.Applied && libOk.Feedback.Contains("Liberated", StringComparison.Ordinal),
                $"liberate_settlement positive must be Applied. Got: {libOk.Outcome}");
            var libNoOp = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, libCmd, OkTicket("liberate_settlement", "OrderLiberateSettlement"), MakeLibView(500, false), MakeLibView(501, false));
            Assert(libNoOp.Outcome == OrderOutcomeKind.PendingOrUnverified, "Missing or ambiguous evidence: libNoOp");

            // 1d. change_capital
            EmpireCompleteHumanView MakeCapView(int frame, bool relocated)
            {
                var v = BuildLiveView(seat: 1, frame: frame);
                v.Meta.EmpireInfo.CapitalSettlementIndex = relocated ? 1 : 0;
                v.Settlements.Add(new SettlementCompleteState { SettlementGuid = 4001UL, Name = "OldCap", Status = "City", IsCapital = !relocated, MainTerritoryIndex = 40 });
                v.Settlements.Add(new SettlementCompleteState { SettlementGuid = 4002UL, Name = "NewCap", Status = "City", IsCapital = relocated, MainTerritoryIndex = 41 });
                return v;
            }
            var capCmd = Cmd("change_capital", new() { ["settlementGuid"] = "4002" });
            var capOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, capCmd, OkTicket("change_capital", "OrderChangeCapital"), MakeCapView(500, false), MakeCapView(501, true));
            Assert(capOk.Outcome == OrderOutcomeKind.Applied && capOk.Feedback.Contains("Relocated capital", StringComparison.Ordinal),
                $"change_capital positive must be Applied. Got: {capOk.Outcome}");
            var capNoOp = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, capCmd, OkTicket("change_capital", "OrderChangeCapital"), MakeCapView(500, false), MakeCapView(501, false));
            Assert(capNoOp.Outcome == OrderOutcomeKind.PendingOrUnverified, "Missing or ambiguous evidence: capNoOp");
            var capAlready = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, capCmd, OkTicket("change_capital", "OrderChangeCapital"), MakeCapView(500, true), MakeCapView(501, true));
            Assert(capAlready.Outcome == OrderOutcomeKind.PendingOrUnverified, "Missing or ambiguous evidence: capAlready");
        });

        runTest("SR37 cancel route reports observed movement only for a bound visible army and destination",()=>{
            EmpireCompleteHumanView Snapshot(bool initial){
                var v=BuildLiveView(frame:initial?31:34);var m=v.Meta;m.BridgeVersion="0.6.20";m.WorldSeed=null;
                m.SeatObservationSequence=initial?1:2;
                m.CapturedAtUtc=DateTimeOffset.Parse(initial?"2026-12-01T10:00:00Z":"2026-12-01T10:00:01Z");
                v.Military.OwnArmies.Add(new(){OwnerEmpireIndex=1,ArmyGuid=41,Column=2,Row=2,TileIndex=42,
                    GoToDestinationTileIndex=initial?65:null,GoToDestinationTurn=initial?0:null,UnitsTotalCount=1,
                    OwnCondition=new(){HasGoToAction=initial,CanFurtherGoToAction=initial,OwnRosterVerified=true,IsLockedByBattle=false},
                    Units=[new(){UnitGuid=88,DefinitionName="Scout",MovementRatio=.5f,MovementRatioExact=.5m}]});
                v.Map.ExploredHexTiles=[new(){Column=2,Row=2,TileIndex=42,VisibilityState="LiveVisible",VisibleArmyGuid=41},
                    new(){Column=5,Row=3,TileIndex=65,VisibilityState="LiveVisible",VisibleArmyGuid=0}];
                return v;
            }
            var a=Snapshot(true);var b=Snapshot(false);var cmd=Cmd("cancel_army_movement",new(){["armyGuid"]="41"});
            var t=OkTicket("cancel_army_movement","OrderCancelArmyMovement");t.PostOrderResponseValue=1;
            string Show()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,t,a,b).Feedback;
            bool Short()=>!Show().Contains("Route cleared for");
            Assert(Show().Contains("Route cleared for armyId=41 F31 -> F34 | Previous destination (5,3) | "+
                "Position unchanged (2,2) | Movement ratios unchanged for 1 unit(s)."),"Missing observation.");
            b.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";Assert(Short(),"Hidden destination.");
            b=Snapshot(false);b.Military.OwnArmies[0].Units[0].MovementRatioExact=.2m;Assert(Short(),"MP changed.");
            b=Snapshot(false);b.Military.OwnArmies[0].Units[0].UnitGuid=89;Assert(Short(),"Unit mismatch.");
            b=Snapshot(false);b.Meta.SeatObservationSequence=1;Assert(Short(),"Unexpected order.");
            b=Snapshot(false);b.Map.ExploredHexTiles[0].VisibleArmyGuid=0;Assert(Short(),"Missing marker.");
        });
        runTest("DeepR17B-2: Uncovered Field & Army actions (cancel_army_movement, cut_forest, goto_and_cut_forest, use_settler_ability, goto_and_use_settler_ability) verify concrete diffs and reject no-ops", () =>
        {
            // 2a. cancel_army_movement
            EmpireCompleteHumanView MakeCancelMoveView(int frame, int? goToTile, bool? hasGoTo, int? goToTurn)
            {
                var v = BuildLiveView(seat: 1, frame: frame);
                v.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = 5001UL, OwnerEmpireIndex = 1, Column = 2, Row = 2, TileIndex = 42,
                    GoToDestinationTileIndex = goToTile, GoToDestinationTurn = goToTurn,
                    OwnCondition = new OwnArmyConditionDto { HasGoToAction = hasGoTo },
                    Units = new() { new() { UnitGuid = 51UL, DefinitionName = "Scout", MovementRatio = 1f } }
                });
                return v;
            }
            var cancelMoveCmd = Cmd("cancel_army_movement", new() { ["armyGuid"] = "5001" });
            var cmOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cancelMoveCmd, OkTicket("cancel_army_movement", "OrderCancelArmyMovement"),
                MakeCancelMoveView(500, 65, true, 122), MakeCancelMoveView(501, -1, false, 0));
            Assert(cmOk.Outcome == OrderOutcomeKind.Applied, $"cancel_army_movement positive must be Applied. Got: {cmOk.Outcome}");
            var cmStillActive = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cancelMoveCmd, OkTicket("cancel_army_movement", "OrderCancelArmyMovement"),
                MakeCancelMoveView(500, 65, true, 122), MakeCancelMoveView(501, 65, true, 122));
            Assert(cmStillActive.Outcome == OrderOutcomeKind.PendingOrUnverified, "Do not confirm partial progress: cmStillActive");
            var cmNoneBefore = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cancelMoveCmd, OkTicket("cancel_army_movement", "OrderCancelArmyMovement"),
                MakeCancelMoveView(500, -1, false, 0), MakeCancelMoveView(501, -1, false, 0));
            Assert(cmNoneBefore.Outcome == OrderOutcomeKind.PendingOrUnverified, "Do not confirm partial progress: cmNoneBefore");

            // 2b. cut_forest (start via overtime state, start via instant forest clear + industry, stop="true", and no-op)
            EmpireCompleteHumanView MakeForestView(int frame, string armyState, int? overtime, string terrain, float prodStock, int? goTo = null, float mp = 1f)
            {
                var v = BuildLiveView(seat: 1, frame: frame);
                v.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = 6001UL, Name = "TimberCity", Status = "City", MainTerritoryIndex = 6,
                    CurrentProductionStock = prodStock
                });
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState
                {
                    TileIndex = 42, Column = 2, Row = 2, TerritoryIndex = 6, TerrainType = terrain, VisibilityState = "LiveVisible"
                });
                v.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = 6101UL, OwnerEmpireIndex = 1, Column = 2, Row = 2, TileIndex = 42, TerritoryIndex = 6,
                    State = armyState, OvertimeRemainingTurns = overtime, IsLocked = false,
                    GoToDestinationTileIndex = goTo, MovementSpeed = 4f,
                    OwnCondition = new OwnArmyConditionDto { HasGoToAction = goTo is >= 0 },
                    Units = new() { new() { UnitGuid = 61UL, DefinitionName = "Swordsmen", MovementRatio = mp, MovementRatioExact = (decimal)mp } }
                });
                return v;
            }
            var active=MakeForestView(501,"CuttingForest",2,"TerrainType_Forest",0);
            active.Military.OwnArmies[0].OwnCondition.CutForest=new(){Stock=0,GaugeSize=12.25m,RemainingTurns=2,
                ProductionGain=5.5m,SiegePointNet=0,PollutionGain=null};
            string activity=EnginePanelInspector.InspectPanel(active,"military","6101");
            Assert(activity.Contains("Progress=0/12.25") && activity.Contains("ProductionGain=5.5") &&
                activity.Contains("SiegePointNet=0") && activity.Contains("PollutionGain=Unknown"),
                $"Live progress lost zero, precision or unknown: {activity}");
            var cutStartCmd = Cmd("cut_forest", new() { ["armyGuid"] = "6101", ["tileIndex"] = "42", ["stop"] = "false" });
            var cutOvertimeOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cutStartCmd, OkTicket("cut_forest", "OrderCutForest"),
                MakeForestView(500, "Idle", null, "TerrainType_Forest", 10f), MakeForestView(501, "CuttingForest", 2, "TerrainType_Forest", 10f));
            Assert(cutOvertimeOk.Outcome == OrderOutcomeKind.Applied, $"cut_forest overtime start must be Applied. Got: {cutOvertimeOk.Outcome}");
            var cutClearedOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cutStartCmd, OkTicket("cut_forest", "OrderCutForest"),
                MakeForestView(500, "Idle", null, "TerrainType_Forest", 10f), MakeForestView(501, "Idle", null, "TerrainType_Grassland", 35f));
            Assert(cutClearedOk.Outcome == OrderOutcomeKind.PendingOrUnverified, "Do not confirm partial progress: cutClearedOk");
            var cutNoOp = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cutStartCmd, OkTicket("cut_forest", "OrderCutForest"),
                MakeForestView(500, "Idle", null, "TerrainType_Forest", 10f), MakeForestView(501, "Idle", null, "TerrainType_Forest", 10f));
            Assert(cutNoOp.Outcome == OrderOutcomeKind.PendingOrUnverified, "Do not confirm partial progress: cutNoOp");

            var cutStopCmd = Cmd("cut_forest", new() { ["armyGuid"] = "6101", ["tileIndex"] = "42", ["stop"] = "true" });
            var cutStopOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cutStopCmd, OkTicket("cut_forest", "OrderCutForest"),
                MakeForestView(500, "CuttingForest", 2, "TerrainType_Forest", 10f), MakeForestView(501, "Idle", null, "TerrainType_Forest", 10f));
            Assert(cutStopOk.Outcome == OrderOutcomeKind.Applied, $"cut_forest(stop=true) when stopped must be Applied. Got: {cutStopOk.Outcome}");
            var cutStopFail = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cutStopCmd, OkTicket("cut_forest", "OrderCutForest"),
                MakeForestView(500, "CuttingForest", 2, "TerrainType_Forest", 10f), MakeForestView(501, "CuttingForest", 2, "TerrainType_Forest", 10f));
            Assert(cutStopFail.Outcome == OrderOutcomeKind.PendingOrUnverified, "Do not confirm partial progress: cutStopFail");

            // 2c. goto_and_cut_forest
            var gotoCutCmd = Cmd("goto_and_cut_forest", new() { ["armyGuid"] = "6101", ["tileIndex"] = "48" });
            var gotoCutOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, gotoCutCmd, OkTicket("goto_and_cut_forest", "OrderGoToAndCutForest"),
                MakeForestView(500, "Idle", null, "TerrainType_Forest", 10f, goTo: -1), MakeForestView(501, "Idle", null, "TerrainType_Forest", 10f, goTo: 48));
            Assert(gotoCutOk.Outcome == OrderOutcomeKind.PendingOrUnverified, "Do not confirm partial progress: gotoCutOk");
            var gotoCutNoOp = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, gotoCutCmd, OkTicket("goto_and_cut_forest", "OrderGoToAndCutForest"),
                MakeForestView(500, "Idle", null, "TerrainType_Forest", 10f, goTo: -1), MakeForestView(501, "Idle", null, "TerrainType_Forest", 10f, goTo: -1));
            Assert(gotoCutNoOp.Outcome == OrderOutcomeKind.PendingOrUnverified, "Do not confirm partial progress: gotoCutNoOp");

            foreach(var changed in new[]{MakeForestView(501,"Fortifying",null,"TerrainType_Forest",10),
                MakeForestView(501,"Defending",1,"TerrainType_Forest",80),MakeForestView(501,"Idle",null,"TerrainType_Forest",10,99,0.4f)})
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cutStartCmd,
                    OkTicket("cut_forest","OrderCutForest"),MakeForestView(500,"Idle",null,"TerrainType_Forest",10),changed)
                    .Outcome==OrderOutcomeKind.PendingOrUnverified,"Unrelated activity credited as cutting.");
            var routeWrong=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,gotoCutCmd,
                OkTicket("goto_and_cut_forest","OrderGoToAndCutForest"),MakeForestView(500,"Idle",null,"Forest",10),
                MakeForestView(501,"Idle",null,"Forest",10,99));
            Assert(routeWrong.Outcome==OrderOutcomeKind.PendingOrUnverified && !routeWrong.Feedback.Contains("has a route to") &&
                gotoCutOk.Feedback.Contains("has a route to"),"Incorrect route identity.");
            // 2d. use_settler_ability & goto_and_use_settler_ability
            EmpireCompleteHumanView MakeSettlerView(int frame, bool consumed, bool newCity, int tile = 50, int? goTo = null, float mp = 1f)
            {
                var v = BuildLiveView(seat: 1, frame: frame);
                if (!consumed)
                {
                    v.Military.OwnArmies.Add(new ArmyCompleteState
                    {
                        ArmyGuid = 7101UL, OwnerEmpireIndex = 1, Column = tile % 20, Row = tile / 20, TileIndex = tile,
                        GoToDestinationTileIndex = goTo, MovementSpeed = 4f,
                        OwnCondition = new OwnArmyConditionDto { HasGoToAction = goTo is >= 0 },
                        Units = new() { new() { UnitGuid = 71UL, DefinitionName = "LandUnit_Era4_Common_Settler", MovementRatio = mp, MovementRatioExact = (decimal)mp } }
                    });
                }
                if (newCity)
                {
                    v.Settlements.Add(new SettlementCompleteState
                    {
                        SettlementGuid = 7901UL, Name = "NewColony", Status = "City", TileIndex = 50, Column = 10, Row = 2, MainTerritoryIndex = 14
                    });
                }
                return v;
            }
            var settlerCmd = Cmd("use_settler_ability", new() { ["armyGuid"] = "7101", ["unitGuid"] = "71", ["tileIndex"] = "50" });
            var setOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, settlerCmd, OkTicket("use_settler_ability", "OrderUseSettlerAbility"),
                MakeSettlerView(500, false, false), MakeSettlerView(501, true, true));
            Assert(setOk.Outcome == OrderOutcomeKind.Applied && setOk.Feedback.Contains("NewColony", StringComparison.Ordinal),
                $"use_settler_ability positive must be Applied. Got: {setOk.Outcome}");
            var setNoOp = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, settlerCmd, OkTicket("use_settler_ability", "OrderUseSettlerAbility"),
                MakeSettlerView(500, false, false), MakeSettlerView(501, false, false));
            Assert(setNoOp.Outcome == OrderOutcomeKind.PendingOrUnverified, "Do not confirm partial progress: setNoOp");

            var otherCity=MakeSettlerView(501,true,true);
            otherCity.Settlements[0].TileIndex=65;
            foreach(var wrong in new[]{otherCity,MakeSettlerView(501,true,false),MakeSettlerView(501,false,true)})
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,settlerCmd,
                    OkTicket("use_settler_ability","OrderUseSettlerAbility"),MakeSettlerView(500,false,false),wrong)
                    .Outcome==OrderOutcomeKind.PendingOrUnverified,"Another city or only consumption credited.");
            var camp=MakeSettlerView(500,false,true);camp.Settlements[0].Status="Camp";
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,settlerCmd,
                OkTicket("use_settler_ability","OrderUseSettlerAbility"),camp,MakeSettlerView(501,true,true))
                .Outcome==OrderOutcomeKind.Applied,"Camp-to-city native transition lost.");
            var gotoSettlerCmd = Cmd("goto_and_use_settler_ability", new() { ["armyGuid"] = "7101", ["unitGuid"] = "71", ["tileIndex"] = "54" });
            var gsMoveOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, gotoSettlerCmd, OkTicket("goto_and_use_settler_ability", "OrderGoToAndUseSettlerAbility"),
                MakeSettlerView(500, false, false, tile: 50, goTo: -1, mp: 1f), MakeSettlerView(501, false, false, tile: 52, goTo: 54, mp: 0.5f));
            Assert(gsMoveOk.Outcome == OrderOutcomeKind.PendingOrUnverified, "Do not confirm partial progress: gsMoveOk");
            var gsNoOp = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, gotoSettlerCmd, OkTicket("goto_and_use_settler_ability", "OrderGoToAndUseSettlerAbility"),
                MakeSettlerView(500, false, false, tile: 50, goTo: -1, mp: 1f), MakeSettlerView(501, false, false, tile: 50, goTo: -1, mp: 1f));
            Assert(gsNoOp.Outcome == OrderOutcomeKind.PendingOrUnverified, "Do not confirm partial progress: gsNoOp");
        });

        runTest("Arrival receipts wait for the named action after multiple steps without reissuing a command", () =>
        {
            EmpireCompleteHumanView Step(int frame,int tile,int? destination=48)
            {
                var v=BuildLiveView(frame:frame);
                v.Meta.BridgeVersion=ArenaRelease.Current;
                v.Military.OwnArmies.Add(new(){ArmyGuid=600,OwnerEmpireIndex=1,TileIndex=tile,State="Idle",
                    Column=tile%v.Meta.WorldWidth,Row=tile/v.Meta.WorldWidth,
                    GoToDestinationTileIndex=destination,GoToDestinationTurn=v.Meta.Turn,
                    OwnCondition=new(){HasGoToAction=destination.HasValue},
                    Units=[new(){UnitGuid=61,MovementRatio=0.5f,MovementRatioExact=0.5m}]});
                return v;
            }
            var before=Step(500,42,null);
            foreach (var (action,order) in new[]{("goto_and_cut_forest","OrderGoToAndCutForest"),
                ("goto_and_settle","OrderGoToAndSettle"),("goto_and_use_settler_ability","OrderGoToAndUseSettlerAbility")})
            {
                var request=Cmd(action,new(){{"armyGuid","600"},{"tileIndex","48"}});
                if (action=="goto_and_settle")request.Parameters["convertIntoCity"]="false";
                if (action=="goto_and_use_settler_ability")request.Parameters["unitGuid"]="61";
                var ticket=OkTicket(action,order);
                ticket.PostOrderResponseValue=1;
                OrderOutcomeKind Verdict(EmpireCompleteHumanView v)=>SimulationOrderToolHandler
                    .VerifySimulationStateDiffOutcome(1,request,ticket,before,v).Outcome;
                EmpireCompleteHumanView Read(EmpireCompleteHumanView start,params EmpireCompleteHumanView[] frames)
                {
                    int i=0;
                    var result=SimulationOrderToolHandler.ReadArrivalAsync(request,ticket,before,start,
                        (_,_)=>Task.FromResult(frames[i++]),()=>false,CancellationToken.None).GetAwaiter().GetResult();
                    Assert(i==frames.Length,"Stopped before the effect frame: "+action);
                    return result;
                }
                var route=Step(501,42);
                var arrived=Step(506,48,null);
                var landing=Step(507,48,null);
                var done=Step(508,48,null);
                if (action=="goto_and_cut_forest")done.Military.OwnArmies.Single().State="CuttingForest";
                else
                {
                    if (action=="goto_and_use_settler_ability")
                    {
                        landing.Military.OwnArmies.Clear();
                        done.Military.OwnArmies.Clear();
                    }
                    done.Map.ExploredHexTiles.Add(new(){TileIndex=48,Column=8,Row=2,TerritoryIndex=33,VisibilityState="LiveVisible"});
                    done.Settlements.Add(new(){SettlementGuid=9012,MainTerritoryIndex=33,TileIndex=48,Column=8,Row=2,
                        Status=action=="goto_and_settle"?"BeingSettled":"City"});
                }
                Assert(Verdict(route)==OrderOutcomeKind.PendingOrUnverified &&
                    Verdict(arrived)==OrderOutcomeKind.PendingOrUnverified &&
                    Verdict(landing)==OrderOutcomeKind.PendingOrUnverified,"Route, arrival or consumption alone credited: "+action);
                var observed=Read(route,route,Step(502,43),Step(503,44),Step(504,45),Step(505,47),arrived,landing,done);
                Assert(observed==done && Verdict(observed)==OrderOutcomeKind.Applied,"Arrival effect missed: "+action);
                var estimate=Step(501,43);estimate.Military.OwnArmies.Single().GoToDestinationTurn++;
                Assert(Verdict(estimate)==OrderOutcomeKind.PendingOrUnverified &&
                    Read(estimate,arrived,landing,done)==done,"Path counter stopped arrival checks: "+action);
                // Closing input cannot accept a snapshot from another load or seat.
                foreach(var change in new Action<EmpireCompleteHumanView>[]{
                    v=>v.Meta.LoadId+="x",v=>v.Meta.GameId+="x",v=>v.Meta.EmpireIndex++,
                    v=>v.Meta.Turn++,v=>v.Meta.SandboxFrame=500,v=>v.Meta.BridgeVersion=""}){
                    var late=Step(502,43);change(late);bool returned=false,rejected=false;
                    try{
                        SimulationOrderToolHandler.ReadArrivalAsync(request,ticket,before,route,(_,_)=>{
                            returned=true;return Task.FromResult(late);
                        },()=>returned,CancellationToken.None).GetAwaiter().GetResult();
                    }catch(InvalidDataException){rejected=true;}
                    Assert(returned && rejected,"Unbound final snapshot: "+action);
                }
                var empty=Step(501,43);var u=empty.Military.OwnArmies.Single().Units.Single();
                u.MovementRatio=0f;u.MovementRatioExact=0m;
                foreach (var stopped in new[]{empty,Step(501,43,51)})
                    Assert(Verdict(Read(stopped))==OrderOutcomeKind.PendingOrUnverified,"March should stop pending: "+action);
                ticket.ActionId="unrelated";
                Assert(Verdict(Read(done))==OrderOutcomeKind.PendingOrUnverified,"Unrelated order credited: "+action);
                ticket.ActionId=request.ActionId;
                done.Meta.LoadId="different";
                Assert(Verdict(done)==OrderOutcomeKind.PendingOrUnverified,"Other load credited: "+action);
                done.Meta.LoadId=before.Meta.LoadId;
                if (action=="goto_and_settle")
                {
                    done.Settlements.Add(done.Settlements.Single());
                    Assert(Verdict(done)==OrderOutcomeKind.PendingOrUnverified,"Duplicate site accepted.");
                }
            }
        });

        runTest("Audit18.05 A timer transition cannot confirm a player action. EndRebellion requires evidence", () =>
        {
            var before=BuildLiveView(frame:500);
            var after=BuildLiveView(frame:501);
            var retired=Cmd("stop_waiting_third_party",new(){{"battleGuid","77"}});
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,retired,
                OkTicket("stop_waiting_third_party","OrderBattleStopWaitingForThirdPartyReinforcement"),before,after)
                .Outcome!=OrderOutcomeKind.Applied,"An automatic transition was credited to a player.");
            // 3b. SignTreaty("EndRebellion")
            EmpireCompleteHumanView MakeRebView(int frame, bool pendingTreaty, string state, bool isAtWar, bool vassalRestored, string? crisisStatus = null, string? treatyStatus = null)
            {
                var v = BuildLiveView(seat: 1, frame: frame);
                if (vassalRestored) v.Diplomacy.VassalEmpireIndices.Add(2);
                var rel = new MajorDiplomaticRelationDto
                {
                    OtherEmpireIndex = 2, DiplomaticState = state, OtherIsAlive = true, IsAtWar = isAtWar,
                    ActiveAgreements = "Skirmish",
                    Conflict = crisisStatus != null || treatyStatus != null
                        ? new EmbassyConflictDto
                        {
                            ViewerEmpireIndex = 1, PartnerEmpireIndex = 2, CrisisStatus = crisisStatus ?? "None",
                            Treaty = treatyStatus != null ? new DiplomaticPropositionDto
                            {
                                Category = "EndRebellion", Status = treatyStatus, InitiatorEmpireIndex = 2, SignerEmpireIndex = 1, TurnProposed = 120
                            } : null
                        }
                        : null
                };
                if (pendingTreaty)
                {
                    rel.PendingTreatyPropositions.Add(new PendingTreatyPropositionDto
                    {
                        TreatyType = "EndRebellion", PropositionStatus = "Proposed", InitiatorEmpireIndex = 2, SignerEmpireIndex = 1, TurnProposed = 120
                    });
                }
                v.Diplomacy.MajorRelations.Add(rel);
                return v;
            }
            var rebBefore = MakeRebView(500, pendingTreaty: true, state: "War", isAtWar: true, vassalRestored: false);
            string rebReview = BilateralOrderRules.Reply(1, rebBefore.Diplomacy.MajorRelations[0], "SignTreaty");
            Assert(rebReview.Length == 64, $"Expected 64-char SHA-256 review token for EndRebellion SignTreaty, got '{rebReview}'.");
            var rebCmd = Cmd("diplomatic_action", new() { ["otherEmpireIndex"] = "2", ["action"] = "SignTreaty", ["review"] = rebReview });
            var dipTicket = OkTicket("diplomatic_action", "OrderDiplomaticAction");

            var rebEndedOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, rebCmd, dipTicket,
                rebBefore, MakeRebView(501, pendingTreaty: false, state: "VassalToLiege", isAtWar: false, vassalRestored: true));
            Assert(rebEndedOk.Outcome == OrderOutcomeKind.Applied, $"SignTreaty(EndRebellion) ending war/restoring vassal must be Applied. Got: {rebEndedOk.Outcome}");

            var rebCrisisOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, rebCmd, dipTicket,
                MakeRebView(500, true, "War", true, false, crisisStatus: "OnGoing"),
                MakeRebView(501, false, "War", true, false, crisisStatus: "None", treatyStatus: "Signed"));
            Assert(rebCrisisOk.Outcome == OrderOutcomeKind.Applied, $"SignTreaty(EndRebellion) closing crisis with Signed receipt must be Applied. Got: {rebCrisisOk.Outcome}");

            var rebNoOp = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, rebCmd, dipTicket,
                rebBefore, MakeRebView(501, pendingTreaty: false, state: "War", isAtWar: true, vassalRestored: false));
            Assert(rebNoOp.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"SignTreaty(EndRebellion) where offer vanished with zero diplomatic/war/crisis/vassal change must remain PendingOrUnverified. Got: {rebNoOp.Outcome}");
        });

        runTest("DeepR17B-4: set_assignment_policy rejects aCity==null, unchanged no-op, and contradicted policy, while accepting policy/priority updates & PatrolTests_97_Plus Workplaces reassignment", () =>
        {
            static EmpireCompleteHumanView MakePolicyView(bool live, int frame, bool includeCity, string policyName, List<string> priorityOrder, int foodWorkers, int indWorkers)
            {
                var v = live ? BuildLiveView(seat: 2, frame: frame) : BuildLegacyView(seat: 2);
                if (includeCity)
                {
                    v.Settlements.Add(new SettlementCompleteState
                    {
                        SettlementGuid = 4990UL, Name = "Tik'al", Status = "City", Population = 20f, PopulationLimit = 24f,
                        GrowthNet = foodWorkers > 4 ? 16f : -4f,
                        PopulationAssignmentPolicyName = policyName, AssignmentPolicyName = policyName,
                        WorkplacePriorityOrder = new List<string>(priorityOrder),
                        Yields = new FimsDto { Food = 100f + (foodWorkers - 4) * 10f, Industry = 365.7f - (8 - indWorkers) * 16.1f, Money = 80f, Science = 120f },
                        Workplaces = new List<WorkplaceSlotDto>
                        {
                            new() { WorkplaceType = "Food", AssignedPopulation = foodWorkers, MaxSlots = 8, GainPerPopulation = 10 },
                            new() { WorkplaceType = "Industry", AssignedPopulation = indWorkers, MaxSlots = 8, GainPerPopulation = 16 },
                            new() { WorkplaceType = "Money", AssignedPopulation = 4, MaxSlots = 4, GainPerPopulation = 10 },
                            new() { WorkplaceType = "Science", AssignedPopulation = 4, MaxSlots = 4, GainPerPopulation = 10 }
                        }
                    });
                }
                return v;
            }

            var prioCmd = Cmd("set_assignment_policy", new() { ["settlementGuid"] = "4990", ["priorityOrder"] = "Food,Industry,Science,Money" });
            var namedCmd = Cmd("set_assignment_policy", new() { ["settlementGuid"] = "4990", ["policyName"] = "Policy_Food" });

            // aCity == null -> must fail (was previously false-positive true!)
            var missingCity = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, namedCmd, OkTicket("set_assignment_policy"),
                MakePolicyView(true, 500, true, "Policy_Balanced", new(), 4, 8),
                MakePolicyView(true, 501, false, "", new(), 4, 8));
            Assert(missingCity.Outcome == OrderOutcomeKind.Failed, $"set_assignment_policy with aCity==null must fail. Got: {missingCity.Outcome}");

            // Unchanged no-op -> must fail (was previously false-positive true!)
            var noOpPolicy = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, namedCmd, OkTicket("set_assignment_policy"),
                MakePolicyView(true, 500, true, "Policy_Balanced", new(), 4, 8),
                MakePolicyView(true, 501, true, "Policy_Balanced", new(), 4, 8));
            Assert(noOpPolicy.Outcome == OrderOutcomeKind.Failed, $"set_assignment_policy unchanged no-op must fail. Got: {noOpPolicy.Outcome}");

            // Named policy actually updated (even if workers unchanged) -> Applied
            var namedOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, namedCmd, OkTicket("set_assignment_policy"),
                MakePolicyView(true, 500, true, "Policy_Balanced", new(), 4, 8),
                MakePolicyView(true, 501, true, "Policy_Food", new(), 4, 8));
            Assert(namedOk.Outcome == OrderOutcomeKind.Applied, $"set_assignment_policy matching Policy_Food change must be Applied. Got: {namedOk.Outcome}");

            // Expert priority order actually updated -> Applied
            var prioOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, prioCmd, OkTicket("set_assignment_policy"),
                MakePolicyView(true, 500, true, "Policy_Balanced", new(), 4, 8),
                MakePolicyView(true, 501, true, "", new() { "Food", "Industry", "Science", "Money" }, 4, 8));
            Assert(prioOk.Outcome == OrderOutcomeKind.Applied, $"set_assignment_policy matching WorkplacePriorityOrder must be Applied. Got: {prioOk.Outcome}");

            // PatrolTests_97_Plus parity: empty WorkplacePriorityOrder with Workplaces slot count reassignment -> Applied
            var (patrolOk, patrolMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(2, prioCmd, new GameActionResultDto { Succeeded = true },
                MakePolicyView(false, 0, true, "", new(), 4, 8),
                MakePolicyView(false, 0, true, "", new(), 6, 6));
            Assert(patrolOk && patrolMsg.Contains("Reassigned=[Food: `4->6`, Industry: `8->6`]", StringComparison.Ordinal),
                $"PatrolTests_97_Plus Workplaces reassignment parity failed. Got ok={patrolOk}, msg={patrolMsg}");
        });

        runTest("DeepR17B-5: toggle_auto_explore, ransack_tile(stop=true/false), and legacy diplomatic_action reject false positives while keeping PatrolTests parity", () =>
        {
            // 5a. toggle_auto_explore
            EmpireCompleteHumanView MakeAutoExploreView(bool live, int frame, bool includeArmy, bool? isAutoExplore)
            {
                var v = live ? BuildLiveView(seat: 0, frame: frame, width: 10, height: 10) : BuildLegacyView(seat: 0, width: 10, height: 10);
                v.Meta.WorldWrap = false;
                if (includeArmy)
                {
                    v.Military.OwnArmies.Add(new ArmyCompleteState
                    {
                        ArmyGuid = 3279UL, OwnerEmpireIndex = 0, Column = 1, Row = 1, TileIndex = 11, TerritoryIndex = 1,
                        IsAutoExplore = isAutoExplore, CanMoveOnWater = true, CanLostAtSea = true, MovementSpeed = 4f,
                        Units = new() { new() { UnitGuid = 1UL, DefinitionName = "Swordsmen", CombatStrength = 25, MovementRatio = 1f } }
                    });
                }
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 11, Column = 1, Row = 1, IsWater = false, NodeFlags = "Stoppable", Neighbors = new() { new() { Direction = "E", TileIndex = 12, Column = 2, Row = 1 } } });
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 12, Column = 2, Row = 1, IsWater = true, MovementType = "DeepWater", TerrainType = "TerrainType_Ocean", NodeFlags = "Stoppable, WaterNode", Neighbors = new() { new() { Direction = "W", TileIndex = 11, Column = 1, Row = 1 }, new() { Direction = "E", TileIndex = 13, Column = 3, Row = 1 } } });
                return v;
            }
            var aeOnCmd = Cmd("toggle_auto_explore", new() { ["armyGuid"] = "3279", ["enabled"] = "true" });
            var aeOffCmd = Cmd("toggle_auto_explore", new() { ["armyGuid"] = "3279", ["enabled"] = "false" });

            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, aeOnCmd, OkTicket("toggle_auto_explore"),
                MakeAutoExploreView(true, 500, true, false), MakeAutoExploreView(true, 501, false, false)).Outcome == OrderOutcomeKind.Failed,
                "toggle_auto_explore with aArmy==null must fail.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, aeOnCmd, OkTicket("toggle_auto_explore"),
                MakeAutoExploreView(true, 500, true, false), MakeAutoExploreView(true, 501, true, false)).Outcome == OrderOutcomeKind.Failed,
                "toggle_auto_explore with unflipped IsAutoExplore=false must fail.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, aeOnCmd, OkTicket("toggle_auto_explore"),
                MakeAutoExploreView(true, 500, true, false), MakeAutoExploreView(true, 500, true, true)).Outcome == OrderOutcomeKind.Failed,
                "toggle_auto_explore on stale live frame must fail.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, aeOnCmd, OkTicket("toggle_auto_explore"),
                MakeAutoExploreView(true, 500, true, false), MakeAutoExploreView(true, 501, true, true)).Outcome == OrderOutcomeKind.Applied,
                "toggle_auto_explore flipped false->true on fresh live frame must be Applied.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, aeOffCmd, OkTicket("toggle_auto_explore"),
                MakeAutoExploreView(true, 500, true, true), MakeAutoExploreView(true, 501, true, false)).Outcome == OrderOutcomeKind.Applied,
                "toggle_auto_explore flipped true->false on fresh live frame must be Applied.");

            // PatrolTests_54_61 parity: legacy expView, expView with IsAutoExplore=true & enabled=true
            var legacyExp = MakeAutoExploreView(false, 0, true, true);
            var (p54Ok, p54Msg) = SimulationOrderToolHandler.VerifySimulationStateDiff(0, aeOnCmd, new GameActionResultDto { Succeeded = true }, legacyExp, legacyExp);
            Assert(p54Ok && p54Msg.Contains("ZeroLandFrontiers_CanLostAtSea", StringComparison.Ordinal) && p54Msg.Contains("DeepWaterOcean=1", StringComparison.Ordinal),
                $"PatrolTests_54_61 parity failed. Got ok={p54Ok}, msg={p54Msg}");

            // 5b. ransack_tile stop="true" vs stop="false"
            EmpireCompleteHumanView MakeRansackView(bool live, int frame, bool activeRansack)
            {
                var v = live ? BuildLiveView(seat: 2, frame: frame) : BuildLegacyView(seat: 2);
                v.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = 1919UL, OwnerEmpireIndex = 2, Column = 4, Row = 3, TileIndex = 64,
                    State = activeRansack ? "Ransacking" : "Idle",
                    OvertimeRemainingTurns = activeRansack ? 3 : null
                });
                if (activeRansack)
                {
                    v.Military.ActiveRansacks.Add(new ActiveRansackDto
                    {
                        ArmyGuid = 1919UL, ArmyEmpireIndex = 2, TargetEmpireIndex = 3, TileIndex = 64, Column = 4, Row = 3,
                        TargetType = "District", DistrictDefinitionName = "Extension_Base_Food", RemainingTurns = 3, InitialDuration = 3
                    });
                }
                return v;
            }
            var rkStopCmd = Cmd("ransack_tile", new() { ["armyGuid"] = "1919", ["tileIndex"] = "64", ["stop"] = "true" });
            var rkStartCmd = Cmd("ransack_tile", new() { ["armyGuid"] = "1919", ["tileIndex"] = "64", ["stop"] = "false" });

            var rkStopOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, rkStopCmd, OkTicket("ransack_tile", "OrderRansack"),
                MakeRansackView(true, 500, true), MakeRansackView(true, 501, false));
            Assert(rkStopOk.Outcome == OrderOutcomeKind.Applied && rkStopOk.Feedback.Contains("stopped ransacking", StringComparison.Ordinal),
                $"ransack_tile(stop=true) when ransack cleared must be Applied. Got: {rkStopOk.Outcome} | {rkStopOk.Feedback}");
            var rkStopStillActive = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, rkStopCmd, OkTicket("ransack_tile", "OrderRansack"),
                MakeRansackView(true, 500, true), MakeRansackView(true, 501, true));
            Assert(rkStopStillActive.Outcome == OrderOutcomeKind.Failed,
                $"ransack_tile(stop=true) while liveRk!=null must fail (was previously inverted!). Got: {rkStopStillActive.Outcome}");
            var rkStopIdle = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, rkStopCmd, OkTicket("ransack_tile", "OrderRansack"),
                MakeRansackView(true, 500, false), MakeRansackView(true, 501, false));
            Assert(rkStopIdle.Outcome == OrderOutcomeKind.Failed,
                $"ransack_tile(stop=true) when not ransacking before must fail. Got: {rkStopIdle.Outcome}");

            // PatrolTests_194_Plus parity for stop="false"
            var (p194Ok, p194Msg) = SimulationOrderToolHandler.VerifySimulationStateDiff(2, rkStartCmd, new GameActionResultDto { Succeeded = true },
                MakeRansackView(false, 0, false), MakeRansackView(false, 0, true));
            Assert(p194Ok && p194Msg.Contains("started ransacking", StringComparison.Ordinal) && p194Msg.Contains("3/3", StringComparison.Ordinal),
                $"PatrolTests_194_Plus start-ransack parity failed. Got ok={p194Ok}, msg={p194Msg}");

            // 5c. Legacy diplomatic_action fallback: bridgeRes.Succeeded alone without state diff must NEVER claim Applied
            var legDipBefore = BuildLegacyView(seat: 1);
            legDipBefore.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 0, DiplomaticState = "Alliance", ActiveAgreements = "AllowHealingAndUpgrade, FreeTrade"
            });
            var legDipSame = BuildLegacyView(seat: 1);
            legDipSame.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 0, DiplomaticState = "Alliance", ActiveAgreements = "AllowHealingAndUpgrade, FreeTrade"
            });
            var legDipPropAfter = BuildLegacyView(seat: 1);
            legDipPropAfter.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 0, DiplomaticState = "Alliance", ActiveAgreements = "AllowHealingAndUpgrade, FreeTrade",
                PendingAgreementProposition = new DiplomaticPropositionDto { InitiatorEmpireIndex = 1, SignerEmpireIndex = 0, Category = "Military", Status = "Proposed" }
            });
            var dipCmd = Cmd("diplomatic_action", new() { ["otherEmpireIndex"] = "0", ["action"] = "ProposeMilitaryAgreement" });
            var dipNoOp = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, dipCmd, new GameActionResultDto { Succeeded = true }, legDipBefore, legDipSame);
            Assert(dipNoOp.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Legacy diplomatic_action with bridgeRes.Succeeded=true and zero state diff must NEVER claim Applied (got {dipNoOp.Outcome}).");
            var (dipPropOk, dipPropMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(1, dipCmd, new GameActionResultDto { Succeeded = true }, legDipBefore, legDipPropAfter);
            Assert(dipPropOk && dipPropMsg.Contains("OutboundProposalSent=[Category=`Military`, Status=`Proposed`", StringComparison.Ordinal),
                $"Legacy diplomatic_action with new PendingAgreementProposition must confirm Applied (PatrolTests_54_61 d397 parity). Got ok={dipPropOk}, msg={dipPropMsg}");
        });

        runTest("DeepR17B-6: Strict line caps on all owned files (<= 980, CityAndFieldUncoveredDiffVerifier <= 450) and zero LocalEmpire or diplomatic_action bridgeRes.Succeeded shortcut", () =>
        {
            string root = FindRepoRoot();
            (string RelPath, int MaxLines)[] owned =
            {
                ("src/HumankindArena.Orchestrator/Tools/Simulation/StateDiffVerifier.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/CityAndFieldUncoveredDiffVerifier.cs", 450),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/SettlementDiffVerifier.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/MilitaryDiffVerifier.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BattleOrderEvidence.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BilateralEvidence.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/SocietyAndDiplomacyDiffVerifier.cs", 980),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound17BStateDiffVerifierCoverageTests.cs", 980)
            };
            foreach (var (rel, maxLines) in owned)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing owned file: {rel}");
                int count = File.ReadAllLines(full).Length;
                Assert(count <= maxLines, $"Line cap exceeded for {rel}: {count} > {maxLines}.");
                if (!rel.EndsWith("Tests.cs", StringComparison.Ordinal))
                {
                    string src = File.ReadAllText(full);
                    Assert(!src.Contains("LocalEmpire", StringComparison.Ordinal), $"{rel} must never reference LocalEmpire.");
                }
            }

            string socSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "SocietyAndDiplomacyDiffVerifier.cs"));
            Assert(!socSrc.Contains("if (stateChanged || bridgeRes.Succeeded)", StringComparison.Ordinal),
                "SocietyAndDiplomacyDiffVerifier.cs diplomatic_action must not accept bridgeRes.Succeeded without state proof.");
        });
    }
}
