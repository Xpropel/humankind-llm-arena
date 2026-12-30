using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunExtractParityTests(Action<string, Action> Run)
    {
        Run("Player map retains terrain but a road or district built in fog cannot change the observation", () =>
        {
            // Recorded T114 -> T115 had the same tiles fogged in both views. The foreign district
            // appeared, MovingOnRoad was added and the movement cost dropped from 2 to 1.
            static HexTileCompleteState Observe(int viewer, int owner, bool visible, bool built)
            {
                var tile = new HexTileCompleteState
                {
                    TileIndex = 22, TerritoryIndex = 4, TerrainType = "WoodLand", HasRiver = true,
                    DistrictName = built ? "Extension_Base_Military" : string.Empty,
                    MovementCost = built ? 1 : 2,
                    NodeFlags = "CanGoThrough, Stoppable, MovingOnRiver" +
                                (built ? ", MovingOnRoad, MovingOnRail" : ""),
                    BorderDistance = built ? 0 : 2,
                    VisibilityState = visible ? "LiveVisible" : "ExploredFogged"
                };
                if (!ViewerMapProjection.CanSeeImprovements(viewer, owner, visible))
                    ViewerMapProjection.HideUnobservedImprovements(tile, "CanGoThrough, Stoppable, MovingOnRiver");
                return tile;
            }

            for (int viewer = 0; viewer < 4; viewer++)
            {
                int other = (viewer + 1) % 4;
                var before = Observe(viewer, other, false, false);
                var after = Observe(viewer, other, false, true);
                Assert(JsonSerializer.Serialize(before) == JsonSerializer.Serialize(after),
                    "Hidden improvements must leave all exposed fields unchanged.");
                Assert(after.TerrainType == "WoodLand" && after.HasRiver && after.MovementCost == null &&
                       after.NodeFlags == "CanGoThrough, Stoppable, MovingOnRiver",
                    "Terrain, river and traversal flags should remain known, while cost is unknown.");
                Assert(Observe(viewer, viewer, false, true).MovementCost == 1 &&
                       Observe(viewer, other, true, true).DistrictName == "Extension_Base_Military",
                    "Own and live-visible improvements must remain available.");
            }
            Assert(!ViewerMapProjection.CanSeeImprovements(-1, -1, true),
                "Missing viewer identity cannot imply ownership.");
        });

        Run("Missing or truncated raw gain tables cannot fall back to host-adjusted tile yields", () =>
        {
            Assert(ViewerMapProjection.CanProjectTileYields(5,5,8,8,true), "Complete tables must preserve exact yields.");
            Assert(!ViewerMapProjection.CanProjectTileYields(5,4,8,8,true) &&
                   !ViewerMapProjection.CanProjectTileYields(5,5,8,7,true) &&
                   !ViewerMapProjection.CanProjectTileYields(5,5,0,8,true) &&
                   !ViewerMapProjection.CanProjectTileYields(0,5,8,8,true) &&
                   !ViewerMapProjection.CanProjectTileYields(5,5,8,8,false),
                "An incomplete table must withhold yields uniformly.");
        });

        Run("Only the acting side sees retreat diagnostics and a bystander has no main-army handles", () =>
        {
            foreach (int viewer in new[] { 0, 1, 2, 3, -1 })
            {
                var battle = new BattleCompleteState
                {
                    AttackerEmpireIndex = 1, DefenderEmpireIndex = 2,
                    AttackerMainArmyGuid = 501, DefenderMainArmyGuid = 502,
                    AttackerRetreatFailures = "AttackerPrivate", DefenderRetreatFailures = "DefenderPrivate",
                    AttackerConfirmationReady = true, DefenderConfirmationReady = true,
                    CanHumanInstantResolve = true, BattleTileIndex = 87
                };
                ViewerMapProjection.LimitBattleActions(battle, viewer);
                Assert(battle.AttackerRetreatFailures == (viewer == 1 ? "AttackerPrivate" : "") &&
                       battle.DefenderRetreatFailures == (viewer == 2 ? "DefenderPrivate" : ""),
                    "A side's private legality is not public battle state.");
                Assert(battle.BattleTileIndex == 87, "The public position must be retained.");
                bool participant = viewer == 1 || viewer == 2;
                Assert(battle.CanHumanInstantResolve == (participant ? true : (bool?)null) &&
                       battle.AttackerMainArmyGuid == (participant ? 501UL : 0UL) &&
                       battle.DefenderMainArmyGuid == (participant ? 502UL : 0UL),
                    "Observer action fields and global army handles must be removed.");
            }
        });

        Run("Valid operations on tile zero survive while legacy empty slots are rejected", () =>
        {
            var strike = new NuclearStrikeDto { TargetTileIndex = 0, Radius = 2, TurnToTrigger = 10 };
            var ransack = new ActiveRansackDto { TileIndex = 0, ArmyGuid = 13, InitialDuration = 2, RemainingTurns = 1 };
            var infiltration = new ActiveInfiltrationDto { TileIndex = 0, ArmyGuid = 14, InfiltrationType = "City" };
            var theft = new ActiveTradeTheftDto { TileIndex = 0, IsStealing = true, StealerEmpireIndex = 0 };
            Assert(!ActionAvailabilityEvaluator.IsAllocatedTradeTheft(theft),
                "IsStealing alone also occurs on unallocated legacy slots.");
            theft.AllocationVerified = true;
            Assert(ActionAvailabilityEvaluator.IsAllocatedNuclearStrike(strike) &&
                   ActionAvailabilityEvaluator.IsAllocatedRansack(ransack) &&
                   ActionAvailabilityEvaluator.IsAllocatedInfiltration(infiltration) &&
                   ActionAvailabilityEvaluator.IsAllocatedTradeTheft(theft),
                "A verified (0,0) operation must be displayed.");
            strike.Radius = 0;
            ransack.ArmyGuid = 0;
            infiltration.InfiltrationType = "None";
            theft.TileIndex = -1;
            Assert(!ActionAvailabilityEvaluator.IsAllocatedNuclearStrike(strike) &&
                   !ActionAvailabilityEvaluator.IsAllocatedRansack(ransack) &&
                   !ActionAvailabilityEvaluator.IsAllocatedInfiltration(infiltration) &&
                   !ActionAvailabilityEvaluator.IsAllocatedTradeTheft(theft),
                "A default or freed pool entry is not an operation.");
        });
    }
}
