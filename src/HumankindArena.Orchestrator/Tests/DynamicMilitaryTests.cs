using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDynamicMilitaryTests(Action<string, Action> Run)
    {
        Run("Army condition follows the current seat and separates missing regeneration from a measured zero", () =>
        {
            var view = Batch2BaseView();
            var army = view.Military.OwnArmies.Single();
            var unit = army.Units.Single();
            army.OwnCondition = new() { StealthRegen = -4, TurnsToDepleteStealth = 2 };
            army.StealthMax = 100;
            army.IsOnWater = army.CanLostAtSea = true;
            unit.OwnCondition = new() { HasPlacedDecoyThisTurn = true, TurnsBeforeDyingInDeepWater = 3 };
            string Inspect() => EnginePanelInspector.InspectPanel(view, "military", "unit:601");
            var first = Inspect();
            Assert(first.Contains("HealthRegen=Unknown") && first.Contains("StealthRegen=-4") && first.Contains("TurnsToDeplete=2") &&
                first.Contains("DecoyPlacedThisTurn=True") && first.Contains("DeepWaterTurnsBeforeDeath=3"), first);
            army.OwnCondition.HealthRegen = 0;
            army.OwnCondition.TurnsToDepleteStealth = 1;
            army.OwnCondition.IsLockedByBattle = false;
            unit.OwnCondition.HasPlacedDecoyThisTurn = false;
            unit.OwnCondition.TurnsBeforeDyingInDeepWater = 0;
            var next = Inspect();
            Assert(next.Contains("HealthRegen=0") && next.Contains("BattleLock=False") && next.Contains("TurnsToDeplete=1") &&
                next.Contains("DecoyPlacedThisTurn=False") && next.Contains("DeepWaterTurnsBeforeDeath=0"), next);
            view.Meta.EmpireIndex = 1;
            Assert(!Inspect().Contains("StealthRegen"), "A different seat cannot inspect the former owner's condition.");
        });

        Run("Healing never rounds an unaffordable quote to the balance or substitutes zero for an unavailable cost", () =>
        {
            var view = Batch2BaseView();
            var army = view.Military.OwnArmies.Single();
            army.OwnCondition = new();
            army.HealthRatio = army.Units.Single().HealthRatio = 0.5f;
            string Read() => EnginePanelInspector.FormatArmyHealStatusTag(army, view);
            Assert(Read().Contains("Unknown"), "Missing heal diagnostics disappeared.");
            army.CanHealNow = army.HealCostKnown = true;
            Assert(!Read().Contains("Cost=0 Money"), "A marker without a price became free.");
            army.HealCost = 0f;
            Assert(Read().Contains("Cost=0 Money"), "A zero quote is known.");
            army.HealCost = 7.025f;
            view.Economy.MoneyStock = 7.01f;
            string? Check() => SimulationOrderToolHandler.ValidateHealUnitsPreflight(view, new() { ["armyGuid"] = "501" });
            Assert(Check()?.Contains("7.025") == true && Read().Contains("7.025"), "A fractionally unaffordable quote passed.");
            view.Economy.MoneyStock = 7.025f;
            Assert(Check() == null, "An exactly covered quote was blocked.");
        });

        Run("Map retains viewer-projected science and follows the selected army's ocean risk independently of era", () =>
        {
            var view = Batch2BaseView();
            view.Meta.BridgeVersion = "0.6.15";
            view.Map.ExploredTerritories.Add(new() { TerritoryIndex = 47, OwnerEmpireIndex = -1 });
            foreach (int x in new[] { 21, 22 })
                view.Map.ExploredHexTiles.Add(new() { TileIndex = 15 * 76 + x, Column = x, Row = 15,
                    TerritoryIndex = 47, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Forest",
                    NodeFlags = "Stoppable", MovementType = "Ground", BaseFims = new() { Science = x == 21 ? 2 : 0 } });
            string hex = LiveMapDatabase.ExecuteMapHex(view, 21, 15, null, null, 1);
            Assert(hex.Contains("Base:[S:+2]") && hex.Contains("7HexOutpostSum:[S:+2"), hex);
            var army = view.Military.OwnArmies.Single();
            army.CanMoveOnWater = true;
            var sea = view.Map.ExploredHexTiles.Last();
            sea.IsWater = true;
            sea.MovementType = "DeepWater";
            string Read() => LiveMapDatabase.FormatRoutePreview(view, army, 22, 15, new() { TerrainOnly = true });
            Assert(!Read().Contains("DEEP WATER WARNING"), "An early era must not override a safe hull.");
            view.EraAndCulture.CurrentEraIndex = 6;
            army.CanLostAtSea = true;
            Assert(Read().Contains("DEEP WATER WARNING") &&
                LiveMapDatabase.ExecuteMapPins(view, "frontiers", army.ArmyGuid).Contains("LostAtSea hazard for armyId=501"),
                "A late era must not suppress an explicit risk.");
        });

        Run("Visible foreign armies never reveal reinforcement candidates and a missing verdict differs from a zero distance", () =>
        {
            for (int viewer = 0; viewer < 4; viewer++)
            {
                var battle = new BattleCompleteState { BattleGuid = 31, AttackerEmpireIndex = viewer, DefenderEmpireIndex = (viewer + 1) % 4 };
                var view = Batch2BaseView(viewer);
                view.Military.OwnArmies.Clear();
                view.Military.ActiveBattles.Add(battle);
                string Summary() => EnginePanelInspector.FormatBattleReportPromptSuffix(battle, viewer) +
                    EnginePanelInspector.InspectPanel(view, "military", null);
                string baseline = Summary();
                battle.Reinforcements.Add(new()
                {
                    ArmyGuid = 789, EmpireIndex = battle.DefenderEmpireIndex, IsVisibleToViewer = true, CanJoin = true
                });
                Assert(Summary() == baseline, "Even the count must exclude another player's candidate list.");
                var own = new BattleReinforcementDto
                {
                    ArmyGuid = 123, EmpireIndex = viewer, OwnCandidate = true, IsVisibleToViewer = true,
                    DestinationTileIndex = 0, DistanceToBattle = 0
                };
                battle.Reinforcements.Add(own);
                Assert(Summary().Contains("dist=0") && Summary().Contains("DirectJoin=Unknown") &&
                    Summary().Contains("OwnJoinUnknown=1") && !Summary().Contains("789"), Summary());
                own.CanJoinHere = own.CanJoinAtDestination = false;
                Assert(Summary().Contains("DirectJoin=False") && !Summary().Contains("OwnJoinUnknown"), Summary());
            }
        });

        Run("Viewer battle role, phase clock, tactical stats and reinforcement position follow a fresh observation", () =>
        {
            var view = Batch2BaseView();
            var army = view.Military.OwnArmies.Single();
            var battle = new BattleCompleteState
            {
                BattleGuid = 31, AttackerEmpireIndex = 1, DefenderEmpireIndex = 0, BattleState = "Confirmation",
                ViewerTurn = new() { EmpireIndex = 0, BattleState = "Confirmation", ConfirmationTimeLimitSeconds = 40,
                    ConfirmationElapsedSeconds = 9, CanRetreatNow = false },
                Report = new() { Available = true }
            };
            view.Military.ActiveBattles.Add(battle);
            var row = new BattleReinforcementDto
            {
                EmpireIndex = 0, ArmyGuid = army.ArmyGuid, TileIndex = army.TileIndex, DestinationTileIndex = 0,
                OwnCandidate = true, IsVisibleToViewer = true, CanJoinHere = false, CanJoinAtDestination = true
            };
            battle.Reinforcements.Add(row);
            view.Map.ExploredHexTiles.Add(new() { TileIndex = 0, VisibilityState = "Detected" });
            string Inspect() => EnginePanelInspector.InspectPanel(view, "military", "battle:31");
            string first = Inspect();
            Assert(first.Contains("OwnRole=Defender") && first.Contains("Retreat=False") && first.Contains("remaining=31s") &&
                   first.Contains("DirectJoin=False") && !first.Contains("Approach="), first);
            view.Map.ExploredHexTiles[0].VisibilityState = "LiveVisible";
            battle.ViewerTurn.ConfirmationElapsedSeconds = 45;
            Assert(Inspect().Contains("remaining=0s") && Inspect().Contains("Approach=(0,0) JoinAtPosition=True"), Inspect());
            Assert(!row.CanRequestJoin(false) && row.CanRequestJoin(true), "Direct join and approach have distinct checks.");
            row.CanJoinAtDestination = false;
            Assert(!row.CanRequestJoin(true), "A rejected destination was allowed.");
            battle.ViewerTurn.BattleState = battle.BattleState = "ContenderRound";
            battle.Report.Units.Add(new() { EmpireIndex = 0, IsVisibleToViewer = true,
                ViewerTurn = new() { DamageResistance = 0.75f, IgnoreLineOfSight = false, VeterancyLevel = 2 } });
            string next = Inspect();
            Assert(!next.Contains("remaining=") && next.Contains("Resistance=0.75") && next.Contains("IgnoreLineOfSight=False"), next);
            battle.DefenderEmpireIndex = 3;
            battle.ViewerTurn.ViewerRole = "Reinforcement";
            Assert(Inspect().Contains("No matching participant"),"A role label alone granted access to a battle.");
            battle.ViewerTurn.OwnContenderVerified=true;
            battle.ViewerTurn.OwnGroupRole="Defender";
            Assert(Inspect().Contains("OwnRole=Reinforcement") && !Inspect().Contains("Retreat="),
                "An actual contender can see its own controls without gaining the leader's withdrawal.");
            view.Meta.EmpireIndex = 2;
            Assert(Inspect().Contains("No matching participant"), "Unrelated viewer received tactical details.");
        });
    }
}
