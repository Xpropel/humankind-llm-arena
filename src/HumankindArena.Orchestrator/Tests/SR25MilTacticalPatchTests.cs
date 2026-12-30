using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-25 tactical patch verification suite (SR24-A FB#1/#2):
/// - SR25-MT-1: DirectOrderAllowed/BattleCreationAllowed=false overrides hypothetical RequestBattlePreview.IsValid=true
///   so [BattleCreationEligibility] prints DirectOrderValid=false (never contradicting Native ValidateBattleCreation=False)
///   and surfaces viewer-safe visible factors without claiming they are the sole engine cause.
/// - SR25-MT-2: Positive DirectOrderAllowed=true control, routed unverified DirectOrderValid control,
///   and fogged-target 0-bit anti-leak control.
/// - SR25-MT-3: LiveFormationPanel triad note, EOL, zero BOM, line caps, and PY_COUNT == 0.
/// </summary>
public static class SR25MilTacticalPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR25-MT-1 (SR24-A FB#1/#2): Native ValidateBattleCreation=False overrides Previewable=true and surfaces visible factors honestly", () =>
        {
            var view = MakePreviewView(ownMovementRatio: 0f, originWater: false, targetWater: false, targetVis: "LiveVisible", atWar: true);
            var attacker = view.Military.OwnArmies[0];
            var preview = new BattlePreviewDto
            {
                ViewerEmpireIndex = 2, AttackerEmpireIndex = 2, AttackerArmyGuid = 5225UL, AttackerTileIndex = 31 * 80 + 19,
                DefenderEmpireIndex = 0, DefenderGuid = 7250UL, DefenderKind = "Army", BattleTileIndex = 32 * 80 + 20,
                Turn = 148, GameId = "sr25-g", LoadId = "sr25-l", ResultFrame = 780,
                Succeeded = true, IsValid = true, EngineValid = true, IsFinished = false,
                DirectPreviewStatus = "Confirmed", ApproachPreviewStatus = "Omitted",
                DirectOrderAllowed = false, BattleCreationAllowed = false, AttackerIsAdjacent = true
            };
            string rendered = InspectionAndMetaToolHandler.FormatSplitPreviewBlocks(
                new BattlePreviewRequestDto { ArmyGuid = 5225UL }, preview, view, attacker);
            Assert(rendered.Contains("[DirectEngagementPreview] Status=Confirmed", StringComparison.Ordinal) &&
                   rendered.Contains("do NOT treat Previewable=true as DirectOrderValid=true!", StringComparison.Ordinal) &&
                   rendered.Contains("Previewable=true | DirectOrderValid=false@F780 | GoToOrderValid=omitted", StringComparison.Ordinal) &&
                   rendered.Contains("ValidateOrderCreateBattle=False/ValidateBattleCreation=False", StringComparison.Ordinal) &&
                   rendered.Contains("ZeroMP(0.0 remaining)", StringComparison.Ordinal) &&
                   rendered.Contains("native validator returns boolean only", StringComparison.Ordinal),
                $"Unexpected SR24-A contradiction fix output:\n{rendered}");
        });

        run("SR25-MT-2 (SR24-A FB#1/#2): Positive direct-valid, routed unverified, and fogged-target anti-leak controls", () =>
        {
            var okPreview = new BattlePreviewDto
            {
                ResultFrame = 781, Succeeded = true, IsValid = true, EngineValid = true, IsFinished = false,
                DirectPreviewStatus = "Confirmed", ApproachPreviewStatus = "Omitted",
                DirectOrderAllowed = true, BattleCreationAllowed = true
            };
            string okSplit = InspectionAndMetaToolHandler.FormatSplitPreviewBlocks(new BattlePreviewRequestDto(), okPreview);
            Assert(okSplit.Contains("Previewable=true | DirectOrderValid=true@F781 | GoToOrderValid=omitted | PublicReason=none", StringComparison.Ordinal) &&
                   !okSplit.Contains("do NOT treat Previewable=true", StringComparison.Ordinal),
                $"Unexpected positive control:\n{okSplit}");

            var routedPreview = new BattlePreviewDto
            {
                ResultFrame = 782, Succeeded = true, IsValid = true, EngineValid = true, IsFinished = false,
                DirectPreviewStatus = "Confirmed", ApproachPreviewStatus = "Confirmed"
            };
            string routedSplit = InspectionAndMetaToolHandler.FormatSplitPreviewBlocks(
                new BattlePreviewRequestDto { Approach = new RouteOptions() }, routedPreview);
            Assert(routedSplit.Contains("DirectOrderValid=unverified@F782", StringComparison.Ordinal),
                $"Routed preview without native direct validator must show unverified:\n{routedSplit}");

            var fogView = MakePreviewView(ownMovementRatio: 1f, originWater: false, targetWater: true, targetVis: "ExploredFogged", atWar: false);
            var fogDenied = new BattlePreviewDto
            {
                ResultFrame = 783, Succeeded = true, IsValid = true, EngineValid = true, IsFinished = false,
                DefenderEmpireIndex = 0, DefenderGuid = 7250UL, DefenderKind = "Army", BattleTileIndex = 32 * 80 + 20,
                DirectPreviewStatus = "Confirmed", ApproachPreviewStatus = "Omitted",
                DirectOrderAllowed = false, BattleCreationAllowed = false,
                AttackDiplomaticAbility = false, AttackerIsAdjacent = false
            };
            string fogSplit = InspectionAndMetaToolHandler.FormatSplitPreviewBlocks(
                new BattlePreviewRequestDto { ArmyGuid = 5225UL }, fogDenied, fogView, fogView.Military.OwnArmies[0]);
            Assert(fogSplit.Contains("DiplomaticState(HasAttackDiplomaticAbility=false)", StringComparison.Ordinal) &&
                   fogSplit.Contains("NotAdjacent(AttackerIsAdjacent=false)", StringComparison.Ordinal) &&
                   !fogSplit.Contains("WaterLandMismatch", StringComparison.Ordinal),
                $"Fogged target tile must never leak WaterLandMismatch:\n{fogSplit}");
        });

        run("SR25-MT-3: LiveFormationPanel triad note, pure LF, zero BOM, line caps, and PY_COUNT == 0", () =>
        {
            var view = MakePreviewView(ownMovementRatio: 1f, originWater: false, targetWater: false, targetVis: "LiveVisible", atWar: true);
            var menu = LiveFormationPanel.ReadAsync(view, 2, 148, "actions:army:5225", null,
                (q, _) => Task.FromResult<FormationMenu?>(new FormationMenu
                {
                    Selection = q, Frame = 784,
                    Buttons = new List<FormationButton>
                    {
                        new FormationButton
                        {
                            Name = "AttackArmy", ActionValue = 0, Ready = false,
                            OwnRestrictions = new[] { "NoTargetAround" },
                            FailureFlags = new List<EngineFlags> { new EngineFlags { EnumType = "ArmyActionFailureFlags_Part1", MaskHex = "0x1", Names = new[] { "NoTargetAround" } } }
                        }
                    }
                }), CancellationToken.None).GetAwaiter().GetResult();
            Assert(menu.Succeeded &&
                   menu.Feedback.Contains("RequestBattlePreview", StringComparison.Ordinal) &&
                   menu.Feedback.Contains("DirectOrderValid=true", StringComparison.Ordinal),
                $"LiveFormationPanel must clarify RequestArmyAction vs RequestBattlePreview vs ValidateBattleCreation:\n{menu.Feedback}");

            string root = FindRepoRoot();
            foreach (var (rel, cap) in new[]
            {
                ("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.BattlePreview.cs", 900),
                ("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.cs", 600),
                ("src/HumankindArena.Orchestrator/Tools/LiveFormationPanel.cs", 300),
                ("src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs", 880),
                ("src/HumankindArena.Orchestrator/Tests/SR25MilTacticalPatchTests.cs", 250)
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

    private static EmpireCompleteHumanView MakePreviewView(float ownMovementRatio, bool originWater, bool targetWater, string targetVis, bool atWar)
    {
        const int w = 80;
        int ownTile = 31 * w + 19;
        int tgtTile = 32 * w + 20;
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = 2, Turn = 148, SandboxFrame = 780, IsAlive = true, WorldWidth = w, WorldHeight = 50,
                GameId = "sr25-g", LoadId = "sr25-l", BridgeVersion = ArenaRelease.Current
            },
            Economy = new EconomyAndResourcesState { MoneyStock = 100f },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                ExploredHexTiles = new List<HexTileCompleteState>
                {
                    new HexTileCompleteState { TileIndex = ownTile, Column = 19, Row = 31, IsWater = originWater, VisibilityState = "LiveVisible" },
                    new HexTileCompleteState { TileIndex = tgtTile, Column = 20, Row = 32, IsWater = targetWater, VisibilityState = targetVis }
                }
            },
            Diplomacy = new DiplomacyCompleteState
            {
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new MajorDiplomaticRelationDto { OtherEmpireIndex = 0, DiplomaticState = atWar ? "War" : "Peace", IsAtWar = atWar }
                }
            },
            Military = new MilitaryCompleteState
            {
                OwnArmies = new List<ArmyCompleteState>
                {
                    new ArmyCompleteState
                    {
                        ArmyGuid = 5225UL, OwnerEmpireIndex = 2, TileIndex = ownTile, Column = 19, Row = 31,
                        MovementSpeed = 4f, IsLocked = false,
                        Units = new List<UnitCompleteState> { new UnitCompleteState { UnitGuid = 901UL, DefinitionName = "Unit_Pikeman", HealthRatio = 1f, MovementRatio = ownMovementRatio } }
                    }
                }
            }
        };
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) && Directory.Exists(Path.Combine(dir.FullName, "docs")))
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
