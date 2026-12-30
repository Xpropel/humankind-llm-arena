using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-23 tactical feedback verification suite (distinct from Wave-1 SR23MilTacticalTests):
/// - SR23-MTP-1 (SR22-B FB#1): TacticalRules.ExplainRestriction explains OutOfRoundMovement
///   and InvalidPath honestly without fabricating path cost or blocking obstacles.
/// - SR23-MTP-2 (SR22-B FB#2): CurrentSeaRisk and MilitaryRosterDetail clarify unit-level
///   LostAtSeaDamageRatio vs DeepWaterTurnsBeforeDeath vs army deep-water countdown.
/// - SR23-MTP-3 (SR22-A FB#2): OccupationReading.Alert and 00_core_rules_charter.md clarify
///   EliminationCountdown ticks while ControlledSettlements == 0 even with surviving armies
///   (preserving Cycle2FixesTests and 14,960..15,580 char budget pins).
/// - SR23-MTP-4: Exact EOL, zero BOM, line caps, C# 7.3 purity, zero forbidden patterns, PY_COUNT == 0.
/// </summary>
public static class SR23MilTacticalPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR23-MTP-1 (SR22-B FB#1): TacticalRules explains OutOfRoundMovement and InvalidPath without inventing path costs", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 1, GameId = "sr23-t", LoadId = "sr23-tl", BridgeVersion = ArenaRelease.Current,
                    Turn = 94, SandboxFrame = 500, WorldWidth = 12, WorldHeight = 10, NumberOfMajorEmpires = 4
                },
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    ExploredHexTiles = new List<HexTileCompleteState>
                    {
                        new HexTileCompleteState { TileIndex = 0, Column = 0, Row = 0, VisibilityState = "LiveVisible" },
                        new HexTileCompleteState { TileIndex = 1, Column = 1, Row = 0, VisibilityState = "LiveVisible" }
                    }
                },
                Military = new MilitaryCompleteState
                {
                    ActiveBattles = new List<BattleCompleteState>
                    {
                        new BattleCompleteState
                        {
                            BattleGuid = 5064UL, BattleState = "ContenderRound", CurrentRound = 2, MaximumRoundCount = 12,
                            AttackerEmpireIndex = 1, DefenderEmpireIndex = 2, EmpirePlayingIndex = 1,
                            ViewerTurn = new BattleViewerTurnDto
                            {
                                EmpireIndex = 1, PlayerControlEnabled = true, BattleState = "ContenderRound",
                                ViewerRole = "Attacker", ForceAIControl = false, CurrentTurn = 0,
                                OwnContenderVerified = true, VisibleArenaTiles = new List<int> { 0, 1 }
                            },
                            BattleUnits = new List<BattleUnitDto>
                            {
                                new BattleUnitDto { EmpireIndex = 1, TileIndex = 0, IsVisibleToViewer = true },
                                new BattleUnitDto { EmpireIndex = 2, TileIndex = 1, Column = 1, IsVisibleToViewer = true }
                            },
                            Report = new BattleReportDto
                            {
                                Available = true, RoundCount = 2, SimulationBattleState = "ContenderRound",
                                AttackerEmpireIndex = 1, DefenderEmpireIndex = 2,
                                Units = new List<BattleReportUnitDto>
                                {
                                    new BattleReportUnitDto
                                    {
                                        EmpireIndex = 1, UnitGuid = 44UL, BattleUnitGuid = 5192UL,
                                        TileIndex = 0, Column = 0, Row = 0, BattleUnitState = "Deployed",
                                        IsVisibleToViewer = true, CanMove = true, CanAttack = true, DefinitionName = "atk",
                                        ViewerTurn = new BattleViewerUnitTurnDto { IsDeployedAndIdle = true, IsTurnFinished = false }
                                    },
                                    new BattleReportUnitDto
                                    {
                                        EmpireIndex = 2, TileIndex = 1, Column = 1, Row = 0,
                                        BattleUnitState = "Deployed", IsVisibleToViewer = true, DefinitionName = "def"
                                    }
                                }
                            }
                        }
                    }
                }
            };
            var q = TacticalRules.Select(view, 5064UL, 5192UL, 1, "inspect");
            Assert(q != null, "Expected valid inspect request.");
            string Explain(string flag, string hex) => TacticalRules.ExplainRestriction(view, q!, new BattleCellResult
            {
                Succeeded = false, Selection = q, SandboxFrame = 501, Action = "",
                Path = new List<int>(), Reachable = new List<int>(),
                ActorRestriction = flag,
                ActionFailureMask = new EngineFlags { EnumType = "BattleAttackFailureFlags", MaskHex = hex, Names = new[] { flag } }
            });

            string outMove = Explain("OutOfRoundMovement", "0x100000");
            string invPath = Explain("InvalidPath", "0x40");
            Assert(Explain("OutOfRoundMovement","0x4")=="" && Explain("InvalidPath","0x8")=="",
                "Mismatched OutOfSight or CannotAttack bits must not be reported as movement failures.");
            Assert(outMove.Contains("Not enough remaining tactical movement this round", StringComparison.Ordinal) &&
                   outMove.Contains("not exposed by this flag", StringComparison.Ordinal) &&
                   invPath.Contains("No valid tactical path exists", StringComparison.Ordinal) &&
                   invPath.Contains("not exposed by this flag", StringComparison.Ordinal) &&
                   outMove != invPath,
                $"Unexpected flag explanations:\n  OutOfRoundMovement={outMove}\n  InvalidPath={invPath}");
        });

        run("SR23-MTP-2 (SR22-B FB#2): CurrentSeaRisk and MilitaryRosterDetail clarify unit vs army deep-water fields", () =>
        {
            var army = new ArmyCompleteState
            {
                ArmyGuid = 3753UL, OwnerEmpireIndex = 0, IsOnWater = true, CanLostAtSea = true,
                TurnsBeforeDyingInDeepWater = 2, LostAtSeaDamageRatio = 1f,
                Units = new List<UnitCompleteState>
                {
                    new UnitCompleteState
                    {
                        UnitGuid = 9001UL, DefinitionName = "Unit_Galley", IsEmbarked = false,
                        OwnCondition = new OwnUnitConditionDto { LostAtSeaDamageRatio = 1f, TurnsBeforeDyingInDeepWater = 0 }
                    }
                }
            };
            string seaRisk = EnginePanelInspector.CurrentSeaRisk(army);
            Assert(seaRisk.Contains("engine deep-water countdown=2t remaining", StringComparison.Ordinal) &&
                   seaRisk.Contains("attrition=100% max-HP per turn when LostAtSea", StringComparison.Ordinal),
                $"Unexpected CurrentSeaRisk output:\n{seaRisk}");

            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 0, Turn = 94, SandboxFrame = 500, IsAlive = true,
                    WorldWidth = 20, WorldHeight = 20, GameId = "sr23-n", LoadId = "sr23-nl",
                    BridgeVersion = ArenaRelease.Current
                },
                Economy = new EconomyAndResourcesState(),
                Military = new MilitaryCompleteState { OwnArmies = new List<ArmyCompleteState> { army } }
            };
            string roster = EnginePanelInspector.InspectPanel(view, "military", "3753");
            Assert(roster.Contains("per-turn max-HP damage ratio while LostAtSea", StringComparison.Ordinal) &&
                   roster.Contains("does not mean immediate sinking", StringComparison.Ordinal),
                $"MilitaryRosterDetail must clarify unit LostAtSeaDamageRatio and DeepWaterTurnsBeforeDeath:\n{roster}");
        });

        run("SR23-MTP-3 (SR22-A FB#2): EliminationCountdown alert and Charter clarify ControlledSettlements==0 rule", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 3, Turn = 358, SandboxFrame = 100, IsAlive = true,
                    EliminationCountdown = 2, IsEliminationCountdownActive = true,
                    EliminationCountdownDuration = 5, IsEliminationCountdownAllowed = true,
                    HasAlreadyFoundACity = true, WorldWidth = 20, WorldHeight = 20,
                    GameId = "sr23-e", LoadId = "sr23-el", BridgeVersion = ArenaRelease.Current
                }
            };
            string alert = OccupationReading.Alert(view);
            Assert(alert.Contains("[ELIMINATION COUNTDOWN ACTIVE]", StringComparison.Ordinal) &&
                   alert.Contains("Active per engine IsEliminationCountdownActive=True", StringComparison.Ordinal) &&
                   alert.Contains("zero settlements alone does not always start it", StringComparison.Ordinal) &&
                   alert.Contains("surviving armies do not pause an active timer", StringComparison.Ordinal) &&
                   alert.Contains("reaching 0 eliminates the empire", StringComparison.Ordinal) &&
                   !alert.Contains("decrements EliminationCountdown", StringComparison.Ordinal),
                $"Unexpected EliminationCountdown alert:\n{alert}");

            string charter = File.ReadAllText(Path.Combine(FindRepoRoot(), "manuals", "00_core_rules_charter.md"));
            Assert(charter.Length is >= 14_960 and <= 15_580 &&
                   charter.Contains("Check `IsEliminationCountdownActive` (not 0 settlements alone); armies don't pause it", StringComparison.Ordinal),
                $"Charter must stay in 14,960..15,580 chars (got {charter.Length}) and clarify IsEliminationCountdownActive.");
        });

        run("SR23-MTP-4: SR-23 tactical patch files preserve exact EOL, zero BOM, line caps, C# 7.3 purity, zero forbidden patterns, and PY_COUNT == 0", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap, bool ExpectCrlf, bool Cs73)[] files =
            {
                ("src/PlayerScope/PlayerRules/TacticalRules.cs", 1000, false, true),
                ("src/HumankindArena.CliHost/Panels/MilitaryRosterDetail.cs", 980, false, false),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs", 945, true, false),
                ("src/HumankindArena.CliHost/Panels/OccupationReading.cs", 1000, false, false),
                ("manuals/00_core_rules_charter.md", 100, false, false),
                ("src/HumankindArena.Orchestrator/Tests/SR23MilTacticalPatchTests.cs", 300, false, false)
            };
            foreach (var (rel, cap, expectCrlf, cs73) in files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"UTF-8 BOM detected in {rel}");
                string text = System.Text.Encoding.UTF8.GetString(bytes);
                if (expectCrlf)
                    Assert(text.Replace("\r\n", "", StringComparison.Ordinal).IndexOfAny(new[] { '\r', '\n' }) < 0,
                        $"Expected pure CRLF in {rel}");
                else
                    Assert(!text.Contains('\r'), $"CR detected in {rel}");
                int lines = text.Split('\n').Length - (text.EndsWith('\n') ? 1 : 0);
                Assert(lines <= cap, $"{rel} has {lines}L > cap {cap}L");
                if (cs73)
                {
                    string code = Regex.Replace(text, @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""", "", RegexOptions.Singleline);
                    Assert(!code.Contains("is not ", StringComparison.Ordinal) &&
                           !Regex.IsMatch(code, @"\bnew\s*\(\s*\)"),
                        $"C# 7.3 syntax violation in {rel}");
                }
            }
            int pyCount = Directory.EnumerateFiles(root, "*.py", SearchOption.AllDirectories)
                .Count(p => !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                            !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));
            Assert(pyCount == 0, $"Expected PY_COUNT == 0, found {pyCount}.");
        });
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
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
