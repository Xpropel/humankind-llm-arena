using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPureMap17Tests(Action<string, Action> Run)
    {
        RunMapPaging19Tests(Run);
        Run("Panels11 an observed unclaimed cell is selectable with unknown suitability and no regional AI price",()=>
        {
            var v=FieldView();v.Meta.BridgeVersion="0.6.19";
            var a=FieldIdentity.Army(v,33);
            a.Column=a.Row=a.TileIndex=0;a.TerritoryIndex=37;a.IsLocked=false;
            var h=v.Map.ExploredHexTiles.Single(h=>h.TileIndex==0);
            h.IsWater=false;h.TerritoryIndex=37;
            var area=new TerritoryCompleteState{TerritoryIndex=37,OwnerEmpireIndex=-1,Claimed=false,IsOcean=true,
                AnyClaimableTile=null,ExploredRatio=null,SettleInfluenceCost=null};
            v.Map.ExploredTerritories=[area];
            Assert(MapIdentity.ExploredLand(v).Contains(area) && ActionAvailabilityEvaluator.EvaluateToolAvailability("found_outpost",v).IsAvailable,
                "Unknown territory suitability suppressed a real army or known land.");
            var args=new Dictionary<string,string>{{"armyId","33"},{"x","0"},{"y","0"},{"mode","direct"},{"convertIntoCity","false"}};
            var command=SimulationOrderToolHandler.TranslateToBridgeCommand("case","found_outpost",args,v).Cmd!;
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(command,v)==null,"An unknown territory price blocked the native check.");
            area.AnyClaimableTile=true;area.SettleInfluenceCost=98765f;
            Assert(!LiveMapDatabase.ExecuteMapAtlas(v,"all",null).Contains("98765"),"An unbound AI cost reached the player.");
            area.AnyClaimableTile=false;
            Assert(MapIdentity.ExploredLand(v).Contains(area),"An AI bit overruled observed land.");
            v.Meta.BridgeVersion="0.6.17";area.AnyClaimableTile=true;
            Assert(!LiveMapDatabase.ExecuteMapAtlas(v,"all",null).Contains("98765"),"Historical data restored a territory price.");
        });
        Run("Current transit directions require two live endpoints. A cloud, detection or stale edge has no road detail",()=>{
            var v=BuildBaseEra1View();v.Meta.BridgeVersion="0.6.19";v.Meta.WorldWidth=10;v.Meta.WorldHeight=10;
            v.Map.TotalWorldTiles=100;v.Map.HexTilesIncluded=true;
            var edge=new HexNeighborEdgeDto{Direction="East",TileIndex=12,Column=2,Row=1,VisibleRoadTypes=["Road","Rail"]};
            var at=new HexTileCompleteState{TileIndex=11,Column=1,Row=1,VisibilityState="LiveVisible",Neighbors=[edge]};
            var other=new HexTileCompleteState{TileIndex=12,Column=2,Row=1,VisibilityState="LiveVisible",Neighbors=[]};
            v.Map.ExploredHexTiles=[at,other];
            bool Safe()=>ViewerMapProjection.SafeTerrainEdges(v,v.Map.ExploredHexTiles.Select(t=>t.TileIndex).ToHashSet(),true);
            string Show()=>LiveMapDatabase.ExecuteMapHex(v,1,1,null,null,1);
            Assert(Safe() && Show().Contains("East:(2,1)[TRANSIT=Road+Rail]"),"A native road direction vanished.");
            other.VisibilityState="Detected";Assert(!Safe() && !Show().Contains("TRANSIT="),"Only detected.");
            other.VisibilityState="LiveVisible";at.VisibilityState="ExploredFogged";
            Assert(!Safe() && !Show().Contains("TRANSIT="),"Stale origin.");
            at.VisibilityState="LiveVisible";edge.Direction=null;Assert(!Safe(),"Direction missing.");
            edge.Direction="East";v.Map.ExploredHexTiles.Remove(other);edge.VisibleRoadTypes=[];
            Assert(!Safe() && !Show().Contains("TRANSIT="),"A negative road observation reached the cloud.");
            edge.VisibleRoadTypes=null;Assert(Safe(),"An unknown edge was rejected.");
        });
        RunPureTactical17Tests(Run);
        RunPureStrike17Tests(Run);
        Run("Audit19 Downstream flow and its reverse require two explored endpoints, never an AI-only or route flag",()=>{
            var v=BuildBaseEra1View();v.Meta.BridgeVersion="0.6.19";v.Meta.WorldWidth=10;v.Meta.WorldHeight=10;
            v.Map.TotalWorldTiles=100;v.Map.HexTilesIncluded=true;
            var down=new HexNeighborEdgeDto{Direction="East",TileIndex=12,Column=2,Row=1,FlowsToNeighbour=true,HasRidge=false};
            var back=new HexNeighborEdgeDto{Direction="West",TileIndex=11,Column=1,Row=1};
            var source=new HexTileCompleteState{TileIndex=11,Column=1,Row=1,HasRiver=true,VisibilityState="LiveVisible",Neighbors=[down]};
            var sink=new HexTileCompleteState{TileIndex=12,Column=2,Row=1,HasRiver=false,VisibilityState="ExploredFogged",Neighbors=[back]};
            v.Map.ExploredHexTiles=[source,sink];
            bool Safe()=>ViewerMapProjection.SafeTerrainEdges(v,v.Map.ExploredHexTiles.Select(t=>t.TileIndex).ToHashSet(),true);
            string Panel()=>LiveMapDatabase.ExecuteMapHex(v,1,1,null,null,1);
            Assert(Safe() && Panel().Contains("East:(2,1)[DOWNSTREAM]") && Panel().Contains("West:(1,1)[UPSTREAM]"),
                "A known mouth must preserve the upstream edge even when the sink is fogged or has no river.");
            down.IsExploitable=false;Assert(!Safe(),"A debug false bit can locate hidden spawn cells.");down.IsExploitable=null;
            down.CrossesRiver=true;Assert(!Safe(),"Unit-specific transition injected as terrain.");down.CrossesRiver=null;
            down.RiverDownstreamMask=7;Assert(!Safe(),"Static encoding mask presented as data.");down.RiverDownstreamMask=null;
            source.Neighbors.Add(down);Assert(!Safe(),"Ambiguous downstream.");source.Neighbors.RemoveAt(1);
            down.Column=4;Assert(!Safe(),"Mismatched coordinate.");down.Column=2;
            v.Map.ExploredHexTiles.Remove(sink);
            Assert(!Safe() && !Panel().Contains("East:(2,1)[DOWNSTREAM]"),"Flow disclosed a cloud neighbor.");
            down.FlowsToNeighbour=null;Assert(!Safe(),"False ridge bit leaked into cloud.");
            down.HasRidge=null;Assert(Safe(),"Geometry-only edge must survive.");
        });
        Run("Tile zero cannot inherit a resource from an unused deposit pool slot", () =>
        {
            const string root="src/HumankindLLMBridge/Extractors/";
            var observed=V065Code(root+"ObservedDepositState.cs");
            var terrain=V065Code(root+"MapAndSettlementExtractor.cs");
            var world=V065Code(root+"StateExtractorCore.cs");
            var options=V065Code(root+"DepositFacts.cs");
            Assert(observed.Contains("deposit.TileIndex!=tile") && observed.Contains("here.ResourceDeposits") &&
                observed.Contains("found || row.Resource!=deposit.Resource") && observed.Contains("live || own") &&
                observed.Contains("tile<0") && !observed.Contains("tile<=0") &&
                world.Contains("int bound=BoundDeposit(worldSnap,t)") && terrain.Contains("int depIdxForPlayer=SeatDeposit") &&
                options.Contains("SeatDeposit(worldSnap,viewerEmpire,deposit.TileIndex,gameSnap.IsPositionVisibleFor"),
                "Deposit selection no longer checks both map identity and live improvements.");
            var edges=V065Code(root+"MapAndSettlementLiveDataHelpers.cs");
            Assert(!edges.Contains("ComputeCrossesRiver(") && !edges.Contains("HexDirectionLabels") &&
                edges.Contains("GetTileIndexNeighbour(selfTileIndex,direction)") && edges.Contains("FlowsToNeighbour"),
                "Map data cannot supply a fixed pathfinder crossing.");
        });
        Run("Military orders release snapshot locks before live checks and rebind the submitted roster", () =>
        {
            const string root="src/HumankindLLMBridge/Orders/";
            var core=V065Code(root+"OrderExecutorCore.cs");
            var military=V065Code(root+"MilitaryAndCombatOrders.cs");
            var overlay=V065Code(root+"MovementOverlay.cs");
            var ownership=V065Code(root+"OrderExecutor.Ownership.cs");
            Assert(core.Contains("insideOrderCheck || MainThreadWork.IsInsideDispatchedWork ? 0 : 500") &&
                core.Contains("if (!taken || !ReferenceEquals(mutex,SandboxAccess.GetAiApiMutex()))") &&
                core.Contains("CheckUnavailable(!taken);") &&
                core.Contains("finally { insideOrderCheck=false; checkIssue=null; }"), "An active game-thread dispatch can wait for a stale AI frame.");
            int release=ownership.IndexOf("Monitor.Exit(mutex)",StringComparison.Ordinal);
            Assert(release>=0 && ownership.IndexOf("return VerifyPendingOwnGuidsOnMainThread(",StringComparison.Ordinal)>release,
                "Ownership resolution waited for the game while holding the API mutex.");
            Assert(military.Contains("MainThreadWork.TryRun(()=>resolved=CurrentMilitaryActor") &&
                military.Contains("stillCurrent:CurrentAttack") &&
                military.Contains("SameArmySelection(empireIndex,srcGuid,origin,unitGuids)") &&
                military.Contains("CurrentMilitaryActor(empireIndex,dstGuid,other)") &&
                overlay.Contains("MainThreadWork.TryRun(()=>current=SameArmy()"),
                "An attack, transfer or movement recheck bypassed the current selection.");
        });

        Run("Map observations distinguish a zero quote and an unavailable reading on the wire", () =>
        {
            var unknown = new TerritoryCompleteState();
            var free = new TerritoryCompleteState { SettleInfluenceCost = 0f, StealTerritoryCost = 0f };
            var data = JsonSerializer.SerializeToElement(new[] { unknown, free });
            Assert(data[0].GetProperty("SettleInfluenceCost").ValueKind == JsonValueKind.Null &&
                   data[1].GetProperty("SettleInfluenceCost").GetSingle() == 0 &&
                   data[1].GetProperty("StealTerritoryCost").GetSingle() == 0, "Missing and free quotes were conflated.");
            var e = new HexNeighborEdgeDto();
            Assert(e.IsExploitable == null && e.HasRidge == null && e.CrossesRiver == null &&
                e.RiverDownstreamMask == null, "An unreadable edge acquired terrain details.");
            var fog = new HexTileCompleteState { MovementCost = 0, NodeFlags = "Stoppable, MovingOnRoad" };
            ViewerMapProjection.HideUnobservedImprovements(fog,"Stoppable");
            Assert(fog.MovementCost == null && !fog.NodeFlags.Contains("MovingOnRoad"), "A road was observable through fog.");
            Assert(!JsonSerializer.SerializeToElement(fog).TryGetProperty("Outpost7HexSumFims", out _),
                "Synthetic placement value was reintroduced.");
            var v = TacticalView(0);
            var row = new CuriosityDto { IsVisible = true, TileIndex = 0, CollectibleType = "Test" };
            v.Map.ExploredHexTiles[0].CollectibleIndex = row.CollectibleIndex = 0;
            v.Map.VisibleCollectibles.Add(row);
            Assert(row.IsAvailableToCollect == null && LiveMapDatabase.GetActionableVisibleCuriosities(v).Count == 0,
                "An unverified curiosity became actionable.");
            row.IsAvailableToCollect = true;
            Assert(LiveMapDatabase.GetActionableVisibleCuriosities(v).Single() == row, "A verified curiosity vanished.");
        });

        Run("An explicit crisis and current effect survive a conflicting numeric threshold", () =>
        {
            var v = TacticalView();
            v.Economy.PublicOrderCrisisThreshold = 30;
            v.Economy.PublicOrderEcstaticThreshold = 90;
            var s = new SettlementCompleteState { Status = "City", StabilityCurrent = 92, StabilityTarget = 4,
                CurrentPublicOrderState = "Unrest", TargetPublicOrderState = "Contentment",
                PublicOrderEffectDefinitionName = "CurrentEffect", IsInCrisis = true };
            v.Settlements.Add(s);
            Assert(EnginePanelInspector.ResolveCurrentPublicOrderState(s, v) == "Unrest" &&
                EnginePanelInspector.ResolveTargetPublicOrderState(s, v) == "Contentment" &&
                EnginePanelInspector.IsSettlementInUnrest(s, v) && EnginePanelInspector.SettlementIndex(v).Contains("CurrentEffect"),
                "Engine state was replaced by a percentage calculation.");
            s.IsInCrisis = false;
            Assert(!EnginePanelInspector.IsSettlementInUnrest(s, v), "A real false crisis flag must survive.");
        });

        Run("Player battle slots are independent of the hidden native pool and preserve engine readiness", () =>
        {
            string Observe(int pool)
            {
                var v = TacticalView(1);
                var b = v.Military.ActiveBattles[0];
                b.NativeBattleIndex = pool;
                b.CanHumanInstantResolve = true;
                b.Report.CanHumanInstantResolve = false;
                b.ViewerTurn.RequireManualBattles = true;
                b.ViewerTurn.AutoDeploy = false;
                b.AttackerConfirmationReady = false;
                b.DefenderConfirmationReady = true;
                b.ViewerTurn.VisibleReinforcementEdges = new() { 0, 3 };
                v.Military.OwnArmies.Add(new() { OwnerEmpireIndex = 1, ArmyGuid = 39, NativeBattleIndex = pool });
                v.Military.ActiveSieges.Add(new() { BesiegerEmpireIndex = 1, DefenderEmpireIndex = 2, BattleGuid = 99,
                    ViewerRole = "Besieger", TileIndex = 1, Column = 1, Row = 0, NativeBattleIndex = pool });
                v.Military.ActiveBattles.Insert(0, new() { NativeBattleIndex = pool - 1, BattleGuid = 991,
                    AttackerEmpireIndex = 2, DefenderEmpireIndex = 3, BattleState = "Confirmation" });
                BattlefieldVisibility.Project(v);
                Assert(b.ViewerBattleSlot == 0 && b.NativeBattleIndex == null &&
                    v.Military.OwnArmies[0].ViewerBattleSlot == 0 && v.Military.OwnArmies[0].NativeBattleIndex == null &&
                    v.Military.ActiveSieges[0].ViewerBattleSlot == 0 && v.Military.ActiveSieges[0].NativeBattleIndex == null &&
                    b.AttackerConfirmationReady == false && b.DefenderConfirmationReady == null &&
                    b.CanHumanInstantResolve == true && b.Report.CanHumanInstantResolve == false &&
                    b.ViewerTurn.AutoDeploy == false && b.ViewerTurn.VisibleReinforcementEdges.SequenceEqual(new[] { 0 }) &&
                    BattleScope.IsSafe(v, new() { 0, 1, 2 }), "Battle handles or native fields changed.");
                string json = JsonSerializer.Serialize(v.Military);
                b.NativeBattleIndex = pool;
                Assert(!BattleScope.IsSafe(v, new() { 0, 1, 2 }), "Native battle identifier crossed the player boundary.");
                return json;
            }
            Assert(Observe(4) == Observe(274), "The visible player snapshot depends on hidden battles.");
        });

        Run("Native withdrawal, AI control and deployment are bound to one seat, turn and role", () =>
        {
            var v = TacticalView(1);
            var b = v.Military.ActiveBattles.Single();
            b.ViewerTurn.RequireManualBattles = true;
            BattleViewerProjection.BindWithdrawalOptions(b, 1, false, null);
            Assert(b.ViewerTurn.CanRetreatNow == false && b.ViewerTurn.CanSurrenderNow == null, "Unknown and denied conflated.");
            b.ViewerTurn.BattleState = "Deployment";
            BattleViewerProjection.BindWithdrawalOptions(b, 1, true, true);
            Assert(b.ViewerTurn.CanRetreatNow == null && b.ViewerTurn.CanSurrenderNow == null, "Stale verdict was used.");
            b.ViewerTurn.BattleState = b.BattleState;
            var args = new Dictionary<string, string> { ["battleGuid"] = "99" };
            string? Check(string action) => SimulationOrderToolHandler.ValidateBattleActionPreflight(v, args, action);
            foreach (string action in new[] { "set_battle_ai_control", "set_battle_auto_deploy" })
            {
                args.Remove("enabled");
                Assert(Check(action) != null, "Missing switch silently enabled automation.");
                args["enabled"] = "true";
                Assert(Check(action) != null, "Automation enabled at a manual-only seat.");
                args["enabled"] = "false";
                Assert(Check(action) == null, "Disabling automation was rejected.");
            }
            args.Remove("enabled");
            Assert(Check("battle_surrender") != null, "Field battle surrender accepted.");
            b.BattleState = b.ViewerTurn.BattleState = "Siege";
            Assert(Check("battle_surrender") != null, "Attacker surrender accepted.");
            b.AttackerEmpireIndex = 2;
            b.DefenderEmpireIndex = 1;
            b.ViewerTurn.ViewerRole = "Defender";
            Assert(Check("battle_surrender") == null, "Siege defender blocked before engine validation.");
        });

        Run("The Bridge strips private army and squadron data without manufacturing zeroes", () =>
        {
            string Observe(bool command, float amount)
            {
                var foreign = new ArmyCompleteState
                {
                    ArmyGuid = 102, OwnerEmpireIndex = 2, Name = "Formation", CombatStrength = 8,
                    IsLocked = command, State = command ? "Defending" : "Attacking", IsAutoExplore = command,
                    IsInvisible = command, HealCost = amount, UpgradeTotalCost = amount,
                    OvertimeRemainingTurns = 7, OvertimeTurnsEstimatedAtStart = 11, GoToDestinationTileIndex = 0,
                    IsLostAtSea = command, Upkeep = amount, StealthValue = amount, NomadicGrowthStock = amount,
                    Units = { new() { UnitGuid = 9001, HealthRatio = 1f, Experience = amount, VeterancyLevel = amount,
                        MovementRatio = amount, UpgradeCost = amount, CanUpgradeNow = command, CanHealNow = command,
                        Operations = new() { StrikeRadius = amount }, OwnAbilityTags = new() { "Agent" } } }
                };
                HumankindLLMBridge.ForeignArmyDesensitizer.Sanitize(foreign);
                var unit = foreign.Units.Single();
                Assert(foreign.State == null && foreign.IsLocked == null && foreign.GoToDestinationTileIndex == null &&
                    foreign.Upkeep == null && foreign.NomadicGrowthStock == null && foreign.IsLostAtSea == null &&
                    !unit.HasMovementReading() && unit.UnitGuid == null && unit.Experience == null &&
                    unit.Operations == null && unit.OwnAbilityTags == null && unit.CanUpgradeNow == null &&
                    unit.HealthRatio == 1f && foreign.CombatStrength == 8, "Private data survived or public data vanished.");
                var air = new SquadronCompleteState { IsLockedByBattle = command, MovementRatio = amount,
                    IsLockedByAirStrike = command, Upkeep = amount, Units = { new() { UnitGuid = 92, MovementRatio = amount } } };
                HumankindLLMBridge.ForeignArmyDesensitizer.Sanitize(air);
                Assert(air.IsLockedByBattle == null && air.IsLockedByAirStrike == null && air.MovementRatio == null &&
                    !air.Units.Single().HasMovementReading(), "An air operation disclosed private state.");
                return JsonSerializer.Serialize(new { foreign, air });
            }
            Assert(Observe(false, 0f) == Observe(true, 1f), "A private change altered an opponent's wire snapshot.");
        });

        Run("Player boundary rejects private foreign state even when a value is zero or false", () =>
        {
            var v = TacticalView(1);
            var army = new ArmyCompleteState { OwnerEmpireIndex = 2, ArmyGuid = 59, TileIndex = 1, Column = 1, Units = { new() } };
            var air = new SquadronCompleteState { OwnerEmpireIndex = 2, SquadronGuid = 92, TileIndex = 2, Column = 2, Units = { new() } };
            v.Military.VisibleForeignArmies.Add(army);
            v.Military.VisibleForeignSquadrons.Add(air);
            bool Safe() => PlayerViewBoundary.HasSafeOperations(v, new() { 0, 1, 2 });
            var unit = army.Units.Single();
            foreach (Action leak in new Action[]
            {
                () => army.IsLocked = false, () => army.Upkeep = 0, () => army.GoToDestinationTileIndex = 0,
                () => army.UpkeepExact = 0m, () => unit.UpkeepExact = 0m, () => unit.MovementRatioExact = 0m,
                () => air.UpkeepExact = 0m, () => air.MovementRatioExact = 0m, () => air.Units[0].UpkeepExact = 0m,
                () => army.OvertimeTurnsEstimatedAtStart = 0, () => army.UpgradeCandidateUnitCount = 0,
                () => army.IsLostAtSeaFatal = false, () => army.Flags = "Investigate", () => army.HealCostExact = 0,
                () => unit.UnitGuid = 0, () => unit.MovementRatio = 0, () => unit.IsPatrolling = false,
                () => unit.Experience = 0, () => unit.UpgradeRequirementsFor = "Research",
                () => unit.HealCostKnown = false, () => unit.HealResourcesMet = false, () => unit.UpgradeCostExact = 0,
                () => air.OwnRosterVerified = false, () => air.MovementRatio = 0, () => air.OwnCarrierArmyGuid = 0,
                () => air.IsLockedByAirStrike = false, () => air.Units[0].CanUpgradeNow = false
            })
            {
                HumankindLLMBridge.ForeignArmyDesensitizer.Sanitize(army);
                HumankindLLMBridge.ForeignArmyDesensitizer.Sanitize(air);
                Assert(Safe(), "Sanitized visible rows failed the host check.");
                leak();
                Assert(!Safe(), "A private foreign field passed the host check.");
            }
        });

        Run("Every own-only squadron member is erased on export and refused after transport", () =>
        {
            var v=TacticalView(1);
            var air=new SquadronCompleteState{OwnerEmpireIndex=2,SquadronGuid=92,TileIndex=2,Column=2,Units={new()}};
            v.Military.VisibleForeignSquadrons.Add(air);
            bool Safe()=>PlayerViewBoundary.HasSafeOperations(v,new(){0,1,2});
            Assert(Safe(),"A clean visible foreign squadron was lost.");
            foreach (var p in typeof(SquadronCompleteState).GetProperties()
                .Where(p=>p.Name.StartsWith("Own",StringComparison.Ordinal) && p.Name!=nameof(SquadronCompleteState.OwnerEmpireIndex)))
            {
                var type=Nullable.GetUnderlyingType(p.PropertyType)??p.PropertyType;
                object? value=type==typeof(string)?"":Activator.CreateInstance(type);
                Assert(value!=null,"Need a sample for "+p.Name);
                p.SetValue(air,value);
                Assert(!Safe(),"Foreign air data accepted by host "+p.Name);
                HumankindLLMBridge.ForeignArmyDesensitizer.Sanitize(air);
                Assert(p.GetValue(air)==null && air.OwnerEmpireIndex==2 && Safe(),"Foreign air data survived "+p.Name);
            }
        });

        Run("Battle preview distinguishes an initialized empty defense from an unreadable roster", () =>
        {
            var g=new BattleGroupPreviewDto();
            PreviewVisibility.FinishGroup(g,0,0,0,0m);
            Assert(g.MainCombatStrength==0 && g.MainCombatStrengthExact==0 && g.UnitCount==0,
                "An initialized empty defender lost its genuine zero.");
            foreach(var count in new int?[]{ null,-1,5 })
            {
                PreviewVisibility.FinishGroup(g,count,0,0,0m);
                Assert(g.MainCombatStrength==null && g.MainCombatStrengthExact==null && g.UnitCount==null,
                    "A missing or invalid roster was announced as empty.");
            }
            PreviewVisibility.FinishGroup(g,1,1,23,23m);
            Assert(g.MainCombatStrength==null && g.UnitCount==0,"A filtered combatant contributed to total strength.");
        });

        Run("A hidden reinforcement cannot change preview totals, slot numbers or visible positions", () =>
        {
            var v=FieldView();
            var seat=v.Meta.EmpireIndex;
            var request=new BattlePreviewRequestDto { ArmyGuid=33,TargetArmyGuid=500,ExpectedGameId=v.Meta.GameId,
                ExpectedLoadId=v.Meta.LoadId,ExpectedTurn=v.Meta.Turn };
            var answer=new BattlePreviewDto
            {
                ViewerEmpireIndex=seat, AttackerEmpireIndex=seat, AttackerArmyGuid=33, AttackerTileIndex=0,
                AttackerPositionTileIndex=0, Turn=v.Meta.Turn, GameId=v.Meta.GameId, LoadId=v.Meta.LoadId,
                DefenderGuid=500, DefenderEmpireIndex=2, DefenderKind="Army", BattleTileIndex=2, BattleColumn=2, BattleRow=0,
                EngineValid=true, IsValid=true, IsFinished=false, Succeeded=true, ResultFrame=v.Meta.SandboxFrame,
                RequestStatus="Completed", Attacker=new(){ EmpireIndex=seat }, Defender=new(){ EmpireIndex=2 }
            };
            bool Safe()=>PlayerViewBoundary.VisibleBattlePreview(v,request,answer);
            var group=answer.Defender;
            string Observe(int hidden)
            {
                group.ReinforcementCombatStrength=hidden;
                group.MainArmyInfoIndex=hidden+2;
                group.ReinforcementArmyInfoIndexes.Add(hidden+4);
                PreviewVisibility.FinishGroup(group,0,0,0,0);
                Assert(Safe(),"A valid visible preview was rejected.");
                return JsonSerializer.Serialize(answer)+"\n"+
                    InspectionAndMetaToolHandler.FormatBattlePreviewResult(v,v.Military.OwnArmies.Single(),answer,33);
            }
            Assert(Observe(0)==Observe(987) && Observe(0).Contains("VisibleReinforcementStr=`0`"),
                "Hidden reinforcement strength changed the response.");
            group.ReinforcementCombatStrength=0;
            Assert(!Safe(),"An unscoped aggregate reached the host.");
            group.ReinforcementCombatStrength=null;
            v.Military.VisibleForeignArmies.Add(new(){ArmyGuid=601,TileIndex=1,Column=1,OwnerEmpireIndex=2});
            group.ReinforcementArmies.Add(new(){ArmyGuid=601,EmpireIndex=2,TileIndex=1,Column=1,Row=0,
                IsVisibleToViewer=true,CombatStrengthExact=17777.351m});
            Assert(Observe(0)==Observe(888) && Observe(0).Contains("VisibleReinforcementStr=`17777.351`"),
                "The visible total did not follow just the visible army.");
            group.ReinforcementArmies[0].CombatStrengthExact=null;
            Assert(Observe(0).Contains("VisibleReinforcementStr=`unknown`"),"An unreadable strength was counted as zero.");
            var actor=new BattlePreviewUnitDto { ArmyGuid=33,EmpireIndex=seat,UnitGuid=31,UnitDefinitionName="Scout",
                TileIndex=0,Column=0,Row=0,IsVisibleToViewer=true };
            answer.Attacker.Units.Add(actor);
            Assert(Safe(),"Own roster binding failed.");
            actor.TileIndex=actor.Column=3;
            Assert(!Safe(),"Projected friendly placement disclosed a fogged position.");
            actor.TileIndex=actor.Column=0;
            actor.UnitGuid=55;
            Assert(!Safe(),"A different unit identity was attached to the requested actor.");
            actor.UnitGuid=31;
            group.ReinforcementArmies[0].Column=2;
            Assert(!Safe(),"A second coordinate bypassed the visible tile check.");
        });

        Run("Map handles require a currently visible matching land or air formation at that location", () =>
        {
            var v = FieldView();
            var m = v.Military;
            var t = v.Map.ExploredHexTiles[2];
            var area = new TerritoryCompleteState { TerritoryIndex = 7, VisibleArmyGuids = { 500 } };
            v.Map.ExploredTerritories.Add(area);
            t.TerritoryIndex = m.VisibleForeignArmies.Single().TerritoryIndex = 7;
            t.VisibleSquadronGuid = 711;
            m.VisibleForeignSquadrons.Add(new() { OwnerEmpireIndex = 2, TileIndex = 2, Column = 2, SquadronGuid = 711 });
            bool Safe() => PlayerViewBoundary.HasSafeOperations(v, new() { 0, 1, 2 });
            Assert(Safe(), "Matching references were lost.");
            t.VisibleSquadronGuid = 700;
            Assert(!Safe(), "A squadron on another tile was accepted.");
            t.VisibleSquadronGuid = 711;
            area.VisibleArmyGuids.Add(32);
            Assert(!Safe(), "An unobserved terrain contact was accepted.");
            ViewerArmyProjection.Refresh(v, 1);
            Assert(Safe() && area.VisibleArmyGuids.Single() == 500, "Unknown reference survived projection.");
            m.VisibleForeignArmies.Clear();
            Assert(!Safe(), "A stale battle contact survived solely via a hex.");
            t.VisibilityState = "ExploredFogged";
            ViewerArmyProjection.Refresh(v, 1);
            Assert(t.VisibleSquadronGuid == 0 && t.VisibleArmyGuid == 0 && m.VisibleForeignSquadrons.Count == 0 &&
                area.VisibleArmyGuids.Count == 0 && Safe(), "Lost vision left a target index or a foreign squadron.");
        });

        Run("An ordinary extension never proves a deposit is extracted and a missing extractor reading stays unknown", () =>
        {
            var v = TacticalView(1);
            v.Economy.Resources.Add(new() { Name = "Strategic01", MapResourceName = "Resource01", HasAppeared = true, IsDiscovered = true });
            var hex = v.Map.ExploredHexTiles[0];
            hex.ResourceDepositIndex = 37;
            hex.ResourceDepositName = "Resource01";
            hex.TerritoryIndex = 42;
            hex.DistrictName = "Extension_PublicBuilding";
            v.Settlements.Add(new() { MainTerritoryIndex = 42, Districts = { new() { TileIndex = 0, DistrictType = "Extension" } } });
            var d = new ResourceDepositDto { TileIndex = 0, Column = 0, Row = 0, TerritoryIndex = 42,
                DepositIndex = 37, OwnerEmpireIndex = 1, ResourceName = "Resource01", DepositState = "Disrupted" };
            v.Map.ExploredTerritories.Add(new() { TerritoryIndex = 42, OwnerEmpireIndex = 1, ExploredResourceDeposits = { d } });
            string Pins() => LiveMapDatabase.ExecuteMapPins(v, "deposits", null);
            Assert(JsonSerializer.SerializeToElement(d).GetProperty("HasExtractor").ValueKind == JsonValueKind.Null &&
                Pins().Contains("Unknown (no extractor reading)") && Pins().Contains("Disrupted") &&
                !PowerInvestorRules.Observed(v, d), "No reading became an unbuilt or built deposit.");
            d.ExtractorStateKnown = true;
            Assert(!PowerInvestorRules.Observed(v, d), "An unsupported known marker replaced the actual reading.");
            d.HasExtractor = false;
            Assert(JsonSerializer.SerializeToElement(d).GetProperty("HasExtractor").ValueKind == JsonValueKind.False &&
                Pins().Contains("UNBUILT") && PowerInvestorRules.Observed(v, d), "An ordinary extension replaced a true false.");
            d.HasExtractor = true;
            Assert(Pins().Contains("Extractor=`BUILT`") && PowerInvestorRules.Observed(v, d), "The extractor vanished.");
            v.Map.ExploredTerritories[0].OwnerEmpireIndex = d.OwnerEmpireIndex = 2;
            hex.VisibilityState = "Detected";
            Assert(Pins().Contains("Unknown (fog)") && !Pins().Contains("Disrupted") && !PowerInvestorRules.Observed(v, d),
                "A previous improvement remained visible in fog.");
        });

        Run("A missing unit identity stays null across serialization while zero movement stays known", () =>
        {
            var rows = new[] { new UnitCompleteState(), new UnitCompleteState { UnitGuid = 12, MovementRatio = 0f,
                Experience = 0f, VeterancyLevel = 0f, UpgradeCost = 0f, CanHealNow = false } };
            var data = JsonSerializer.SerializeToElement(rows);
            foreach (string field in new[] { "UnitGuid", "MovementRatio", "Experience", "VeterancyLevel", "UpgradeCost", "CanHealNow" })
                Assert(data[0].GetProperty(field).ValueKind == JsonValueKind.Null, field + " acquired a fabricated default.");
            Assert(ViewerUnitFacts.Number(2000001f)=="2000001" && ViewerUnitFacts.Number(float.NaN)=="Unknown",
                "A valid high experience value was removed by a display cap.");
            var copy = JsonSerializer.Deserialize<UnitCompleteState[]>(data)!;
            Assert(!copy[0].HasMovementReading() && copy[1].HasMovementReading() && copy[1].MovementRatio == 0 &&
                copy[1].CanHealNow == false && copy[1].UpgradeCost == 0 && copy[1].Experience == 0,
                "A true zero or false was erased by serialization.");
        });
    }
}
