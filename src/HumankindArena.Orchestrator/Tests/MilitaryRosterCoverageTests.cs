using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunMilitaryRosterCoverageTests(Action<string, Action> Run)
    {
        Run("Military detail maps an own army to per-unit visibility, upkeep, movement and engine status", () =>
        {
            var v = new EmpireCompleteHumanView();
            v.Meta.EmpireIndex = 3;
            var a = new ArmyCompleteState
            {
                ArmyGuid = 703, OwnerEmpireIndex = 3, HealthRatio = 1, MovementSpeed = 4,
                OwnCondition = new() { InHealingArea = true, CanTrespass = false, BattleRole = "Stale" },
                AvailableUnitTags = { "CoastalVessel:EveryUnit" },
                Units = { new UnitCompleteState
                {
                    UnitGuid = 704, DefinitionName = "LandUnit_Era3_Common_Knights", LocalizedName = "Knights",
                    Experience = 13.48f, VisionRange = 2, AttackRange = 1, Upkeep = 14, MovementRatio = .25f,
                    HealthRatio = 1, LandSpeed = 6, NavalSpeed = 7, IsEmbarked = true, AntiAirCombatStrength = -1
                } }
            };
            v.Military.OwnArmies.Add(a);
            v.Military.OwnArmies.Add(new ArmyCompleteState { OwnerEmpireIndex = 3, ArmyGuid = 914 });
            string detail = EnginePanelInspector.InspectPanel(v, "military", "703");
            foreach (var part in new[] { "unitId=704", "XP=13.48", "Vision=2", "TacticalRange=1", "Upkeep=14/t",
                "LandSpeed=6", "NavalSpeed=7", "MovementLeft=25%", "AntiAir=Unknown", "Embarked=True",
                "InHealingArea=True", "CanTrespass=False", "CoastalVessel:EveryUnit" })
                Assert(detail.Contains(part), "Missing per-army field " + part);
            Assert(!detail.Contains("armyId=914") && !detail.Contains("Stale"), "Return only the requested stack and a current role.");
            a.OwnCondition = null!;
            Assert(!EnginePanelInspector.InspectPanel(v, "military", "703").Contains("InHealingArea="),
                "Old snapshots must not invent recovery permissions.");
        });

        Run("Upgrade access uses the matching target and the viewer's appeared resources", () =>
        {
            var v = new EmpireCompleteHumanView();
            v.Meta.EmpireIndex = 2;
            var unit = new UnitCompleteState
            {
                UnitGuid = 89, HasUpgrade = true, UpgradeDefinitionName = "Target", UpgradeRequirementsFor = "Target",
                DefinitionName = "Scout", LocalizedName = "Scout", HealthRatio = 1,
                UpgradeRequirements = { new ResourceRequirementDto
                    { ResourceDefinitionName = "Strategic03", MinimalLevelAccess = 1, OptimalLevelAccess = 2 } }
            };
            v.Military.OwnArmies.Add(new ArmyCompleteState { OwnerEmpireIndex = 2, ArmyGuid = 88, Units = { unit }, HealthRatio = 1 });
            var resource = new EmpireResourceStateDto { Name = "Strategic03", LocalizedName = "Iron", TotalAccessCount = 0 };
            v.Economy.Resources.Add(resource);
            string Panel() => EnginePanelInspector.InspectPanel(v, "military", "88");
            Assert(!Panel().Contains("Upgrade access"), "A resource must be known to this empire.");
            resource.HasAppeared = true;
            Assert(Panel().Contains("Current=0, Minimum=1, Optimal=2"), "Distinguish zero available access from the engine requirement.");
            unit.UpgradeDefinitionName = "Changed";
            Assert(!Panel().Contains("Upgrade access"), "Do not apply a stale access table to another upgrade.");
        });

        Run("Military detail does not read another empire or silently return all units on a miss", () =>
        {
            var v = new EmpireCompleteHumanView();
            v.Meta.EmpireIndex = 1;
            var foreign = new ArmyCompleteState { ArmyGuid = 81, OwnerEmpireIndex = 2, State = "Secret" };
            v.Military.VisibleForeignArmies.Add(foreign);
            string Query(string id) => EnginePanelInspector.InspectPanel(v, "military", id);
            string miss = Query("999");
            Assert(miss.Contains("No matching own army") && Query("81") == miss && Query("0") == miss && Query("oops") == miss,
                "A foreign, missing or malformed ID cannot select another roster.");
            v.Military.OwnArmies.Add(foreign);
            Assert(Query("81") == miss, "Enforce ownership even for a misfiled row.");
        });

        Run("The military panel includes tile zero and every deployed visible unit past the prompt cap", () =>
        {
            var v = new EmpireCompleteHumanView();
            var battle = new BattleCompleteState { BattleGuid = 19, BattleState = "Combat" };
            for (int i = 0; i < 10; i++)
                battle.BattleUnits.Add(new BattleUnitDto { TileIndex = i, Column = i, Row = 0, State = $"Deployed{i}", IsVisibleToViewer = i != 8 });
            v.Military.ActiveBattles.Add(battle);
            string compact = EnginePanelInspector.FormatVisibleBattleUnitsTag(battle);
            string panel = EnginePanelInspector.InspectPanel(v, "military", null);
            Assert(compact.Contains("Deployed0@") && compact.Contains("+1 visible") && !compact.Contains("Deployed9@"),
                "Eight visible rows and the remaining count should fit the prompt.");
            Assert(panel.Contains("Deployed0@") && panel.Contains("Deployed9@") && !panel.Contains("Deployed8@"),
                "Only the full panel may expand the list, and it must not expose hidden units.");
        });
    }
}
