using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-24 tactical patch verification suite (SR23r2-A FB#2):
/// - SR24-MT-1: LiveFormationPanel stamps MenuFrame/ViewFrame/ObsSeq and discloses RequestArmyAction
///   NoTargetAround lag/divergence after DeclareSurpriseWar without flipping Ready or leaking fogged armies.
/// - SR24-MT-2: Bridge cache invalidation + fresh read contract, EOL, zero BOM, line caps, and PY_COUNT == 0.
/// </summary>
public static class SR24MilTacticalPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR24-MT-1 (SR23r2-A FB#2): actions:army stamps frame/ObsSeq and discloses NoTargetAround vs battle_preview without FoW leak", () =>
        {
            var view = MakeArmyView(includeAdjacentEnemy: true, isAtWar: true, obsSeq: 412);
            var outcome = ReadMenu(view, menuFrame: 780);
            Assert(outcome.Succeeded &&
                   outcome.Feedback.Contains("MenuFrame=F780 | ViewFrame=F778 | SeatObsSeq=412", StringComparison.Ordinal) &&
                   !outcome.Feedback.Contains(" | ObsSeq=", StringComparison.Ordinal) &&
                   outcome.Feedback.Contains("- AttackArmy | failed | NoTargetAround", StringComparison.Ordinal) &&
                   outcome.Feedback.Contains("RequestArmyAction button check at F780 may lag diplomatic changes", StringComparison.Ordinal) &&
                   outcome.Feedback.Contains("1 visible foreign army(s) at distance 1 (e.g. targetArmyId=7250, IsAtWar=True)", StringComparison.Ordinal) &&
                   outcome.Feedback.Contains("battle_preview(armyId, targetArmyId)", StringComparison.Ordinal),
                $"Unexpected actions:army NoTargetAround readout with adjacent visible enemy:\n{outcome.Feedback}");

            var noAdjView = MakeArmyView(includeAdjacentEnemy: false, isAtWar: true, obsSeq: null);
            var noAdjOutcome = ReadMenu(noAdjView, menuFrame: 780);
            Assert(noAdjOutcome.Succeeded &&
                   noAdjOutcome.Feedback.Contains("MenuFrame=F780 | ViewFrame=F778", StringComparison.Ordinal) &&
                   !noAdjOutcome.Feedback.Contains("SeatObsSeq=", StringComparison.Ordinal) &&
                   !noAdjOutcome.Feedback.Contains("ObsSeq=", StringComparison.Ordinal) &&
                   noAdjOutcome.Feedback.Contains("RequestArmyAction button check at F780 may lag diplomatic changes", StringComparison.Ordinal) &&
                   !noAdjOutcome.Feedback.Contains("visible foreign army(s) at distance 1", StringComparison.Ordinal) &&
                   !noAdjOutcome.Feedback.Contains("7250", StringComparison.Ordinal),
                $"Hidden/absent foreign army must never appear in NoTargetAround readout:\n{noAdjOutcome.Feedback}");

            var distantView = MakeArmyView(includeAdjacentEnemy: true, isAtWar: false, obsSeq: 413);
            distantView.Military.VisibleForeignArmies[0].Column = 40;
            distantView.Military.VisibleForeignArmies[0].Row = 30;
            distantView.Military.VisibleForeignArmies[0].TileIndex = 30 * 80 + 40;
            var distantOutcome = ReadMenu(distantView, menuFrame: 780);
            Assert(distantOutcome.Succeeded &&
                   !distantOutcome.Feedback.Contains("visible foreign army(s) at distance 1", StringComparison.Ordinal),
                $"Distant foreign army must not be counted at distance 1:\n{distantOutcome.Feedback}");
        });

        run("SR24-MT-2 (SR23r2-A FB#2): Bridge invalidates cache on sim order and reads fresh views; EOL/BOM/caps/PY_COUNT==0", () =>
        {
            string root = FindRepoRoot();
            string core = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "OrderExecutorCore.cs"));
            string menus = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "FormationMenus.cs"));
            Assert(core.Contains("SnapshotSyncHook.InvalidateCache();", StringComparison.Ordinal) &&
                   menus.Contains("SnapshotSyncHook.GetEmpireHumanView(viewer,true,true)", StringComparison.Ordinal),
                "Expected SnapshotSyncHook invalidation on orders and fresh reads in FormationMenus.InspectFormation.");

            foreach (var (rel, cap) in new[]
            {
                ("src/HumankindArena.Orchestrator/Tools/LiveFormationPanel.cs", 300),
                ("src/HumankindArena.Orchestrator/Tests/SR24MilTacticalPatchTests.cs", 250)
            })
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"BOM in {rel}");
                string text = Encoding.UTF8.GetString(bytes);
                Assert(!text.Contains('\r'), $"CR in {rel}");
                int lines = text.Split('\n').Length - (text.EndsWith('\n') ? 1 : 0);
                Assert(lines <= cap, $"{rel} has {lines}L > cap {cap}L");
            }
            int pyCount = Directory.EnumerateFiles(root, "*.py", SearchOption.AllDirectories)
                .Count(p => !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                            !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));
            Assert(pyCount == 0, $"Expected PY_COUNT == 0, found {pyCount}.");
        });
    }

    private static ToolProcessOutcome ReadMenu(EmpireCompleteHumanView view, int menuFrame) =>
        LiveFormationPanel.ReadAsync(
            view, view.Meta.EmpireIndex, view.Meta.Turn, "actions:army:5874", null,
            (q, _) => Task.FromResult<FormationMenu?>(new FormationMenu
            {
                Selection = q,
                Frame = menuFrame,
                Buttons = new List<FormationButton>
                {
                    new FormationButton
                    {
                        Name = "AttackArmy", ActionValue = 0, Ready = false,
                        OwnRestrictions = new[] { "NoTargetAround" },
                        FailureFlags = new List<EngineFlags>
                        {
                            new EngineFlags { EnumType = "ArmyActionFailureFlags_Part1", MaskHex = "0x1", Names = new[] { "NoTargetAround" } }
                        }
                    }
                }
            }),
            CancellationToken.None).GetAwaiter().GetResult();

    private static EmpireCompleteHumanView MakeArmyView(bool includeAdjacentEnemy, bool isAtWar, long? obsSeq)
    {
        const int w = 80;
        int ownTile = 30 * w + 50;
        int foeTile = 30 * w + 51;
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = 2, Turn = 147, SandboxFrame = 778, IsAlive = true,
                ObservationSequence = 9999,
                SeatObservationSequence = obsSeq,
                WorldWidth = w, WorldHeight = 50, WorldWrap = false,
                GameId = "sr24-g", LoadId = "sr24-l", BridgeVersion = ArenaRelease.Current
            },
            Economy = new EconomyAndResourcesState { MoneyStock = 100f },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                ExploredHexTiles = new List<HexTileCompleteState>
                {
                    new HexTileCompleteState { TileIndex = ownTile, Column = 50, Row = 30, VisibilityState = "LiveVisible" },
                    new HexTileCompleteState { TileIndex = foeTile, Column = 51, Row = 30, VisibilityState = "LiveVisible" }
                }
            },
            Military = new MilitaryCompleteState
            {
                OwnArmies = new List<ArmyCompleteState>
                {
                    new ArmyCompleteState
                    {
                        ArmyGuid = 5874UL, OwnerEmpireIndex = 2, TileIndex = ownTile, Column = 50, Row = 30,
                        Units = new List<UnitCompleteState>
                        {
                            new UnitCompleteState { UnitGuid = 901UL, DefinitionName = "Unit_Swordsman", HealthRatio = 1f }
                        }
                    }
                },
                VisibleForeignArmies = includeAdjacentEnemy
                    ? new List<ArmyCompleteState>
                    {
                        new ArmyCompleteState
                        {
                            ArmyGuid = 7250UL, OwnerEmpireIndex = 0, TileIndex = foeTile, Column = 51, Row = 30,
                            IsAtWarWithViewer = isAtWar
                        }
                    }
                    : new List<ArmyCompleteState>()
            }
        };
        return view;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "docs")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
