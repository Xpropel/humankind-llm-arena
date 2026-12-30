using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    /// <summary>
    /// MR-03 Alpha verification suite:
    /// - P1-6: Airports/Aerodromes explicit labeling across prompt section, military overview panel,
    ///   and military:air (including per-hex DefinitionName + DistrictGuid on extra built facilities).
    /// - P1-7: Hardened legacy MilitaryDiffVerifier branches (manage_siege, disband_units,
    ///   upgrade_units, heal_units) with zero -0.5f treasury shortcuts and zero fake Applied paths.
    /// - P2-6: steal_trade strict armyGuid binding via unique own-army occupancy + Army.State.
    /// - ds1017_t93 UX: military:previews prefers active besieged/engaged own army over idle army.
    /// - P1-5: EmpireTurnToolSession clean partial split (all files <= 500 lines) & all 8 Blueprint §3 invariants.
    /// </summary>
    internal static void RunMR03MilitaryAndSessionSplitTests(Action<string, Action> run)
    {
        static EmpireCompleteHumanView BuildBaseView(
            int seat = 1,
            int turn = 93,
            int frame = 500,
            string? bridgeVersion = null) => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = bridgeVersion ?? ArenaRelease.Current,
                GameId = "mr03-game",
                LoadId = "mr03-load",
                SandboxFrame = frame,
                Turn = turn,
                WorldWidth = 100,
                WorldHeight = 50,
                EmpireIndex = seat,
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                EmpireName = $"Empire{seat}",
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = seat, IsSelf = true, IsAlive = true },
                    new() { EmpireIndex = 2, IsAlive = true }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 5,
                CurrentEraName = "Contemporary",
                CurrentFactionName = "Faction_Test"
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 1000f,
                MoneyStockExact = 1000m,
                InfluenceStock = 500f,
                InfluenceStockExact = 500m
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                TotalWorldTiles = 5000,
                ExploredHexTiles = Enumerable.Range(0, 10)
                    .Select(i => new HexTileCompleteState
                    {
                        TileIndex = i, Column = i, Row = 0, TerrainType = "Plain",
                        VisibilityState = i <= 4 ? "LiveVisible" : "ExploredFogged"
                    }).ToList()
            },
            Military = new MilitaryCompleteState()
        };

        static GameActionResultDto OkTicket(string id, string actionType, string orderType) => new()
        {
            ActionId = id,
            ActionType = actionType,
            OrderType = orderType,
            Succeeded = true,
            OrderResponse = "Valid",
            PostOrderResponse = "Valid"
        };

        static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            dir = new DirectoryInfo(Directory.GetCurrentDirectory());
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new InvalidOperationException("Could not locate repo root containing HumankindLLMArena.sln.");
        }

        // ---------------------------------------------------------------------
        // 1. P1-6: Airports vs Aerodromes clarity + per-hex DefinitionName/DistrictGuid
        // ---------------------------------------------------------------------
        run("MR03-P1-6: prompt, military overview, and military:air distinguish Aerodromes, AirportSpawnSites, and extra built DistrictGuids", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 356, frame: 900);
            var aeroTiles = new List<int>();
            for (int i = 0; i < 9; i++)
            {
                int t = 10 * 100 + (10 + i);
                aeroTiles.Add(t);
                view.Military.AirportTileIndices.Add(t);
                view.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = (ulong)(900 + i),
                    Name = $"AeroCity{i}",
                    Status = "City",
                    Districts = new List<DistrictCompleteState>
                    {
                        new() { DistrictGuid = (ulong)(20000 + i), DefinitionName = "Extension_Base_Airfield", TileIndex = t, Status = "Normal" }
                    },
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new() { DefinitionName = "AirUnit_Era6_Common_JetFighter", Category = "AirUnit", IsAvailable = false, FailureFlags = "NoAirSpawnPointAvailable" }
                    }
                });
            }

            // Add 3 built City Airports outside native AirFields (matching ds1017_t356 scenario).
            int[] extraPortTiles = { 20 * 100 + 30, 21 * 100 + 31, 22 * 100 + 32 };
            ulong[] extraPortGuids = { 55101UL, 55102UL, 55103UL };
            for (int i = 0; i < extraPortTiles.Length; i++)
            {
                view.Settlements[i].Districts.Add(new DistrictCompleteState
                {
                    DistrictGuid = extraPortGuids[i],
                    DefinitionName = "Extension_Base_Airport",
                    TileIndex = extraPortTiles[i],
                    Status = "Normal"
                });
            }

            string prompt = TurnPromptAssembler.Assemble(view, new ManualRepository()).PromptMarkdown;
            Assert(prompt.Contains("Aerodromes=`9`", StringComparison.Ordinal) &&
                   prompt.Contains("AirportSpawnSites=`0`", StringComparison.Ordinal) &&
                   prompt.Contains("ExtraBuiltCityAirports=`3`", StringComparison.Ordinal) &&
                   !prompt.Contains("Airports=`9`", StringComparison.Ordinal),
                $"Prompt section must never print bare Airports=`9` for 9 Aerodromes:\n{prompt}");

            string milOverview = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(milOverview.Contains("Aerodromes=`9`", StringComparison.Ordinal) &&
                   milOverview.Contains("AirportSpawnSites=`0`", StringComparison.Ordinal) &&
                   milOverview.Contains("ExtraBuiltCityAirports=`3`", StringComparison.Ordinal) &&
                   milOverview.Contains("**Airfields/Airports**:", StringComparison.Ordinal) &&
                   !milOverview.Contains("Airports=`9`", StringComparison.Ordinal) &&
                   !milOverview.Contains("**Airports**:", StringComparison.Ordinal),
                $"Military overview panel must separate Aerodromes vs AirportSpawnSites:\n{milOverview}");

            string airPanel = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(airPanel.Contains("- Built City Airports outside native AirFields (3):", StringComparison.Ordinal) &&
                   airPanel.Contains("(30,20): `Extension_Base_Airport`, districtGuid=55101", StringComparison.Ordinal) &&
                   airPanel.Contains("(31,21): `Extension_Base_Airport`, districtGuid=55102", StringComparison.Ordinal) &&
                   airPanel.Contains("(32,22): `Extension_Base_Airport`, districtGuid=55103", StringComparison.Ordinal),
                $"military:air must include exact DefinitionName and DistrictGuid for extra built City Airports:\n{airPanel}");

            // Non-hoisted (<4 cities) inline header must also include DefinitionName + DistrictGuid,
            // and omit districtGuid when DistrictGuid == 0 (zero invention).
            var small = BuildBaseView(seat: 0, turn: 356, frame: 901);
            int sAero = 10 * 100 + 12, sPort = 15 * 100 + 25, sPortNoGuid = 16 * 100 + 26;
            small.Military.AirportTileIndices.Add(sAero);
            small.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 1001,
                Name = "SmallCity0",
                Status = "City",
                Districts = new List<DistrictCompleteState>
                {
                    new() { DistrictGuid = 60001UL, DefinitionName = "Extension_Base_Airfield", TileIndex = sAero, Status = "Normal" },
                    new() { DistrictGuid = 60002UL, DefinitionName = "Extension_Base_Airport", TileIndex = sPort, Status = "Normal" },
                    new() { DistrictGuid = 0UL, DefinitionName = "Extension_Base_Airport", TileIndex = sPortNoGuid, Status = "Normal" }
                }
            });
            string smallPanel = EnginePanelInspector.InspectPanel(small, "military", "air");
            Assert(smallPanel.Contains("Built City Airports outside native AirFields (2):", StringComparison.Ordinal) &&
                   smallPanel.Contains("(25,15): `Extension_Base_Airport`, districtGuid=60002", StringComparison.Ordinal) &&
                   smallPanel.Contains("(26,16): `Extension_Base_Airport`", StringComparison.Ordinal) &&
                   !smallPanel.Contains("districtGuid=0", StringComparison.Ordinal),
                $"Inline military:air header must list real DistrictGuids and never fabricate districtGuid=0:\n{smallPanel}");
        });

        // ---------------------------------------------------------------------
        // 2. P1-7: Hardened legacy MilitaryDiffVerifier branches (Bridge 0.6.9)
        // ---------------------------------------------------------------------
        run("MR03-P1-7: legacy manage_siege, disband_units, upgrade_units, and heal_units fail closed without domain state evidence", () =>
        {
            static EmpireCompleteHumanView LegacyView(int seat = 1, int frame = 200) => BuildBaseView(seat, 90, frame, "0.6.9");

            // (a) manage_siege
            var sCmd = new GameActionCommandDto { ActionId = "ms-1", ActionType = "manage_siege", Parameters = new() { ["battleGuid"] = "900", ["decision"] = "assault" } };
            var sTick = OkTicket("ms-1", "manage_siege", "OrderBattleLaunchCityAssault");

            // Missing before siege -> PendingOrUnverified
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, sCmd, sTick, LegacyView(frame: 200), LegacyView(frame: 201)).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Legacy manage_siege without pre-order battle/siege must be PendingOrUnverified.");

            // Unchanged state -> PendingOrUnverified
            var bSiege = LegacyView(frame: 200);
            bSiege.Military.ActiveBattles.Add(new BattleCompleteState { BattleGuid = 900, BattleType = "Siege", BattleState = "Siege", AttackerEmpireIndex = 1, DefenderEmpireIndex = 2 });
            var aSiegeSame = LegacyView(frame: 201);
            aSiegeSame.Military.ActiveBattles.Add(new BattleCompleteState { BattleGuid = 900, BattleType = "Siege", BattleState = "Siege", AttackerEmpireIndex = 1, DefenderEmpireIndex = 2 });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, sCmd, sTick, bSiege, aSiegeSame).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Legacy manage_siege with unchanged BattleState must be PendingOrUnverified.");

            // Disappearance with NO RetainedBattleResult or BattleAftermath -> PendingOrUnverified
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, sCmd, sTick, bSiege, LegacyView(frame: 201)).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Legacy manage_siege disappearance without closure report must be PendingOrUnverified.");

            // Transition to Deployment -> Applied
            var aSiegeMoved = LegacyView(frame: 201);
            aSiegeMoved.Military.ActiveBattles.Add(new BattleCompleteState { BattleGuid = 900, BattleType = "Siege", BattleState = "Deployment", AttackerEmpireIndex = 1, DefenderEmpireIndex = 2 });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, sCmd, sTick, bSiege, aSiegeMoved).Outcome == OrderOutcomeKind.Applied,
                "Legacy manage_siege with concrete BattleState transition must be Applied.");

            // Closure with RetainedBattleResult -> Applied
            var aSiegeClosed = LegacyView(frame: 201);
            aSiegeClosed.Military.RetainedBattleResults.Add(new RetainedBattleResult { BattleGuid = 900, ViewerEmpireIndex = 1 });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, sCmd, sTick, bSiege, aSiegeClosed).Outcome == OrderOutcomeKind.Applied,
                "Legacy manage_siege closed with RetainedBattleResult must be Applied.");

            // (b) upgrade_units: treasury drop alone must NOT verify Applied
            var uCmd = new GameActionCommandDto { ActionId = "ug-1", ActionType = "upgrade_units", Parameters = new() { ["entityGuid"] = "501", ["unitGuids"] = "5001" } };
            var uTick = OkTicket("ug-1", "upgrade_units", "OrderUpgradeUnits");
            var bArm = LegacyView(frame: 200);
            bArm.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 501, OwnerEmpireIndex = 1, TileIndex = 2, HealthRatio = 0.5f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 5001, DefinitionName = "Unit_Warrior", HealthRatio = 0.5f } }
            });
            var aMoneyDropOnly = LegacyView(frame: 201);
            aMoneyDropOnly.Economy.MoneyStock = 500f; // unrelated -500 treasury drop
            aMoneyDropOnly.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 501, OwnerEmpireIndex = 1, TileIndex = 2, HealthRatio = 0.5f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 5001, DefinitionName = "Unit_Warrior", HealthRatio = 0.5f } }
            });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, uCmd, uTick, bArm, aMoneyDropOnly).Outcome == OrderOutcomeKind.Failed,
                "Legacy upgrade_units must reject treasury drop alone without unit DefinitionName change.");

            var aUpgOk = LegacyView(frame: 201);
            aUpgOk.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 501, OwnerEmpireIndex = 1, TileIndex = 2, HealthRatio = 0.5f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 5001, DefinitionName = "Unit_Swordsman", HealthRatio = 0.5f } }
            });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, uCmd, uTick, bArm, aUpgOk).Outcome == OrderOutcomeKind.Applied,
                "Legacy upgrade_units must verify matching UnitGuid DefinitionName change.");

            // (c) heal_units: treasury drop alone must NOT verify Applied (army + squadron)
            var hCmd = new GameActionCommandDto { ActionId = "hl-1", ActionType = "heal_units", Parameters = new() { ["entityGuid"] = "501", ["unitGuids"] = "5001" } };
            var hTick = OkTicket("hl-1", "heal_units", "OrderHealUnits");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, hCmd, hTick, bArm, aMoneyDropOnly).Outcome == OrderOutcomeKind.Failed,
                "Legacy heal_units (army) must reject treasury drop alone without HP increase.");

            var bSq = LegacyView(frame: 200);
            bSq.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 801, OwnerEmpireIndex = 1, TileIndex = 2, HealthRatio = 0.5f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 8001, DefinitionName = "Unit_Biplane", HealthRatio = 0.5f } }
            });
            var aSqDropOnly = LegacyView(frame: 201);
            aSqDropOnly.Economy.MoneyStock = 500f;
            aSqDropOnly.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 801, OwnerEmpireIndex = 1, TileIndex = 2, HealthRatio = 0.5f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 8001, DefinitionName = "Unit_Biplane", HealthRatio = 0.5f } }
            });
            var hSqCmd = new GameActionCommandDto { ActionId = "hl-sq", ActionType = "heal_units", Parameters = new() { ["entityGuid"] = "801", ["unitGuids"] = "8001" } };
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, hSqCmd, hTick, bSq, aSqDropOnly).Outcome == OrderOutcomeKind.Failed,
                "Legacy heal_units (squadron) must reject treasury drop alone without HP increase.");

            var aHealOk = LegacyView(frame: 201);
            aHealOk.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 501, OwnerEmpireIndex = 1, TileIndex = 2, HealthRatio = 1.0f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 5001, DefinitionName = "Unit_Warrior", HealthRatio = 1.0f } }
            });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, hCmd, hTick, bArm, aHealOk).Outcome == OrderOutcomeKind.Applied,
                "Legacy heal_units (army) must verify positive HP increase.");

            // (d) disband_units: RosterEvidence intentionally keeps legacy 0.6.9 disband_units fail-closed (PendingOrUnverified),
            // and MilitaryDiffVerifier.TryVerifyMilitaryDiff rejects missing bArmy, partial vanishing, merge-into-other-army, and battle loss.
            var dCmd = new GameActionCommandDto { ActionId = "ds-1", ActionType = "disband_units", Parameters = new() { ["entityGuid"] = "501", ["unitGuids"] = "5001" } };
            var dTick = OkTicket("ds-1", "disband_units", "OrderDisbandUnits");
            var tryMil = typeof(SimulationOrderToolHandler).GetMethod(
                "TryVerifyMilitaryDiff",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert(tryMil != null, "Could not locate TryVerifyMilitaryDiff.");
            (bool VerifiedOk, string Feedback)? InvokeMil(EmpireCompleteHumanView b, EmpireCompleteHumanView a) =>
                ((ValueTuple<bool, string>?)tryMil!.Invoke(null, new object[] { 1, dCmd, dTick, b, a, dCmd.Parameters, "disband_units", 100 }));

            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, dCmd, dTick, LegacyView(frame: 200), LegacyView(frame: 201)).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Legacy disband_units with missing pre-order army must never return Applied.");
            Assert(InvokeMil(LegacyView(frame: 200), LegacyView(frame: 201)) == null,
                "TryVerifyMilitaryDiff disband_units with missing pre-order army must return null.");

            var bTwo = LegacyView(frame: 200);
            bTwo.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 501, OwnerEmpireIndex = 1, TileIndex = 2,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 5001 }, new() { UnitGuid = 5002 } }
            });
            Assert(InvokeMil(bTwo, LegacyView(frame: 201)) == null,
                "Legacy partial disband_units where entire army vanished must return null (PendingOrUnverified).");

            var aMerged = LegacyView(frame: 201);
            aMerged.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 501, OwnerEmpireIndex = 1, TileIndex = 2,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 5002 } }
            });
            aMerged.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 502, OwnerEmpireIndex = 1, TileIndex = 3,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 5001 } }
            });
            Assert(InvokeMil(bTwo, aMerged) == null,
                "Legacy disband_units must not confirm when removed unit moved into another own army.");

            var aDisbandBattle = LegacyView(frame: 201);
            aDisbandBattle.Military.ActiveBattles.Add(new BattleCompleteState { BattleGuid = 999, AttackerMainArmyGuid = 501, IsFinished = false });
            Assert(InvokeMil(bArm, aDisbandBattle) == null,
                "Legacy full disband_units must not confirm when army appears in an active battle.");

            var aDisbandPartialOk = LegacyView(frame: 201);
            aDisbandPartialOk.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 501, OwnerEmpireIndex = 1, TileIndex = 2,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 5002 } }
            });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, dCmd, dTick, bTwo, aDisbandPartialOk).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "RosterEvidence must keep legacy 0.6.9 disband_units fail-closed without ObservedDisband.");
            Assert(InvokeMil(bTwo, aDisbandPartialOk)?.VerifiedOk == true,
                "TryVerifyMilitaryDiff partial disband_units removing selected unit absent from all OwnArmies must be VerifiedOk.");

            Assert(InvokeMil(bArm, LegacyView(frame: 201))?.VerifiedOk == true,
                "TryVerifyMilitaryDiff full-army disband_units removing all units cleanly must be VerifiedOk.");

            // (e) CS8602 null-safety smoke check on move_army with null OwnArmies/VisibleForeignArmies
            var mBefore = LegacyView(frame: 200);
            mBefore.Military.OwnArmies = null!;
            var mAfter = LegacyView(frame: 201);
            mAfter.Military.VisibleForeignArmies = null!;
            mAfter.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 501, OwnerEmpireIndex = 1, TileIndex = 3, Column = 3, Row = 0,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 5001, MovementRatio = 0f } }
            });
            var mCmd = new GameActionCommandDto { ActionId = "mv-n", ActionType = "move_army", Parameters = new() { ["armyGuid"] = "501", ["tileIndex"] = "3" } };
            var mOut = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, mCmd, OkTicket("mv-n", "move_army", "OrderGoTo"), mBefore, mAfter);
            Assert(mOut.Outcome == OrderOutcomeKind.Failed && mOut.Feedback.Contains("Army `501`", StringComparison.Ordinal),
                $"move_army null-safety check failed (must not throw or fabricate -1->3 move): {mOut}");
        });

        // ---------------------------------------------------------------------
        // 3. P2-6: steal_trade strict armyGuid binding
        // ---------------------------------------------------------------------
        run("MR03-P2-6: steal_trade binds armyGuid via unique own-army occupancy and live Army.State", () =>
        {
            static EmpireCompleteHumanView TradeView(int frame, string state501, bool addTheft, bool addSecondArmyAtTile2 = false)
            {
                var v = BuildBaseView(seat: 1, turn: 80, frame: frame);
                v.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = 501, OwnerEmpireIndex = 1, TileIndex = 2, Column = 2, Row = 0,
                    UnitsTotalCount = 1, IsLocked = false, State = state501,
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 5001, DefinitionName = "Unit_Agent" } }
                });
                if (addSecondArmyAtTile2)
                {
                    v.Military.OwnArmies.Add(new ArmyCompleteState
                    {
                        ArmyGuid = 502, OwnerEmpireIndex = 1, TileIndex = 2, Column = 2, Row = 0,
                        UnitsTotalCount = 1, IsLocked = false, State = "StealingTrade",
                        Units = new List<UnitCompleteState> { new() { UnitGuid = 5002, DefinitionName = "Unit_Agent" } }
                    });
                }
                if (addTheft)
                {
                    v.Military.ActiveTradeThefts.Add(new ActiveTradeTheftDto
                    {
                        StealerEmpireIndex = 1, TileIndex = 2, AllocationVerified = true, IsStealing = true
                    });
                }
                return v;
            }

            var startCmd = new GameActionCommandDto { ActionId = "st-1", ActionType = "steal_trade", Parameters = new() { ["armyGuid"] = "501", ["tileIndex"] = "2", ["stop"] = "false" } };
            var startTick = OkTicket("st-1", "steal_trade", "OrderStealTrade");
            var stopCmd = new GameActionCommandDto { ActionId = "st-2", ActionType = "steal_trade", Parameters = new() { ["armyGuid"] = "501", ["tileIndex"] = "2", ["stop"] = "true" } };
            var stopTick = OkTicket("st-2", "steal_trade", "OrderStealTrade");

            // Positive live start & stop
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, startCmd, startTick, TradeView(200, "Idle", false), TradeView(201, "StealingTrade", true)).Outcome == OrderOutcomeKind.Applied,
                "Live steal_trade start (Idle -> StealingTrade, unique army) must be Applied.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, stopCmd, stopTick, TradeView(200, "StealingTrade", true), TradeView(201, "Idle", false)).Outcome == OrderOutcomeKind.Applied,
                "Live steal_trade stop (StealingTrade -> Idle, unique army) must be Applied.");

            // Negative: unrelated theft row while army stays Idle
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, startCmd, startTick, TradeView(200, "Idle", false), TradeView(201, "Idle", true)).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "steal_trade must reject unrelated theft row when army State remains Idle.");

            // Negative: second own army on same tile creates ambiguity
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, startCmd, startTick, TradeView(200, "Idle", false, true), TradeView(201, "StealingTrade", true, true)).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "steal_trade must reject ambiguous tile occupancy with two own armies.");

            // Negative: already StealingTrade on start
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, startCmd, startTick, TradeView(200, "StealingTrade", false), TradeView(201, "StealingTrade", true)).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "steal_trade start must reject army already in StealingTrade state.");

            // Negative: stop while still StealingTrade or previously Idle
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, stopCmd, stopTick, TradeView(200, "StealingTrade", true), TradeView(201, "StealingTrade", false)).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "steal_trade stop must reject army still in StealingTrade state.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, stopCmd, stopTick, TradeView(200, "Idle", true), TradeView(201, "Idle", false)).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "steal_trade stop must reject army that was previously Idle.");
        });

        // ---------------------------------------------------------------------
        // 4. ds1017_t93 UX Pick: military:previews prefers besieged/engaged army
        // ---------------------------------------------------------------------
        run("MR03-PreviewUX: military:previews prefers active besieged or battle-engaged own army over earlier idle army", () =>
        {
            // Besieged army 3752 must beat earlier idle army 2767.
            var siegeView = BuildBaseView(seat: 0, turn: 93, frame: 300);
            siegeView.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = 2767UL, OwnerEmpireIndex = 0, TileIndex = 10, State = "Idle", Units = new() { new() { UnitGuid = 11UL } } });
            siegeView.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = 3752UL, OwnerEmpireIndex = 0, TileIndex = 20, State = "Idle", Units = new() { new() { UnitGuid = 22UL } } });
            siegeView.Military.ActiveSieges.Add(new SiegeSummaryDto { SiegeGuid = 800UL, BattleGuid = 900UL, BesiegerEmpireIndex = 0, DefenderEmpireIndex = 2, TileIndex = 20 });
            siegeView.Military.ActiveBattles.Add(new BattleCompleteState { BattleGuid = 900UL, BattleType = "Siege", AttackerEmpireIndex = 0, DefenderEmpireIndex = 2, AttackerMainArmyGuid = 3752UL, IsFinished = false });
            string siegePrev = EnginePanelInspector.InspectPanel(siegeView, "military", "previews");
            Assert(siegePrev.Contains("`army_actions:3752`", StringComparison.Ordinal) &&
                   siegePrev.Contains("`veterancy:22`", StringComparison.Ordinal) &&
                   !siegePrev.Contains("`army_actions:2767`", StringComparison.Ordinal),
                $"military:previews must prefer besieged army 3752 over idle army 2767:\n{siegePrev}");

            // Engaged battle army beats earlier idle army when no siege exists.
            var battleView = BuildBaseView(seat: 0, turn: 93, frame: 301);
            battleView.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = 2767UL, OwnerEmpireIndex = 0, TileIndex = 10, State = "Idle", Units = new() { new() { UnitGuid = 11UL } } });
            battleView.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = 4400UL, OwnerEmpireIndex = 0, TileIndex = 30, State = "Idle", Units = new() { new() { UnitGuid = 44UL } } });
            battleView.Military.ActiveBattles.Add(new BattleCompleteState { BattleGuid = 901UL, BattleType = "Field", AttackerEmpireIndex = 0, DefenderEmpireIndex = 2, AttackerMainArmyGuid = 4400UL, IsFinished = false });
            string battlePrev = EnginePanelInspector.InspectPanel(battleView, "military", "previews");
            Assert(battlePrev.Contains("`army_actions:4400`", StringComparison.Ordinal) &&
                   battlePrev.Contains("`veterancy:44`", StringComparison.Ordinal),
                $"military:previews must prefer active-battle army 4400:\n{battlePrev}");

            // Seat isolation: foreign army in siege must never be suggested.
            var foreignView = BuildBaseView(seat: 0, turn: 93, frame: 302);
            foreignView.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = 2767UL, OwnerEmpireIndex = 0, TileIndex = 10, State = "Idle", Units = new() { new() { UnitGuid = 11UL } } });
            foreignView.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = 9999UL, OwnerEmpireIndex = 2, TileIndex = 20, State = "Idle", Units = new() { new() { UnitGuid = 99UL } } });
            foreignView.Military.ActiveSieges.Add(new SiegeSummaryDto { SiegeGuid = 802UL, BattleGuid = 902UL, BesiegerEmpireIndex = 2, DefenderEmpireIndex = 3, TileIndex = 20 });
            string isoPrev = EnginePanelInspector.InspectPanel(foreignView, "military", "previews");
            Assert(isoPrev.Contains("`army_actions:2767`", StringComparison.Ordinal) &&
                   !isoPrev.Contains("9999", StringComparison.Ordinal),
                $"military:previews must never suggest foreign army 9999:\n{isoPrev}");
        });

        // ---------------------------------------------------------------------
        // 5. P1-5: EmpireTurnToolSession clean partial split & Blueprint §3 invariants
        // ---------------------------------------------------------------------
        run("MR03-P1-5: EmpireTurnToolSession partial split stays <= 500 lines/file and preserves all 8 Blueprint §3 invariants", () =>
        {
            string root = FindRepoRoot();
            string orchDir = Path.Combine(root, "src", "HumankindArena.Orchestrator");
            string[] partials =
            {
                "EmpireTurnToolSession.cs",
                "EmpireTurnToolSession.Palette.cs",
                "EmpireTurnToolSession.Input.cs",
                "EmpireTurnToolSession.Dispatch.cs",
                "EmpireTurnToolSession.RoundExecution.cs",
                "EmpireTurnToolSession.Progress.cs",
                "EmpireTurnToolSession.Combat.cs"
            };

            foreach (string file in partials)
            {
                string fullPath = Path.Combine(orchDir, file);
                Assert(File.Exists(fullPath), $"Missing EmpireTurnToolSession partial file: {file}");
                int lines = File.ReadAllLines(fullPath).Length;
                Assert(lines <= 500, $"{file} must stay <= 500 lines (got {lines}).");
            }

            string core = File.ReadAllText(Path.Combine(orchDir, "EmpireTurnToolSession.cs"));
            string palette = File.ReadAllText(Path.Combine(orchDir, "EmpireTurnToolSession.Palette.cs"));
            int preserveIdx = core.IndexOf("profile.PreserveToolHistory()", StringComparison.Ordinal);
            int toolOnlyIdx = core.IndexOf("ToolOutputContinuationCompactor.ApplyToolOutputsOnly(messages)", StringComparison.Ordinal);
            int legacyApplyIdx = core.IndexOf("ContinuationPromptBudget.Apply(messages)", StringComparison.Ordinal);
            int userPromptIdx = core.IndexOf("userPrompt", StringComparison.Ordinal);

            Assert(core.Contains("TurnPromptAssembler.WakeUpReply(", StringComparison.Ordinal) &&
                   preserveIdx >= 0 && toolOnlyIdx > preserveIdx && legacyApplyIdx > toolOnlyIdx &&
                   userPromptIdx >= 0 && legacyApplyIdx > userPromptIdx &&
                   core.Contains("NeedsFreshViewBeforeNextMutation", StringComparison.Ordinal) &&
                   core.Contains("FinalizeSequentialToolView", StringComparison.Ordinal) &&
                   core.Contains("WonderPlacementEnricher.EnrichAsync", StringComparison.Ordinal) &&
                   core.Contains("WonderPlacementEnricher.ApplyCachedResults", StringComparison.Ordinal) &&
                   core.Contains("continuationChars: continuationMetrics.Chars", StringComparison.Ordinal) &&
                   core.Contains("continuationRawChars: continuationMetrics.RawChars", StringComparison.Ordinal) &&
                   core.Contains("InjectRoundCapNoticeIfNeeded", StringComparison.Ordinal) &&
                   core.Contains("progress.Complete", StringComparison.Ordinal) &&
                   core.Contains("promptChars: assembledPrompt.Length", StringComparison.Ordinal) &&
                   !core.Contains("RecordTurnAutoFinalized", StringComparison.Ordinal) &&
                   !(core + palette).Contains("AutoFinalizedByRoundCap", StringComparison.Ordinal) &&
                   (core + palette).Contains("BuildRoundCapNoticeText", StringComparison.Ordinal),
                "EmpireTurnToolSession.cs split broke one or more Blueprint §3 source-text invariants.");
        });
    }
}
