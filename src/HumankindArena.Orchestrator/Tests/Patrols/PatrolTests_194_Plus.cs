using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPatrolTests_194_Plus(Action<string, Action> Run)
    {
        Run("194. Patrol #111 (FB#77-#80): Empty-Roster army_transfer Reason, Adjacent City/MainBorough Siege Attack Unblock, Sanitizer No-Hijack, Siege Diff Verification & Wartime/Urban map_route Parity", () =>
        {
            // (a) FB#77: When OwnArmies is empty (or all locked), army_transfer reports NoUnlockedArmy
            // (consistent with army_upkeep), rather than misleading SingleUnitSingleArmyCannotSplitOrMerge!
            var emptyMilView = BuildBaseEra1View();
            emptyMilView.Military.OwnArmies.Clear();
            var emptyTransfer = ActionAvailabilityEvaluator.EvaluateToolAvailability("army_transfer", emptyMilView);
            var emptyUpkeep = ActionAvailabilityEvaluator.EvaluateToolAvailability("army_upkeep", emptyMilView);
            Assert(!emptyTransfer.IsAvailable &&
                   emptyTransfer.Reason == "NoUnlockedArmy" &&
                   emptyUpkeep.Reason == "NoUnlockedArmy",
                $"FB#77 empty OwnArmies must emit NoUnlockedArmy for both army_transfer and army_upkeep. Got army_transfer={emptyTransfer.Reason}, army_upkeep={emptyUpkeep.Reason}");

            // Single unlocked 1-unit army still emits SingleUnitSingleArmyCannotSplitOrMerge
            emptyMilView.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 3001UL, Column = 10, Row = 10, TileIndex = 10 * 76 + 10, IsLocked = false,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 3002UL, MovementRatio = 1f } }
            });
            var singleTransfer = ActionAvailabilityEvaluator.EvaluateToolAvailability("army_transfer", emptyMilView);
            Assert(!singleTransfer.IsAvailable &&
                   singleTransfer.Reason == "SingleUnitSingleArmyCannotSplitOrMerge",
                $"FB#77 single unlocked 1-unit army must still report SingleUnitSingleArmyCannotSplitOrMerge. Got: {singleTransfer.Reason}");

            // (b) FB#78: City / MainBorough / District siege attack unblock & anti-hijack sanitizer
            var siegeView = BuildBaseEra1View();
            siegeView.Meta.EmpireIndex = 0;
            siegeView.Meta.WorldWidth = 76;
            siegeView.Meta.WorldHeight = 46;
            siegeView.Meta.WorldWrap = true;
            siegeView.Diplomacy.NumberOfWars = 1;
            siegeView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1, OtherEmpireName = "Carthage", DiplomaticState = "War", IsAtWar = true
            });
            siegeView.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 2000UL, Column = 24, Row = 10, TileIndex = 10 * 76 + 24, MovementSpeed = 4f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 2001UL, MovementRatio = 1f } }
            });
            // Distant enemy army standing at City Center (26,11) — NOT on (24,11)!
            siegeView.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 1576UL, OwnerEmpireIndex = 1, Column = 26, Row = 11, TileIndex = 11 * 76 + 26, CombatStrength = 28f
            });
            siegeView.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 38, Name = "Shama", OwnerEmpireIndex = 1,
                SettlementGuid = 827UL, SettlementName = "Babylon", SettlementStatus = "City"
            });
            siegeView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 10 * 76 + 24, Column = 24, Row = 10, TerritoryIndex = 38, TerrainType = "TerrainType_Forest", VisibilityState = "LiveVisible", NodeFlags = "CanGoThrough, Stoppable" },
                new() { TileIndex = 11 * 76 + 24, Column = 24, Row = 11, TerritoryIndex = 38, TerrainType = "TerrainType_Forest", DistrictName = "Extension_Base_Industry", VisibilityState = "LiveVisible", NodeFlags = "CanGoThrough, Stoppable" },
                new() { TileIndex = 11 * 76 + 25, Column = 25, Row = 11, TerritoryIndex = 38, TerrainType = "TerrainType_Forest", DistrictName = "Extension_Base_Industry", VisibilityState = "ExploredFogged", NodeFlags = "CanGoThrough, Stoppable" },
                new() { TileIndex = 11 * 76 + 26, Column = 26, Row = 11, TerritoryIndex = 38, TerrainType = "TerrainType_WoodLand", DistrictName = "Extension_Base_CityCenter", VisibilityState = "LiveVisible", NodeFlags = "CanGoThrough, Stoppable" }
            };

            // (b.1) attack(armyId=2000, targetId=962) MainBorough GUID at war translates cleanly (NO TargetNotVisible!)
            siegeView.Map.HexTilesIncluded=true;siegeView.Meta.BridgeVersion="0.6.17";siegeView.Meta.GameId="siege";siegeView.Meta.LoadId="live";siegeView.Meta.SandboxFrame=1;
            siegeView.Military.OwnArmies.Single(a=>a.ArmyGuid==2000).OwnerEmpireIndex=0;
            (string? Error,GameActionCommandDto? Cmd) Attack(string? target,string? row)
            {
                var a=new Dictionary<string,string>{{"armyId","2000"},{"mode","direct"},{"useInstantResolve","false"}};
                if (target!=null)a["targetId"]=target;
                if (row!=null){a["x"]=row;a["y"]="11";}
                return SimulationOrderToolHandler.TranslateToBridgeCommand("call_mb","attack",a,siegeView);
            }
            var (mbErr,mbCmd)=Attack("962","24");
            Assert(mbErr==null && mbCmd?.ActionType=="create_battle" && mbCmd.Parameters["targetGuid"]=="962",
                $"Attack must name the district. {mbErr}");
            var (mbSanitized,_)=CommandPreFlightSanitizer.SanitizeBatch(siegeView,[mbCmd!]);
            Assert(mbSanitized.Count==1 && mbSanitized[0].Parameters["targetGuid"]=="962" &&
                mbSanitized[0].Parameters["tileIndex"]==(11*76+24).ToString(),"A distant army replaced the district.");
            Assert(Attack(null,"24").Cmd==null && Attack("962","25").Cmd==null && Attack("2000",null).Cmd==null,
                "A guessed, fogged or own selection was accepted.");
            var ticket=new GameActionResultDto{Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",OrderType="OrderCreateBattle",
                SubmittedTargetKind="MainBorough",SubmittedTargetTile=11*76+24,SubmittedVisibleSettlement=827};
            var afterSiege = BuildBaseEra1View();
            afterSiege.Meta.EmpireIndex = 0;
            afterSiege.Meta.WorldWidth = 76;
            afterSiege.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 2000UL, Column = 24, Row = 10, TileIndex = 10 * 76 + 24, IsLocked = true,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 2001UL, MovementRatio = 0f } }
            });
            afterSiege.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                BattleGuid = 4201UL, SettlementGuid = 827UL, SettlementName = "Babylon",ViewerRole="Besieger",
                BesiegerEmpireIndex = 0, DefenderEmpireIndex = 1, SiegeState = "WaitTurn", CanLaunchAssault = true
            });
            afterSiege.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid=4201UL,BattleType="Siege",BattleState="Siege",AttackerEmpireIndex=0,DefenderEmpireIndex=1,
                ViewerTurn=new(){EmpireIndex=0,BattleState="Siege",ViewerRole="Attacker",OwnContenderVerified=true,
                    CanContinueSiegeNow=true,CanAbandonSiegeNow=true}
            });
            afterSiege.Meta.BridgeVersion="0.6.17";afterSiege.Meta.GameId="siege";afterSiege.Meta.LoadId="live";
            afterSiege.Meta.SandboxFrame=2;afterSiege.Meta.Turn=siegeView.Meta.Turn;
            afterSiege.Meta.WorldHeight=siegeView.Meta.WorldHeight;afterSiege.Meta.WorldWrap=siegeView.Meta.WorldWrap;
            afterSiege.Military.ActiveBattles[0].AttackerMainArmyGuid=2000;
            var (siegeOk,siegeMsg)=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,mbCmd!,ticket,siegeView,afterSiege);
            Assert(siegeOk==OrderOutcomeKind.Applied && siegeMsg.Contains("4201"),$"Verify the exact visible siege {siegeMsg}");
            foreach (var changed in new[]{0UL,828UL})
            {
                ticket.SubmittedVisibleSettlement=changed;
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,mbCmd!,ticket,siegeView,afterSiege).Outcome==OrderOutcomeKind.PendingOrUnverified,
                    "A different city or missing evidence verified an urban engagement.");
            }
            ticket.SubmittedVisibleSettlement=827;

            var afterNoOp = BuildBaseEra1View();
            afterNoOp.Meta.EmpireIndex = 0;
            afterNoOp.Meta.WorldWidth = 76;
            afterNoOp.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 2000UL, Column = 24, Row = 10, TileIndex = 10 * 76 + 24, IsLocked = false,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 2001UL, MovementRatio = 1f } }
            });
            var (noOpOk, noOpMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                0, mbCmd!, new GameActionResultDto { Succeeded = true }, siegeView, afterNoOp);
            Assert(!noOpOk && !noOpMsg.Contains("eliminated or retreated", StringComparison.OrdinalIgnoreCase),
                $"FB#78 unchanged non-army targetGuid=962 must NEVER false-positive as 'eliminated or retreated'! Got ok={noOpOk}, msg={noOpMsg}");

            var rejected=new GameActionResultDto{OrderType="OrderCreateBattle",OrderResponse="Invalid",Succeeded=false};
            var failed=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,mbCmd!,rejected,siegeView,afterSiege);
            Assert(failed.Outcome==OrderOutcomeKind.Failed && rejected.OrderResponse=="Invalid",
                "The independently changing siege cannot replace a native rejection.");

            // (c) FB#79 & FB#80: Wartime map_route diagnostics never claim closed borders & flag enemy built urban district destinations!
            var warRouteView = BuildBaseEra1View();
            warRouteView.Meta.EmpireIndex = 2;
            warRouteView.Meta.WorldWidth = 76;
            warRouteView.Meta.WorldHeight = 46;
            warRouteView.Meta.WorldWrap = true;
            warRouteView.Diplomacy.NumberOfWars = 1;
            warRouteView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 3, OtherEmpireName = "Egyptians", DiplomaticState = "War", IsAtWar = true
            });
            var army1954 = new ArmyCompleteState
            {
                ArmyGuid = 1954UL, Column = 48, Row = 30, TileIndex = 30 * 76 + 48, MovementSpeed = 4f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 1955UL, MovementRatio = 1f } }
            };
            warRouteView.Military.OwnArmies.Add(army1954);
            warRouteView.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 40, Name = "Eltanin", OwnerEmpireIndex = 3,
                SettlementGuid = 818UL, SettlementName = "Memphis", SettlementStatus = "City"
            });
            warRouteView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 30 * 76 + 48, Column = 48, Row = 30, TerritoryIndex = 40, TerrainType = "TerrainType_StoneField", VisibilityState = "LiveVisible", NodeFlags = "CanGoThrough, Stoppable" },
                new() { TileIndex = 29 * 76 + 49, Column = 49, Row = 29, TerritoryIndex = 40, TerrainType = "TerrainType_Prairie", DistrictName = "Extension_Era1_EgyptianKingdom", VisibilityState = "LiveVisible", NodeFlags = "CanGoThrough, Stoppable" },
                new() { TileIndex = 30 * 76 + 49, Column = 49, Row = 30, TerritoryIndex = 40, TerrainType = "TerrainType_StoneField", DistrictName = "Extension_Base_Industry", VisibilityState = "LiveVisible", NodeFlags = "CanGoThrough, Stoppable" }
            };

            // FB#79: Blocked engine route preview while At War must replace "(closed borders block entry)" with wartime district blocker
            string blockedRouteOut = LiveMapDatabase.FormatRoutePreview(
                warRouteView, army1954, 49, 29,
                new RoutePreviewResponseDto
                {
                    Succeeded = false,
                    ArmyGuid = 1954UL,
                    TargetTileIndex = 29 * 76 + 49,
                    Message = "Pathfinding failed to tileIndex=2253 (status=Fail, steps=0): Territory #40 is already claimed by Empire #3 (closed borders block entry)."
                });
            Assert(!blockedRouteOut.Contains("(closed borders block entry)", StringComparison.OrdinalIgnoreCase) &&
                   blockedRouteOut.Contains("at War — borders are NOT closed", StringComparison.OrdinalIgnoreCase) &&
                   blockedRouteOut.Contains("Extension_Era1_EgyptianKingdom", StringComparison.OrdinalIgnoreCase) &&
                   blockedRouteOut.Contains("Wartime Blocker", StringComparison.OrdinalIgnoreCase),
                $"FB#79 wartime blocked map_route must strip closed-borders text and name the enemy district. Got:\n{blockedRouteOut}");

            // FB#80: Engine preview Succeeded=true (AcceptEnemyCityAtDestination=true) onto enemy built district (49,30)
            // must explicitly mark BLOCKED FOR move_army and point to attack from an adjacent open hex!
            string urbanRouteOut = LiveMapDatabase.FormatRoutePreview(
                warRouteView, army1954, 49, 30,
                new RoutePreviewResponseDto
                {
                    Succeeded = true,
                    ArmyGuid = 1954UL,
                    OriginTileIndex = 30 * 76 + 48,
                    TargetTileIndex = 30 * 76 + 49,
                    TotalSteps = 1,
                    TurnsRequired = 1,
                    StepTileIndices = new List<int> { 30 * 76 + 49 },
                    Steps = new List<RouteStepDto>
                    {
                        new() { StepIndex = 0, TileIndex = 30 * 76 + 49, Column = 49, Row = 30, TurnIndex = 1, EnterCostMp = 1f, RemainingMpAfter = 3f, IsExplored = true }
                    }
                });
            Assert(urbanRouteOut.Contains("BLOCKED FOR `move_army` — FOREIGN CITY / BUILT DISTRICT DESTINATION", StringComparison.Ordinal) &&
                   urbanRouteOut.Contains("ENEMY CITY / BUILT DISTRICT BLOCKS `move_army`", StringComparison.Ordinal) &&
                   urbanRouteOut.Contains("Extension_Base_Industry", StringComparison.Ordinal) &&
                   urbanRouteOut.Contains("battle_preview(armyId=\"1954\", targetX=49, targetY=30)", StringComparison.Ordinal) &&
                   urbanRouteOut.Contains("mode=direct with useInstantResolve") && urbanRouteOut.Contains("mode=move with maxTurns"),
                $"FB#80 map_route onto enemy built district must warn BLOCKED FOR move_army and guide to attack. Got:\n{urbanRouteOut}");
        });

        Run("195. Patrol #111 Addendum (FB#81-#86): battle_preview targetId Alias & [L2.1] Alignment, Ransacking Attacker Warning, Closed-Assault Siege Guard, Siege Raw-Strength Legend & Partial Reorder Head-Omission Guard", () =>
        {
            // (a) FB#82: [L2.1] prompt uses exact targetArmyId/targetCityId/targetX/targetY schema names AND
            // BuildBattlePreviewRequest gracefully accepts targetId alias + echoes unrecognized keys on MissingTarget.
            var bpView = BuildBaseEra1View();
            bpView.Meta.WorldWidth = 76;
            bpView.Meta.WorldHeight = 46;
            bpView.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 1919UL, Column = 47, Row = 31, TileIndex = 31 * 76 + 47, MovementSpeed = 5f,
                State = "Ransacking", ActiveOvertimeAction = "2/3", OvertimeRemainingTurns = 2,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 1918UL, MovementRatio = 1f } }
            });
            bpView.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 2133UL, OwnerEmpireIndex = 3, Column = 48, Row = 31, TileIndex = 31 * 76 + 48, CombatStrength = 25f
            });
            var (promptText, _) = TurnPromptAssembler.Assemble(bpView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")), null, null, 0);
            Assert(promptText.Contains("battle_preview(armyId=<ownArmyId>, targetArmyId=<visible hostile armyId>)", StringComparison.Ordinal) &&
                   !promptText.Contains("battle_preview(armyId=<ownArmyId>, targetId=", StringComparison.Ordinal),
                "FB#82 [L2.1] prompt must instruct targetArmyId (not mismatched targetId).");

            var (aliasReq, aliasErr, _) = InspectionAndMetaToolHandler.BuildBattlePreviewRequest(
                new Dictionary<string, string> { ["armyId"] = "1919", ["targetId"] = "2133" }, bpView, 1919UL);
            Assert(aliasErr == null && aliasReq != null && aliasReq.TargetGuid == 2133UL,
                $"FB#82 BuildBattlePreviewRequest must accept targetId alias mapped to TargetGuid. Err={aliasErr}");

            var (badReq, badErr, badCode) = InspectionAndMetaToolHandler.BuildBattlePreviewRequest(
                new Dictionary<string, string> { ["armyId"] = "1919", ["bogusKey"] = "123" }, bpView, 1919UL);
            Assert(badReq == null && badCode == "MissingTarget" && badErr != null && badErr.Contains("bogusKey"),
                $"FB#82 MissingTarget must echo unrecognized parameter keys. Got: {badErr}");

            // (b) FB#83: Ransacking / busy attacker surfaces explicit warning in both battle_preview and attack failure echo
            var army1919 = bpView.Military.OwnArmies.First(a => a.ArmyGuid == 1919UL);
            string bpOut = InspectionAndMetaToolHandler.FormatBattlePreviewResult(
                bpView, army1919,
                new BattlePreviewDto
                {
                    Succeeded = true, IsValid = true, AttackerArmyGuid = 1919UL, DefenderGuid = 2133UL,
                    DefenderKind = "Army", BattleTileIndex = 31 * 76 + 48, BattleColumn = 48, BattleRow = 31,
                    Attacker = new BattleGroupPreviewDto { EmpireIndex = 0, MainCombatStrength = 116f },
                    Defender = new BattleGroupPreviewDto { EmpireIndex = 3, MainCombatStrength = 25f }
                }, 1919UL);
            Assert(bpOut.Contains("ATTACKER BUSY / OVERTIME ACTION WARNING", StringComparison.Ordinal) &&
                   bpOut.Contains("State=Ransacking", StringComparison.Ordinal) &&
                   bpOut.Contains("2`t remaining", StringComparison.Ordinal),
                $"FB#83 battle_preview must warn when attacker army is Ransacking/busy. Got:\n{bpOut}");

            string atkEcho = SimulationOrderToolHandler.FormatAttackFailureEcho(
                new Dictionary<string, string> { ["attackerArmyGuid"] = "1919", ["targetGuid"] = "2133" }, bpView);
            Assert(atkEcho.Contains("State=Ransacking", StringComparison.Ordinal) &&
                   atkEcho.Contains("BusyOvertimeAction=2/3", StringComparison.Ordinal),
                $"FB#83 FormatAttackFailureEcho must surface State=Ransacking and BusyOvertimeAction. Got: {atkEcho}");

            // (c) FB#84 & FB#85: Closed post-assault siege ghost does NOT mount siege_command, fails pre-flight cleanly
            // with SiegeAssaultAlreadyClosed, renders closed-assault badge, and Active Sieges includes raw-strength legend!
            var ghostSiegeView = BuildBaseEra1View();
            ghostSiegeView.Meta.EmpireIndex = 0;
            ghostSiegeView.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                SiegeGuid = 2149UL, BattleGuid = 2148UL, SettlementGuid = 827UL, SettlementName = "Babylon",
                SiegeState = "Assault", ViewerRole = BattleActionPolicy.ViewerRoleBesieger,
                BesiegerEmpireIndex = 0, DefenderEmpireIndex = 1,
                SettlementFortification = 15f, SiegeWorksStock = 4f, SiegeWorksMax = 6f,
                BesiegersCombatStrength = 407f, DefendersCombatStrength = 256f,
                CanLaunchAssault = false, CanLaunchSortie = false, IsVisibleToViewer = true
            });
            var siegeToolAvail = ActionAvailabilityEvaluator.EvaluateToolAvailability("siege_command", ghostSiegeView);
            Assert(!siegeToolAvail.IsAvailable,
                $"FB#84 closed post-assault siege (State=Assault, AllowedSiege=[], no active battle) must NOT mount siege_command. Got: {siegeToolAvail}");

            var ghostCmd = new GameActionCommandDto
            {
                ActionId = "c_siege_ghost", ActionType = "manage_siege",
                Parameters = new Dictionary<string, string> { ["battleGuid"] = "2148", ["decision"] = "abandon" }
            };
            string? ghostPreErr = SimulationOrderToolHandler.ValidateAgainstLiveState(ghostCmd, ghostSiegeView);
            Assert(ghostPreErr != null && ghostPreErr.Contains("ERROR [SiegeAssaultAlreadyClosed]"),
                $"FB#84 pre-flight must reject siege_command on closed-assault ghost with SiegeAssaultAlreadyClosed. Got: {ghostPreErr}");

            string siegePanelText = EnginePanelInspector.FormatActiveSiegesSection(ghostSiegeView);
            Assert(siegePanelText.Contains("Assault already resolved", StringComparison.Ordinal) &&
                   siegePanelText.Contains("Siege Strength Note:", StringComparison.Ordinal) &&
                   siegePanelText.Contains("NOT folded into that raw sum", StringComparison.Ordinal),
                $"FB#84/FB#85 Active Sieges panel must label closed assault and include factual Siege Strength Note. Got:\n{siegePanelText}");

            // (d) FB#86: city_queue(op="reorder") guards against omitting head row [0] when listing all N-1 remaining rows,
            // while allowing explicit full permutations (including 0 at tail) and short front-pull prefixes!
            var qCity = new SettlementCompleteState
            {
                SettlementGuid = 901UL, Name = "San Lorenzo", Status = "City",
                ConstructionQueue = Enumerable.Range(0, 7).Select(i => new QueuedConstructionDto
                {
                    QueueIndex = i,
                    DefinitionName = i == 0 ? "EmpireWideConstructionParticipation_Wonder_Zion" : $"Extension_Base_Item{i}",
                    LocalizedName = i == 0 ? "Shared Wonder Zion" : $"Item {i}",
                    InvestedProduction = i == 0 ? 649f : 0f,
                    ProductionCost = i == 0 ? 980f : 100f
                }).ToList()
            };
            var guarded = ExplicitQueueView();
            guarded.Settlements=[qCity];
            foreach(string order in new[] { "1,2,4,5,3,6", "1,2,4,5,3,6,0", "5,6" })
                RejectQueueInput(guarded,false,new() { ["op"]="reorder",["cityId"]="901",["order"]=order });
            Assert(qCity.ConstructionQueue[0].InvestedProduction==649,
                "FB#86 unsupported orders must never demote a shared head.");

            // (e) FB#87 & FB#88: Mid-turn simultaneous siege resolution + Era unlock alert, and stale mid-turn battle_preview hint
            var simStart = BuildBaseEra1View();
            simStart.Meta.EmpireIndex = 1;
            simStart.Meta.GameId="patrol-194"; simStart.Meta.LoadId="held"; simStart.Meta.Turn=57;
            simStart.Meta.BridgeVersion="0.6.20"; simStart.Meta.SandboxFrame=5;
            simStart.Meta.SeatObservationSequence=1; simStart.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(1);
            simStart.Economy.MoneyNet = 0.8f;
            simStart.Economy.ResearchNet = 17.0f;
            simStart.EraAndCulture.EraStarsEarned = 5;
            simStart.EraAndCulture.EraStarsRequired = 7;
            simStart.EraAndCulture.IsNextEraUnlocked = false;
            simStart.Settlements[0].Population = 10f;
            simStart.Settlements[0].GrowthNet = -26.7f;
            simStart.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                BattleGuid = 2148UL, SettlementGuid = simStart.Settlements[0].SettlementGuid, SettlementName = "Babylon",
                SiegeState = "WaitTurn", ViewerRole = BattleActionPolicy.ViewerRoleDefender,
                BesiegerEmpireIndex = 0, DefenderEmpireIndex = 1, CanLaunchSortie = true
            });
            var simCtx = new ToolSessionContext(57, 1, new ArenaMatchConfig(), null!, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")), null!);
            simCtx.SeedMidTurnAlertBaseline(simStart);

            var simAfter = BuildBaseEra1View();
            simAfter.Meta.EmpireIndex = 1;
            simAfter.Meta.GameId="patrol-194"; simAfter.Meta.LoadId="held"; simAfter.Meta.Turn=57;
            simAfter.Meta.BridgeVersion="0.6.20"; simAfter.Meta.SandboxFrame=10;
            simAfter.Meta.SeatObservationSequence=2; simAfter.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(2);
            simAfter.Economy.MoneyNet = 73.6f;
            simAfter.Economy.ResearchNet = 142.7f;
            simAfter.EraAndCulture.EraStarsEarned = 8;
            simAfter.EraAndCulture.EraStarsRequired = 7;
            simAfter.EraAndCulture.IsNextEraUnlocked = true;
            simAfter.Settlements[0].Population = 5f;
            simAfter.Settlements[0].GrowthNet = 24.4f;
            string midTurnAlert = simCtx.BuildSimultaneousMidTurnAlertIfChanged(simAfter);
            Assert(midTurnAlert.Contains("LIVE SIMULTANEOUS-TURN SIEGE RESOLVED ALERT", StringComparison.Ordinal) &&
                   midTurnAlert.Contains("LIVE SIMULTANEOUS-TURN ERA UNLOCKED ALERT", StringComparison.Ordinal) &&
                   midTurnAlert.Contains("MoneyNet `+0.8->+73.6/t`", StringComparison.Ordinal),
                $"FB#87 simultaneous mid-turn siege closure & Era unlock must alert with macro/city shifts. Got:\n{midTurnAlert}");

            var (staleBpCode, staleBpText) = InspectionAndMetaToolHandler.FormatBattlePreviewFailure(new BattlePreviewDto
            {
                Succeeded = false, UnavailableReason = "InvalidTarget",
                Message = "No army with GUID 1906 exists in the current game state (stale/unknown targetArmyId)."
            });
            Assert(staleBpCode == "BattlePreviewUnavailable" && staleBpText.Contains("simultaneous-turn multiplayer", StringComparison.OrdinalIgnoreCase),
                $"FB#88 stale mid-turn battle_preview error must mention simultaneous-turn destruction/refresh. Got:\n{staleBpText}");
        });

        Run("196. Patrol #112 (FB#89-#95): Zombie Siege Pool-Tail Pruner, Bridge v0.6.3 NoUnits Heal Unblock in Own Territory, Skirmish Manual Rule & Simultaneous Mid-Turn Own Army Lost Alert", () =>
        {
            // (a) FB#89/#91/#92: Bridge v0.6.3 SiegeInfo pool-tail zombie (ViewerBattleSlot = -1, State=Assault, CanLaunchAssault=false,
            // CanLaunchSortie=false, Peace with E0, dead besieger 694) is completely pruned across panels, map lenses, prompts & tools!
            var zView = BuildBaseEra1View();
            zView.Meta.EmpireIndex = 1;
            zView.Meta.WorldWidth = 76;
            zView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 0, OtherEmpireName = "Olmecs", DiplomaticState = "Peace", IsAtWar = false,
                ActiveAgreements = "Skirmish, ForbidNewTrade, ClosedBorder, ShareCapitalPosition"
            });
            var zombieSiege = new SiegeSummaryDto
            {
                SiegeGuid = 2149UL, BattleGuid = 2148UL, ViewerBattleSlot = -1,
                SettlementGuid = zView.Settlements[0].SettlementGuid, SettlementName = "Babylon",
                SiegeState = "Assault", TileIndex = 11 * 76 + 26, Column = 26, Row = 11,
                BesiegerEmpireIndex = 0, DefenderEmpireIndex = 1, ViewerRole = BattleActionPolicy.ViewerRoleDefender,
                CanLaunchAssault = false, CanLaunchSortie = false,
                BesiegingArmyGuids = new List<ulong> { 694UL },
                BesiegersCombatStrength = 407f, DefendersCombatStrength = 256f, IsVisibleToViewer = true
            };
            zView.Military.ActiveSieges.Add(zombieSiege);
            zView.Settlements[0].ActiveSiege = zombieSiege;

            Assert(EnginePanelInspector.IsBridgeV063ZombieSiege(zombieSiege, zView),
                "FB#89/#91/#92 Bridge v0.6.3 zombie siege (ViewerBattleSlot = -1, Assault, no legal actions, no active battle) must be detected.");
            Assert(LiveMapDatabase.GetSafeActiveSieges(zView).Count == 0,
                "FB#89/#91/#92 GetSafeActiveSieges must filter out Bridge v0.6.3 zombie siege.");
            Assert(string.IsNullOrEmpty(EnginePanelInspector.FormatActiveSiegesSection(zView)),
                "FB#89/#91/#92 military panel must NOT render Bridge v0.6.3 zombie siege.");
            Assert(string.IsNullOrEmpty(EnginePanelInspector.FormatSettlementSiegeTag(zombieSiege, zView, 76)),
                "FB#89/#91/#92 cities panel must NOT render Bridge v0.6.3 zombie siege.");
            Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("siege_command", zView).IsAvailable,
                "FB#89/#91/#92 siege_command must NOT mount for zombie siege.");
            var (zPrompt, _) = TurnPromptAssembler.Assemble(zView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")), null, null, 0);
            Assert(!zPrompt.Contains("battleId=\"2148\"", StringComparison.Ordinal) && !zPrompt.Contains("Active Siege Telemetry", StringComparison.Ordinal),
                $"FB#89/#91/#92 [L2.1] prompt must NOT emit Active Siege Telemetry for zombie siege 2148.");
            int pruned = EnginePanelInspector.PruneBridgeV063ZombieSieges(zView);
            Assert(pruned == 2 && zView.Military.ActiveSieges.Count == 0 && zView.Settlements[0].ActiveSiege == null,
                $"FB#89/#91/#92 PruneBridgeV063ZombieSieges must clear both ActiveSieges and Settlement.ActiveSiege. pruned={pruned}");

            // (b) FB#90: Bridge v0.6.3 broken NoUnits heal diag on damaged army standing in OWN Capital Babylon MUST NOT block OrderHealUnits!
            var healView = BuildBaseEra1View();
            healView.Meta.EmpireIndex = 1;
            healView.EraAndCulture.CurrentEraIndex = 3;
            healView.Economy.MoneyStock = 283f;
            healView.Settlements[0].MainTerritoryIndex = 38;
            healView.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 38, OwnerEmpireIndex = 1, SettlementName = "Babylon", SettlementStatus = "City" });
            var army1576 = new ArmyCompleteState
            {
                ArmyGuid = 1576UL, OwnerEmpireIndex = 1, Column = 26, Row = 11, TileIndex = 11 * 76 + 26, TerritoryIndex = 38,
                HealthRatio = 0.566f, IsLocked = false, CanHealNow = false, HealCost = 0f,
                HealFailureReason = "NoUnits", HealFailureFlags = "NoUnits",
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 2029UL, DefinitionName = "LandUnit_Era2_Common_Swordsmen", HealthRatio = 0.4f },
                    new() { UnitGuid = 2124UL, DefinitionName = "LandUnit_Era2_Common_Swordsmen", HealthRatio = 0.65f },
                    new() { UnitGuid = 2131UL, DefinitionName = "LandUnit_Era2_Common_Swordsmen", HealthRatio = 0.65f }
                }
            };
            healView.Military.OwnArmies.Add(army1576);
            var healCmd = new GameActionCommandDto
            {
                ActionId = "c_heal_1576", ActionType = "heal_units",
                Parameters = new Dictionary<string, string> { ["entityGuid"] = "1576", ["unitGuids"] = "2029,2124,2131" }
            };
            string? healPre = SimulationOrderToolHandler.ValidateAgainstLiveState(healCmd, healView);
            Assert(healPre == null,
                $"FB#90 damaged army in OWN territory with Bridge v0.6.3 bogus NoUnits MUST pass pre-flight so OrderHealUnits executes! Got: {healPre}");
            string healTag = EnginePanelInspector.FormatArmyHealStatusTag(army1576, healView);
            Assert(healTag.Contains("InstantHeal=`ELIGIBLE (friendly Terr#38", StringComparison.Ordinal) && !healTag.Contains("NoUnits"),
                $"FB#90 military panel must show InstantHeal=ELIGIBLE in own territory instead of bogus NoUnits. Got: {healTag}");
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (healPromptText, _) = TurnPromptAssembler.Assemble(healView, manuals, null, null, 0);
            Assert(healPromptText.Contains("**Heal ELIGIBLE**", StringComparison.Ordinal) && !healPromptText.Contains("Heal LOCKED** (flags=`NoUnits"),
                $"FB#90 [L2.9] prompt must show Heal ELIGIBLE instead of Heal LOCKED(NoUnits).");

            // (c) FB#93: Manual Ch.04 documents exact IL-verified Skirmish rule (allows neutral/outpost skirmishes, forbids City siege without War)
            string ch04 = manuals.ReadChapter("04")?.MarkdownContent ?? string.Empty;
            Assert(ch04.Contains("Skirmish", StringComparison.Ordinal) &&
                   ch04.Contains("forbids attacking or besieging a rival's `City`", StringComparison.Ordinal),
                "FB#93 Manual Ch.04 must document exact Skirmish vs City-siege rule.");

            // (d) FB#94/#95: Simultaneous mid-turn destroyed own army fires OWN ARMY LOST ALERT + war-time read-only live refresh predicate
            var e3Start = BuildBaseEra1View();
            e3Start.Meta.EmpireIndex = 3;
            e3Start.Diplomacy.NumberOfWars = 1;
            e3Start.Economy.UnitCollectionUpkeep = 8.0f;
            e3Start.Military.OwnArmies.Clear();
            e3Start.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 2133UL, OwnerEmpireIndex = 3, Column = 48, Row = 31, TileIndex = 31 * 76 + 48, CombatStrength = 52f,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 2132UL, CombatStrength = 26f, HealthRatio = 1f, MovementRatio = 1f },
                    new() { UnitGuid = 2134UL, CombatStrength = 26f, HealthRatio = 1f, MovementRatio = 1f }
                }
            });
            Assert(EmpireTurnToolSession.ShouldRefreshLiveViewBeforeReadOnlyGroup(
                e3Start, new List<LlmToolCall> { new() { Id = "c1", Name = "view_panel", ArgumentsJson = "{\"tab\":\"military\"}" } }),
                "FB#94/#95 wartime view_panel/map_hex read-only group must trigger proactive live refresh.");

            var e3Ctx = new ToolSessionContext(59, 3, new ArenaMatchConfig(), null!, manuals, null!);
            e3Ctx.SeedMidTurnAlertBaseline(e3Start);
            var e3AfterKill = BuildBaseEra1View();
            e3AfterKill.Meta.EmpireIndex = 3;
            e3AfterKill.Economy.UnitCollectionUpkeep = 0f;
            e3AfterKill.Military.OwnArmies.Clear();
            string lostAlert = e3Ctx.BuildSimultaneousMidTurnAlertIfChanged(e3AfterKill);
            Assert(lostAlert.Contains("LIVE SIMULTANEOUS-TURN OWN ARMY LOST ALERT", StringComparison.Ordinal) &&
                   lostAlert.Contains("Army `2133` @ (48,31)", StringComparison.Ordinal) &&
                   lostAlert.Contains("OwnArmies=0", StringComparison.Ordinal),
                $"FB#94/#95 simultaneous mid-turn own army destruction must fire OWN ARMY LOST ALERT. Got:\n{lostAlert}");
            // Self-caused army removal (suppressOwnArmyLossAlert=true) must NOT emit simultaneous loss alert
            var e3SelfCtx = new ToolSessionContext(59, 3, new ArenaMatchConfig(), null!, manuals, null!);
            e3SelfCtx.SeedMidTurnAlertBaseline(e3Start);
            string selfAlert = e3SelfCtx.BuildSimultaneousMidTurnAlertIfChanged(e3AfterKill, suppressOwnArmyLossAlert: true);
            Assert(!selfAlert.Contains("OWN ARMY LOST ALERT", StringComparison.Ordinal),
                $"FB#94/#95 self-initiated disband/merge must not emit simultaneous rival army loss alert. Got:\n{selfAlert}");

            // (e) FB#96: Military panel surfaces active Ransack action/ETA on own army rows, pre-flight rejects
            // duplicate ransack on busy army & empty destroyed City-territory tile, and MilitaryDiffVerifier verifies ransack!
            var rkView = BuildBaseEra1View();
            rkView.Meta.EmpireIndex = 2;
            rkView.Meta.WorldWidth = 76;
            rkView.Military.OwnArmies.Clear();
            rkView.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 1919UL, OwnerEmpireIndex = 2, Column = 47, Row = 31, TileIndex = 31 * 76 + 47, TerritoryIndex = 40,
                State = "Ransacking", ActiveOvertimeAction = "2/3", OvertimeRemainingTurns = 2, CombatStrength = 116f, MovementSpeed = 5f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 1918UL, MovementRatio = 1f, HealthRatio = 1f } }
            });
            rkView.Military.ActiveRansacks.Add(new ActiveRansackDto
            {
                ArmyGuid = 1919UL, ArmyEmpireIndex = 2, TargetEmpireIndex = 3, TileIndex = 31 * 76 + 47, Column = 47, Row = 31,
                TargetType = "District", DistrictDefinitionName = "Extension_ArtificialWonder_Era1_TempleOfArtemis",
                RemainingTurns = 2, InitialDuration = 3
            });
            string rkMilPanel = EnginePanelInspector.InspectPanel(rkView, "military", null);
            Assert(rkMilPanel.Contains("Action=`Ransacking", StringComparison.Ordinal) &&
                   rkMilPanel.Contains("[2/3t left]", StringComparison.Ordinal),
                $"FB#96 military panel must display active Ransack action & turns remaining on own army row. Got:\n{rkMilPanel}");

            var dupRkCmd = new GameActionCommandDto
            {
                ActionId = "c_rk_dup", ActionType = "ransack_tile",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "1919", ["tileIndex"] = (31 * 76 + 47).ToString() }
            };
            string? dupRkErr = SimulationOrderToolHandler.ValidateAgainstLiveState(dupRkCmd, rkView);
            Assert(dupRkErr != null && dupRkErr.Contains("ERROR [ArmyAlreadyRansacking]"),
                $"FB#96 duplicate ransack on busy Ransacking army must fail with ArmyAlreadyRansacking. Got: {dupRkErr}");

            rkView.Military.OwnArmies[0].State = "Idle";
            rkView.Military.OwnArmies[0].OvertimeRemainingTurns = 0;
            rkView.Military.OwnArmies[0].ActiveOvertimeAction = string.Empty;
            rkView.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 40, OwnerEmpireIndex = 3, SettlementStatus = "City" });
            rkView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 31 * 76 + 47, Column = 47, Row = 31, TerritoryIndex = 40, DistrictName = "", PoiName = "" }
            };
            string? emptyRkErr = SimulationOrderToolHandler.ValidateAgainstLiveState(dupRkCmd, rkView);
            Assert(emptyRkErr != null && emptyRkErr.Contains("ERROR [NoRansackableTargetOnTile]"),
                $"FB#96 ransack on destroyed/empty City-territory tile must fail with NoRansackableTargetOnTile. Got: {emptyRkErr}");

            var rkAfter = BuildBaseEra1View();
            rkAfter.Meta.EmpireIndex = 2;
            rkAfter.Military.ActiveRansacks.Add(new ActiveRansackDto
            {
                ArmyGuid = 1919UL, ArmyEmpireIndex = 2, TargetEmpireIndex = 3, TileIndex = 31 * 76 + 47, Column = 47, Row = 31,
                TargetType = "District", DistrictDefinitionName = "Extension_Base_Food", RemainingTurns = 3, InitialDuration = 3
            });
            var (rkOk, rkMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                2, dupRkCmd, new GameActionResultDto { Succeeded = true }, rkView, rkAfter);
            Assert(rkOk && rkMsg.Contains("started ransacking", StringComparison.Ordinal) && rkMsg.Contains("3/3", StringComparison.Ordinal),
                $"FB#96 ransack_tile verifier must confirm active ransack with ETA instead of PendingOrUnverified. Got ok={rkOk}, msg={rkMsg}");
        });

        Run("197. Patrol #113 (FB#97-#101): Locked Procession StatusDefinition & Speed Duration, Viewer-Own Outgoing Proposal Ledger, Dedicated Deeds Tab & Outpost Camp Ransack/Stand-On-Tile IL Parity", () =>
        {
            // (a) FB#97: Even when procession is LOCKED (e.g. NotEnoughMoney), city panel exposes exact Status_Settlement_Procession
            // DefinitionName + Fast-speed duration (5t = 10t base x 0.5x speed) so inspect_definition(status) works immediately!
            var pView = BuildBaseEra1View();
            pView.Meta.GameSpeedMultiplier = 0.5f;
            pView.Settlements[0].ProcessionAction = new SettlementActionDto
            {
                IsAvailable = false, Cost = 80f, CurrencyType = "Money", FailureFlags = "NotEnoughMoney",
                StatusDefinitionName="Status_Settlement_Procession",EffectDurationTurns=5
            };
            string cPanel = EnginePanelInspector.InspectPanel(pView, "cities", null);
            Assert(cPanel.Contains("Status=`Status_Settlement_Procession`", StringComparison.Ordinal) &&
                   cPanel.Contains("(5t)", StringComparison.Ordinal) && !cPanel.Contains("10t base") &&
                   cPanel.Contains("inspect_definition(definitionType=\"status\", definitionName=\"Status_Settlement_Procession\")", StringComparison.Ordinal),
                $"FB#97 locked procession row must display Status_Settlement_Procession and Fast-speed 5t duration. Got:\n{cPanel}");

            // (b) FB#98 & FB#99: Viewer-own outgoing proposal ledger distinguishes PENDING vs ACCEPTED vs REFUSED/EXPIRED (zero FoW leak!)
            var proj = new IncomingDemandProjector();
            var dBefore = BuildBaseEra1View();
            dBefore.Meta.EmpireIndex = 3;
            dBefore.Meta.Turn = 65;
            dBefore.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2, DiplomaticState = "War", IsAtWar = true, ActiveAgreements = "ClosedBorder",
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "ProposeEndWarTreaty", InfluenceCost = 0f, MoneyCost = 0f, IsAvailable = true }
                }
            });
            proj.RecordOutgoingProposal(3, 2, "ProposeEndWarTreaty", 65, dBefore);
            var dNextTurnRefused = BuildBaseEra1View();
            dNextTurnRefused.Meta.EmpireIndex = 3;
            dNextTurnRefused.Meta.Turn = 66;
            dNextTurnRefused.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2, DiplomaticState = "War", IsAtWar = true, ActiveAgreements = "ClosedBorder"
            });
            string refSec = proj.FormatViewerOutgoingProposalsSection(3, dNextTurnRefused);
            Assert(refSec.Contains("ProposeEndWarTreaty", StringComparison.Ordinal) &&
                   refSec.Contains("`REFUSED / EXPIRED`", StringComparison.Ordinal),
                $"FB#99 refused/expired outgoing ProposeEndWarTreaty must show REFUSED / EXPIRED. Got:\n{refSec}");

            var dNextTurnAccepted = BuildBaseEra1View();
            dNextTurnAccepted.Meta.EmpireIndex = 3;
            dNextTurnAccepted.Meta.Turn = 66;
            dNextTurnAccepted.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2, DiplomaticState = "Peace", IsAtWar = false, ActiveAgreements = "ClosedBorder"
            });
            string accSec = proj.FormatViewerOutgoingProposalsSection(3, dNextTurnAccepted);
            Assert(accSec.Contains("`ACCEPTED`", StringComparison.Ordinal),
                $"FB#98 accepted outgoing treaty must show ACCEPTED. Got:\n{accSec}");

            // Other empires NEVER see E3's outgoing ledger
            Assert(string.IsNullOrEmpty(proj.FormatViewerOutgoingProposalsSection(0, dNextTurnRefused)),
                "FB#98/#99 outgoing proposal ledger must stay strictly viewer-own-only.");

            // (c) FB#100: view_panel(tab="deeds") renders ONLY Competitive Deeds without the 30-row Cultural Wonders dump!
            var wdView = BuildBaseEra1View();
            wdView.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era1_PyramidsOfGiza", LocalizedName = "Pyramids of Giza", Status = "Unclaimed"
            });
            wdView.WondersAndProjects.CompetitiveDeeds.Add(new CompetitiveDeedDto
            {
                DefinitionName = "CompetitiveDeed_Era1_Discovery", LocalizedName = "Seafaring Mastery", FameReward = 100f, IsCompleted = false
            });
            string deedsOnly = EnginePanelInspector.InspectPanel(wdView, "deeds", null);
            string wondersFull = EnginePanelInspector.InspectPanel(wdView, "wonders", null);
            Assert(deedsOnly.Contains("Seafaring Mastery", StringComparison.Ordinal) &&
                   !deedsOnly.Contains("Pyramids of Giza", StringComparison.Ordinal) &&
                   deedsOnly != wondersFull &&
                   wondersFull.Contains("Pyramids of Giza", StringComparison.Ordinal),
                $"FB#100 tab=\"deeds\" must render Competitive Deeds only (without Wonders catalog). Got:\n{deedsOnly}");

            // (d) FB#101: Outpost Camp (Minor #5 Cantabri (35,7) Extension_Camp_CampCenter) cannot be attacked via OrderCreateBattle
            // AND OrderRansack requires standing ON (35,7); MapRouteLens allows stepping onto unwalled Outpost Camp!
            var campView = BuildBaseEra1View();
            campView.Meta.EmpireIndex = 1;
            campView.Meta.WorldWidth = 76;
            campView.Meta.WorldHeight = 46;
            campView.Meta.WorldWrap = true;
            var army1576 = new ArmyCompleteState
            {
                ArmyGuid = 1576UL, OwnerEmpireIndex = 1, Column = 35, Row = 8, TileIndex = 8 * 76 + 35, TerritoryIndex = 32, MovementSpeed = 4f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 2029UL, MovementRatio = 1f, HealthRatio = 1f } }
            };
            campView.Military.OwnArmies.Clear();
            campView.Military.OwnArmies.Add(army1576);
            campView.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 32, Name = "Alpheratz", OwnerEmpireIndex = 5, SettlementGuid = 2566UL, SettlementName = "Alpheratz", SettlementStatus = "Camp"
            });
            campView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 8 * 76 + 35, Column = 35, Row = 8, TerritoryIndex = 32, TerrainType = "TerrainType_Prairie", DistrictName = "", VisibilityState = "LiveVisible", NodeFlags = "CanGoThrough, Stoppable" },
                new() { TileIndex = 7 * 76 + 35, Column = 35, Row = 7, TerritoryIndex = 32, TerrainType = "TerrainType_Prairie", DistrictName = "Extension_Camp_CampCenter", VisibilityState = "LiveVisible", NodeFlags = "CanGoThrough, Stoppable" }
            };

            // army_upkeep(op="ransack", armyId=1576, x=35, y=7) while standing at (35,8) must return MustStandOnTargetToRansack!
            var (rkTrErr, rkTrCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "c_rk_adj", "army_upkeep", new Dictionary<string, string> { ["op"] = "ransack", ["armyId"] = "1576", ["x"] = "35", ["y"] = "7", ["stop"]="false" }, campView);
            Assert(rkTrErr == null && rkTrCmd != null && rkTrCmd.Parameters.GetValueOrDefault("tileIndex") == (7 * 76 + 35).ToString(),
                $"FB#101 ransack translator must preserve x,y into tileIndex. Err={rkTrErr}");
            string? adjRkPre = SimulationOrderToolHandler.ValidateAgainstLiveState(rkTrCmd!, campView);
            Assert(adjRkPre != null && adjRkPre.Contains("ERROR [MustStandOnTargetToRansack]") && adjRkPre.Contains("x=35, y=7"),
                $"FB#101 ransack from adjacent (35,8) to (35,7) must return MustStandOnTargetToRansack. Got: {adjRkPre}");

            // Outpost Camp hint on battle_preview / attack InvalidTarget
            string campHint = SimulationOrderToolHandler.FormatOutpostCampNotBattleTargetHint(campView, 1576UL, 7 * 76 + 35, 2566UL);
            Assert(campHint.Contains("Outpost Camp Rule", StringComparison.Ordinal) &&
                   campHint.Contains("move_army(armyId=\"1576\", x=35, y=7)", StringComparison.Ordinal) &&
                   campHint.Contains("op=\"ransack\"", StringComparison.Ordinal),
                $"FB#101 Outpost Camp battle rejection must explain move_army onto camp + ransack. Got: {campHint}");

            // MapRouteLens must NOT mark unwalled Outpost Camp (35,7) as BLOCKED FOR move_army!
            string campRoute = LiveMapDatabase.FormatRoutePreview(
                campView, army1576, 35, 7,
                new RoutePreviewResponseDto
                {
                    Succeeded = true, ArmyGuid = 1576UL, OriginTileIndex = 8 * 76 + 35, TargetTileIndex = 7 * 76 + 35,
                    TotalSteps = 1, TurnsRequired = 1, StepTileIndices = new List<int> { 7 * 76 + 35 },
                    Steps = new List<RouteStepDto> { new() { StepIndex = 0, TileIndex = 7 * 76 + 35, Column = 35, Row = 7, TurnIndex = 1, EnterCostMp = 1f, RemainingMpAfter = 3f, IsExplored = true } }
                });
            Assert(!campRoute.Contains("BLOCKED FOR `move_army`", StringComparison.Ordinal) && campRoute.Contains("**REACHABLE**", StringComparison.Ordinal),
                $"FB#101 map_route onto unwalled Outpost Camp (35,7) must remain REACHABLE so army can step on and ransack. Got:\n{campRoute}");
        });

        Run("198. Patrol #114 (FB#103-#104): Shared Empire-Wide Wonder Claim Influence Threshold Label & Status-Aware Counter-Offer Money Semantics (Proposed=0 vs Countered=Immediate)", () =>
        {
            // (a) FB#103: WonderClaimInfluenceThreshold is a single shared empire-wide Influence cost across all eras
            // (proven by ArtificialWonderManager.CanClaimArtificialWonder/ClaimArtificialWonder IL), NEVER per-wonder!
            var wView = BuildBaseEra1View();
            wView.Economy.InfluenceStock = 600f;
            wView.WondersAndProjects.WonderClaimInfluenceThreshold = 1050f;
            wView.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era2_LighthouseOfAlexandria",
                LocalizedName = "Lighthouse of Alexandria",
                EraIndex = 2,
                Status = "Unclaimed",
                ClaimedByEmpireIndex = -1,
                CanClaimNow = false,
                ClaimFailureFlags = "NotEnoughWonderCulturalStock"
            });
            string wPanel = EnginePanelInspector.InspectPanel(wView, "wonders", null);
            Assert(wPanel.Contains("shared empire-wide", StringComparison.OrdinalIgnoreCase) &&
                   wPanel.Contains("across all Eras", StringComparison.OrdinalIgnoreCase),
                $"FB#103 wonders panel must state WonderClaimInfluenceThreshold is shared empire-wide across all eras. Got:\n{wPanel}");

            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (l28Prompt, _) = TurnPromptAssembler.Assemble(wView, manuals, null, null, 0);
            Assert(l28Prompt.Contains("shared empire-wide claim cost for ANY unclaimed wonder across all eras", StringComparison.Ordinal),
                $"FB#103 [L2.8] must label NextClaimThreshold as shared empire-wide across all eras.");
            string ch05 = manuals.ReadChapter("05")?.MarkdownContent ?? string.Empty;
            Assert(ch05.Contains("single shared empire-wide Influence claim cost identical for every unclaimed Cultural Wonder", StringComparison.Ordinal),
                "FB#103 Manual Ch.05 must document shared empire-wide Wonder claim Influence cost.");

            // (b) FB#104: Status=Proposed Alliance treaty carries Bribe=568 as the PRE-COMPUTED Counter-Offer cost ONLY!
            // Signing while Status=Proposed transfers 0 Money; ONLY Status=Countered transfers Money immediately on Sign!
            var dView = BuildBaseEra1View();
            dView.Meta.EmpireIndex = 0;
            dView.Economy.MoneyStock = 412.4f;
            dView.Economy.InfluenceStock = 716.1f;
            dView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                OtherEmpireName = "Khmer",
                OtherFactionName = "Civilization_Era2_KhmerEmpire",
                DiplomaticState = "Peace",
                ActiveAgreements = "NonAggression, AllResourceTrade",
                PendingTreatyPropositions = new List<PendingTreatyPropositionDto>
                {
                    new()
                    {
                        TreatyType = "Alliance",
                        PropositionStatus = "Proposed",
                        InitiatorEmpireIndex = 1,
                        SignerEmpireIndex = 0,
                        TurnProposed = 75,
                        Bribe = 568f
                    }
                },
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "SignTreaty", IsAvailable = true, CanAfford = true },
                    new() { Action = "IgnoreTreaty", IsAvailable = true, CanAfford = true },
                    new() { Action = "CounterTreaty", IsAvailable = true, CanAfford = true },
                    new() { Action = "InsultTreaty", IsAvailable = true, CanAfford = true }
                }
            });

            string dipPanelProp = EnginePanelInspector.InspectPanel(dView, "diplomacy", null);
            Assert(!dipPanelProp.Contains("Bribe=`568` Money", StringComparison.Ordinal) &&
                   dipPanelProp.Contains("0 Money transfer on Sign", StringComparison.Ordinal) &&
                   dipPanelProp.Contains("optional Counter fee=`568` Money ONLY if you Counter", StringComparison.Ordinal),
                $"FB#104 Proposed Alliance panel must NOT print misleading 'Bribe=568 Money' and must clarify 0 Money on Sign. Got:\n{dipPanelProp}");

            var (propPromptText, _) = TurnPromptAssembler.Assemble(dView, manuals, null, null, 0);
            Assert(!propPromptText.Contains("Bribe=`568` Money", StringComparison.Ordinal) &&
                   propPromptText.Contains("0 Money transfer on Sign", StringComparison.Ordinal),
                $"FB#104 [L2.1]/[L2.9] Proposed Alliance prompt must clarify 0 Money on Sign without misleading Bribe=568 Money.");

            // Countered status (Status=Countered, Signer=E0) MUST clearly say YOU pay 568 Money immediately upon signing!
            dView.Diplomacy.MajorRelations[0].PendingTreatyPropositions[0].PropositionStatus = "Countered";
            dView.Diplomacy.MajorRelations[0].AvailableActions.RemoveAll(a => a.Action is "CounterTreaty" or "InsultTreaty");
            string dipPanelCtr = EnginePanelInspector.InspectPanel(dView, "diplomacy", null);
            Assert(dipPanelCtr.Contains("ActiveCounterFee=`568` Money (YOU pay `568` Money immediately upon signing)", StringComparison.Ordinal),
                $"FB#104 Countered Alliance panel must state ActiveCounterFee paid immediately by Signer. Got:\n{dipPanelCtr}");

            // Diff verifier on SignTreaty must echo Money delta (both 0 transfer on Proposed and -568 on Countered)
            var dAfterProp = BuildBaseEra1View();
            dAfterProp.Meta.EmpireIndex = 0;
            dAfterProp.Economy.MoneyStock = 412.4f;
            dAfterProp.Economy.InfluenceStock = 716.1f;
            dAfterProp.Diplomacy.NumberOfAlliances = 1;
            dAfterProp.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1, DiplomaticState = "Alliance", ActiveAgreements = "JoinBattle, CheapTrade, EnterCity, ShareVision"
            });
            var signCmd = new GameActionCommandDto
            {
                ActionId = "c_sign_tr",
                ActionType = "diplomatic_action",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "1", ["action"] = "SignTreaty" }
            };
            var (okProp, msgProp) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                0, signCmd, new GameActionResultDto { Succeeded = true }, dView, dAfterProp);
            Assert(okProp && msgProp.Contains("Money=`412.4 -> 412.4`", StringComparison.Ordinal) &&
                   msgProp.Contains("0` Money transfer", StringComparison.Ordinal),
                $"FB#104 SignTreaty diff verifier must echo Money and clarify 0 Money transfer on Proposed signing. Got: {msgProp}");

            var dAfterCtr = BuildBaseEra1View();
            dAfterCtr.Meta.EmpireIndex = 0;
            dAfterCtr.Economy.MoneyStock = 1000f - 568f;
            dAfterCtr.Economy.InfluenceStock = 716.1f;
            dAfterCtr.Diplomacy.NumberOfAlliances = 1;
            dAfterCtr.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1, DiplomaticState = "Alliance", ActiveAgreements = "JoinBattle, CheapTrade, EnterCity, ShareVision"
            });
            dView.Economy.MoneyStock = 1000f;
            var (okCtr, msgCtr) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                0, signCmd, new GameActionResultDto { Succeeded = true }, dView, dAfterCtr);
            Assert(okCtr && msgCtr.Contains("Money=`1000.0 -> 432.0` (`-568.0`)", StringComparison.Ordinal),
                $"FB#104 SignTreaty diff verifier must echo exact immediate Money delta on Countered signing. Got: {msgCtr}");

            string ch04 = manuals.ReadChapter("04")?.MarkdownContent ?? string.Empty;
            Assert(ch04.Contains("Counter-Offer Money Settlement Rule", StringComparison.Ordinal) &&
                   ch04.Contains("`Status=Proposed` Agreement or Treaty transfers **`0` Money**", StringComparison.Ordinal),
                "FB#104 Manual Ch.04 must document Proposed vs Countered Money settlement timing.");
        });

        Run("199. Patrol #115 (FB#105): AnswerPropositionFirst Distinguishes Own Outbound Offer (OutboundProposalAlreadyPending) vs Genuine Incoming Offer vs Neutral Fallback", () =>
        {
            var baseCmd = new GameActionCommandDto
            {
                ActionId = "c_prop_eco",
                ActionType = "diplomatic_action",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "3", ["action"] = "ProposeEconomicalAgreement" }
            };

            // (a) Own OUTBOUND Alliance proposal (Initiator=E1, Signer=E3): must NOT tell E1 to call SignTreaty on rival's offer!
            var outView = BuildBaseEra1View();
            outView.Meta.EmpireIndex = 1;
            outView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 3,
                OtherEmpireName = "Egyptians",
                DiplomaticState = "Peace",
                PendingTreatyPropositions = new List<PendingTreatyPropositionDto>
                {
                    new() { TreatyType = "Alliance", PropositionStatus = "Proposed", InitiatorEmpireIndex = 1, SignerEmpireIndex = 3, TurnProposed = 78 }
                },
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "ProposeEconomicalAgreement", IsAvailable = false, CanAfford = true, FailureFlags = "WrongTreatyStatus, AnswerPropositionFirst" },
                    new() { Action = "SignTreaty", IsAvailable = false, CanAfford = true, FailureFlags = "WrongEmpire" }
                }
            });
            string? outErr = SimulationOrderToolHandler.ValidateAgainstLiveState(baseCmd, outView);
            Assert(outErr != null &&
                   outErr.Contains("OutboundProposalAlreadyPending", StringComparison.Ordinal) &&
                   outErr.Contains("do NOT call `SignTreaty` on your own outbound offer", StringComparison.Ordinal) &&
                   !outErr.Contains("ALREADY sent a pending proposal awaiting YOUR answer", StringComparison.Ordinal),
                $"FB#105 outbound Alliance offer must report OutboundProposalAlreadyPending and forbid SignTreaty. Got: {outErr}");

            // (b) Genuine INCOMING Alliance proposal (Initiator=E3, Signer=E1): SHOULD guide SignTreaty | IgnoreTreaty | CounterTreaty!
            var inView = BuildBaseEra1View();
            inView.Meta.EmpireIndex = 1;
            inView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 3,
                OtherEmpireName = "Egyptians",
                DiplomaticState = "Peace",
                PendingTreatyPropositions = new List<PendingTreatyPropositionDto>
                {
                    new() { TreatyType = "Alliance", PropositionStatus = "Proposed", InitiatorEmpireIndex = 3, SignerEmpireIndex = 1, TurnProposed = 78 }
                },
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "ProposeEconomicalAgreement", IsAvailable = false, CanAfford = true, FailureFlags = "WrongTreatyStatus, AnswerPropositionFirst" },
                    new() { Action = "SignTreaty", IsAvailable = true, CanAfford = true },
                    new() { Action = "IgnoreTreaty", IsAvailable = true, CanAfford = true },
                    new() { Action = "CounterTreaty", IsAvailable = true, CanAfford = true }
                }
            });
            string? inErr = SimulationOrderToolHandler.ValidateAgainstLiveState(baseCmd, inView);
            Assert(inErr != null &&
                   inErr.Contains("INCOMING TREATY PROPOSITION from Empire #3", StringComparison.Ordinal) &&
                   inErr.Contains("\"SignTreaty\"", StringComparison.Ordinal),
                $"FB#105 genuine incoming treaty must instruct SignTreaty. Got: {inErr}");

            // (c) Ambiguous snapshot (no pending DTO populated, SignTreaty/SignAgreement unavailable): neutral check-panel hint, NEVER blind SignTreaty!
            var ambView = BuildBaseEra1View();
            ambView.Meta.EmpireIndex = 1;
            ambView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 3,
                OtherEmpireName = "Egyptians",
                DiplomaticState = "Peace",
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "ProposeEconomicalAgreement", IsAvailable = false, CanAfford = true, FailureFlags = "WrongTreatyStatus, AnswerPropositionFirst" }
                }
            });
            string? ambErr = SimulationOrderToolHandler.ValidateAgainstLiveState(baseCmd, ambView);
            Assert(ambErr != null &&
                   ambErr.Contains("check `Initiator` vs `Signer`", StringComparison.Ordinal) &&
                   !ambErr.Contains("ALREADY sent a pending proposal awaiting YOUR answer", StringComparison.Ordinal),
                $"FB#105 ambiguous AnswerPropositionFirst must emit neutral check-panel guidance without blindly telling caller to SignTreaty. Got: {ambErr}");

            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            string ch04 = manuals.ReadChapter("04")?.MarkdownContent ?? string.Empty;
            Assert(ch04.Contains("never call `SignTreaty`/`SignAgreement` on your own outbound offer", StringComparison.Ordinal),
                "FB#105 Manual Ch.04 must clarify AnswerPropositionFirst applies to both incoming and outbound proposals.");
        });
    }
}
