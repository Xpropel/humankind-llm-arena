using System;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>R31 regression checks for native military identity projection.</summary>
public static class Takeover31NativeTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    /// <summary>Parent test registration entry point.</summary>
    public static void Register(Action<string, Action> run)
    {
        if (run == null) throw new ArgumentNullException(nameof(run));
        run("R31 unknown minor identities are suppressed while known minor owners survive", () =>
        {
            EmpireCompleteHumanView Build(bool known)
            {
                var view = new EmpireCompleteHumanView();
                view.Meta.EmpireIndex = 0;
                view.Meta.NumberOfMajorEmpires = 4;
                view.Meta.WorldWidth = 1;
                view.Meta.WorldHeight = 1;
                view.Map.ExploredHexTiles.Add(new HexTileCompleteState
                {
                    TileIndex = 0, Column = 0, Row = 0, VisibilityState = "LiveVisible"
                });
                if (known)
                    view.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto { MinorEmpireIndex = 5 });
                view.Military.ActiveNuclearStrikes.Add(new NuclearStrikeDto
                {
                    InstigatorEmpireIndex = 5, TargetEmpireIndex = 6,
                    TargetTileIndex = 0, TargetColumn = 0, TargetRow = 0
                });
                return view;
            }

            var hidden = Build(false);
            BattlefieldVisibility.Project(hidden);
            var hiddenStrike = hidden.Military.ActiveNuclearStrikes[0];
            Assert(hiddenStrike.InstigatorEmpireIndex == -1 && hiddenStrike.TargetEmpireIndex == -1,
                "An uncontacted minor identity survived the seat projection.");

            var known = Build(true);
            BattlefieldVisibility.Project(known);
            var knownStrike = known.Military.ActiveNuclearStrikes[0];
            Assert(knownStrike.InstigatorEmpireIndex == 5 && knownStrike.TargetEmpireIndex == -1,
                "A known minor owner was discarded or an unknown minor target leaked.");
            Assert(ViewerMapProjection.KnowsOwner(known, 5) && !ViewerMapProjection.KnowsOwner(known, 6),
                "Minor contact proof disagrees with the final military projection.");
        });
    }
}
