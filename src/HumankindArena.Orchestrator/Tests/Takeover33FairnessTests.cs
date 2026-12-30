using System;
using System.IO;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunTakeover33FairnessTests(Action<string, Action> Run)
    {
        Run("R33 clears a foreign ViewerTurn before any BattleSightOnly filtering", () =>
        {
            string source = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "PlayerScope", "BridgeGuard", "BattlefieldVisibility.cs"));
            int guard = source.IndexOf("sightTurn != null && sightTurn.EmpireIndex != me", StringComparison.Ordinal);
            int filter = source.IndexOf("b.BattleUnits?.RemoveAll", StringComparison.Ordinal);
            Assert(guard >= 0 && filter > guard,
                "Foreign tactical sight must be cleared before BattleUnits reads BattleSightOnly.");

            var v = TacticalView(1);
            var b = v.Military.ActiveBattles[0];
            b.ViewerTurn.EmpireIndex = 2;
            b.ViewerTurn.BattleSightOnly.Add(3);
            b.BattleUnits.Add(new BattleUnitDto
            {
                EmpireIndex = 2, TileIndex = 3, Column = 3, Row = 0,
                BattleSightOnly = true, State = "Deployed", IsVisibleToViewer = true
            });
            BattlefieldVisibility.Project(v);
            Assert(b.ViewerTurn == null && b.Report == null &&
                b.BattleUnits.All(u => u.TileIndex != 3),
                "A foreign ViewerTurn or tactical unit survived projection.");
        });

        Run("R33 null tactical collections degrade to unavailable instead of throwing", () =>
        {
            var v = TacticalView(1);
            var b = v.Military.ActiveBattles[0];
            b.ViewerTurn.BattleSightOnly = null;
            b.ViewerTurn.VisibleFortifications = null;
            b.BattleUnits = null;
            b.Reinforcements = null;
            b.Report = null;
            try
            {
                BattlefieldVisibility.Project(v);
            }
            catch (NullReferenceException ex)
            {
                throw new InvalidOperationException("Null tactical collections crashed read-only projection.", ex);
            }
            Assert(b.ViewerTurn != null && b.ViewerTurn.BattleSightOnly == null &&
                b.ViewerTurn.VisibleFortifications == null && b.BattleUnits == null &&
                b.Reinforcements == null,
                "Unavailable tactical collections were replaced with empty lists.");
        });

        Run("R33 marks null root military containers unavailable instead of publishing a partial view", () =>
        {
            var v = TacticalView(1);
            v.Military.ActiveBattles = null;
            BattlefieldVisibility.Project(v);
            Assert(v.UnavailableSections.Contains("Domain9.Military"),
                "A view with a missing root military collection was published as complete.");
        });

        Run("R33 treats negative native battle slots as missing and falls back to viewer slots", () =>
        {
            var v = TacticalView(1);
            var b = v.Military.ActiveBattles[0];
            b.NativeBattleIndex = 0;
            b.ViewerBattleSlot = 0;
            var army = new ArmyCompleteState
            {
                ArmyGuid = 700, OwnerEmpireIndex = 1, TileIndex = 0,
                NativeBattleIndex = -1, ViewerBattleSlot = 0
            };
            v.Military.OwnArmies.Add(army);
            BattlefieldVisibility.Project(v);
            Assert(army.ViewerBattleSlot == 0,
                "NativeBattleIndex=-1 must not discard the valid viewer-local slot.");
        });

        Run("R33 preserves participant nuclear knowledge while removing unjustified or inconsistent rows", () =>
        {
            var v = TacticalView(1);
            v.Military.ActiveNuclearStrikes.Add(new NuclearStrikeDto
            {
                InstigatorEmpireIndex = 1, TargetEmpireIndex = 2,
                TargetTileIndex = 3, TargetColumn = 3, TargetRow = 0,
                Radius = 1, TurnLaunched = 126, TurnToTrigger = 128
            });
            v.Military.ActiveNuclearStrikes.Add(new NuclearStrikeDto
            {
                InstigatorEmpireIndex = 2, TargetEmpireIndex = 3,
                TargetTileIndex = 3, TargetColumn = 3, TargetRow = 0,
                Radius = 1, TurnLaunched = 126, TurnToTrigger = 128
            });
            v.Military.ActiveNuclearStrikes.Add(new NuclearStrikeDto
            {
                InstigatorEmpireIndex = 1, TargetEmpireIndex = 2,
                TargetTileIndex = 3, TargetColumn = 4, TargetRow = 0,
                Radius = 1, TurnLaunched = 126, TurnToTrigger = 128
            });
            BattlefieldVisibility.Project(v);
            Assert(v.Military.ActiveNuclearStrikes.Count == 1 &&
                v.Military.ActiveNuclearStrikes[0].InstigatorEmpireIndex == 1 &&
                v.Military.ActiveNuclearStrikes[0].TargetTileIndex == 3,
                "Participant knowledge was lost or a foreign/inconsistent strike survived.");
        });

        Run("R33 does not mount city_buyout when every payment channel is unknown", () =>
        {
            var v = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    BridgeVersion = "0.6.17", EmpireIndex = 0,
                    NumberOfMajorEmpires = 1, Turn = 1, WorldWidth = 4, WorldHeight = 4
                }
            };
            v.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 1, Status = "City", IsAbleToProduce = true,
                AvailableConstructions =
                {
                    new AvailableConstructionDto { DefinitionName = "UnknownQuote", IsAvailable = true }
                }
            });
            var result = ActionAvailabilityEvaluator.EvaluateToolAvailability("city_buyout", v);
            Assert(!result.IsAvailable,
                "city_buyout was mounted from null currency eligibility.");
        });
    }
}
