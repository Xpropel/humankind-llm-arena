using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDynamicArmyInputsTests(Action<string, Action> Run)
    {
        Run("Live army projection follows changing units, diplomacy and fog across refreshes", () =>
        {
            // Seat 1, army 2208, turns 76, 77 and 83 in the 20261210_191836 archive.
            var view = new EmpireCompleteHumanView();
            view.Meta.EmpireIndex = 1;
            view.Meta.WorldWidth = 76;
            view.Meta.WorldHeight = 43;
            view.Meta.WorldWrap = true;
            view.Map.HexTilesIncluded = true;
            var relation = new MajorDiplomaticRelationDto { OtherEmpireIndex = 2, IsAtWar = true };
            view.Diplomacy.MajorRelations.Add(relation);
            var target = new ArmyCompleteState { ArmyGuid = 2208, OwnerEmpireIndex = 2 };
            target.Units.Add(new UnitCompleteState { IsEmbarked = false });
            view.Military.VisibleForeignArmies.Add(target);

            void Frame(int position, params int[] own)
            {
                target.TileIndex = position;
                target.Column = position % 76;
                target.Row = position / 76;
                view.Map.ExploredHexTiles.Clear();
                view.Map.ExploredHexTiles.Add(new() { TileIndex = position, VisibilityState = "LiveVisible" });
                view.Military.OwnArmies.Clear();
                foreach (var tile in own)
                    view.Military.OwnArmies.Add(new()
                    {
                        ArmyGuid = (ulong)tile, OwnerEmpireIndex = 1, TileIndex = tile,
                        Column = tile % 76, Row = tile / 76
                    });
                ViewerArmyProjection.Refresh(view, 1);
            }

            Frame(2683, 2529, 2984);
            Assert(target.MinDistanceToOwnArmy == null && target.IsAtWarWithViewer == null &&
                target.AttackPreviewUnavailableReason == null, "Roster data cannot establish attack restrictions");
            target.CanBeAttackedByViewer = true;
            target.MinDistanceToOwnArmy = 1;
            target.IsAdjacentToViewerArmy = true;
            Frame(2681, 2605, 3062, 2905);
            Assert(target.MinDistanceToOwnArmy == 1 && target.IsAdjacentToViewerArmy == true &&
                target.CanBeAttackPreviewTarget == null && target.AttackPreviewUnavailableReason == null &&
                EnginePanelInspector.InspectPanel(view, "military", null).Contains("EngineAttackable=True"),
                "Empire permission and distance do not establish a preview result");
            relation.IsAtWar = false;
            target.IsOnWater = true;
            target.CanBeAttackedByViewer = false;
            target.MinDistanceToOwnArmy = 4;
            Frame(2909, 3057, 2905);
            Assert(target.MinDistanceToOwnArmy == 4 && target.CanBeAttackedByViewer == false &&
                target.CanBeAttackPreviewTarget == null && string.IsNullOrEmpty(target.Domain),
                "Never infer attack or domain from a terrain flag");
            view.Map.ExploredHexTiles[0].VisibilityState = "Detected";
            ViewerArmyProjection.Refresh(view, 1);
            Assert(view.Military.VisibleForeignArmies.Count == 0 && view.Military.VisibleForeignArmyCount == 0 &&
                view.Military.ForeignArmyUnitsTotalCount == 0 && view.Military.VisibleForeignArmiesTotalCount == 0,
                "Detection without line of sight cannot identify an army or reveal its count");
        });

        Run("Compact refresh retains only the authorized roster, without tactical or diplomatic guesses", () =>
        {
            var view = new EmpireCompleteHumanView();
            view.Meta.EmpireIndex = 0;
            view.Meta.WorldWidth = 8;
            view.Meta.WorldHeight = 4;
            view.Meta.WorldWrap = true;
            var own = new ArmyCompleteState { ArmyGuid = 11, OwnerEmpireIndex = 0, TileIndex = 0, AttackRange = 1 };
            var target = new ArmyCompleteState { ArmyGuid = 12, OwnerEmpireIndex = 1,
                TileIndex = 15, Column = 7, Row = 1 };
            view.Military.OwnArmies.Add(own);
            view.Military.VisibleForeignArmies.Add(target);
            ViewerArmyProjection.Refresh(view, 0);
            Assert(target.CanBeAttackPreviewTarget == null && target.MinDistanceToOwnArmy == null, "Await engine facts");
            view.Diplomacy.MajorRelations.Add(new() { OtherEmpireIndex = 1, ActiveAgreements = "NonAggression" });
            ViewerArmyProjection.Refresh(view, 0);
            Assert(target.AttackPreviewUnavailableReason == null, "Agreement text cannot establish a blocker");
            view.Diplomacy.MajorRelations.Clear();
            target.IsOnWater = true;
            target.Units.Add(new() { IsEmbarked = true });
            ViewerArmyProjection.Refresh(view, 0);
            Assert(string.IsNullOrEmpty(target.Domain) && target.AttackPreviewUnavailableReason == null,
                "A terrain bit cannot predict a coastal attack");
            own.Units.Add(new() { AttackRange = 3 });
            ViewerArmyProjection.Refresh(view, 0);
            Assert(target.CanBeAttackPreviewTarget == null, "mixed stack awaits engine");
            own.OwnerEmpireIndex = 3;
            ViewerArmyProjection.Refresh(view, 0);
            Assert(target.MinDistanceToOwnArmy == null && target.CanBeAttackPreviewTarget == null &&
                target.AttackPreviewUnavailableReason == null, "ignore another seat's units");
            ViewerArmyProjection.Refresh(view, 1);
            Assert(view.Military.VisibleForeignArmyCount == 0, "viewer mismatch");
        });

        Run("Own roster uses per-unit movement speeds and identifies limited upgrade budgets", () =>
        {
            var army = new ArmyCompleteState
            {
                MovementSpeed = 3, UpgradeCandidateUnitCount = 2, UpgradeReadyUnitCount = 2,
                UpgradeTotalCost = 120, UpgradeBudgetLimited = true, CanUpgradeAnyNow = true, HasUpgradeRightHere = true
            };
            army.Units.Add(new() { UnitGuid = 10, LandSpeed = 3, NavalSpeed = 4, MovementRatio = 0.5f });
            army.Units.Add(new() { UnitGuid = 11, LandSpeed = 6, NavalSpeed = 5, MovementRatio = 0.5f });
            Assert(EnginePanelInspector.FormatArmyUnitRoster(army, true).Contains("MP=3.0/6.0"), "land speed");
            army.IsOnWater = true;
            Assert(EnginePanelInspector.FormatArmyUnitRoster(army, true).Contains("MP=2.5/5.0"), "sea speed");
            Assert(EnginePanelInspector.FormatArmyUpgradeStatusTag(army).Contains("subset only"), "budget-limited group");
            army.UpgradeBudgetLimited = false;
            Assert(!EnginePanelInspector.FormatArmyUpgradeStatusTag(army).Contains("subset only"), "new treasury");
        });
    }
}
